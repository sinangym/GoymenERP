using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// YOL-D253: takes a cancelled invoice's cost difference back out of the average while the whole difference is still in the stock.
/// SAT-D544: goods that were only sold since, and never lay with goods of another cost, go back to the cost they had before; the sold part
/// is corrected on its own. Everything else is refused before a write.
/// Purchasing's transaction alone commits or rolls back.
/// </summary>
public sealed partial class InventoryPurchaseInvoiceCancellationParticipant : IInventoryPurchaseInvoiceCancellationParticipantV1
{
    private const string EventType = "inventory.purchase-invoice-cost.reversed.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid Tl = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly int[] NotAnExit = [(int)StockMovementKind.Receipt, (int)StockMovementKind.Block, (int)StockMovementKind.Release];
    private readonly InventoryDbContext context;
    private readonly CompanyContext company;
    private readonly AuditEventCollector audit;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly TimeProvider clock;
    private int started;

    private InventoryPurchaseInvoiceCancellationParticipant(InventoryDbContext context, CompanyContext company, AuditEventCollector audit,
        DbConnection connection, DbTransaction transaction, TimeProvider clock)
    {
        this.context = context;
        this.company = company;
        this.audit = audit;
        this.connection = connection;
        this.transaction = transaction;
        this.clock = clock;
    }

