using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore : IInventoryTransferWriterV2
{
    private const string BasePlanCommand = "inventory.transfer.plan.v2";
    private const string BaseDispatchCommand = "inventory.transfer.dispatch.v2";
    private const string BaseCancelCommand = "inventory.transfer.cancel-dispatch.v2";
    private const string BaseAcceptCommand = "inventory.transfer.accept-line.v2";
    private sealed record BaseTransferFrame(InventoryTransferRow Header, InventoryTransferLineRow[] Lines,
        InventoryTransferDispatchRow? Dispatch, InventoryTransferDispatchLineRow[] Actual, InventoryTransferBucketRow[] Buckets,
        InventoryTransferAcceptanceRow[] Accepted, Dictionary<Guid, LabelRow> Labels, InventoryTransfer Aggregate);

    public async Task<InventoryTransferViewV2?> ReadBaseAsync(Guid transferId, CancellationToken token = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == transferId, token);
        if (row is null) return null;
        if (row.QuantityKind != 2) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var frame = await BaseTransferFrameAsync(row, token);
        var version = await dbContext.Transfers.AsNoTracking().Where(x => x.Id == transferId).Select(x => x.Version).SingleAsync(token);
        if (version != row.Version) throw TransferError(409, InventoryTransferCodesV1.TransferVersionConflict);
        return BaseTransferView(frame);
    }
    public Task<InventoryTransferResultV2?> ReplayBasePlanAsync(PlanInventoryTransferV2 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) => BaseReplayAsync(BasePlanCommand, request.TransferId, request, metadata, fence, token);
    public Task<InventoryTransferResultV2?> ReplayBaseDispatchAsync(Guid id, DispatchInventoryTransferV1 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) => BaseReplayAsync(BaseDispatchCommand, id, request, metadata, fence, token);
    public Task<InventoryTransferResultV2?> ReplayBaseAcceptAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) => BaseReplayAsync(BaseAcceptCommand, id, new { lineId, request }, metadata, fence, token);

    public Task<InventoryTransferResultV2> PlanBaseAsync(PlanInventoryTransferV2 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) => WithinPhysicalValidationTransactionAsync(async () =>
    {
        RequireTransferCall(metadata);
        if (await ReplayBasePlanAsync(request, metadata, fence, token) is { } replay) return replay;
        if (request.TransferId == Guid.Empty || request.Lines is null || request.Lines.Count is < 1 or > InventoryTransferApiV1.MaximumLines
            || request.Lines.Any(x => x is null || x.LineId == Guid.Empty || x.LabelId == Guid.Empty || !TryVersion(x.ExpectedLabelVersion, out _))
            || request.Lines.Select(x => x.LineId).Distinct().Count() != request.Lines.Count
            || request.Lines.Select(x => x.LabelId).Distinct().Count() != request.Lines.Count
            || !Enum.TryParse<StockPartyKind>(request.SourceCustodianKind, false, out var sourceKind) || !Enum.IsDefined(sourceKind) || sourceKind.ToString() != request.SourceCustodianKind
            || !Enum.TryParse<StockPartyKind>(request.DestinationCustodianKind, false, out var destinationKind) || !Enum.IsDefined(destinationKind) || destinationKind.ToString() != request.DestinationCustodianKind)
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        var company = companyContext.CompanyId;
        if (await dbContext.Transfers.AnyAsync(x => x.Id == request.TransferId, token)) throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
        if (!await dbContext.Set<OrganizationLocationReference>().AnyAsync(x => x.CompanyId == company && x.Id == request.SourceLocationId, token))
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        var ids = request.Lines.Select(x => x.LabelId).ToArray();
        var labels = await dbContext.Labels.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, token);
        await RequireFreshAuthorityAsync(fence, token);
        if (labels.Count != ids.Length) throw TransferError(404, InventoryTransferCodesV1.LabelNotFound);
        var rows = request.Lines.Select((input, i) =>
        {
            var label = labels[input.LabelId]; var binding = ReadBaseUnitBinding(label) ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            if (input.ExpectedLabelVersion != BaseTransferText(label.Version)) throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
            var quantity = BaseTransferQuantity(input.PlannedQuantity, binding);
            return new InventoryTransferLineRow { CompanyId = company, TransferId = request.TransferId, LineId = input.LineId, LabelId = input.LabelId,
                Sequence = i + 1, ExpectedLabelVersion = label.Version, QuantityKind = 2, PlannedBaseQuantity = quantity,
                UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale };
        }).ToArray();
        InventoryTransfer aggregate;
        try { aggregate = new InventoryTransfer(request.TransferId, company, request.SourceLocationId, new(sourceKind, request.SourceCustodianId),
            request.DestinationLocationId, new(destinationKind, request.DestinationCustodianId), request.PlannedAtUtc,
            rows.Select(x => InventoryTransferPlanLine.InBaseUnit(x.LineId, x.LabelId, x.ExpectedLabelVersion, BaseTransferBinding(x), x.PlannedBaseQuantity!.Value))); }
        catch (InventoryRuleException error) { throw TransferError(400, InventoryTransferCodesV1.ValidationFailed, error); }
        var now = timeProvider.GetUtcNow(); var header = new InventoryTransferRow { Id = aggregate.Id, CompanyId = company, QuantityKind = 2,
            Version = aggregate.Version, Status = (int)aggregate.Status, SourceLocationId = aggregate.SourceLocationId,
            SourceCustodianKind = (int)sourceKind, SourceCustodianId = aggregate.SourceCustodian.Id,
            DestinationLocationId = aggregate.DestinationLocationId, DestinationCustodianKind = (int)destinationKind, DestinationCustodianId = aggregate.DestinationCustodian.Id,
            PlannedAtUtc = aggregate.PlannedAtUtc, PayloadHash = BaseTransferHash(request.TransferId, request), RecordedAtUtc = now, UpdatedAtUtc = now,
            RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId };
        dbContext.Transfers.Add(header); dbContext.TransferLines.AddRange(rows);
        return await SaveBaseTransferAsync(new(header, rows, null, [], [], [], labels, aggregate), BasePlanCommand, request, metadata, fence, token);
    }, token);

    public Task<InventoryTransferResultV2> DispatchBaseAsync(Guid id, DispatchInventoryTransferV1 request,
        InventoryTransferOutgoingDocumentOwnerSnapshotV1 proof, InventoryTransferSourceScaleSetting setting, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default, InventoryTransferOutsideDispatchV1? outside = null) => WithinPhysicalValidationTransactionAsync(async () =>
    {
        RequireTransferCall(metadata);
        if (await ReplayBaseDispatchAsync(id, request, metadata, fence, token) is { } replay) return replay;
        var parsed = DispatchPayload(id, request);
        if (!Enum.IsDefined(setting)) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        await LockTransferPhysicalValidationAsync(token);
        var header = await BaseTransferHeaderAsync(id, parsed.ExpectedVersion, fence, token);
        var frame = await BaseTransferFrameAsync(header, token);
        if (!SameOutgoingBinding(proof, header.CompanyId, id, request.OutgoingDocumentId, parsed.DocumentVersion, frame.Lines))
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        RequireOutsideDispatch(header, request, outside);
        // K04-3: a subcontract order names kilograms; goods kept in another unit cannot be compared with it, so they are not sent on it.
        if (request.SubcontractOrderId is not null) throw TransferError(422, InventoryTransferSubcontractCodesV1.OrderMismatch);
        var reverse = await RequireBaseReverseDispatchAsync(frame, token);
        var physical = new Dictionary<Guid, (LabelRow Label, Guid? Transformation)>();
        if (reverse)
        {
            if (header.Status != (int)InventoryTransferStatus.Planned) throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
            foreach (var line in frame.Lines)
                physical.Add(line.LineId, await StageBaseReversePieceAsync(frame, line, metadata, request.DispatchedAtUtc, token));
            await RequireFreshAuthorityAsync(fence, token);
            // Flush staged label identities/genealogy under this same transaction, never an independent movement/commit.
            await dbContext.SaveChangesAsync(token);
            var effective = frame.Lines.Select(line => BasePhysicalLine(line, physical[line.LineId].Label.Id, physical[line.LineId].Label.Version)).ToArray();
            var aggregate = new InventoryTransfer(header.Id, header.CompanyId, header.SourceLocationId,
                new((StockPartyKind)header.SourceCustodianKind, header.SourceCustodianId), header.DestinationLocationId,
                new((StockPartyKind)header.DestinationCustodianKind, header.DestinationCustodianId), header.PlannedAtUtc,
                effective.Select(line => InventoryTransferPlanLine.InBaseUnit(line.LineId, line.LabelId, line.ExpectedLabelVersion, BaseTransferBinding(line), line.PlannedBaseQuantity!.Value)));
            frame = frame with { Lines = effective, Labels = physical.Values.Select(x => x.Label).ToDictionary(x => x.Id), Aggregate = aggregate };
        }
        var ids = frame.Lines.Select(x => x.LabelId).ToArray();
        if (await dbContext.PhysicalAllocations.AnyAsync(x => ids.Contains(x.LabelId) && x.Status == (int)StockAllocationStatus.Active, token))
            throw TransferError(409, InventoryTransferCodesV1.ActiveAllocationConflict);
        var balances = await dbContext.PhysicalBalances.Where(x => ids.Contains(x.LabelId)).ToArrayAsync(token);
        await RequireFreshAuthorityAsync(fence, token);
        var actual = frame.Lines.Select(line =>
        {
            var label = frame.Labels[line.LabelId];
            if (label.Version != line.ExpectedLabelVersion) throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
            var stored = balances.Where(x => x.LabelId == line.LabelId && x is BaseUnitBalanceRow { BaseQuantity: > 0m })
                .Select(x => StoredBalance(x, IdentityOnly(label))).ToArray();
            if (stored.Length == 0) throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
            return new InventoryTransferDispatchLine(line.LineId, label.Version, stored);
        }).ToArray();
        InventoryTransferDispatchEffect effect;
        try { effect = frame.Aggregate.Dispatch(header.Version, request.DispatchedAtUtc, parsed.Document, actual); }
        catch (InventoryRuleException error) { throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict, error); }
        var movement = effect.Movement(Guid.NewGuid(), header.CompanyId);
        RequireOwnGoodsForStorage(movement, outside);
        await StageTransferMovementAsync(movement, metadata, fence, token);
        var now = timeProvider.GetUtcNow();
        var dispatch = new InventoryTransferDispatchRow { CompanyId = header.CompanyId, TransferId = id,
            MovementId = movement.Id,
            DocumentKind = parsed.Document.Kind, DocumentId = parsed.Document.Id, DocumentLineId = parsed.Document.LineId, DocumentVersion = parsed.DocumentVersion,
            SubcontractOrderId = request.SubcontractOrderId, DispatchedAtUtc = request.DispatchedAtUtc, SourceScaleSettingAtDispatch = (int)setting,
            PayloadHash = BaseTransferHash(id, request), RecordedAtUtc = now, RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId };
        dbContext.TransferDispatches.Add(dispatch);
        foreach (var line in effect.Lines)
        {
            var binding = line.PhysicalActualQuantity.Binding!;
            dbContext.TransferDispatchLines.Add(new() { CompanyId = header.CompanyId, TransferId = id, LineId = line.LineId, QuantityKind = 2,
                PhysicalLabelId = physical.TryGetValue(line.LineId, out var piece) && piece.Transformation is not null ? piece.Label.Id : null,
                PhysicalExpectedLabelVersion = physical.TryGetValue(line.LineId, out piece) && piece.Transformation is not null ? frame.Lines.Single(x => x.LineId == line.LineId).ExpectedLabelVersion : null,
                SplitTransformationId = physical.TryGetValue(line.LineId, out piece) ? piece.Transformation : null,
                LabelVersionAfterDispatch = frame.Labels[line.LabelId].Version, ActualBaseQuantity = line.PhysicalActualQuantity.Value, DifferenceBaseQuantity = line.PhysicalDifference,
                UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale });
            var sequence = 0;
            foreach (var bucket in line.Buckets) dbContext.TransferBuckets.Add(new() { CompanyId = header.CompanyId, TransferId = id, LineId = line.LineId,
                Sequence = ++sequence, QuantityKind = 2, OwnerKind = (int)bucket.Position.Owner.Kind, OwnerId = bucket.Position.Owner.Id,
                CustodianKind = (int)bucket.Position.Custodian.Kind, CustodianId = bucket.Position.Custodian.Id, LocationId = bucket.Position.LocationId,
                LabelId = bucket.Position.LabelId, ProductId = bucket.Position.ProductId, Block = (int)bucket.Position.Block, BaseQuantity = bucket.PhysicalQuantity.Value,
                UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale });
        }
        header.Version = effect.TransferVersion; header.Status = (int)frame.Aggregate.Status; header.UpdatedAtUtc = now;
        await RequireFreshAuthorityAsync(fence, token); await dbContext.SaveChangesAsync(token);
        return await SaveBaseTransferAsync(await BaseTransferFrameAsync(header, token), BaseDispatchCommand, request, metadata, fence, token);
    }, token);

    public Task<InventoryTransferResultV2> AcceptBaseAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => WithinPhysicalValidationTransactionAsync(async () =>
    {
        RequireTransferCall(metadata);
        if (await ReplayBaseAcceptAsync(id, lineId, request, metadata, fence, token) is { } replay) return replay;
        if (!TryVersion(request.ExpectedTransferVersion, out var version) || request.IncomingDocument is null
            || request.IncomingDocument.Id == Guid.Empty || request.IncomingDocument.LineId is not { } incomingLine || incomingLine == Guid.Empty
            || string.IsNullOrWhiteSpace(request.IncomingDocument.Kind) || request.IncomingDocument.Kind.Length > 64
            || request.IncomingDocument.Kind != request.IncomingDocument.Kind.Trim() || request.IncomingDocument.Kind.Any(char.IsControl)) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        await LockTransferPhysicalValidationAsync(token); var header = await BaseTransferHeaderAsync(id, version, fence, token);
        var frame = await BaseTransferFrameAsync(header, token); var line = frame.Lines.SingleOrDefault(x => x.LineId == lineId)
            ?? throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        var binding = BaseTransferBinding(line); var quantity = BaseTransferQuantity(request.ReceivedQuantity, binding);
        var document = new InventoryTransferDocumentReference(request.IncomingDocument.Kind, request.IncomingDocument.Id, request.IncomingDocument.LineId);
        await RequireBaseReceiptDocumentProofAsync(frame, line, document, request, quantity, fence, token);
        var latest = frame.Accepted.Where(x => x.LineId == lineId).OrderBy(x => x.Sequence).LastOrDefault();
        var expectedLabelVersion = latest?.LabelVersionAfterAcceptance ?? frame.Actual.Single(x => x.LineId == lineId).LabelVersionAfterDispatch;
        var label = frame.Labels[line.LabelId];
        if (!await BaseClassificationOnlyGapAsync(label.Id, expectedLabelVersion, label.Version, token))
            throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
        InventoryTransferAcceptanceEffect effect;
        try { effect = frame.Aggregate.AcceptBaseLine(version, lineId, request.AcceptedAtUtc, document, StockPhysicalQuantityV1.InBaseUnit(binding, quantity), BaseTransferSelections(request.Buckets, binding)); }
        catch (InventoryRuleException error) { throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict, error); }
        var declared = effect.Movement(Guid.NewGuid(), header.CompanyId);
        // One real receipt-document line identifies each partial physical event. The original transfer line remains in its owner history.
        var movement = new StockMovement(declared.Id, declared.CompanyId, declared.Kind, declared.OccurredAtUtc,
            new StockSourceReference(InventoryTransfer.SourceKind, id, document.LineId), declared.Lines);
        await StageTransferMovementAsync(movement, metadata, fence, token);
        var acceptance = new InventoryTransferAcceptanceRow { CompanyId = header.CompanyId, TransferId = id, LineId = lineId, Sequence = (latest?.Sequence ?? 0) + 1,
            QuantityKind = 2, AcceptedBaseQuantity = quantity, LabelVersionAfterAcceptance = label.Version,
            AcceptedBucketsJson = request.Buckets is null ? null : JsonSerializer.Serialize(request.Buckets, Json),
            UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale,
            MovementId = movement.Id, DocumentKind = document.Kind, DocumentId = document.Id, DocumentLineId = document.LineId,
            AcceptedAtUtc = request.AcceptedAtUtc, PayloadHash = BaseTransferHash(id, new { lineId, request }), RecordedAtUtc = timeProvider.GetUtcNow(),
            RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId };
        dbContext.TransferAcceptances.Add(acceptance); header.Version = effect.TransferVersion; header.Status = (int)frame.Aggregate.Status; header.UpdatedAtUtc = timeProvider.GetUtcNow();
        await RequireFreshAuthorityAsync(fence, token); await dbContext.SaveChangesAsync(token);
        return await SaveBaseTransferAsync(await BaseTransferFrameAsync(header, token), BaseAcceptCommand, new { lineId, request }, metadata, fence, token);
    }, token);

    private async Task<InventoryTransferRow> BaseTransferHeaderAsync(Guid id, long expected, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var row = await dbContext.Transfers.SingleOrDefaultAsync(x => x.Id == id, token); await RequireFreshAuthorityAsync(fence, token);
        if (row is null) throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        if (row.QuantityKind != 2) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        if (row.Version != expected) throw TransferError(409, InventoryTransferCodesV1.TransferVersionConflict);
        return row;
    }
    private async Task<InventoryTransferResultV2?> BaseReplayAsync(string command, Guid id, object payload, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token)
    {
        RequireTransferCall(metadata);
        var key = GenealogyHash(metadata.IdempotencyKey.Trim());
        var row = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == key, token);
        await RequireFreshAuthorityAsync(fence, token); if (row is null) return null;
        if (row.ActorId != metadata.ActorId || row.TargetId != id || row.PayloadHash != BaseTransferHash(id, payload)) throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
        // Existing successful V2 receipts remain bare views; terminal refusals are additive and command-bound.
        using (var document = JsonDocument.Parse(row.ResultJson))
            if (document.RootElement.TryGetProperty("refusalStatus", out _))
            {
                var refusal = JsonSerializer.Deserialize<BaseTransferRefusalReceipt>(row.ResultJson, Json);
                if (refusal is not null && refusal.RefusalStatus == 409
                    && ((command == BaseDispatchCommand && RecordableDispatchRefusals.Contains(refusal.RefusalCode))
                        || (command == BaseCancelCommand && refusal.RefusalCode == InventoryTransferCodesV1.CancelWindowClosed)))
                    throw new InventoryTransferException(409, refusal.RefusalCode, isReplay: true, row.CorrelationId);
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            }
        var result = JsonSerializer.Deserialize<InventoryTransferViewV2>(row.ResultJson, Json) ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        if (result.CompanyId != companyContext.CompanyId || result.TransferId != id) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        return new(result, true, row.CorrelationId);
    }
    private async Task<InventoryTransferResultV2> SaveBaseTransferAsync(BaseTransferFrame frame, string command, object payload,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var view = BaseTransferView(frame); var json = JsonSerializer.Serialize(view, Json);
        dbContext.Commands.Add(new() { CompanyId = view.CompanyId, CommandName = command, TargetId = view.TransferId, ActorId = metadata.ActorId,
            IdempotencyKeyHash = GenealogyHash(metadata.IdempotencyKey.Trim()), PayloadHash = BaseTransferHash(view.TransferId, payload),
            ResultJson = json, CorrelationId = metadata.CorrelationId, RecordedAtUtc = timeProvider.GetUtcNow() });
        Audit(metadata, view.CompanyId, TransferEntityType, view.TransferId, command, command,
            frame.Header.Version > 1 ? frame.Header.Version - 1 : null, frame.Header.Version, "{}", json, "Temel birimli gerçek transfer kaydedildi");
        await RequireFreshAuthorityAsync(fence, token);
        try { await dbContext.SaveChangesAsync(token); }
        catch (DbUpdateException error) when (error is DbUpdateConcurrencyException || IsUniqueConstraintViolation(error))
        { throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, error); }
        await RequireFreshAuthorityAsync(fence, token); return new(view, false, metadata.CorrelationId);
    }
    private sealed record BaseTransferRefusalReceipt(int RefusalStatus, string RefusalCode);
    private static string BaseTransferHash(Guid id, object payload) => GenealogyPayloadHash(new { transferId = id, request = payload });
    private static string BaseTransferText(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string BaseTransferText(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static decimal BaseTransferQuantity(string text, StockBaseUnitBindingV1 binding)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value <= 0 || text != BaseTransferText(value))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        try { _ = StockPhysicalQuantityV1.InBaseUnit(binding, value); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { throw TransferError(400, InventoryTransferCodesV1.ValidationFailed, error); }
        return value;
    }
    private static StockBaseUnitBindingV1 BaseTransferBinding(InventoryTransferLineRow row) => row.QuantityKind == 2 && row.StoredPlannedKg is null
        && row.PlannedBaseQuantity is > 0m && row.UnitId is { } unit && row.UnitProfileId is { } profile && row.UnitProfileVersion is { } version && row.QuantityScale is { } scale
        ? new(row.CompanyId, unit, profile, version, scale) : throw TransferError(503, InventoryTransferCodesV1.Unavailable);
}
