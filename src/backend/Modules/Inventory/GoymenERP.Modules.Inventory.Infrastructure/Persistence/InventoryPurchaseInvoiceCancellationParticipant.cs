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
/// YOL-D153: takes a cancelled invoice's cost difference back out of the average, only while the whole difference is still in the
/// stock and nothing left the location since. Every other case is refused before a write; which cost the goods keep there is open.
/// Purchasing's transaction alone commits or rolls back.
/// </summary>
public sealed class InventoryPurchaseInvoiceCancellationParticipant : IInventoryPurchaseInvoiceCancellationParticipantV1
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
        if (applied.InitialRecognitions is { Count: > 0 } || applied.UnorderedBaseUnitRecognitions is { Count: > 0 }
            || applied.UnorderedBaseUnitInvoiceShares is { Count: > 0 })
        {
            throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.FirstCost);
        }

        if (applied.Receipts is null || applied.Positions is null)
        {
            throw Refused(503, InventoryPurchaseInvoiceCancellationCodesV1.Unavailable);
        }

        if (applied.CostDifferenceEventId is not null || applied.Positions.Any(position => position.UnabsorbedDifference.Value().Sign != 0))
        {
            throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.DifferenceNotInStock);
        }

        foreach (var position in applied.Positions)
        {
            await RequireNothingLeftAsync(application, position, cancellationToken);
        }

        var positions = new List<InventoryPurchaseInvoiceCancellationPositionV1>();
        foreach (var position in applied.Positions)
        {
            positions.Add(await TakeBackAsync(position, cancellationToken));
        }

        var result = new InventoryPurchaseInvoiceCancellationResultV1(company.CompanyId, request.CancellationId, request.InvoiceId,
            application.SourceEventId, positions, IsReplay: false, metadata.CorrelationId);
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
            RecordedAtUtc = clock.GetUtcNow(),
        });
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
    private async Task RequireNothingLeftAsync(PurchaseInvoiceCostApplicationRow application,
        InventoryPurchaseInvoiceCostPositionResultV1 position, CancellationToken token)
    {
        var lines = from line in context.MovementLines.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on line.MovementId equals movement.Id
            where line.LocationId == position.LocationId && line.ProductId == position.ProductId
            select new { line, movement };
        if (await lines.AnyAsync(row => row.line.Direction == (int)StockDirection.Out && !NotAnExit.Contains(row.movement.Kind)
            && row.movement.RecordedAtUtc >= application.RecordedAtUtc, token))
        {
            throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.GoodsLeft);
        }

        var completions = await (from row in lines
            join completion in context.ShipmentCostCompletions.AsNoTracking() on row.movement.Id equals completion.MovementId
            select completion.ResultJson).ToListAsync(token);
        var changed = position.RecordedPoolValueEffect.Value().Sign != 0;
        if (completions.Select(json => Read<StoredShipmentCostCompletion>(json).PoolVersion)
            .Any(version => version > position.PoolVersion || changed && version == position.PoolVersion))
        {
            throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.StockCostChanged);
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
                throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.StockCostChanged);
            }
        }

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