    public static async Task<IInventoryPurchaseInvoiceCancellationParticipantV1> EnlistAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, CancellationToken cancellationToken = default, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty || connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || transaction.IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Inventory requires a company and the owner's open Serializable transaction.");
        }

        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        var context = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            return new InventoryPurchaseInvoiceCancellationParticipant(context, company, audit, connection, transaction,
                clock ?? TimeProvider.System);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public async Task<InventoryPurchaseInvoiceCancellationResultV1> StageAsync(InventoryPurchaseInvoiceCancellationRequestV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            throw new InvalidOperationException("One participant stages one cancellation.");
        }

        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection))
        {
            throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable);
        }

        Validate(request, metadata);
        var requestHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, Json)));
        var application = await context.PurchaseInvoiceCostApplications.AsNoTracking()
            .SingleOrDefaultAsync(row => row.InvoiceId == request.InvoiceId, cancellationToken)
            ?? throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.CostNotApplied);
        if (application.SourceEventId != request.FinalizedEventId || application.InvoiceVersion != request.FinalizedInvoiceVersion
            || application.AdmissionId != request.AdmissionId)
        {
            throw Refused(400, InventoryPurchaseInvoiceCancellationCodesV1.InvalidRequest);
        }

        var previous = await context.PurchaseInvoiceCostReversals.AsNoTracking().SingleOrDefaultAsync(
            row => row.SourceEventId == application.SourceEventId || row.CancellationId == request.CancellationId, cancellationToken);
        if (previous is not null)
        {
            if (previous.RequestSha256 != requestHash || previous.CancelledBy != metadata.ActorId)
            {
                throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.AlreadyCancelled);
            }

            return Read<InventoryPurchaseInvoiceCancellationResultV1>(previous.ResultJson) with { IsReplay = true };
        }

        var applied = Read<InventoryPurchaseInvoiceCostApplicationResultV1>(application.ResultJson);
        if (applied.UnorderedBaseUnitRecognitions is { Count: > 0 } || applied.UnorderedBaseUnitInvoiceShares is { Count: > 0 })
        {
            throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.FirstCost);
        }

        if (applied.Receipts is null || applied.Positions is null)
        {
            throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable);
        }

        // An invoice that gave the stock nothing has nothing to take back here; what it gave to the cost of sales is its own event.
        var changed = applied.Positions.Where(position => position.RecordedPoolValueEffect.Value().Sign != 0).ToArray();
        var untouched = new HashSet<InventoryPurchaseInvoiceCostPositionResultV1>();
        var sold = new Dictionary<InventoryPurchaseInvoiceCostPositionResultV1, SoldGoods>();
        foreach (var position in changed)
        {
            if (await IsWholeInStockAsync(application, position, cancellationToken)) untouched.Add(position);
            else sold.Add(position, await TraceKnownAsync(applied, position, cancellationToken));
        }

        var first = new List<SoldGoods>();
        foreach (var group in (applied.InitialRecognitions ?? []).SelectMany(line => line.Receipts.Select(receipt => (line, receipt)))
            .GroupBy(row => (row.line.ProductId, row.receipt.ReceiptLocationId)))
        {
            first.Add(await TraceFirstCostAsync(applied, group.Key.ProductId, group.Key.ReceiptLocationId,
                [.. group.Select(row => row.receipt)], cancellationToken));
        }

        // Every refusal is behind; only now does anything change.
        var now = clock.GetUtcNow();
        var positions = new List<InventoryPurchaseInvoiceCancellationPositionV1>();
        var corrections = new List<InventoryShipmentCostCorrectionV1>();
        foreach (var position in changed)
        {
            positions.Add(untouched.Contains(position) ? await TakeBackAsync(position, cancellationToken)
                : await ReturnToPreviousCostAsync(application, position, sold[position], corrections, metadata, now, cancellationToken));
        }

        foreach (var goods in first)
        {
            if (await WithdrawFirstCostAsync(application, goods, corrections, metadata, now, cancellationToken) is { } position)
            {
                positions.Add(position);
            }
        }

        Guid? costOfSalesEvent = corrections.Count > 0 || applied.CostDifferenceEventId is not null ? Guid.NewGuid() : null;
        var result = new InventoryPurchaseInvoiceCancellationResultV1(company.CompanyId, request.CancellationId, request.InvoiceId,
            application.SourceEventId, positions, IsReplay: false, metadata.CorrelationId, costOfSalesEvent,
            corrections.Count == 0 ? null : corrections);
        var resultJson = JsonSerializer.Serialize(result, Json);
        context.PurchaseInvoiceCostReversals.Add(new PurchaseInvoiceCostReversalRow
        {
            CompanyId = company.CompanyId,
            SourceEventId = application.SourceEventId,
            CancellationId = request.CancellationId,
            RequestSha256 = requestHash,
            ResultJson = resultJson,
            Reason = request.Reason,
            CancelledOn = request.CancelledOn,
            CancelledBy = metadata.ActorId,
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = now,
        });
        if (costOfSalesEvent is { } eventId)
        {
            Announce(eventId, request, application, applied, positions, corrections, metadata, now);
        }

        audit.Enqueue(new AuditEventDraft(company.CompanyId, EventType, InventoryPurchaseInvoiceCostDifferenceV1.AggregateType,
            request.InvoiceId.ToString("D"), "Reversed", request.FinalizedInvoiceVersion, request.FinalizedInvoiceVersion,
            AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes, application.ResultJson, resultJson,
            request.Reason, ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null, metadata.SourceChannel,
            metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 1205 or 2601 or 2627 })
        {
            throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.ConcurrentChange, exception);
        }

        return result;
    }

    /// <summary>
    /// The recorded times name a physical exit; the average's own version chain proves it without a clock. Every version after the
    /// invoice must belong to a receipt, another invoice or another cancellation: those add or remove their own exact value and leave this
    /// invoice's value whole. Any other writer took goods out at, or recalculated, the average that contained this invoice.
    /// </summary>
    private async Task<bool> IsWholeInStockAsync(PurchaseInvoiceCostApplicationRow application,
        InventoryPurchaseInvoiceCostPositionResultV1 position, CancellationToken token)
    {
        var lines = from line in context.MovementLines.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on line.MovementId equals movement.Id
            where line.LocationId == position.LocationId && line.ProductId == position.ProductId
            select new { line, movement };
        if (await lines.AnyAsync(row => row.line.Direction == (int)StockDirection.Out && !NotAnExit.Contains(row.movement.Kind)
            && row.movement.RecordedAtUtc >= application.RecordedAtUtc, token))
        {
            return false;
        }

        var completions = await (from row in lines
            join completion in context.ShipmentCostCompletions.AsNoTracking() on row.movement.Id equals completion.MovementId
            select completion.ResultJson).ToListAsync(token);
        completions.AddRange(await (from row in lines
            join correction in context.ShipmentCostCorrections.AsNoTracking() on row.movement.Id equals correction.MovementId
            where correction.ResultJson != null
            select correction.ResultJson).ToListAsync(token));
        if (completions.Select(json => StoredShipmentCostCompletion.Read(json, Json).PoolVersion).Any(version => version >= position.PoolVersion))
        {
            return false;
        }

        var explained = (await (from row in lines
            join stamp in context.MovementCostStamps.AsNoTracking() on new { row.line.MovementId, row.line.LineNumber }
                equals new { stamp.MovementId, stamp.LineNumber }
            where row.movement.Kind == (int)StockMovementKind.Receipt && stamp.CurrencyId == Tl && stamp.LedgerVersion > position.PoolVersion
            select stamp.LedgerVersion!.Value).ToListAsync(token)).ToHashSet();
        var others = await context.PurchaseInvoiceCostApplications.AsNoTracking()
            .Where(row => row.SourceEventId != application.SourceEventId && row.RecordedAtUtc >= application.RecordedAtUtc)
            .Select(row => row.ResultJson).ToListAsync(token);
        foreach (var other in others.Select(Read<InventoryPurchaseInvoiceCostApplicationResultV1>))
        {
            explained.UnionWith((other.Positions ?? []).Where(row => Same(row.ProductId, row.LocationId)).Select(row => row.PoolVersion));
            explained.UnionWith((other.InitialRecognitions ?? []).SelectMany(row => row.Positions
                .Where(item => Same(row.ProductId, item.LocationId)).Select(item => item.PoolVersion)));
        }

        var reversals = await context.PurchaseInvoiceCostReversals.AsNoTracking()
            .Where(row => row.RecordedAtUtc >= application.RecordedAtUtc).Select(row => row.ResultJson).ToListAsync(token);
        explained.UnionWith(reversals.Select(Read<InventoryPurchaseInvoiceCancellationResultV1>).SelectMany(row => row.Positions)
            .Where(row => Same(row.ProductId, row.LocationId)).Select(row => row.PoolVersion));
        var pool = await PoolAsync(position, token);
        for (var version = position.PoolVersion + 1; version <= pool.Version; version++)
        {
            if (!explained.Contains(version))
            {
                return false;
            }
        }

        return true;

        bool Same(Guid product, Guid location) => product == position.ProductId && location == position.LocationId;
    }

    private async Task<InventoryPurchaseInvoiceCancellationPositionV1> TakeBackAsync(InventoryPurchaseInvoiceCostPositionResultV1 position,
        CancellationToken token)
    {
        var pool = await PoolAsync(position, token);
        var before = pool.ExactPosition!;
        // The value the invoice really added at the recorded average precision, so an untouched pool returns to its former average exactly.
        var step = AverageCostLateInvoiceDifferenceCalculator.ApplyExact(before, position.RecordedPoolValueEffect.Value().Multiply(-1m));
        if (step.UnabsorbedDifference.Sign != 0)
        {
            throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable);
        }

        var version = step.AbsorbedDifference.Sign == 0 ? pool.Version : await InventoryStore.WriteCostPoolAsync(context, company, clock,
            position.LocationId, position.ProductId, Tl, pool, step.Position, token);
        return new(position.ProductId, position.LocationId, InventoryExactCostRatioV1.From(step.RecordedPoolValueEffect),
            before.AverageCostPerKg, step.Position.AverageCostPerKg, version);
    }

    private async Task<InventoryStore.CostPool> PoolAsync(InventoryPurchaseInvoiceCostPositionResultV1 position, CancellationToken token)
    {
        var pool = await InventoryStore.ReadCostPoolAsync(context, company, position.LocationId, position.ProductId, Tl, token);
        return pool is { IsConsistent: true, ExactPosition: not null } ? pool
            : throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable);
    }

    private void Validate(InventoryPurchaseInvoiceCancellationRequestV1 request, InventoryCommandMetadata metadata)
    {
        if (request.CompanyId != company.CompanyId || request.CancellationId == Guid.Empty || request.InvoiceId == Guid.Empty
            || request.FinalizedEventId == Guid.Empty || request.AdmissionId == Guid.Empty || request.FinalizedInvoiceVersion < 1
            || request.CancelledOn == default || !Text(request.Reason, 1000) || !Text(metadata.ActorId, 128)
            || !Text(metadata.PermissionCode, 256) || !Text(metadata.CorrelationId, 128) || !Text(metadata.IdempotencyKey, 256)
            || !Text(metadata.SourceChannel, 128))
        {
            throw Refused(400, InventoryPurchaseInvoiceCancellationCodesV1.InvalidRequest);
        }

        static bool Text(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;
    }

    private static T Read<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable);
        }
        catch (JsonException exception)
        {
            throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable, exception);
        }
    }

    private static InventoryPurchaseInvoiceCancellationException Refused(int status, string code, Exception? inner = null) => new(status, code, inner);

    public ValueTask DisposeAsync() => context.DisposeAsync();
}
