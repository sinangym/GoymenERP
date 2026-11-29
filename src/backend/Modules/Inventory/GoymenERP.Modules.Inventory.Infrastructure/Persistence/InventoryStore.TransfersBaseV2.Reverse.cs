using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryStore
{
    private const string BaseReverseCommand = "inventory.transfer.reverse.v2";
    private sealed record BaseReverseReceipt(InventoryTransferViewV2 Transfer, InventoryTransferReversalLinkViewV2 Reversal);
    public async Task<InventoryTransferReverseResultV2?> ReplayBaseReverseAsync(Guid originalId, ReverseInventoryTransferV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        RequireTransferCall(metadata);
        var key = GenealogyHash(metadata.IdempotencyKey.Trim());
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == BaseReverseCommand && x.IdempotencyKeyHash == key, token);
        await RequireFreshAuthorityAsync(fence, token); if (prior is null) return null;
        if (prior.TargetId != request.ReverseTransferId || prior.ActorId != metadata.ActorId || prior.PayloadHash != BaseTransferHash(originalId, request))
            throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
        var value = JsonSerializer.Deserialize<BaseReverseReceipt>(prior.ResultJson, Json);
        if (value is null || value.Transfer.CompanyId != companyContext.CompanyId || value.Transfer.TransferId != request.ReverseTransferId
            || value.Reversal.OriginalTransferId != originalId || value.Reversal.ReverseTransferId != request.ReverseTransferId)
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        return new(value.Transfer, value.Reversal, true, prior.CorrelationId);
    }
    public Task<InventoryTransferReverseResultV2> ReverseBaseAsync(Guid originalId, ReverseInventoryTransferV2 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => WithinPhysicalValidationTransactionAsync(async () =>
    {
        RequireTransferCall(metadata);
        if (await ReplayBaseReverseAsync(originalId, request, metadata, fence, token) is { } replay) return replay;
        if (originalId == Guid.Empty || request.ReverseTransferId == Guid.Empty || originalId == request.ReverseTransferId
            || !TryVersion(request.ExpectedOriginalVersion, out var expected) || request.PlannedAtUtc.Offset != TimeSpan.Zero
            || request.Lines is not { Count: > 0 and <= InventoryTransferApiV1.MaximumLines }
            || request.Lines.Any(x => x is null || x.LineId == Guid.Empty || x.OriginalLineId == Guid.Empty || x.OriginalAcceptanceSequence < 1 || !TryVersion(x.ExpectedLabelVersion, out _))
            || request.Lines.Select(x => x.LineId).Distinct().Count() != request.Lines.Count
            || request.Lines.Select(x => x.OriginalLineId).Distinct().Count() != request.Lines.Count)
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        var reason = InventoryTransferReverseApiV1.NormalizeReason(request.Reason)
            ?? throw TransferError(422, InventoryTransferReverseCodesV1.ReasonRequired);
        await LockTransferPhysicalValidationAsync(token);
        var original = await BaseTransferHeaderAsync(originalId, expected, fence, token);
        var frame = await BaseTransferFrameAsync(original, token);
        if (frame.Accepted.Length == 0) throw TransferError(409, InventoryTransferReverseCodesV1.OriginalNotAccepted);
        var reversed = await ActiveBaseReversedQuantitiesAsync(frame, token);
        var links = new List<InventoryTransferReversalLineViewV2>();
        var planned = new List<PlanInventoryTransferLineV2>();
        foreach (var input in request.Lines)
        {
            var line = frame.Lines.SingleOrDefault(x => x.LineId == input.OriginalLineId)
                ?? throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
            var receipt = frame.Accepted.SingleOrDefault(x => x.LineId == input.OriginalLineId && x.Sequence == input.OriginalAcceptanceSequence)
                ?? throw TransferError(409, InventoryTransferReverseCodesV1.LineNotAccepted);
            if (request.PlannedAtUtc < receipt.AcceptedAtUtc) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
            var quantity = BaseTransferQuantity(input.PlannedQuantity, BaseTransferBinding(line));
            if (quantity > receipt.AcceptedBaseQuantity) throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
            if (quantity > receipt.AcceptedBaseQuantity - reversed.GetValueOrDefault((input.OriginalLineId, input.OriginalAcceptanceSequence)))
                throw TransferError(409, InventoryTransferReverseCodesV1.LineAlreadyReversed);
            planned.Add(new(input.LineId, line.LabelId, input.ExpectedLabelVersion, input.PlannedQuantity));
            links.Add(new(input.LineId, input.OriginalLineId, input.OriginalAcceptanceSequence, BaseTransferText(receipt.AcceptedBaseQuantity!.Value),
                input.PlannedQuantity, receipt.DocumentId, receipt.DocumentLineId!.Value));
        }
        // A reverse is an inert native plan; the normal dispatch/receipt commands own every subsequent physical effect.
        var plan = new PlanInventoryTransferV2(request.ReverseTransferId, original.DestinationLocationId,
            ((Domain.Stock.StockPartyKind)original.DestinationCustodianKind).ToString(), original.DestinationCustodianId,
            original.SourceLocationId, ((Domain.Stock.StockPartyKind)original.SourceCustodianKind).ToString(), original.SourceCustodianId,
            request.PlannedAtUtc, planned);
        var saved = await PlanBaseAsync(plan, metadata, fence, token);
        var now = timeProvider.GetUtcNow(); var hash = BaseTransferHash(originalId, request);
        dbContext.TransferReversals.Add(new() { CompanyId = original.CompanyId, TransferId = request.ReverseTransferId,
            OriginalTransferId = originalId, Reason = reason, PayloadHash = hash, RecordedAtUtc = now,
            RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId });
        foreach (var link in links) dbContext.TransferReversalLines.Add(new() { CompanyId = original.CompanyId,
            TransferId = request.ReverseTransferId, LineId = link.LineId, OriginalTransferId = originalId,
            OriginalLineId = link.OriginalLineId, AcceptanceSequence = link.OriginalAcceptanceSequence });
        var reversal = new InventoryTransferReversalLinkViewV2(request.ReverseTransferId, originalId, reason, links);
        var json = JsonSerializer.Serialize(new BaseReverseReceipt(saved.Transfer, reversal), Json);
        dbContext.Commands.Add(new() { CompanyId = original.CompanyId, CommandName = BaseReverseCommand, TargetId = request.ReverseTransferId,
            ActorId = metadata.ActorId, IdempotencyKeyHash = GenealogyHash(metadata.IdempotencyKey.Trim()), PayloadHash = hash,
            ResultJson = json, RecordedAtUtc = now, CorrelationId = metadata.CorrelationId });
        Audit(metadata, original.CompanyId, TransferEntityType, request.ReverseTransferId, BaseReverseCommand, "Reverse", null, 1, "{}", json,
            "Gerçek kabul kaydına bağlı ters temel birim transferi planlandı");
        await RequireFreshAuthorityAsync(fence, token);
        try { await dbContext.SaveChangesAsync(token); }
        catch (DbUpdateException error) when (error is DbUpdateConcurrencyException || IsUniqueConstraintViolation(error))
        { throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, error); }
        await RequireFreshAuthorityAsync(fence, token);
        return new(saved.Transfer, reversal, false, metadata.CorrelationId);
    }, token);

    private async Task<IReadOnlyDictionary<Guid, StockBalance[]>?> RequireBaseReverseDispatchAsync(BaseTransferFrame frame, CancellationToken token)
    {
        var reversal = await dbContext.TransferReversals.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == frame.Header.Id, token);
        if (reversal is null) return null;
        var links = await dbContext.TransferReversalLines.AsNoTracking().Where(x => x.TransferId == frame.Header.Id).ToArrayAsync(token);
        if (links.Length != frame.Lines.Length) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var original = await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == reversal.OriginalTransferId, token)
            ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var originalFrame = await BaseTransferFrameAsync(original, token);
        var reversed = await ActiveBaseReversedQuantitiesAsync(originalFrame, token);
        if (frame.Header.SourceLocationId != original.DestinationLocationId
            || frame.Header.SourceCustodianKind != original.DestinationCustodianKind
            || frame.Header.SourceCustodianId != original.DestinationCustodianId)
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var selected = new Dictionary<Guid, StockBalance[]>();
        foreach (var link in links)
        {
            if (link.OriginalTransferId != reversal.OriginalTransferId)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var receipt = await dbContext.TransferAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == link.OriginalTransferId
                && x.LineId == link.OriginalLineId && x.Sequence == link.AcceptanceSequence, token);
            var line = frame.Lines.SingleOrDefault(x => x.LineId == link.LineId) ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var binding = BaseTransferBinding(line);
            var originalLine = originalFrame.Lines.SingleOrDefault(x => x.LineId == link.OriginalLineId);
            if (originalLine is null || originalLine.LabelId != line.LabelId || BaseTransferBinding(originalLine) != binding)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            if (receipt is null || receipt.QuantityKind != 2 || receipt.UnitId != binding.UnitId || receipt.UnitProfileId != binding.ProfileId
                || receipt.UnitProfileVersion != binding.ProfileVersion || receipt.QuantityScale != binding.Scale || receipt.AcceptedBaseQuantity is not > 0m)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var balances = await dbContext.PhysicalBalances.Where(x => x.LabelId == line.LabelId).ToArrayAsync(token);
            if (balances.Any(x => x is not BaseUnitBalanceRow row || row.QuantityKind != 2 || row.UnitId != binding.UnitId || row.UnitProfileId != binding.ProfileId
                || row.UnitProfileVersion != binding.ProfileVersion || row.QuantityScale != binding.Scale))
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var current = balances.Select(x => StoredBalance(x, IdentityOnly(frame.Labels[line.LabelId]))).ToArray();
            if (current.Any(x => x.PhysicalQuantity.Value < 0m))
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            // Other portions of this label can already be back at the original source.
            // Select only this reverse's physical pool; never borrow a different location/custodian.
            var positive = current.Where(x => x.PhysicalQuantity.Value > 0m
                && x.Position.CompanyId == frame.Header.CompanyId && x.Position.LocationId == frame.Header.SourceLocationId
                && (int)x.Position.Custodian.Kind == frame.Header.SourceCustodianKind
                && x.Position.Custodian.Id == frame.Header.SourceCustodianId).ToArray();
            if (positive.Length == 0
                || positive.Select(x => new { x.Position.Owner, x.Position.ProductId }).Distinct().Count() != 1
                || positive.Select(x => x.Position.Block).Distinct().Count() != positive.Length)
                throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);

            var buckets = originalFrame.Buckets.Where(x => x.LineId == link.OriginalLineId).OrderBy(x => x.Sequence).ToArray();
            var shares = ReadBaseAcceptedSelections(receipt, binding);
            if (shares is null)
            {
                if (buckets.Length == 1)
                    shares = [new(1, receipt.AcceptedBaseQuantity.Value)];
                else if (buckets.Sum(x => x.BaseQuantity!.Value) == receipt.AcceptedBaseQuantity)
                    shares = buckets.Select(x => new InventoryTransferBaseBucketSelection(x.Sequence, x.BaseQuantity!.Value)).ToArray();
                else throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            }
            var planned = line.PlannedBaseQuantity ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            if (planned <= 0m || planned > receipt.AcceptedBaseQuantity)
                throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
            if (planned > receipt.AcceptedBaseQuantity - reversed.GetValueOrDefault((link.OriginalLineId, link.AcceptanceSequence)))
                throw TransferError(409, InventoryTransferReverseCodesV1.LineAlreadyReversed);
            // There is no operator bucket selection on the reverse contract: do not invent a split.
            if (shares.Length > 1 && planned != receipt.AcceptedBaseQuantity)
                throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
            var output = new List<StockBalance>(shares.Length);
            foreach (var share in shares)
            {
                var bucket = buckets.SingleOrDefault(x => x.Sequence == share.Sequence)
                    ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                var balance = positive.SingleOrDefault(x => (int)x.Position.Block == bucket.Block
                    && (int)x.Position.Owner.Kind == bucket.OwnerKind && x.Position.Owner.Id == bucket.OwnerId
                    && x.Position.ProductId == bucket.ProductId);
                var quantity = shares.Length == 1 ? planned : share.Quantity;
                if (share.Quantity > bucket.BaseQuantity || balance is null || balance.PhysicalQuantity.Value < quantity)
                    throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
                output.Add(StockBalance.InBaseUnit(balance.Position, binding, quantity));
            }
            if (output.Sum(x => x.PhysicalQuantity.Value) != planned)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            selected.Add(line.LineId, output.ToArray());
        }
        return selected;
    }

    // V1 reverses a whole line. V2 must retain each actual receipt's independent quantity budget.
    // Both callers hold the existing physical validation lock through dispatch/commit.
    private async Task<Dictionary<(Guid LineId, int Sequence), decimal>> ActiveBaseReversedQuantitiesAsync(
        BaseTransferFrame original, CancellationToken token)
    {
        var links = await (from link in dbContext.TransferReversalLines.AsNoTracking()
            join header in dbContext.Transfers.AsNoTracking() on link.TransferId equals header.Id
            join dispatch in dbContext.TransferDispatches.AsNoTracking() on link.TransferId equals dispatch.TransferId
            where link.OriginalTransferId == original.Header.Id && header.Status != (int)InventoryTransferStatus.DispatchCancelled
            select new { Link = link, Header = header }).ToArrayAsync(token);
        if (links.Length == 0) return [];
        var ids = links.Select(x => x.Link.TransferId).Distinct().ToArray();
        var actuals = await dbContext.TransferDispatchLines.AsNoTracking().Where(x => ids.Contains(x.TransferId)).ToArrayAsync(token);
        var result = new Dictionary<(Guid, int), decimal>();
        foreach (var item in links)
        {
            var link = item.Link;
            var line = original.Lines.SingleOrDefault(x => x.LineId == link.OriginalLineId);
            var receipt = original.Accepted.SingleOrDefault(x => x.LineId == link.OriginalLineId && x.Sequence == link.AcceptanceSequence);
            var actual = actuals.SingleOrDefault(x => x.TransferId == link.TransferId && x.LineId == link.LineId);
            if (item.Header.QuantityKind != 2 || line is null || receipt?.AcceptedBaseQuantity is not > 0m
                || actual is null || actual.QuantityKind != 2 || actual.StoredActualKg is not null || actual.ActualBaseQuantity is not > 0m)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var binding = BaseTransferBinding(line);
            if (actual.UnitId != binding.UnitId || actual.UnitProfileId != binding.ProfileId
                || actual.UnitProfileVersion != binding.ProfileVersion || actual.QuantityScale != binding.Scale)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var key = (link.OriginalLineId, link.AcceptanceSequence);
            var previous = result.GetValueOrDefault(key);
            if (actual.ActualBaseQuantity > receipt.AcceptedBaseQuantity - previous)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            result[key] = previous + actual.ActualBaseQuantity.Value;
        }
        return result;
    }
}
