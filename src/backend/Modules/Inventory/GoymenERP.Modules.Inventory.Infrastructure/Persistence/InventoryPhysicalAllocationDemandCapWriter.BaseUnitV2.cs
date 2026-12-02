using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.FutureSupply;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Engine = GoymenERP.Modules.Inventory.Infrastructure.Persistence.InventoryFutureAllocationEngine;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryPhysicalAllocationDemandCapWriter
{
    public Task<InventoryPhysicalAllocationResultV2> CreateBaseAsync(CreatePhysicalSalesAllocationV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
        inner.RunBaseAllocationAsync(async (fence, replayOnly) =>
        {
            if (request is not null && metadata is not null && !string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
                && request.SalesOrderId != Guid.Empty && request.SalesOrderLineId != Guid.Empty && request.ProductId != Guid.Empty
                && InventoryStore.TryBaseAllocationQuantity(request.Quantity, out var quantity)
                && !await IsReplayAsync(InventoryStore.CreateBaseAllocationCommand, metadata.IdempotencyKey, cancellationToken) && !replayOnly)
            {
                await AcquireBaseAllocationDemandLock(request.SalesOrderLineId, cancellationToken);
                await RequireBaseRoomAsync(request.SalesOrderId, request.SalesOrderLineId, request.ProductId, request.LabelId, quantity, fence, cancellationToken);
            }
            return await inner.StageCreateBaseAllocationAsync(request!, metadata!, fence, replayOnly, cancellationToken);
        }, freshAuthorityFence, cancellationToken);

    public Task<InventoryPhysicalAllocationResultV2> ReleaseBaseAsync(Guid allocationId, ReleasePhysicalAllocationV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
        inner.RunBaseAllocationAsync((fence, replayOnly) => inner.StageReleaseBaseAllocationAsync(allocationId, request, metadata, fence, replayOnly, cancellationToken), freshAuthorityFence, cancellationToken);

    public Task<InventoryPhysicalAllocationChangeResultV2> ChangeBaseAsync(Guid allocationId, ChangePhysicalSalesAllocationV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
        inner.RunBaseAllocationAsync(async (fence, replayOnly) =>
        {
            if (request is not null && metadata is not null && !string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
                && request.SalesOrderId != Guid.Empty && request.SalesOrderLineId != Guid.Empty && request.ProductId != Guid.Empty
                && InventoryStore.TryBaseAllocationQuantity(request.Quantity, out var quantity)
                && !await IsReplayAsync(InventoryStore.ChangeBaseAllocationCommand, metadata.IdempotencyKey, cancellationToken) && !replayOnly)
            {
                await AcquireBaseAllocationDemandLock(request.SalesOrderLineId, cancellationToken);
                var previous = await dbContext.BaseUnitAllocations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == allocationId, cancellationToken);
                await fence(cancellationToken);
                if (previous is not null && previous.DemandId == request.SalesOrderId && previous.DemandLineId == request.SalesOrderLineId
                    && previous.DemandKind == InventoryAllocationDemandKindsV1.SalesOrderLine && previous.DemandProductId == request.ProductId)
                {
                    _ = await ReadBaseDemandUnitAsync(request.SalesOrderId, request.SalesOrderLineId, request.ProductId, request.TargetLabelId, fence, cancellationToken);
                    // Decrease/release cannot make a previously overallocated line worse. Increases alone use its true cap.
                    if (quantity > previous.RemainingBaseQuantity)
                        await RequireBaseRoomAsync(request.SalesOrderId, request.SalesOrderLineId, request.ProductId, request.TargetLabelId,
                            quantity - previous.RemainingBaseQuantity, fence, cancellationToken);
                }
            }
            return await inner.StageChangeBaseAllocationAsync(allocationId, request!, metadata!, fence, replayOnly, cancellationToken);
        }, freshAuthorityFence, cancellationToken);

    private async Task AcquireBaseAllocationDemandLock(Guid lineId, CancellationToken token)
    {
        if (salesLineLocks is null || dbContext.Database.CurrentTransaction is null) throw Engine.Error(503, InventoryAllocationCodesV1.InvalidReference);
        try { await salesLineLocks.Bind(dbContext.Database.GetDbConnection(), dbContext.Database.CurrentTransaction.GetDbTransaction()).AcquireAsync(lineId, token); }
        catch (SalesOrderLineBusyException error) { throw Engine.Error(409, error.Code, error); }
    }

    private async Task RequireBaseRoomAsync(Guid orderId, Guid lineId, Guid productId, Guid labelId, decimal added,
        Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var (demand, unit) = await ReadBaseDemandUnitAsync(orderId, lineId, productId, labelId, fence, token);
        // The native base branch never invokes the KG converter, including when no earlier base allocation exists.
        if (await dbContext.Allocations.AsNoTracking().AnyAsync(row => row.DemandKind == InventoryAllocationDemandKindsV1.SalesOrderLine
                && row.DemandId == orderId && row.DemandLineId == lineId && row.Status == (int)StockAllocationStatus.Active, token)
            || await dbContext.FutureSupplyAllocations.AsNoTracking().AnyAsync(row => row.DemandKind == InventoryFutureAllocationKindsV1.SalesOrderLine
                && row.DemandId == orderId && row.DemandLineId == lineId && row.Status == (int)FutureSupplyAllocationStatus.Active && row.PurchaseUnitId != unit, token))
            throw Engine.Error(422, InventoryAllocationCodesV1.UnitConversionUnavailable);
        var outcome = await InventoryAllocationDemandCap.CheckAsync(dbContext, unitConverter, demand,
            InventoryAllocationDemandCapRequest.Future(added, unit), 0m, token); await fence(token);
        if (outcome != InventoryAllocationDemandCapOutcome.Fits)
            throw Engine.Error(outcome == InventoryAllocationDemandCapOutcome.Exceeds ? 409 : outcome == InventoryAllocationDemandCapOutcome.ConversionUnavailable ? 422 : 503,
                outcome == InventoryAllocationDemandCapOutcome.Exceeds ? InventoryAllocationCodesV1.ExceedsDemandOpenQuantity
                    : outcome == InventoryAllocationDemandCapOutcome.ConversionUnavailable ? InventoryAllocationCodesV1.UnitConversionUnavailable : InventoryAllocationCodesV1.InvalidReference);
    }
    private async Task<(InventoryFutureDemandLineV1 Demand, Guid Unit)> ReadBaseDemandUnitAsync(Guid orderId, Guid lineId, Guid productId,
        Guid labelId, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var demand = await ReadNativeDemandAsync(orderId, lineId, productId, token);
        var label = await dbContext.Labels.AsNoTracking().SingleOrDefaultAsync(x => x.Id == labelId, token); await fence(token);
        if (label is null || label.ProductId != productId || label.StockQuantityKind != 2 || label.StockUnitId is not { } unit || unit != demand.UnitId)
            throw Engine.Error(422, InventoryAllocationCodesV1.UnitConversionUnavailable);
        return (demand, unit);
    }

}
