using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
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
        var active = await ActiveReversedLineIdsAsync(originalId, token);
        var links = new List<InventoryTransferReversalLineViewV2>();
        var planned = new List<PlanInventoryTransferLineV2>();
        foreach (var input in request.Lines)
        {
            var line = frame.Lines.SingleOrDefault(x => x.LineId == input.OriginalLineId)
                ?? throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
            var receipt = frame.Accepted.SingleOrDefault(x => x.LineId == input.OriginalLineId && x.Sequence == input.OriginalAcceptanceSequence)
                ?? throw TransferError(409, InventoryTransferReverseCodesV1.LineNotAccepted);
            if (request.PlannedAtUtc < receipt.AcceptedAtUtc) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
            if (active.Contains(input.OriginalLineId)) throw TransferError(409, InventoryTransferReverseCodesV1.LineAlreadyReversed);
            var quantity = BaseTransferQuantity(input.PlannedQuantity, BaseTransferBinding(line));
            if (quantity > receipt.AcceptedBaseQuantity) throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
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

    private async Task RequireBaseReverseDispatchAsync(BaseTransferFrame frame, CancellationToken token)
    {
        var reversal = await dbContext.TransferReversals.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == frame.Header.Id, token);
        if (reversal is null) return;
        var links = await dbContext.TransferReversalLines.AsNoTracking().Where(x => x.TransferId == frame.Header.Id).ToArrayAsync(token);
        if (links.Length != frame.Lines.Length) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var active = await ActiveReversedLineIdsAsync(reversal.OriginalTransferId, token);
        foreach (var link in links)
        {
            if (active.Contains(link.OriginalLineId)) throw TransferError(409, InventoryTransferReverseCodesV1.LineAlreadyReversed);
            var receipt = await dbContext.TransferAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == link.OriginalTransferId
                && x.LineId == link.OriginalLineId && x.Sequence == link.AcceptanceSequence, token);
            var line = frame.Lines.SingleOrDefault(x => x.LineId == link.LineId) ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var binding = BaseTransferBinding(line);
            if (receipt is null || receipt.QuantityKind != 2 || receipt.UnitId != binding.UnitId || receipt.UnitProfileId != binding.ProfileId
                || receipt.UnitProfileVersion != binding.ProfileVersion || receipt.QuantityScale != binding.Scale || receipt.AcceptedBaseQuantity is not > 0m)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var balances = await dbContext.PhysicalBalances.Where(x => x.LabelId == line.LabelId).ToArrayAsync(token);
            if (balances.Any(x => x is not BaseUnitBalanceRow row || row.QuantityKind != 2 || row.UnitId != binding.UnitId || row.UnitProfileId != binding.ProfileId
                || row.UnitProfileVersion != binding.ProfileVersion || row.QuantityScale != binding.Scale))
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var quantity = balances.Cast<BaseUnitBalanceRow>().Sum(x => x.BaseQuantity);
            if (quantity > receipt.AcceptedBaseQuantity) throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        }
    }
}
