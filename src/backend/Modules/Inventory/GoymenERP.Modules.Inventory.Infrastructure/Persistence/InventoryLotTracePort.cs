using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.FutureSupply;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryLotTraceCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>ALS-D174: the lot commands on the caller's transaction. When a hold ends, the reservations that waited with the lot are linked.</summary>
internal sealed class InventoryLotTracePort(ICompanyContext companyContext, ISettingsPrerequisiteProvider settings,
    IInventoryGoodsReceiptFutureSupplyPortV1 futureSupply, TimeProvider timeProvider, IInventoryBaseUnitProductSourceV1? baseUnitProducts = null)
    : IInventoryLotTracePortV1
{
    public async Task<IInventoryLotTraceSessionV1> EnlistAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !ReferenceEquals(transaction.Connection, connection))
            throw new InvalidOperationException("Parti izi komutu çözümlenmiş şirket ve sahibin açık işlemini ister.");
        var company = new CompanyContext();
        company.Set(companyContext.CompanyId);
        var audit = new AuditEventCollector();
        var context = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer(connection, contextOwnsConnection: false)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            return new Session(context, new InventoryStore(context, company, audit, new InventoryKilogramScale(settings), timeProvider,
                baseUnitProducts: baseUnitProducts), futureSupply, connection, transaction, timeProvider);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    private sealed class Session(InventoryDbContext context, InventoryStore store, IInventoryGoodsReceiptFutureSupplyPortV1 futureSupply,
        DbConnection connection, DbTransaction transaction, TimeProvider clock) : IInventoryLotTraceSessionV1
    {
        private int started;

        public async Task<InventoryLotTraceResultV1> SetAsync(SetInventoryLotTraceV1 request, InventoryCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            RequireFirst();
            return await LinkAsync(await store.SetLotTraceAsync(request, metadata, cancellationToken), metadata, cancellationToken);
        }

        public async Task<InventoryLotTraceResultV1> ReleaseAsync(ReleaseInventoryLotTraceHoldV1 request, InventoryCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            RequireFirst();
            return await LinkAsync(await store.ReleaseLotTraceAsync(request, metadata, cancellationToken), metadata, cancellationToken);
        }

        private async Task<InventoryLotTraceResultV1> LinkAsync(InventoryLotTraceResultV1 result, InventoryCommandMetadata metadata, CancellationToken token)
        {
            if (result.IsReplay || result.Trace.TraceHold is not null) return result;
            var waiting = await context.LotTraceReservations.Where(row => row.LotId == result.Trace.LotId && row.LinkedAtUtc == null)
                .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.AcceptanceId).ToListAsync(token);
            if (waiting.Count == 0) return result;
            var linked = new List<InventoryGoodsReceiptFutureSupplyResultV1>();
            foreach (var row in waiting)
            {
                var request = JsonSerializer.Deserialize<InventoryGoodsReceiptFutureSupplyRequestV1>(row.RequestJson, InventoryStore.TraceJson)
                    ?? throw new InventoryLotTraceException(503, Codes.Unavailable);
                row.LinkedAtUtc = clock.GetUtcNow();
                // Goods that went back in the meantime leave the reservation waiting for the next receipt.
                if (await WhatIsLeftAsync(request, token) is not { } left) continue;
                try
                {
                    await using var session = await futureSupply.EnlistAsync(connection, transaction, token);
                    linked.Add(await session.ConvertAsync(left, metadata with { IdempotencyKey = $"{row.AcceptanceId:N}:lot-trace:{result.Trace.LotTraceVersion}" }, token));
                }
                catch (InventoryAllocationException exception)
                {
                    throw new InventoryLotTraceException(exception.Status == 409 ? 409 : 503,
                        exception.Status == 409 ? Codes.ConcurrentChange : Codes.Unavailable, exception);
                }
            }

            await context.SaveChangesAsync(token);
            return result with { FutureSupply = linked };
        }

        /// <summary>
        /// The stored request as it is true today: only the quantity that is still on the label, and only the reservations that still wait in
        /// the order the receiver chose. A part that went back, was scrapped or counted off stays reserved for the next receipt.
        /// </summary>
        private async Task<InventoryGoodsReceiptFutureSupplyRequestV1?> WhatIsLeftAsync(InventoryGoodsReceiptFutureSupplyRequestV1 request, CancellationToken token)
        {
            var stock = await context.Balances.AsNoTracking().Where(balance => balance.LabelId == request.LabelId && balance.QuantityKg > 0m).ToListAsync(token);
            if (stock.Count == 0) return null;
            var chosen = request.AllocationOrder ?? [];
            var active = await context.FutureSupplyAllocations.AsNoTracking().Where(row => row.PurchaseOrderLineId == request.PurchaseOrderGeneralLineId
                && row.Status == (int)FutureSupplyAllocationStatus.Active && chosen.Contains(row.Id)).Select(row => row.Id).ToListAsync(token);
            var order = request.AllocationOrder is null ? null : chosen.Where(active.Contains).ToArray();
            if (!decimal.TryParse(request.AcceptedQuantityText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var accepted)
                || !decimal.TryParse(request.ReceivedQuantityKgText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var received) || received <= 0m)
                throw new InventoryLotTraceException(503, Codes.Unavailable);
            var kilograms = stock.Sum(balance => balance.QuantityKg);
            if (kilograms >= received) return request with { AllocationOrder = order };

            // Goods bought by the piece are counted, not weighed back into pieces.
            var receivedPieces = await (from movement in context.Movements.AsNoTracking()
                                        where movement.Kind == (int)StockMovementKind.Receipt && movement.SourceId == request.AcceptanceId
                                        join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                                        where line.LabelId == request.LabelId
                                        select line.PieceCount).FirstOrDefaultAsync(token);
            var quantity = receivedPieces is { } pieces && pieces == accepted ? stock.Sum(balance => balance.PieceCount ?? 0)
                : decimal.Round(accepted * kilograms / received, FutureSupplyQuantity.MaximumDecimals, MidpointRounding.ToZero);
            return quantity <= 0m ? null : request with
            {
                AllocationOrder = order,
                AcceptedQuantityText = quantity.ToString("0.############", CultureInfo.InvariantCulture),
                ReceivedQuantityKgText = kilograms.ToString("0.############", CultureInfo.InvariantCulture),
            };
        }

        private void RequireFirst()
        {
            if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("One lot trace session runs one command.");
        }

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }
}
