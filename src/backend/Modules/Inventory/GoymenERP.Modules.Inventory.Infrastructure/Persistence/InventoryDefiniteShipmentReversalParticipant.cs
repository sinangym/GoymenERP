using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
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
using Codes = GoymenERP.Modules.Inventory.Application.InventoryDefiniteShipmentReversalCodesV1;
using Outbox = GoymenERP.Modules.Inventory.Application.InventoryDefiniteShipmentReversalOutboxV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>AG-081: the reversing side of <see cref="InventoryDefiniteShipmentParticipant"/> (same borrowed-handle rules).</summary>
public sealed partial class InventoryDefiniteShipmentReversalParticipant : IInventoryDefiniteShipmentReversalParticipantV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly InventoryDbContext context;
    private readonly InventoryStore store;
    private readonly AuditEventCollector audit;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly Guid companyId;
    private readonly TimeProvider clock;
    private int started;
    private bool disposed;

    private InventoryDefiniteShipmentReversalParticipant(InventoryDbContext context, InventoryStore store,
        AuditEventCollector audit, DbConnection connection, DbTransaction transaction, Guid companyId, TimeProvider clock)
    {
        this.context = context;
        this.store = store;
        this.audit = audit;
        this.connection = connection;
        this.transaction = transaction;
        this.companyId = companyId;
        this.clock = clock;
    }

    public static async Task<InventoryDefiniteShipmentReversalParticipant> EnlistAsync(DbConnection connection,
        DbTransaction transaction, Guid companyId, ISettingsPrerequisiteProvider settings,
        CancellationToken cancellationToken = default, TimeProvider? clock = null)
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
            return new InventoryDefiniteShipmentReversalParticipant(context, store, audit, connection, transaction, companyId,
                effectiveClock);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public async Task<InventoryDefiniteShipmentReversalResultV1> StageAsync(
        InventoryDefiniteShipmentReversalRequestV1 request, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await StageCoreAsync(request, metadata, cancellationToken);
        }
        catch (Exception victim) when (InventoryStore.IsDeadlockVictim(victim))
        {
            // As for the shipment itself: SQL Server has rolled the owner's transaction back, so the same key may retry.
            throw Refused(409, Codes.ConcurrentChange, new InventoryStoreException(InventoryStoreCodes.ConcurrentChange,
                "Aynı stokta başka bir işlem sürüyordu; hiçbir şey kaydedilmedi.", victim));
        }
    }

    private async Task<InventoryDefiniteShipmentReversalResultV1> StageCoreAsync(
        InventoryDefiniteShipmentReversalRequestV1 request, InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        EnsureActive();
        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            throw new InvalidOperationException("An Inventory participant can execute only one command attempt.");
        }

        Require(request, metadata);
        var keyHash = Hash(metadata.IdempotencyKey);
        // The time is the host's, not the caller's content: a retry of the same cancellation replays its first result.
        var payloadHash = Hash(JsonSerializer.Serialize(
            new { request.CompanyId, request.ShipmentId, request.CancellationId, request.MovementId }, Json));
        // Two cancellations of one shipment queue here, before either reads anything. This is an extra guard: the company
        // validation lock below already orders them, and the concurrency tests pass without this one; it is kept so the
        // single-shipment rule does not hang on that wider lock.
        await SerializeShipmentAsync(request.ShipmentId, cancellationToken);

        // Lock first, then read the key: a concurrent attempt with the same key waits here and replays the first result.
        try { await store.LockPhysicalValidationAsync(cancellationToken); }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            throw Refused(409, Codes.ConcurrentChange, exception);
        }

        var existing = await context.Commands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == Outbox.SourceOperation && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (existing is not null)
        {
            if (!string.Equals(existing.ActorId, metadata.ActorId, StringComparison.Ordinal)
                || !string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw Refused(409, Codes.IdempotencyConflict);
            }

            var replay = JsonSerializer.Deserialize<InventoryDefiniteShipmentReversalResultV1>(existing.ResultJson, Json)
                ?? throw Refused(503, Codes.Unavailable);
            return replay with { IsReplay = true, OriginalCorrelationId = existing.CorrelationId };
        }

        // The shipment's own stored answer names the movement and the allocation; nothing is taken from the caller.
        var commands = await context.Commands.AsNoTracking().Where(row => row.TargetId == request.ShipmentId
            && row.CommandName == InventoryDefiniteShipmentOutboxV1.SourceOperation).Take(2).ToArrayAsync(cancellationToken);
        if (commands is not [var command])
        {
            throw Refused(404, Codes.InvalidReference);
        }

        var shipped = JsonSerializer.Deserialize<InventoryDefiniteShipmentResultV1>(command.ResultJson, Json)
            ?? throw Refused(503, Codes.Unavailable);
        var original = await context.Movements.AsNoTracking().SingleOrDefaultAsync(row => row.Id == shipped.MovementId,
            cancellationToken);
        var lines = await context.MovementLines.AsNoTracking().Where(row => row.MovementId == shipped.MovementId)
            .ToArrayAsync(cancellationToken);
        if (shipped.ShipmentId != request.ShipmentId || original is null || original.Kind != (int)StockMovementKind.Issue
            || original.SourceKind != InventoryLabelDispositionReader.DefiniteShipmentSourceKind
            || original.SourceId != request.ShipmentId || lines is not [var line] || line.Direction != (int)StockDirection.Out)
        {
            throw Refused(503, Codes.Unavailable);
        }

        if (await context.Movements.AnyAsync(row => row.Kind == (int)StockMovementKind.DefiniteShipmentReversal
            && row.SourceId == original.Id, cancellationToken))
        {
            throw Refused(409, Codes.AlreadyReversed);
        }

        await RequireNothingMovedSinceAsync(line.LabelId, original, cancellationToken);
        var allocationRow = await context.Allocations.SingleOrDefaultAsync(row => row.Id == shipped.AllocationId,
            cancellationToken) ?? throw Refused(503, Codes.Unavailable);
        var labelRow = await context.Labels.SingleOrDefaultAsync(row => row.Id == line.LabelId, cancellationToken)
            ?? throw Refused(503, Codes.Unavailable);
        var balances = await context.Balances.AsNoTracking().Where(row => row.LabelId == line.LabelId && row.QuantityKg != 0m)
            .ToArrayAsync(cancellationToken);
        if (balances.Any(row => row.OwnerKind != line.OwnerKind || row.OwnerId != line.OwnerId
            || row.CustodianKind != line.CustodianKind || row.CustodianId != line.CustodianId || row.LocationId != line.LocationId))
        {
            throw Refused(409, Codes.StockMoved);
        }

        // The goods come back into the block state they left from. When the rest of the label was blocked (or released)
        // since, adding to the old state would make quality-blocked goods partly free.
        if (balances.Any(row => row.Block != line.Block))
        {
            throw Refused(409, Codes.LabelBlocked);
        }

        var quantity = Kilograms.Positive(line.QuantityKg);
        PieceCount? pieces = line.PieceCount is { } count ? PieceCount.Positive(count) : null;
        StockPosition position;
        StockAllocation allocation;
        try
        {
            var label = await RestoreLabelAsync(labelRow, cancellationToken);
            position = new StockPosition(companyId, new StockOwner((StockPartyKind)line.OwnerKind, line.OwnerId),
                new StockCustodian((StockPartyKind)line.CustodianKind, line.CustodianId), line.LocationId, label,
                (BlockState)line.Block);
            allocation = StockAllocation.Restore(allocationRow.Id, position,
                Kilograms.Positive(allocationRow.AllocatedKg), Kilograms.Of(allocationRow.RemainingKg), allocationRow.Version,
                (StockAllocationStatus)allocationRow.Status,
                allocationRow.AllocatedPieces is { } allocatedPieces ? PieceCount.Of(allocatedPieces) : null,
                allocationRow.RemainingPieces is { } remainingPieces ? PieceCount.Of(remainingPieces) : null);
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            throw Refused(503, Codes.Unavailable, exception);
        }

        var versionBefore = allocationRow.Version;
        var remainingBefore = allocationRow.RemainingKg;
        Kilograms? raised = null;
        if (shipped.AllocationRaisedKg is { } text)
        {
            raised = decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var kg) && kg > 0m
                ? Kilograms.Positive(kg) : throw Refused(503, Codes.Unavailable);
        }

        var weighing = await ReadWeighingEntryAsync(shipped, line, cancellationToken);
        try
        {
            allocation.RestoreShipped(quantity, pieces, raised);
            if (weighing is not null)
            {
                allocation.LowerRaised(weighing.Raised);
            }
        }
        catch (StockAllocationException exception)
        {
            throw Refused(409, Codes.AllocationState, exception);
        }

        var movement = new StockMovement(request.MovementId, companyId, StockMovementKind.DefiniteShipmentReversal,
            request.OccurredAtUtc, new StockSourceReference(Outbox.SourceKind, original.Id, request.ShipmentId),
            [new StockMovementLine(position, StockDirection.In, quantity, pieces)], CostResult.NotCalculated);
        try
        {
            if (weighing is not null)
            {
                store.UseWeighingEntry(movement.Id, weighing.MovementId, weighing.Quantity.Value);
            }

            if (await store.StageMovementAsync(movement, metadata, recordAudit: false, cancellationToken)
                != InventoryWriteOutcome.Recorded)
            {
                throw Refused(409, Codes.IdempotencyConflict);
            }

            if (weighing is not null)
            {
                await StageWeighingReversalAsync(weighing, request, position, pieces, metadata, cancellationToken);
            }
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.DuplicateSource)
        {
            throw Refused(409, Codes.AlreadyReversed, exception);
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.MovementIdConflict)
        {
            throw Refused(409, Codes.IdempotencyConflict, exception);
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            throw Refused(409, Codes.ConcurrentChange, exception);
        }
        catch (Exception exception) when (exception is InventoryStoreException or InventoryRuleException)
        {
            throw Refused(503, Codes.Unavailable, exception);
        }

        allocationRow.AllocatedKg = allocation.Allocated.Value;
        allocationRow.RemainingKg = allocation.Remaining.Value;
        allocationRow.RemainingPieces = allocation.RemainingPieces?.Value;
        allocationRow.Status = (int)allocation.Status;
        allocationRow.Version = allocation.Version;
        allocationRow.UpdatedAtUtc = clock.GetUtcNow();

        var outboxMessageId = Guid.NewGuid();
        var result = new InventoryDefiniteShipmentReversalResultV1(companyId, request.ShipmentId, request.CancellationId,
            allocation.Id, allocation.Version.ToString(CultureInfo.InvariantCulture), allocation.Remaining.ToString(),
            quantity.ToString(), line.LabelId, labelRow.Version.ToString(CultureInfo.InvariantCulture), original.Id,
            request.MovementId, outboxMessageId, IsReplay: false, OriginalCorrelationId: metadata.CorrelationId);
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = outboxMessageId,
            CompanyId = companyId,
            EventType = Outbox.EventType,
            SchemaVersion = Outbox.SchemaVersion,
            SourceOperation = Outbox.SourceOperation,
            AggregateType = Outbox.AggregateType,
            AggregateId = line.LabelId,
            AggregateVersion = labelRow.Version,
            Sequence = labelRow.Version,
            PayloadJson = JsonSerializer.Serialize(new InventoryDefiniteShipmentReversedV1(companyId, request.ShipmentId,
                request.CancellationId, allocation.Id, result.AllocationVersion, line.LabelId, original.Id, request.MovementId,
                result.RestoredKg, request.OccurredAtUtc, metadata.CorrelationId, metadata.CausationId), Json),
            OccurredAtUtc = request.OccurredAtUtc,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = clock.GetUtcNow(),
        });
        context.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId,
            CommandName = Outbox.SourceOperation,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = request.ShipmentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = clock.GetUtcNow(),
        });
        audit.Enqueue(new AuditEventDraft(companyId, Outbox.EventType, "Inventory.StockAllocation", allocation.Id.ToString("D"),
            "RestoreForShipmentCancellation", versionBefore, allocation.Version, AuditActorTypes.User, metadata.ActorId,
            metadata.PermissionCode, metadata.RoleCodes,
            JsonSerializer.Serialize(new { version = versionBefore, remainingKg = remainingBefore }, Json),
            JsonSerializer.Serialize(new
            {
                version = allocation.Version,
                remainingKg = allocation.Remaining.Value,
                request.ShipmentId,
                request.CancellationId,
                request.MovementId,
                outboxMessageId,
                weighingDifference = weighing is null ? null : new
                {
                    entryKg = weighing.Quantity.Value,
                    entryMovementId = weighing.MovementId,
                    reversalMovementId = weighing.ReversalMovementId,
                },
            }, Json),
            "Kesin sevk iptali stok girişi ve ayırma geri alma", ApprovalContextJson: null, AuditAiInvolvement.None,
            AiContextJson: null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId,
            metadata.CausationId, metadata.IdempotencyKey));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw Refused(409, Codes.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw Refused(409, Codes.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception) when (!InventoryStore.IsDeadlockVictim(exception))
        {
            throw Refused(503, Codes.Unavailable, exception);
        }

        return result;
    }

    private async Task SerializeShipmentAsync(Guid shipmentId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', "
            + "@LockOwner = N'Transaction', @LockTimeout = 30000; SELECT @result;";
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.Value = $"goymen:inventory:shipment-reversal:{companyId:N}:{shipmentId:N}";
        command.Parameters.Add(resource);
        command.CommandTimeout = 35;
        if (await command.ExecuteScalarAsync(cancellationToken) is not int result || result < 0)
        {
            throw Refused(409, Codes.ConcurrentChange);
        }
    }

    /// <summary>
    /// Narrow core (fail closed): only other definite shipments, their reversals and block changes may have touched the label
    /// since this shipment. A transfer, count, scrap, return or split may already have placed these goods somewhere else.
    /// </summary>
    private async Task RequireNothingMovedSinceAsync(Guid labelId, MovementRow original, CancellationToken cancellationToken)
    {
        var moved = await (from line in context.MovementLines
                           join movement in context.Movements on line.MovementId equals movement.Id
                           where line.LabelId == labelId && movement.Id != original.Id
                               && movement.RecordedAtUtc >= original.RecordedAtUtc
                               && movement.Kind != (int)StockMovementKind.Block && movement.Kind != (int)StockMovementKind.Release
                               && movement.Kind != (int)StockMovementKind.DefiniteShipmentReversal
                               // SAT-D322: a shipment's own weighing difference belongs to that shipment.
                               && movement.Kind != (int)StockMovementKind.WeighingDifferenceEntry
                               && movement.Kind != (int)StockMovementKind.WeighingDifferenceEntryReversal
                               && !(movement.Kind == (int)StockMovementKind.Issue
                                   && movement.SourceKind == InventoryLabelDispositionReader.DefiniteShipmentSourceKind)
                               // SAT-D320 (3): the count that took the shipment's own weight residue to zero is no move of goods.
                               && !(movement.Kind == (int)StockMovementKind.CountAdjustment
                                   && context.StockCounts.Any(count => count.Id == movement.SourceId && count.LabelId == labelId
                                       && count.BookPieceCount == 0 && count.CountedPieceCount == 0 && count.CountedKg == 0m))
                           select movement.Id).AnyAsync(cancellationToken);
        var returned = await context.Movements.AnyAsync(movement => movement.Kind == (int)StockMovementKind.Return
            && movement.SourceId == original.Id, cancellationToken);
        var transformed = await (from input in context.LabelTransformationInputs
                                 join transformation in context.LabelTransformations on input.TransformationId equals transformation.Id
                                 where input.LabelId == labelId && transformation.RecordedAtUtc >= original.RecordedAtUtc
                                 select transformation.Id).AnyAsync(cancellationToken);
        if (moved || returned || transformed)
        {
            throw Refused(409, Codes.StockMoved);
        }
    }

    private async Task<MaterialLabel> RestoreLabelAsync(LabelRow row, CancellationToken cancellationToken)
    {
        var required = JsonSerializer.Deserialize<string[]>(row.RequiredDocumentsJson, Json)
            ?? throw Refused(503, Codes.Unavailable);
        var documents = await context.LabelDocuments.AsNoTracking().Where(item => item.LabelId == row.Id)
            .OrderBy(item => item.Sequence).Select(item =>
                new LabelDocumentAttachment(item.Kind, item.AttachedAtUtc, item.AttachedBy))
            .ToListAsync(cancellationToken);
        return MaterialLabel.Restore(row.Id, row.CompanyId, row.Code, row.ProductId, row.LotId, row.ProductVersion,
            required, row.HeatNumber, row.CoilNumber, [], documents);
    }

    private void Require(InventoryDefiniteShipmentReversalRequestV1 request, InventoryCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (request.CompanyId == Guid.Empty || request.ShipmentId == Guid.Empty || request.CancellationId == Guid.Empty
            || request.MovementId == Guid.Empty || request.OccurredAtUtc.Offset != TimeSpan.Zero
            || request.ReturnVerifiedOn == default || string.IsNullOrWhiteSpace(request.ReturnReference)
            || string.IsNullOrWhiteSpace(metadata.ActorId) || string.IsNullOrWhiteSpace(metadata.PermissionCode)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.IdempotencyKey))
        {
            throw Refused(400, Codes.InvalidRequest);
        }

        if (request.CompanyId != companyId)
        {
            throw Refused(404, Codes.InvalidReference);
        }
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

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToUpperInvariant();

    private static InventoryDefiniteShipmentReversalException Refused(int status, string code, Exception? inner = null) =>
        new(status, code, inner);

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
