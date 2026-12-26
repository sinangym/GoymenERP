using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// INV-R20 persistence. Plans are inert. Dispatch removes every stored bucket of every planned label in one movement;
/// accepting one dispatched whole-label line restores its exact buckets at the target. Transfer row, immutable events,
/// movement, balances, label versions, command replay and audit share one Inventory save.
/// </summary>
public sealed partial class InventoryStore : IInventoryTransferWriterV1, IInventoryTransferReaderV1
{
    internal const string PlanTransferCommand = "inventory.transfer.plan.v1";
    internal const string DispatchTransferCommand = "inventory.transfer.dispatch.v1";
    internal const string AcceptTransferLineCommand = "inventory.transfer.accept-line.v1";
    internal const string CancelDispatchTransferCommand = "inventory.transfer.cancel-dispatch.v1";
    private const string TransferEntityType = "Inventory.Transfer";

    public async Task<InventoryTransferResultV1?> ReplayPlanAsync(
        PlanInventoryTransferV1 request,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var parsed = ParsePlan(request);
        return await FindTransferKeyReplayAsync(PlanTransferCommand,
            GenealogyHash(metadata.IdempotencyKey.Trim()), PlanPayloadHash(request, parsed), metadata.ActorId,
            freshAuthorityFence, cancellationToken);
    }

    public async Task<InventoryTransferResultV1> PlanAsync(
        PlanInventoryTransferV1 request,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var parsed = ParsePlan(request);
        var companyId = companyContext.CompanyId;
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PlanPayloadHash(request, parsed);
        if (await FindTransferKeyReplayAsync(PlanTransferCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } keyReplay)
        {
            return keyReplay;
        }

        if (await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.TransferId,
                cancellationToken) is { } prior)
        {
            var priorView = await TransferViewAsync(prior.Id, cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            if (!string.Equals(prior.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
            }

            return new(priorView, true, prior.CorrelationId);
        }

        await RequirePlanReferencesAsync(companyId, request.SourceLocationId, parsed.Lines,
            freshAuthorityFence, cancellationToken);

        InventoryTransfer transfer;
        try
        {
            transfer = new InventoryTransfer(request.TransferId, companyId, request.SourceLocationId,
                parsed.SourceCustodian, request.DestinationLocationId, parsed.DestinationCustodian,
                request.PlannedAtUtc, parsed.Lines);
        }
        catch (InventoryRuleException exception)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed, exception);
        }
        var now = timeProvider.GetUtcNow();
        var row = new InventoryTransferRow
        {
            Id = transfer.Id,
            CompanyId = companyId,
            Version = transfer.Version,
            Status = (int)transfer.Status,
            SourceLocationId = transfer.SourceLocationId,
            SourceCustodianKind = (int)transfer.SourceCustodian.Kind,
            SourceCustodianId = transfer.SourceCustodian.Id,
            DestinationLocationId = transfer.DestinationLocationId,
            DestinationCustodianKind = (int)transfer.DestinationCustodian.Kind,
            DestinationCustodianId = transfer.DestinationCustodian.Id,
            PlannedAtUtc = transfer.PlannedAtUtc,
            PayloadHash = payloadHash,
            RecordedAtUtc = now,
            UpdatedAtUtc = now,
            RecordedBy = metadata.ActorId.Trim(),
            CorrelationId = metadata.CorrelationId.Trim(),
        };
        dbContext.Transfers.Add(row);
        var sequence = 0;
        var stagedLines = new List<InventoryTransferLineRow>(transfer.Lines.Count);
        foreach (var line in transfer.Lines)
        {
            var stagedLine = new InventoryTransferLineRow
            {
                CompanyId = companyId,
                TransferId = transfer.Id,
                LineId = line.LineId,
                Sequence = ++sequence,
                LabelId = line.LabelId,
                ExpectedLabelVersion = line.ExpectedLabelVersion,
                PlannedKg = line.PlannedQuantity.Value,
            };
            stagedLines.Add(stagedLine);
            dbContext.TransferLines.Add(stagedLine);
        }

