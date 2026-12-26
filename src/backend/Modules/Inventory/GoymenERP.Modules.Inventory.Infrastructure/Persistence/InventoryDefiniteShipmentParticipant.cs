using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Inventory's single-use participant in the central host's already-open definite-shipment
/// transaction. It flushes Inventory rows but never commits, rolls back or closes borrowed handles.
/// </summary>
public sealed partial class InventoryDefiniteShipmentParticipant : IInventoryDefiniteShipmentParticipantV1
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private readonly InventoryDbContext context;
    private readonly InventoryStore store;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly Guid companyId;
    private readonly TimeProvider clock;
    private readonly Func<CancellationToken, Task>? onStaged;
    private int started;
    private bool disposed;

    private InventoryDefiniteShipmentParticipant(InventoryDbContext context, InventoryStore store,
        DbConnection connection, DbTransaction transaction, Guid companyId, TimeProvider clock,
        Func<CancellationToken, Task>? onStaged)
    {
        this.context = context;
        this.store = store;
        this.connection = connection;
        this.transaction = transaction;
        this.companyId = companyId;
        this.clock = clock;
        this.onStaged = onStaged;
    }

    public static async Task<InventoryDefiniteShipmentParticipant> EnlistAsync(
        DbConnection connection,
        DbTransaction transaction,
        Guid companyId,
        ISettingsPrerequisiteProvider settings,
        CancellationToken cancellationToken = default,
        TimeProvider? clock = null,
        Func<CancellationToken, Task>? onStaged = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(settings);
        if (companyId == Guid.Empty || connection.State != ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new InvalidOperationException("Inventory requires a company and the owner's open transaction.");
        }

        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company))
            .Options;
        var context = new InventoryDbContext(options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            var effectiveClock = clock ?? TimeProvider.System;
            var store = new InventoryStore(context, company, audit, new InventoryKilogramScale(settings), effectiveClock);
            return new InventoryDefiniteShipmentParticipant(context, store, connection, transaction, companyId, effectiveClock, onStaged);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public async Task<InventoryDefiniteShipmentResultV1> StageAsync(
        InventoryDefiniteShipmentRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await StageCoreAsync(request, metadata, cancellationToken);
        }
        catch (Exception victim) when (InventoryStore.IsDeadlockVictim(victim))
        {
            // SQL Server has rolled the owner's transaction back: nothing of this attempt remains, so the owner answers the
            // retryable conflict (same key, one effect) instead of a raw database error.
            throw Refused(409, InventoryDefiniteShipmentCodesV1.ConcurrentChange,
                new InventoryStoreException(InventoryStoreCodes.ConcurrentChange,
                    "Aynı stokta başka bir işlem sürüyordu; hiçbir şey kaydedilmedi.", victim));
        }
    }

    private async Task<InventoryDefiniteShipmentResultV1> StageCoreAsync(
        InventoryDefiniteShipmentRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        EnsureActive();
        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            throw new InvalidOperationException("An Inventory participant can execute only one command attempt.");
        }

        var quantity = InventoryDefiniteShipmentContractV1.Validate(request, metadata, companyId);
        var keyHash = Hash(metadata.IdempotencyKey);
        var payloadHash = RequestHash(request);
        var existing = await context.Commands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == InventoryDefiniteShipmentOutboxV1.SourceOperation
            && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (existing is not null)
        {
            if (!string.Equals(existing.ActorId, metadata.ActorId, StringComparison.Ordinal)
                || !string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw Refused(409, InventoryDefiniteShipmentCodesV1.IdempotencyConflict);
            }

            var replay = JsonSerializer.Deserialize<InventoryDefiniteShipmentResultV1>(existing.ResultJson, Json)
                ?? throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
            return replay with { IsReplay = true, OriginalCorrelationId = existing.CorrelationId };
        }

        await AcquirePhysicalValidationAsync(store.LockPhysicalValidationAsync, cancellationToken);
        var allocationRow = await context.Allocations.SingleOrDefaultAsync(row => row.Id == request.AllocationId,
            cancellationToken) ?? throw Refused(404, InventoryDefiniteShipmentCodesV1.InvalidReference);
        // B-01: a definite shipment consumes only a Sales order line's allocation (or a legacy row without demand); a
        // Manufacturing plan input is never shipped, whatever id the caller supplies.
        if (allocationRow.DemandKind is not null
            && !string.Equals(allocationRow.DemandKind, InventoryAllocationDemandKindsV1.SalesOrderLine,
                StringComparison.Ordinal))
        {
            throw Refused(404, InventoryDefiniteShipmentCodesV1.InvalidReference);
        }
        var labelRow = await context.Labels.SingleOrDefaultAsync(row => row.Id == request.LabelId, cancellationToken)
            ?? throw Refused(404, InventoryDefiniteShipmentCodesV1.InvalidReference);
        var expectedAllocationVersion = long.Parse(request.ExpectedAllocationVersion, CultureInfo.InvariantCulture);
        var expectedLabelVersion = long.Parse(request.ExpectedLabelVersion, CultureInfo.InvariantCulture);
        if (labelRow.Version != expectedLabelVersion)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.LabelVersionConflict);
        }

        MaterialLabel label;
        StockPosition position;
        StockAllocation allocation;
        try
        {
            label = await RestoreLabelAsync(labelRow, cancellationToken);
            position = new StockPosition(companyId,
                new StockOwner((StockPartyKind)allocationRow.OwnerKind, allocationRow.OwnerId),
                new StockCustodian((StockPartyKind)allocationRow.CustodianKind, allocationRow.CustodianId),
                allocationRow.LocationId, label, (BlockState)allocationRow.Block);
            allocation = StockAllocation.Restore(allocationRow.Id, position,
                Kilograms.Positive(allocationRow.AllocatedKg),
                Kilograms.Of(allocationRow.RemainingKg), allocationRow.Version,
                (StockAllocationStatus)allocationRow.Status,
                allocationRow.AllocatedPieces is { } allocatedPieces ? PieceCount.Of(allocatedPieces) : null,
                allocationRow.RemainingPieces is { } remainingPieces ? PieceCount.Of(remainingPieces) : null);
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
        }

        // An allocation stored before the Sales ownership gate (or any legacy row) may still name a position this
        // company does not own and hold; a definite shipment never consumes one (#479 review P2-2).
        // TODO(#66/5830378162): replace with the accepted customer-owned/fason rule once decided.
        if (!InventorySalesOwnershipGuardV1.IsCompanyOwnedAndHeld(position.Owner.Kind, position.Owner.Id,
                position.Custodian.Kind, position.Custodian.Id, companyId))
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.OwnerNotCompany);
        }

        if (!label.IsReleasableForProductionOrShipment)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.LabelNotReleasable);
        }
        PieceCount? pieces;
        try
        {
            pieces = request.PieceCount is { } count ? PieceCount.Positive(count) : null;
        }
        catch (InventoryRuleException)
        {
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidQuantity);
        }

        // SAT-D320 (3): every remaining piece at a lower scale weight goes with that weight; the rest is free stock again.
        var reservedKg = allocation.Remaining.Value;
        var shortWeighed = allocation.LowerToShortWeighing(expectedAllocationVersion, request.LabelId, quantity, pieces);
        var shortfallApprovalId = shortWeighed
            ? await RequireShortfallApprovalAsync(request, allocationRow.Version, Kilograms.Of(reservedKg), quantity, metadata, cancellationToken)
            : null;
        var weighing = await ReadWeighingDifferenceAsync(request, allocation, position, quantity, pieces, cancellationToken);
        if (weighing.EntryKg > 0m)
        {
            allocation.RaiseToWeighed(expectedAllocationVersion, request.LabelId, quantity, pieces);
        }

        try
        {
            // KLN-D119 / SAT-D434 (AK-4b): an allocation that holds pieces gives them up with its kilograms.
            var short_ = quantity.Value - allocation.Remaining.Value;
            if (short_ > 0m && request.WeighingExcessKg is { } weighed
                && decimal.TryParse(weighed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var allowed)
                && short_ <= allowed)
            {
                await RequirePhysicalForWeighingAsync(allocationRow, quantity.Value, cancellationToken);
                allocation.ConsumeWithWeighingExcess(expectedAllocationVersion, request.LabelId, quantity, Kilograms.Positive(short_), pieces);
            }
            else
            {
                allocation.Consume(expectedAllocationVersion, request.LabelId, quantity, pieces);
            }
        }
        catch (StockAllocationException exception)
        {
            throw exception.Failure switch
            {
                StockAllocationFailure.VersionConflict => Refused(409, InventoryDefiniteShipmentCodesV1.AllocationVersionConflict),
                StockAllocationFailure.StateConflict => Refused(409, InventoryDefiniteShipmentCodesV1.AllocationState),
                StockAllocationFailure.LabelMismatch => Refused(409, InventoryDefiniteShipmentCodesV1.AllocationLabelMismatch),
                StockAllocationFailure.Insufficient or StockAllocationFailure.PiecesInsufficient =>
                    Refused(409, InventoryDefiniteShipmentCodesV1.AllocationInsufficient),
                // The allocation holds pieces and the shipment names none, or pieces and kilograms do not run out together.
                StockAllocationFailure.PiecesRequired or StockAllocationFailure.PiecesInvalid =>
                    Refused(400, InventoryDefiniteShipmentCodesV1.InvalidQuantity),
                _ => Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable),
            };
        }

        var movement = new StockMovement(request.MovementId, companyId, StockMovementKind.Issue,
            request.OccurredAtUtc,
            new StockSourceReference("logistics.definite-shipment", request.ShipmentId,
                request.LoadingInstructionLineId),
            [new StockMovementLine(position, StockDirection.Out, quantity, pieces)], CostResult.NotCalculated);
        if (weighing.EntryKg > 0m)
        {
            await StageOrRefuseAsync(WeighingEntryMovement(request, weighing, position, pieces), metadata, cancellationToken);
            store.UseWeighingEntry(movement.Id, weighing.MovementId, weighing.EntryKg);
        }

        await StageOrRefuseAsync(movement, metadata, cancellationToken);
        if (weighing.EntryKg > 0m)
        {
            AnnounceWeighingEntry(request, weighing, position, metadata);
        }

        var versionBefore = allocationRow.Version;
        var remainingBefore = allocationRow.RemainingKg;
        var raisedKg = allocation.Allocated.Value - allocationRow.AllocatedKg;
        allocationRow.AllocatedKg = allocation.Allocated.Value;
        allocationRow.RemainingKg = allocation.Remaining.Value;
        allocationRow.RemainingPieces = allocation.RemainingPieces?.Value;
        allocationRow.Status = (int)allocation.Status;
        allocationRow.Version = allocation.Version;
        allocationRow.UpdatedAtUtc = clock.GetUtcNow();

        // KLN-D39: the stock leaves from the loaded label; when it is a substitute the answer and the event name its own product.
        var isSubstitute = allocationRow.DemandProductId is { } ordered && ordered != labelRow.ProductId;
        var outboxMessageId = Guid.NewGuid();
        var result = new InventoryDefiniteShipmentResultV1(companyId, request.ShipmentId,
            allocation.Id, allocation.Version.ToString(CultureInfo.InvariantCulture), allocation.Remaining.ToString(),
            label.Id, labelRow.Version.ToString(CultureInfo.InvariantCulture), request.MovementId, outboxMessageId,
            IsReplay: false, OriginalCorrelationId: metadata.CorrelationId,
            WeighingEntryKg: Kilograms.Of(weighing.EntryKg).ToString(), PhysicalKgBefore: Kilograms.Of(weighing.LabelKg).ToString(),
            WeighingEntryMovementId: weighing.EntryKg > 0m ? weighing.MovementId : null,
            WeighingRaisedKg: weighing.EntryKg > 0m ? Kilograms.Of(quantity.Value - reservedKg).ToString() : null,
            // A weighing-difference entry records its own raise (WeighingRaisedKg); this one is the below-band excess only.
            AllocationRaisedKg: weighing.EntryKg <= 0m && raisedKg > 0m ? Kilograms.Positive(raisedKg).ToString() : null,
            LabelProductId: isSubstitute ? labelRow.ProductId : null, LabelProductVersion: isSubstitute ? labelRow.ProductVersion : null);
        var payload = new InventoryDefiniteShipmentRecordedV1(companyId, request.ShipmentId,
            request.LoadingInstructionId, request.LoadingInstructionLineId, allocation.Id,
            result.AllocationVersion, label.Id, result.LabelVersion, request.MovementId, quantity.ToString(),
            request.OccurredAtUtc, metadata.CorrelationId, metadata.CausationId, result.LabelProductId, result.LabelProductVersion);
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = outboxMessageId,
            CompanyId = companyId,
            EventType = InventoryDefiniteShipmentOutboxV1.EventType,
            SchemaVersion = InventoryDefiniteShipmentOutboxV1.SchemaVersion,
            SourceOperation = InventoryDefiniteShipmentOutboxV1.SourceOperation,
            AggregateType = InventoryDefiniteShipmentOutboxV1.AggregateType,
            AggregateId = allocation.Id,
            AggregateVersion = allocation.Version,
            Sequence = allocation.Version,
            PayloadJson = JsonSerializer.Serialize(payload, Json),
            OccurredAtUtc = request.OccurredAtUtc,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = clock.GetUtcNow(),
        });
        context.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId,
            CommandName = InventoryDefiniteShipmentOutboxV1.SourceOperation,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = request.ShipmentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = clock.GetUtcNow(),
        });
        store.AuditDefiniteShipment(metadata, companyId, allocation.Id, versionBefore, allocation.Version,
            JsonSerializer.Serialize(new { version = versionBefore, remainingKg = remainingBefore }, Json),
            JsonSerializer.Serialize(new
            {
                version = allocation.Version,
                remainingKg = allocation.Remaining.Value,
                request.ShipmentId,
                request.MovementId,
                outboxMessageId,
                shortWeighing = shortWeighed
                    ? new
                    {
                        reservedKg,
                        weighedKg = quantity.Value,
                        differenceKg = reservedKg - quantity.Value,
                        approvalRatePercent = request.ShortfallApprovalRatePercent,
                        approvalId = shortfallApprovalId,
                    }
                    : null,
                weighingDifference = weighing.EntryKg > 0m
                    ? new
                    {
                        labelKg = weighing.LabelKg,
                        weighedKg = quantity.Value,
                        entryKg = weighing.EntryKg,
                        entryMovementId = weighing.MovementId,
                    }
                    : null,
            }, Json));

        if (onStaged is not null)
        {
            await onStaged(cancellationToken);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.ConcurrentChange);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.ConcurrentChange);
        }
        catch (DbUpdateException exception) when (!InventoryStore.IsDeadlockVictim(exception))
        {
            throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
        }

        return result;
    }

    private async Task StageOrRefuseAsync(StockMovement movement, InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        InventoryWriteOutcome movementOutcome;
        try
        {
            movementOutcome = await store.StageMovementAsync(movement, metadata, recordAudit: false, cancellationToken);
        }
        catch (InventoryRuleException exception) when (exception.Code == InventoryRuleCodes.NegativePhysicalStock)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.PhysicalStockInsufficient, exception);
        }
        catch (InventoryRuleException exception) when (exception.Code is InventoryRuleCodes.PieceCountRequired
            or InventoryRuleCodes.PieceCountNotTracked or InventoryRuleCodes.NegativePieceCount
            or InventoryRuleCodes.InvalidPieceCount)
        {
            // KLN-D119: an unknown, extra or impossible piece count for this label is the request's quantity fault.
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidQuantity, exception);
        }
        catch (InventoryStoreException exception) when (exception.Code is
            InventoryStoreCodes.MovementIdConflict or InventoryStoreCodes.DuplicateSource)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.IdempotencyConflict);
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.ConcurrentChange);
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryLotTraceCodesV1.Hold)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.PhysicalStockInsufficient, exception);
        }
        catch (Exception exception) when (exception is InventoryStoreException or InventoryRuleException)
        {
            throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
        }

        if (movementOutcome != InventoryWriteOutcome.Recorded)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.IdempotencyConflict);
        }
    }

    private async Task<MaterialLabel> RestoreLabelAsync(LabelRow row, CancellationToken cancellationToken)
    {
        var required = JsonSerializer.Deserialize<string[]>(row.RequiredDocumentsJson, Json)
            ?? throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
        var documents = await context.LabelDocuments.AsNoTracking().Where(item => item.LabelId == row.Id)
            .OrderBy(item => item.Sequence).Select(item =>
                new LabelDocumentAttachment(item.Kind, item.AttachedAtUtc, item.AttachedBy))
            .ToListAsync(cancellationToken);
        return MaterialLabel.Restore(row.Id, row.CompanyId, row.Code, row.ProductId, row.LotId,
            row.ProductVersion,
            required, row.HeatNumber, row.CoilNumber, [], documents);
    }

    private void EnsureActive()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || context.Database.CurrentTransaction is not { } enlisted
            || !ReferenceEquals(enlisted.GetDbTransaction(), transaction))
        {
            throw new InvalidOperationException("The owner's Inventory transaction is no longer active.");
        }
    }

    /// <summary>KLN-D119: the piece count joins the hash only when given, so every piece-less request keeps its stored hash.</summary>
    /// <summary>
    /// SAT-D322/D325/D342: a real weighing passes when this label physically holds it at this position in this state, even if
    /// part of it is reserved for another order (free stock is then shown negative for a while). Physical stock never goes
    /// below zero, another label or a blocked state is never used, and no stock is created.
    /// </summary>
    private async Task RequirePhysicalForWeighingAsync(AllocationRow row, decimal weighed, CancellationToken cancellationToken)
    {
        var physical = await context.Balances.AsNoTracking()
            .Where(candidate => candidate.LabelId == row.LabelId && candidate.Block == row.Block
                && candidate.OwnerKind == row.OwnerKind && candidate.OwnerId == row.OwnerId
                && candidate.CustodianKind == row.CustodianKind && candidate.CustodianId == row.CustodianId
                && candidate.LocationId == row.LocationId)
            .SumAsync(candidate => candidate.QuantityKg, cancellationToken);
        if (weighed > physical)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.WeighingStockShort);
        }
    }

    /// <summary>
    /// SAT-D531. Null: the shortfall is within the company's percent. Otherwise the approval of exactly this allocation version and
    /// weight, given by someone other than the person who ships it and those who entered the weight (SAT-D542).
    /// </summary>
    private async Task<Guid?> RequireShortfallApprovalAsync(InventoryDefiniteShipmentRequestV1 request, long allocationVersion,
        Kilograms reserved, Kilograms weighed, InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        if (request.ShortfallApprovalRatePercent is not (>= 0m and <= 100m and var rate))
        {
            throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
        }

        if (!ShipmentShortfallRule.NeedsApproval(reserved, weighed, rate))
        {
            return null;
        }

        if (request.WeightEnteredBy is not { } enteredBy)
        {
            throw Refused(503, InventoryDefiniteShipmentCodesV1.Unavailable);
        }

        var approval = await context.ShipmentShortfalls.AsNoTracking().SingleOrDefaultAsync(row => row.AllocationId == request.AllocationId
            && row.AllocationVersion == allocationVersion && row.WeighedKg == weighed.Value && row.Status == ShipmentShortfallRow.Approved,
            cancellationToken);
        return approval is not null && !string.Equals(approval.DecidedBy, metadata.ActorId, StringComparison.OrdinalIgnoreCase)
            && !enteredBy.Contains(approval.DecidedBy, StringComparer.OrdinalIgnoreCase)
            ? approval.Id
            : throw Refused(409, InventoryDefiniteShipmentCodesV1.ShortfallApprovalRequired);
    }

    private static string RequestHash(InventoryDefiniteShipmentRequestV1 request)
    {
        var core = KilogramRequestContent(request);
        // Each joins the hash only when given, so earlier keys replay unchanged.
        if (request is { RecordWeighingDifference: true, WeighingExcessKg: { } bothExcess })
        {
            return Hash(JsonSerializer.Serialize(new { core, pieceCount = request.PieceCount, recordWeighingDifference = true,
                weighingExcessKg = bothExcess }, Json));
        }

        if (request.RecordWeighingDifference)
        {
            return Hash(JsonSerializer.Serialize(new { core, pieceCount = request.PieceCount, recordWeighingDifference = true }, Json));
        }

        if (request.WeighingExcessKg is { } excess)
        {
            return Hash(JsonSerializer.Serialize(new { core, pieceCount = request.PieceCount, weighingExcessKg = excess }, Json));
        }

        return Hash(request.PieceCount is { } pieces
            ? JsonSerializer.Serialize(new { core, pieceCount = pieces }, Json)
            : JsonSerializer.Serialize(core, Json));
    }

    private static object KilogramRequestContent(InventoryDefiniteShipmentRequestV1 request) => new
        {
            request.CompanyId,
            request.ShipmentId,
            request.LoadingInstructionId,
            request.LoadingInstructionLineId,
            request.AllocationId,
            request.ExpectedAllocationVersion,
            request.LabelId,
            request.ExpectedLabelVersion,
            request.MovementId,
            request.QuantityKg,
            request.OccurredAtUtc,
        };

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToUpperInvariant();

    internal static async Task AcquirePhysicalValidationAsync(Func<CancellationToken, Task> acquire, CancellationToken token)
    {
        try { await acquire(token); }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            throw Refused(409, InventoryDefiniteShipmentCodesV1.ConcurrentChange, exception);
        }
    }

    private static InventoryDefiniteShipmentException Refused(int status, string code, Exception? inner = null) =>
        InventoryDefiniteShipmentException.Refused(status, code, inner);

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        await context.DisposeAsync();
    }
}