        var view = TransferView(row, stagedLines, dispatch: null, [], []);
        dbContext.Commands.Add(TransferCommandRow(PlanTransferCommand, keyHash, payloadHash, metadata, row.Id, view));
        Audit(metadata, companyId, TransferEntityType, row.Id, "inventory.transfer.planned.v1", "Plan",
            null, row.Version, "{}", JsonSerializer.Serialize(view, Json), "Transfer planlandı");
        return await SaveTransferAsync(view, row.CorrelationId, metadata, PlanTransferCommand, keyHash, payloadHash,
            freshAuthorityFence, cancellationToken);
    }

    public async Task<InventoryTransferResultV1?> ReplayDispatchAsync(
        Guid transferId,
        DispatchInventoryTransferV1 request,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var parsed = DispatchPayload(transferId, request);
        return await FindTransferKeyReplayAsync(DispatchTransferCommand, GenealogyHash(metadata.IdempotencyKey.Trim()),
            parsed.PayloadHash, metadata.ActorId, freshAuthorityFence, cancellationToken);
    }

    public async Task<InventoryTransferResultV1?> RecordDispatchRefusalAsync(
        Guid transferId,
        DispatchInventoryTransferV1 request,
        InventoryTransferException refusal,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        if (refusal.Status != 409 || !RecordableDispatchRefusals.Contains(refusal.Code))
        {
            throw new ArgumentOutOfRangeException(nameof(refusal), "Only a terminal outgoing-document refusal is recorded.");
        }

        var parsed = DispatchPayload(transferId, request);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        if (await FindTransferKeyReplayAsync(DispatchTransferCommand, keyHash, parsed.PayloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } winner)
        {
            // The key already holds an answer (a recorded refusal re-throws itself); nothing is recorded over it.
            return winner;
        }

        var row = await dbContext.Transfers.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == transferId, cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (row is null)
        {
            throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        }

        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyContext.CompanyId,
            CommandName = DispatchTransferCommand,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId.Trim(),
            PayloadHash = parsed.PayloadHash,
            TargetId = transferId,
            ResultJson = JsonSerializer.Serialize(new TransferCommandResult(null, refusal.Status, refusal.Code), Json),
            CorrelationId = metadata.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });
        var state = JsonSerializer.Serialize(new { transferId, version = row.Version, status = row.Status }, Json);
        Audit(metadata, row.CompanyId, TransferEntityType, row.Id, "inventory.transfer.dispatch-refused.v1",
            "DispatchRefused", row.Version, row.Version, state,
            JsonSerializer.Serialize(new { refusal.Status, refusal.Code, parsed.DocumentVersion,
                outgoingDocumentId = request.OutgoingDocumentId }, Json),
            "Transfer çıkışı reddedildi");
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || IsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();
            // Same key raced: the winner's answer (success or refusal) is the answer for this key.
            if (await FindTransferKeyReplayAsync(DispatchTransferCommand, keyHash, parsed.PayloadHash, metadata.ActorId,
                    freshAuthorityFence, cancellationToken) is { } raced)
            {
                return raced;
            }

            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception);
        }

        return null;
    }

    public Task<InventoryTransferResultV1> DispatchAsync(Guid transferId, DispatchInventoryTransferV1 request,
        InventoryTransferOutgoingDocumentOwnerSnapshotV1 effectiveOutgoingDocument,
        InventoryTransferSourceScaleSetting sourceScaleSettingAtDispatch, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default,
        InventoryTransferOutsideDispatchV1? outside = null) =>
        WithinPhysicalValidationTransactionAsync(() => DispatchCoreAsync(transferId, request, effectiveOutgoingDocument,
            sourceScaleSettingAtDispatch, metadata, freshAuthorityFence, outside, cancellationToken), cancellationToken);

    private async Task<InventoryTransferResultV1> DispatchCoreAsync(
        Guid transferId,
        DispatchInventoryTransferV1 request,
        InventoryTransferOutgoingDocumentOwnerSnapshotV1 effectiveOutgoingDocument,
        InventoryTransferSourceScaleSetting sourceScaleSettingAtDispatch,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        InventoryTransferOutsideDispatchV1? outside,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(effectiveOutgoingDocument);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        if (!Enum.IsDefined(sourceScaleSettingAtDispatch))
        {
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        }
        var (expectedVersion, documentVersion, document, payloadHash) = DispatchPayload(transferId, request);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        if (await FindTransferKeyReplayAsync(DispatchTransferCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } keyReplay)
        {
            return keyReplay;
        }

        if (await dbContext.TransferDispatches.AsNoTracking()
                .SingleOrDefaultAsync(row => row.TransferId == transferId, cancellationToken) is { } prior)
        {
            var priorView = await TransferViewAsync(transferId, cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            if (!string.Equals(prior.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
            }

            return new(priorView, true, prior.CorrelationId);
        }

        await LockTransferPhysicalValidationAsync(cancellationToken);
        var row = await dbContext.Transfers.SingleOrDefaultAsync(candidate => candidate.Id == transferId, cancellationToken);
        if (row is null)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        }
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (row.Version != expectedVersion)
        {
            throw TransferError(409, InventoryTransferCodesV1.TransferVersionConflict);
        }

        var lines = await dbContext.TransferLines.AsNoTracking().Where(line => line.TransferId == transferId)
            .OrderBy(line => line.Sequence).ToListAsync(cancellationToken);
        if (!SameOutgoingBinding(effectiveOutgoingDocument, row.CompanyId, transferId, request.OutgoingDocumentId,
                documentVersion, lines))
        {
            // The proof must be the exact current effective binding of this stored transfer (full-label v1, every line
            // in order); anything else is a composition fault and moves no stock.
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        }
        RequireOutsideDispatch(row, request, outside);

        var labelIds = lines.Select(line => line.LabelId).ToArray();
        var hasActiveAllocation = await dbContext.Allocations.AsNoTracking().AnyAsync(
            allocation => labelIds.Contains(allocation.LabelId)
                && allocation.Status == (int)StockAllocationStatus.Active && allocation.RemainingKg > 0m,
            cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (hasActiveAllocation)
        {
            throw TransferError(409, InventoryTransferCodesV1.ActiveAllocationConflict);
        }

        var labels = await dbContext.Labels.Where(label => labelIds.Contains(label.Id))
            .ToDictionaryAsync(label => label.Id, cancellationToken);
        var balances = await dbContext.Balances
            .Where(balance => labelIds.Contains(balance.LabelId) && balance.QuantityKg > 0m)
            .ToListAsync(cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        var actualLines = new List<InventoryTransferDispatchLine>(lines.Count);
        foreach (var line in lines)
        {
            if (!labels.TryGetValue(line.LabelId, out var label))
            {
                throw TransferError(404, InventoryTransferCodesV1.LabelNotFound);
            }

            if (label.Version != line.ExpectedLabelVersion)
            {
                throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
            }

            var lineBalances = balances.Where(balance => balance.LabelId == line.LabelId).ToArray();
            if (lineBalances.Length == 0)
            {
                throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
            }

            actualLines.Add(new(line.LineId, label.Version,
                [.. lineBalances.Select(balance => new StockBalance(
                    Position(balance.CompanyId, balance.OwnerKind, balance.OwnerId, balance.CustodianKind,
                        balance.CustodianId, balance.LocationId, IdentityOnly(label), balance.Block),
                    Kilograms.Positive(balance.QuantityKg),
                    balance.PieceCount is { } pieces ? PieceCount.Of(pieces) : null))]));
        }

        var aggregate = RestoreTransfer(row, lines, dispatch: null, [], []);
        InventoryTransferDispatchEffect effect;
        try
        {
            effect = aggregate.Dispatch(expectedVersion, request.DispatchedAtUtc, document, actualLines);
        }
        catch (InventoryRuleException exception)
        {
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict, exception);
        }

        var movement = effect.Movement(Guid.NewGuid(), row.CompanyId);
        RequireOwnGoodsForStorage(movement, outside);
        await StageTransferMovementAsync(movement, metadata, freshAuthorityFence, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var dispatch = new InventoryTransferDispatchRow
        {
            CompanyId = row.CompanyId,
            TransferId = row.Id,
            MovementId = movement.Id,
            DocumentKind = document.Kind,
            DocumentId = document.Id,
            DocumentLineId = document.LineId,
            DocumentVersion = documentVersion,
            SubcontractOrderId = request.SubcontractOrderId,
            DispatchedAtUtc = request.DispatchedAtUtc,
            SourceScaleSettingAtDispatch = (int)sourceScaleSettingAtDispatch,
            PayloadHash = payloadHash,
            RecordedAtUtc = now,
            RecordedBy = metadata.ActorId.Trim(),
            CorrelationId = metadata.CorrelationId.Trim(),
        };
        dbContext.TransferDispatches.Add(dispatch);
        await RequireSubcontractQuantityAsync(row, request, outside, movement, metadata, now, cancellationToken);
        foreach (var line in effect.Lines)
        {
            var planned = lines.Single(candidate => candidate.LineId == line.LineId);
            dbContext.TransferDispatchLines.Add(new InventoryTransferDispatchLineRow
            {
                CompanyId = row.CompanyId,
                TransferId = row.Id,
                LineId = line.LineId,
                LabelVersionAfterDispatch = labels[planned.LabelId].Version,
                ActualKg = line.ActualQuantity.Value,
                DifferenceKg = line.DifferenceKg,
            });
            var bucketSequence = 0;
            foreach (var bucket in line.Buckets)
            {
                dbContext.TransferBuckets.Add(new InventoryTransferBucketRow
                {
                    CompanyId = row.CompanyId,
                    TransferId = row.Id,
                    LineId = line.LineId,
                    Sequence = ++bucketSequence,
                    OwnerKind = (int)bucket.Position.Owner.Kind,
                    OwnerId = bucket.Position.Owner.Id,
                    CustodianKind = (int)bucket.Position.Custodian.Kind,
                    CustodianId = bucket.Position.Custodian.Id,
                    LocationId = bucket.Position.LocationId,
                    LabelId = bucket.Position.LabelId,
                    ProductId = bucket.Position.ProductId,
                    Block = (int)bucket.Position.Block,
                    QuantityKg = bucket.Quantity.Value,
                    PieceCount = bucket.Pieces?.Value,
                });
            }
        }

        var before = await TransferViewAsync(row.Id, cancellationToken);
        row.Version = effect.TransferVersion;
        row.Status = (int)aggregate.Status;
        row.UpdatedAtUtc = now;
        var view = TransferView(row, lines, dispatch, effect.Lines.Select(ToDispatchRow).ToArray(), [],
            dispatchedPieces: effect.Lines.Where(line => line.ActualPieces is not null)
                .ToDictionary(line => line.LineId, line => line.ActualPieces!.Value.Value));
        dbContext.Commands.Add(TransferCommandRow(DispatchTransferCommand, keyHash, payloadHash, metadata, row.Id, view));
        Audit(metadata, row.CompanyId, TransferEntityType, row.Id, "inventory.transfer.dispatched.v1", "Dispatch",
            expectedVersion, row.Version, JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(view, Json),
            "Transfer yola çıkarıldı");
        return await SaveTransferAsync(view, dispatch.CorrelationId, metadata, DispatchTransferCommand, keyHash,
            payloadHash, freshAuthorityFence, cancellationToken);
    }

    public async Task<InventoryTransferResultV1?> ReplayAcceptLineAsync(
        Guid transferId,
        Guid lineId,
        AcceptInventoryTransferLineV1 request,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var (_, _, payloadHash) = AcceptLinePayload(transferId, lineId, request);
        return await FindTransferKeyReplayAsync(AcceptTransferLineCommand,
            GenealogyHash(metadata.IdempotencyKey.Trim()), payloadHash, metadata.ActorId,
            freshAuthorityFence, cancellationToken);
    }

    public Task<InventoryTransferResultV1> AcceptLineAsync(Guid transferId, Guid lineId,
        AcceptInventoryTransferLineV1 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
        WithinPhysicalValidationTransactionAsync(() => AcceptLineCoreAsync(transferId, lineId, request, metadata,
            freshAuthorityFence, cancellationToken), cancellationToken);

    private async Task<InventoryTransferResultV1> AcceptLineCoreAsync(
        Guid transferId,
        Guid lineId,
        AcceptInventoryTransferLineV1 request,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var (expectedVersion, document, payloadHash) = AcceptLinePayload(transferId, lineId, request);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        if (await FindTransferKeyReplayAsync(AcceptTransferLineCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } keyReplay)
        {
            return keyReplay;
        }

        if (await dbContext.TransferAcceptances.AsNoTracking()
                .SingleOrDefaultAsync(row => row.TransferId == transferId && row.LineId == lineId,
                    cancellationToken) is { } prior)
        {
            var priorView = await TransferViewAsync(transferId, cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            if (!string.Equals(prior.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
            }

            return new(priorView, true, prior.CorrelationId);
        }

        await LockTransferPhysicalValidationAsync(cancellationToken);
        var row = await dbContext.Transfers.SingleOrDefaultAsync(candidate => candidate.Id == transferId, cancellationToken);
        if (row is null)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        }
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (row.Version != expectedVersion)
        {
            throw TransferError(409, InventoryTransferCodesV1.TransferVersionConflict);
        }

        var lines = await dbContext.TransferLines.AsNoTracking().Where(line => line.TransferId == transferId)
            .OrderBy(line => line.Sequence).ToListAsync(cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (lines.All(line => line.LineId != lineId))
        {
            throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        }

        if (row.Status == (int)InventoryTransferStatus.DispatchCancelled)
        {
            // KLN-D20: a cancelled dispatch is terminal; its stock is back at the source and nothing is accepted.
            throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
        }

        var dispatch = await dbContext.TransferDispatches.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.TransferId == transferId, cancellationToken);
        if (dispatch is null)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
        }
        var dispatchLines = await dbContext.TransferDispatchLines.AsNoTracking()
            .Where(candidate => candidate.TransferId == transferId).ToListAsync(cancellationToken);
        var buckets = await dbContext.TransferBuckets.AsNoTracking()
            .Where(candidate => candidate.TransferId == transferId).OrderBy(candidate => candidate.Sequence)
            .ToListAsync(cancellationToken);
        var accepted = await dbContext.TransferAcceptances.AsNoTracking()
            .Where(candidate => candidate.TransferId == transferId).ToListAsync(cancellationToken);
        var writtenOff = await ApprovedLossDecisionsAsync(transferId, cancellationToken);
        var lossPending = await LossPendingAsync(transferId, lineId, cancellationToken);
        var labelIds = lines.Select(line => line.LabelId).ToArray();
        var labels = await dbContext.Labels.Where(candidate => labelIds.Contains(candidate.Id))
            .ToDictionaryAsync(candidate => candidate.Id, cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (lossPending || writtenOff.Any(candidate => candidate.LineId == lineId))
        {
            // KLN-D23: a written-off line is terminal and a line with an undecided loss request is not accepted.
            throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
        }

        var dispatchLine = dispatchLines.Single(candidate => candidate.LineId == lineId);
        var labelId = lines.Single(candidate => candidate.LineId == lineId).LabelId;
        await RequireReceiptDocumentProofAsync(transferId, lineId, document, request.ExpectedIncomingDocumentVersion,
            request.AcceptedAtUtc, dispatchLine.ActualKg, null, freshAuthorityFence, cancellationToken);
        if (labels.Count != labelIds.Length || !labels.TryGetValue(labelId, out var label))
        {
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        }
        if (label.Version != dispatchLine.LabelVersionAfterDispatch)
        {
            throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
        }

        var aggregate = RestoreTransfer(row, lines, dispatch, dispatchLines, accepted, buckets, labels,
            writtenOff: writtenOff);
        InventoryTransferAcceptanceEffect effect;
        try
        {
            effect = aggregate.AcceptLine(expectedVersion, lineId, request.AcceptedAtUtc, document);
        }
        catch (InventoryRuleException exception)
        {
            throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict, exception);
        }

        var movement = effect.Movement(Guid.NewGuid(), row.CompanyId);
        await StageTransferMovementAsync(movement, metadata, freshAuthorityFence, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var acceptance = new InventoryTransferAcceptanceRow
        {
            CompanyId = row.CompanyId,
            TransferId = row.Id,
            LineId = lineId,
            MovementId = movement.Id,
            DocumentKind = document.Kind,
            DocumentId = document.Id,
            DocumentLineId = document.LineId,
            AcceptedAtUtc = request.AcceptedAtUtc,
            PayloadHash = payloadHash,
            RecordedAtUtc = now,
            RecordedBy = metadata.ActorId.Trim(),
            CorrelationId = metadata.CorrelationId.Trim(),
        };
        dbContext.TransferAcceptances.Add(acceptance);
        var writtenOffIds = writtenOff.Select(candidate => candidate.LineId).ToArray();
        var before = TransferView(row, lines, dispatch, dispatchLines, accepted, writtenOffIds, DispatchedPieces(buckets));
        row.Version = effect.TransferVersion;
        row.Status = (int)aggregate.Status;
        row.UpdatedAtUtc = now;
        var afterAccepted = accepted.Append(acceptance).ToArray();
        var view = TransferView(row, lines, dispatch, dispatchLines, afterAccepted, writtenOffIds, DispatchedPieces(buckets));
        dbContext.Commands.Add(TransferCommandRow(AcceptTransferLineCommand, keyHash, payloadHash, metadata, row.Id, view));
        Audit(metadata, row.CompanyId, TransferEntityType, row.Id, "inventory.transfer.line-accepted.v1", "AcceptLine",
            expectedVersion, row.Version, JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(view, Json),
            "Transfer satırı hedefte kabul edildi");
        return await SaveTransferAsync(view, acceptance.CorrelationId, metadata, AcceptTransferLineCommand, keyHash,
            payloadHash, freshAuthorityFence, cancellationToken);
    }

    async Task<InventoryTransferViewV1?> IInventoryTransferReaderV1.ReadAsync(
        Guid transferId,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        if (transferId == Guid.Empty)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }

        return await dbContext.Transfers.AsNoTracking().AnyAsync(row => row.Id == transferId, cancellationToken)
            ? await TransferViewAsync(transferId, cancellationToken)
            : null;
    }

    async Task<InventoryTransferListV1> IInventoryTransferReaderV1.ListAsync(int limit, CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        if (limit is < 1 or > 50) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        var rows = await dbContext.Transfers.AsNoTracking().OrderByDescending(row => row.PlannedAtUtc)
            .ThenBy(row => row.Id).Take(limit + 1).ToListAsync(cancellationToken);
        if (rows.Any(row => row.QuantityKind is not (1 or 2))) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var ids = rows.Take(limit).Select(row => row.Id).ToArray();
        var dispatches = await dbContext.TransferDispatches.AsNoTracking().Where(row => ids.Contains(row.TransferId))
            .ToDictionaryAsync(row => row.TransferId, row => row.DispatchedAtUtc, cancellationToken);
        return new(companyContext.CompanyId, [.. rows.Take(limit).Select(row => new InventoryTransferListItemV1(
            row.Id, row.CompanyId, row.Version.ToString(CultureInfo.InvariantCulture),
            ((InventoryTransferStatus)row.Status).ToString(), row.SourceLocationId, row.DestinationLocationId,
            row.PlannedAtUtc, dispatches.TryGetValue(row.Id, out var dispatched) ? dispatched : null,
            row.QuantityKind == 2 ? "BaseUnit" : null))], rows.Count > limit);
    }

    private async Task StageTransferMovementAsync(
        Domain.Movements.StockMovement movement,
        InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken)
    {
        try
        {
            if (await StageMovementAsync(movement, metadata, recordAudit: true, cancellationToken)
                != InventoryWriteOutcome.Recorded)
            {
                throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange);
            }
        }
        catch (InventoryStoreException exception)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw exception.Code switch
            {
                InventoryScaleCodes.ScaleExceeded => TransferError(400, exception.Code, exception),
                InventoryStoreCodes.ConcurrentChange or InventoryStoreCodes.DuplicateSource
                    or InventoryStoreCodes.SourceGrainMismatch =>
                    TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception),
                InventoryCustomerReturnStockCodesV1.Held or InventoryLotTraceCodesV1.Hold => TransferError(409, exception.Code, exception),
                _ => TransferError(503, InventoryTransferCodesV1.Unavailable, exception),
            };
        }
        catch (InventoryRuleException exception)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            if (dbContext.Database.CurrentTransaction is null)
            {
                dbContext.ChangeTracker.Clear();
                await RecordPhysicalRefusalAfterRollbackAsync(exception);
            }
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict, exception);
        }
    }

    private InventoryTransfer RestoreTransfer(
        InventoryTransferRow row,
        IReadOnlyList<InventoryTransferLineRow> lines,
        InventoryTransferDispatchRow? dispatch,
        IReadOnlyList<InventoryTransferDispatchLineRow> dispatchLines,
        IReadOnlyList<InventoryTransferAcceptanceRow> acceptances,
        IReadOnlyList<InventoryTransferBucketRow>? storedBuckets = null,
        IReadOnlyDictionary<Guid, LabelRow>? storedLabels = null,
        InventoryTransferDispatchCancellationRow? cancellation = null,
        IReadOnlyList<InventoryTransferLossDecisionRow>? writtenOff = null)
    {
        var labelRows = storedLabels ?? new Dictionary<Guid, LabelRow>();
        var buckets = storedBuckets ?? [];
        var actual = dispatch is null ? null : dispatchLines.Select(actualLine =>
        {
            var planned = lines.Single(line => line.LineId == actualLine.LineId);
            if (!labelRows.TryGetValue(planned.LabelId, out var label))
            {
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            }

            return new InventoryTransferDispatchLine(actualLine.LineId, planned.ExpectedLabelVersion,
                [.. buckets.Where(bucket => bucket.LineId == actualLine.LineId).OrderBy(bucket => bucket.Sequence)
                    .Select(bucket => new StockBalance(
                        Position(bucket.CompanyId, bucket.OwnerKind, bucket.OwnerId, bucket.CustodianKind,
                            bucket.CustodianId, bucket.LocationId, IdentityOnly(label), bucket.Block),
                        Kilograms.Positive(bucket.QuantityKg),
                        bucket.PieceCount is { } pieces ? PieceCount.Of(pieces) : null))]);
        }).ToArray();
        return InventoryTransfer.Restore(row.Id, row.CompanyId, row.SourceLocationId,
            new StockCustodian((StockPartyKind)row.SourceCustodianKind, row.SourceCustodianId),
            row.DestinationLocationId,
            new StockCustodian((StockPartyKind)row.DestinationCustodianKind, row.DestinationCustodianId),
            row.PlannedAtUtc,
            lines.Select(line => new InventoryTransferPlanLine(line.LineId, line.LabelId, line.ExpectedLabelVersion,
                Kilograms.Positive(line.PlannedKg))),
            row.Version, (InventoryTransferStatus)row.Status,
            dispatch?.DispatchedAtUtc,
            dispatch is null ? null : new InventoryTransferDocumentReference(
                dispatch.DocumentKind, dispatch.DocumentId, dispatch.DocumentLineId),
            actual,
            acceptances.Select(acceptance => new InventoryTransferAcceptedLineState(acceptance.LineId,
                acceptance.AcceptedAtUtc,
                new InventoryTransferDocumentReference(acceptance.DocumentKind, acceptance.DocumentId,
                    acceptance.DocumentLineId))),
            cancellation?.CancelledAtUtc,
            writtenOff?.Select(decision => new InventoryTransferWrittenOffLineState(decision.LineId,
                decision.DecidedAtUtc)));
    }

    private async Task<InventoryTransferViewV1> TransferViewAsync(Guid transferId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Transfers.AsNoTracking().SingleAsync(candidate => candidate.Id == transferId,
            cancellationToken);
        if (row.QuantityKind != 1) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var lines = await dbContext.TransferLines.AsNoTracking().Where(line => line.TransferId == transferId)
            .OrderBy(line => line.Sequence).ToListAsync(cancellationToken);
        var dispatch = await dbContext.TransferDispatches.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.TransferId == transferId, cancellationToken);
        var actual = await dbContext.TransferDispatchLines.AsNoTracking()
            .Where(line => line.TransferId == transferId).ToListAsync(cancellationToken);
        var accepted = await dbContext.TransferAcceptances.AsNoTracking()
            .Where(line => line.TransferId == transferId).ToListAsync(cancellationToken);
        var writtenOff = await ApprovedLossDecisionsAsync(transferId, cancellationToken);
        var buckets = await dbContext.TransferBuckets.AsNoTracking()
            .Where(bucket => bucket.TransferId == transferId).ToListAsync(cancellationToken);
        return TransferView(row, lines, dispatch, actual, accepted,
            writtenOff.Select(decision => decision.LineId).ToArray(), DispatchedPieces(buckets));
    }

    /// <summary>
    /// KLN-D119: each dispatched line's pieces — the sum of its buckets' pieces when every bucket carries pieces (a
    /// piece-tracking label), none otherwise (the bucket check keeps a label's buckets all-or-none).
    /// </summary>
    internal static IReadOnlyDictionary<Guid, int> DispatchedPieces(IEnumerable<InventoryTransferBucketRow> buckets) =>
        buckets.GroupBy(bucket => bucket.LineId)
            .Where(group => group.All(bucket => bucket.PieceCount is not null))
            .ToDictionary(group => group.Key, group => group.Sum(bucket => bucket.PieceCount!.Value));

    private static InventoryTransferViewV1 TransferView(
        InventoryTransferRow row,
        IReadOnlyList<InventoryTransferLineRow> lines,
        InventoryTransferDispatchRow? dispatch,
        IReadOnlyList<InventoryTransferDispatchLineRow> actual,
        IReadOnlyList<InventoryTransferAcceptanceRow> accepted,
        IReadOnlyCollection<Guid>? writtenOffLineIds = null,
        IReadOnlyDictionary<Guid, int>? dispatchedPieces = null)
    {
        var actualByLine = actual.ToDictionary(line => line.LineId);
        var acceptedIds = accepted.Select(line => line.LineId).ToHashSet();
        var writtenOffIds = writtenOffLineIds?.ToHashSet() ?? [];
        return new InventoryTransferViewV1(row.Id, row.CompanyId, row.Version.ToString(CultureInfo.InvariantCulture),
            ((InventoryTransferStatus)row.Status).ToString(), row.SourceLocationId,
            ((StockPartyKind)row.SourceCustodianKind).ToString(), row.SourceCustodianId,
            row.DestinationLocationId, ((StockPartyKind)row.DestinationCustodianKind).ToString(),
            row.DestinationCustodianId, row.PlannedAtUtc, dispatch?.DispatchedAtUtc,
            [.. lines.Select(line =>
            {
                actualByLine.TryGetValue(line.LineId, out var dispatched);
                var status = acceptedIds.Contains(line.LineId) ? InventoryTransferLineStatus.Accepted
                    : writtenOffIds.Contains(line.LineId) ? InventoryTransferLineStatus.WrittenOff
                    : dispatched is null ? InventoryTransferLineStatus.Planned
                    : row.Status == (int)InventoryTransferStatus.DispatchCancelled
                        ? InventoryTransferLineStatus.DispatchCancelled
                        : InventoryTransferLineStatus.InTransit;
                return new InventoryTransferLineViewV1(line.LineId, line.LabelId,
                    line.ExpectedLabelVersion.ToString(CultureInfo.InvariantCulture), Kilograms.Positive(line.PlannedKg).ToString(),
                    dispatched is null ? null : Kilograms.Positive(dispatched.ActualKg).ToString(),
                    dispatched is null ? null : SignedKilograms(dispatched.DifferenceKg), status.ToString(),
                    dispatched is not null && dispatchedPieces is not null && dispatchedPieces.TryGetValue(line.LineId, out var pieces)
                        ? pieces : null);
            })]);
    }

    private async Task<InventoryTransferResultV1?> FindTransferKeyReplayAsync(
        string command,
        string keyHash,
        string payloadHash,
        string actorId,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (prior is null) return null;
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (!string.Equals(prior.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(prior.ActorId, actorId.Trim(), StringComparison.Ordinal))
        {
            throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<TransferCommandResult>(prior.ResultJson, Json)
            ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        if (stored.Transfer is { } transfer && stored.RefusalStatus is null && stored.RefusalCode is null)
        {
            return new(transfer, true, prior.CorrelationId);
        }

        if (stored.Transfer is null && stored.RefusalStatus == 409 && stored.RefusalCode is { } code
            && ((RecordableDispatchRefusals.Contains(code)
                    && string.Equals(command, DispatchTransferCommand, StringComparison.Ordinal))
                || (string.Equals(code, InventoryTransferCodesV1.CancelWindowClosed, StringComparison.Ordinal)
                    && string.Equals(command, CancelDispatchTransferCommand, StringComparison.Ordinal))))
        {
            throw new InventoryTransferException(409, code, isReplay: true, prior.CorrelationId);
        }

        throw TransferError(503, InventoryTransferCodesV1.Unavailable);
    }

    private async Task LockTransferPhysicalValidationAsync(CancellationToken cancellationToken)
    {
        try
        {
            await LockPhysicalValidationAsync(cancellationToken);
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            // The guard is acquired before movement staging, so its technical loser must use
            // the same transfer refusal as staging. The owning transaction still rolls back.
            // A deadlock on the guard arrives as the same code; other store failures and SQL timeouts are not mapped here.
            throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception);
        }
    }

    private async Task<InventoryTransferResultV1> SaveTransferAsync(
        InventoryTransferViewV1 view,
        string correlationId,
        InventoryCommandMetadata metadata,
        string command,
        string keyHash,
        string payloadHash,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken)
    {
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || IsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();
            if (await FindTransferKeyReplayAsync(command, keyHash, payloadHash, metadata.ActorId,
                    freshAuthorityFence, cancellationToken) is { } winner)
            {
                return winner;
            }

            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception);
        }

        if (command is AcceptTransferLineCommand or CancelDispatchTransferCommand)
            await AnnounceDueInvoiceCostsAsync(view.TransferId, metadata, cancellationToken);
        return new(view, false, correlationId);
    }

    private async Task RequireFreshAuthorityAsync(
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken)
    {
        try
        {
            await freshAuthorityFence(cancellationToken);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private InventoryCommandRow TransferCommandRow(
        string command,
        string keyHash,
        string payloadHash,
        InventoryCommandMetadata metadata,
        Guid transferId,
        InventoryTransferViewV1 view) => new()
        {
            CompanyId = companyContext.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId.Trim(),
            PayloadHash = payloadHash,
            TargetId = transferId,
            ResultJson = JsonSerializer.Serialize(new TransferCommandResult(view), Json),
            CorrelationId = metadata.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        };

    private static (StockCustodian SourceCustodian, StockCustodian DestinationCustodian,
        InventoryTransferPlanLine[] Lines) ParsePlan(PlanInventoryTransferV1 request)
    {
        if (request.TransferId == Guid.Empty || request.SourceLocationId == Guid.Empty
            || request.DestinationLocationId == Guid.Empty || request.PlannedAtUtc.Offset != TimeSpan.Zero
            || request.Lines is null || request.Lines.Count is < 1 or > InventoryTransferApiV1.MaximumLines
            || !TryParty(request.SourceCustodianKind, request.SourceCustodianId, out var source)
            || !TryParty(request.DestinationCustodianKind, request.DestinationCustodianId, out var destination))
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }

        var lines = new List<InventoryTransferPlanLine>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            if (line is null || line.LineId == Guid.Empty || line.LabelId == Guid.Empty
                || !TryVersion(line.ExpectedLabelVersion, out var version)
                || !TryQuantity(line.PlannedKg, out var quantity))
            {
                throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
            }

            lines.Add(new(line.LineId, line.LabelId, version, quantity));
        }

        if ((request.SourceLocationId == request.DestinationLocationId && source == destination)
            || lines.Select(line => line.LineId).Distinct().Count() != lines.Count
            || lines.Select(line => line.LabelId).Distinct().Count() != lines.Count)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }

        return (source, destination, lines.ToArray());
    }

    private static string PlanPayloadHash(
        PlanInventoryTransferV1 request,
        (StockCustodian SourceCustodian, StockCustodian DestinationCustodian,
            InventoryTransferPlanLine[] Lines) parsed) => GenealogyPayloadHash(new
        {
            request.TransferId,
            request.SourceLocationId,
            sourceCustodianKind = (int)parsed.SourceCustodian.Kind,
            request.SourceCustodianId,
            request.DestinationLocationId,
            destinationCustodianKind = (int)parsed.DestinationCustodian.Kind,
            request.DestinationCustodianId,
            plannedAtUtc = request.PlannedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            lines = parsed.Lines.Select(line => new
            {
                line.LineId,
                line.LabelId,
                line.ExpectedLabelVersion,
                plannedKg = line.PlannedQuantity.ToString(),
            }),
        });

    private static (long ExpectedVersion, InventoryTransferDocumentReference Document, string PayloadHash)
        AcceptLinePayload(Guid transferId, Guid lineId, AcceptInventoryTransferLineV1 request)
    {
        if (transferId == Guid.Empty || lineId == Guid.Empty
            || !TryVersion(request.ExpectedTransferVersion, out var expectedVersion)
            || request.AcceptedAtUtc.Offset != TimeSpan.Zero)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }

        var document = ParseDocument(request.IncomingDocument);
        var payloadHash = request.ExpectedIncomingDocumentVersion is null ? GenealogyPayloadHash(new
        {
            transferId,
            lineId,
            expectedVersion,
            acceptedAtUtc = request.AcceptedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            document,
        }) : GenealogyPayloadHash(new
        {
            transferId,
            lineId,
            expectedVersion,
            acceptedAtUtc = request.AcceptedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            document,
            expectedIncomingDocumentVersion = request.ExpectedIncomingDocumentVersion,
        });
        return (expectedVersion, document, payloadHash);
    }

    private async Task RequirePlanReferencesAsync(
        Guid companyId,
        Guid sourceLocationId,
        IReadOnlyList<InventoryTransferPlanLine> lines,
        Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken)
    {
        var labelIds = lines.Select(line => line.LabelId).ToArray();
        var labels = await dbContext.Labels.AsNoTracking()
            .Where(row => labelIds.Contains(row.Id))
            .Select(row => new { row.Id, row.StockQuantityKind }).ToArrayAsync(cancellationToken);
        var sourceExists = await dbContext.Set<OrganizationLocationReference>().AsNoTracking()
            .AnyAsync(row => row.CompanyId == companyId && row.Id == sourceLocationId, cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);

        if (labels.Length != labelIds.Length)
        {
            throw TransferError(404, InventoryTransferCodesV1.LabelNotFound);
        }

        // V1 plan quantities and every later dispatch/receipt row are kilograms. A base label cannot acquire
        // an invented KG plan merely because no physical effect is written until dispatch. Its immutable
        // quantity kind must be supported before creating the plan, command receipt or audit record.
        if (labels.Any(label => label.StockQuantityKind != 1))
        {
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        }

        if (!sourceExists)
        {
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        }
    }

    private static (long ExpectedVersion, int DocumentVersion, InventoryTransferDocumentReference Document,
        string PayloadHash) DispatchPayload(Guid transferId, DispatchInventoryTransferV1 request)
    {
        if (transferId == Guid.Empty || request.OutgoingDocumentId == Guid.Empty
            || !TryVersion(request.ExpectedTransferVersion, out var expectedVersion)
            || !InventoryTransferApiV1.TryParseOutgoingDocumentVersion(request.ExpectedOutgoingDocumentVersion,
                out var documentVersion)
            || request.DispatchedAtUtc.Offset != TimeSpan.Zero)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }

        InventoryTransferDocumentReference document;
        try
        {
            document = new(InventoryTransferDocumentKindsV1.LogisticsOutgoingDocument, request.OutgoingDocumentId, null);
        }
        catch (InventoryRuleException exception)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed, exception);
        }

        var payloadHash = GenealogyPayloadHash(new
        {
            transferId,
            expectedVersion,
            dispatchedAtUtc = request.DispatchedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            outgoingDocumentId = request.OutgoingDocumentId,
            outgoingDocumentVersion = documentVersion,
        });
        // The order joins the hash only when there is one, so a key used before the gate keeps its answer.
        if (request.SubcontractOrderId is { } subcontractOrderId)
            payloadHash = GenealogyPayloadHash(new { payloadHash, subcontractOrderId });
        if (request.WholeCoilExcess is { } wholeCoilExcess)
            payloadHash = GenealogyPayloadHash(new { payloadHash, wholeCoilExcess });
        return (expectedVersion, documentVersion, document, payloadHash);
    }

    /// <summary>URT-D17, kural: goods go out to an outside party with the order the service checked, or into a storage warehouse without one.</summary>
    private static void RequireOutsideDispatch(InventoryTransferRow transfer, DispatchInventoryTransferV1 request, InventoryTransferOutsideDispatchV1? outside)
    {
        if (transfer.DestinationCustodianKind != (int)StockPartyKind.Counterparty)
        {
            if (outside is not null) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            return;
        }

        var storage = outside?.Purpose == InventoryTransferDestinationPurposeV1.Storage;
        if (!storage && request.SubcontractOrderId is null) throw TransferError(422, InventoryTransferSubcontractCodesV1.OrderRequired);
        if (storage && request.SubcontractOrderId is not null) throw TransferError(422, InventoryTransferSubcontractCodesV1.OrderMismatch);
    }

    /// <summary>kural: read from the stock that leaves now, so a change after the service's own look does not pass.</summary>
    private static void RequireOwnGoodsForStorage(StockMovement movement, InventoryTransferOutsideDispatchV1? outside)
    {
        if (outside?.Purpose == InventoryTransferDestinationPurposeV1.Storage && movement.Lines.Any(line =>
                line.Position.Owner.Kind != StockPartyKind.Company || line.Position.Owner.Id != movement.CompanyId))
            throw TransferError(422, InventoryTransferSubcontractCodesV1.StorageOwnGoodsOnly);
    }

    private static bool SameOutgoingBinding(
        InventoryTransferOutgoingDocumentOwnerSnapshotV1 binding,
        Guid companyId,
        Guid transferId,
        Guid documentId,
        int documentVersion,
        IReadOnlyList<InventoryTransferLineRow> orderedLines) =>
        binding.CompanyId != Guid.Empty
        && binding.CompanyId == companyId
        && binding.TransferId == transferId
        && binding.DocumentId == documentId
        && binding.DocumentVersion == documentVersion
        && binding.OrderedTransferLineIds.SequenceEqual(orderedLines.Select(line => line.LineId));

    /// <summary>The outgoing-document state and version refusals recorded as terminal answers for a dispatch key.</summary>
    internal static readonly IReadOnlySet<string> RecordableDispatchRefusals = new HashSet<string>(StringComparer.Ordinal)
    {
        InventoryTransferCodesV1.OutgoingDocumentNotFinal,
        InventoryTransferCodesV1.OutgoingDocumentCancelled,
        InventoryTransferCodesV1.OutgoingDocumentReversed,
        InventoryTransferCodesV1.OutgoingDocumentVersionConflict,
    };

    private static InventoryTransferDocumentReference ParseDocument(InventoryTransferDocumentReferenceV1? value)
    {
        if (value is null)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }

        try
        {
            return new(value.Kind, value.Id, value.LineId);
        }
        catch (InventoryRuleException exception)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed, exception);
        }
    }

    private static bool TryParty(string? kindText, Guid id, out StockCustodian custodian)
    {
        custodian = default;
        if (id == Guid.Empty || !Enum.TryParse<StockPartyKind>(kindText, ignoreCase: false, out var kind)
            || !Enum.IsDefined(kind)) return false;
        custodian = new StockCustodian(kind, id);
        return true;
    }

    private void RequireTransferCall(InventoryCommandMetadata metadata)
    {
        RequireMetadata(metadata);
        RequireResolvedCompany();
        if (!string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
            || metadata.IdempotencyKey.Length > 128 || metadata.IdempotencyKey.Any(char.IsControl)
            || !string.Equals(metadata.ActorId, metadata.ActorId.Trim(), StringComparison.Ordinal)
            || metadata.ActorId.Length > 128 || metadata.ActorId.Any(char.IsControl)
            || !string.Equals(metadata.CorrelationId, metadata.CorrelationId.Trim(), StringComparison.Ordinal)
            || metadata.CorrelationId.Length > 128)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        }
    }

    private static InventoryTransferDispatchLineRow ToDispatchRow(InventoryTransferLineEffect line) => new()
    {
        LineId = line.LineId,
        ActualKg = line.ActualQuantity.Value,
        DifferenceKg = line.DifferenceKg,
    };

    private static InventoryTransferException TransferError(int status, string code, Exception? inner = null) =>
        new(status, code, inner);

    private sealed record TransferCommandResult(
        InventoryTransferViewV1? Transfer,
        int? RefusalStatus = null,
        string? RefusalCode = null);
}
