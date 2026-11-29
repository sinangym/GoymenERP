using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryStore
{
    private async Task<BaseTransferFrame> BaseTransferFrameAsync(InventoryTransferRow header, CancellationToken token)
    {
        try
        {
            if (header.QuantityKind != 2 || header.CompanyId != companyContext.CompanyId) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var id = header.Id;
            var lines = await dbContext.TransferLines.AsNoTracking().Where(x => x.TransferId == id).OrderBy(x => x.Sequence).Take(InventoryTransferApiV1.MaximumLines + 1).ToArrayAsync(token);
            if (lines.Length is < 1 or > InventoryTransferApiV1.MaximumLines || !lines.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, lines.Length)))
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var dispatch = await dbContext.TransferDispatches.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == id, token);
            var actual = await dbContext.TransferDispatchLines.AsNoTracking().Where(x => x.TransferId == id).ToArrayAsync(token);
            if (actual.Any(x => x.PhysicalLabelId is not null || x.PhysicalExpectedLabelVersion is not null || x.SplitTransformationId is not null))
            {
                foreach (var line in lines)
                {
                    var measured = actual.SingleOrDefault(x => x.LineId == line.LineId);
                    if (measured?.PhysicalLabelId is not null) await ValidateBasePhysicalDispatchAsync(line, measured, token);
                    else if (measured?.PhysicalExpectedLabelVersion is not null || measured?.SplitTransformationId is not null)
                        throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                }
                lines = lines.Select(line => actual.SingleOrDefault(x => x.LineId == line.LineId) is { PhysicalLabelId: { } label, PhysicalExpectedLabelVersion: { } version }
                    ? BasePhysicalLine(line, label, version) : line).ToArray();
            }
            var ids = lines.Select(x => x.LabelId).ToArray();
            var labels = await dbContext.Labels.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, token);
            if (labels.Count != ids.Length) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            foreach (var line in lines)
                if (ReadBaseUnitBinding(labels[line.LabelId]) != BaseTransferBinding(line)) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var buckets = await dbContext.TransferBuckets.AsNoTracking().Where(x => x.TransferId == id).OrderBy(x => x.Sequence).ToArrayAsync(token);
            // The request line count is bounded; lifetime receipt history is not a business limit.
            // Read each immutable line history by its native sequence key in bounded SQL pages.
            var historyRows = new List<InventoryTransferAcceptanceRow>();
            const int historyPageSize = 256;
            foreach (var line in lines)
            {
                var afterSequence = 0;
                while (true)
                {
                    var page = await dbContext.TransferAcceptances.AsNoTracking()
                        .Where(x => x.TransferId == id && x.LineId == line.LineId && x.Sequence > afterSequence)
                        .OrderBy(x => x.Sequence).Take(historyPageSize).ToArrayAsync(token);
                    historyRows.AddRange(page);
                    if (page.Length < historyPageSize) break;
                    afterSequence = page[^1].Sequence;
                }
            }
            var accepted = historyRows.OrderBy(x => x.AcceptedAtUtc).ThenBy(x => x.Sequence).ToArray();
            if (buckets.Length > InventoryTransferApiV1.MaximumLines * 2
                || dispatch is null && (actual.Length != 0 || buckets.Length != 0 || accepted.Length != 0)
                || dispatch is not null && actual.Length != lines.Length) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            if (dispatch is not null)
                foreach (var line in lines)
                {
                    var previousVersion = actual.Single(x => x.LineId == line.LineId).LabelVersionAfterDispatch;
                    foreach (var receipt in accepted.Where(x => x.LineId == line.LineId).OrderBy(x => x.Sequence))
                    {
                        if (receipt.LabelVersionAfterAcceptance is not { } receiptVersion || receiptVersion <= previousVersion
                            || !await BaseClassificationOnlyGapAsync(line.LabelId, previousVersion, receiptVersion - 1, token))
                            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                        previousVersion = receiptVersion;
                    }
                }
            var inputs = dispatch is null ? null : lines.Select(line =>
            {
                var binding = BaseTransferBinding(line); var measured = actual.Single(x => x.LineId == line.LineId);
                if (measured.QuantityKind != 2 || measured.StoredActualKg is not null || measured.StoredDifferenceKg is not null
                    || measured.ActualBaseQuantity is not > 0m || measured.DifferenceBaseQuantity != measured.ActualBaseQuantity - line.PlannedBaseQuantity
                    || measured.UnitId != binding.UnitId || measured.UnitProfileId != binding.ProfileId || measured.UnitProfileVersion != binding.ProfileVersion || measured.QuantityScale != binding.Scale
                    || measured.LabelVersionAfterDispatch != checked(line.ExpectedLabelVersion + 1)) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                var stored = buckets.Where(x => x.LineId == line.LineId).OrderBy(x => x.Sequence).ToArray();
                if (stored.Length == 0 || !stored.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, stored.Length))) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                var balances = stored.Select(bucket =>
                {
                    if (bucket.QuantityKind != 2 || bucket.StoredQuantityKg is not null || bucket.PieceCount is not null || bucket.LabelId != line.LabelId
                        || bucket.ProductId != labels[line.LabelId].ProductId || bucket.UnitId != binding.UnitId || bucket.UnitProfileId != binding.ProfileId
                        || bucket.UnitProfileVersion != binding.ProfileVersion || bucket.QuantityScale != binding.Scale || bucket.BaseQuantity is not > 0m)
                        throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                    return StockBalance.InBaseUnit(Position(bucket.CompanyId, bucket.OwnerKind, bucket.OwnerId, bucket.CustodianKind, bucket.CustodianId,
                        bucket.LocationId, IdentityOnly(labels[line.LabelId]), bucket.Block), binding, bucket.BaseQuantity.Value);
                }).ToArray();
                if (balances.Sum(x => x.PhysicalQuantity.Value) != measured.ActualBaseQuantity) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                var history = accepted.Where(x => x.LineId == line.LineId).OrderBy(x => x.Sequence).ToArray();
                if (!history.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, history.Length))) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                foreach (var receipt in history)
                    if (receipt.QuantityKind != 2 || receipt.AcceptedBaseQuantity is not > 0m || receipt.DocumentLineId is null
                        || receipt.UnitId != binding.UnitId || receipt.UnitProfileId != binding.ProfileId || receipt.UnitProfileVersion != binding.ProfileVersion || receipt.QuantityScale != binding.Scale)
                        throw TransferError(503, InventoryTransferCodesV1.Unavailable);
                return new InventoryTransferDispatchLine(line.LineId, line.ExpectedLabelVersion, balances);
            }).ToArray();
            var cancellation = await dbContext.TransferDispatchCancellations.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == id, token);
            if (cancellation is not null && (dispatch is null || accepted.Length != 0 || cancellation.CancelledAtUtc < dispatch.DispatchedAtUtc))
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var aggregate = InventoryTransfer.Restore(header.Id, header.CompanyId, header.SourceLocationId,
                new((StockPartyKind)header.SourceCustodianKind, header.SourceCustodianId), header.DestinationLocationId,
                new((StockPartyKind)header.DestinationCustodianKind, header.DestinationCustodianId), header.PlannedAtUtc,
                lines.Select(x => InventoryTransferPlanLine.InBaseUnit(x.LineId, x.LabelId, x.ExpectedLabelVersion, BaseTransferBinding(x), x.PlannedBaseQuantity!.Value)),
                header.Version, (InventoryTransferStatus)header.Status, dispatch?.DispatchedAtUtc,
                dispatch is null ? null : new(dispatch.DocumentKind, dispatch.DocumentId, dispatch.DocumentLineId), inputs,
                accepted.Select(x => new InventoryTransferAcceptedLineState(x.LineId, x.AcceptedAtUtc, new(x.DocumentKind, x.DocumentId, x.DocumentLineId))
                    { PhysicalQuantity = StockPhysicalQuantityV1.InBaseUnit(BaseTransferBinding(lines.Single(line => line.LineId == x.LineId)), x.AcceptedBaseQuantity!.Value),
                        BaseBuckets = ReadBaseAcceptedSelections(x, BaseTransferBinding(lines.Single(line => line.LineId == x.LineId))) }), dispatchCancelledAtUtc: cancellation?.CancelledAtUtc);
            return new(header, lines, dispatch, actual, buckets, accepted, labels, aggregate);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InventoryRuleException or OverflowException)
        { throw TransferError(503, InventoryTransferCodesV1.Unavailable, error); }
    }
    // A quality-only command has an immutable, company-filtered native receipt for its new
    // label version. Never treat an unexplained version change as harmless metadata.
    private async Task<bool> BaseClassificationOnlyGapAsync(Guid labelId, long afterVersion, long throughVersion, CancellationToken token)
    {
        if (throughVersion < afterVersion) return false;
        if (throughVersion == afterVersion) return true;
        var proven = new HashSet<long>();
        await foreach (var json in dbContext.Commands.AsNoTracking()
            .Where(x => x.TargetId == labelId && x.CommandName == ClassifyLabelCommand)
            .Select(x => x.ResultJson).AsAsyncEnumerable().WithCancellation(token))
        {
            ClassificationCommandResult? result;
            try { result = JsonSerializer.Deserialize<ClassificationCommandResult>(json, Json); }
            catch (JsonException) { return false; }
            if (result?.Classification is not { } classification || classification.LabelId != labelId
                || !TryVersion(classification.LabelVersion, out var version)) return false;
            if (version > afterVersion && version <= throughVersion && !proven.Add(version)) return false;
        }
        return proven.Count == throughVersion - afterVersion;
    }
    private static InventoryTransferViewV2 BaseTransferView(BaseTransferFrame frame)
    {
        var header = frame.Header;
        return new(header.Id, header.CompanyId, BaseTransferText(header.Version), ((InventoryTransferStatus)header.Status).ToString(),
            header.SourceLocationId, ((StockPartyKind)header.SourceCustodianKind).ToString(), header.SourceCustodianId, header.DestinationLocationId,
            ((StockPartyKind)header.DestinationCustodianKind).ToString(), header.DestinationCustodianId, header.PlannedAtUtc, frame.Dispatch?.DispatchedAtUtc,
            frame.Lines.Select(line =>
            {
                var binding = BaseTransferBinding(line); var dispatched = frame.Actual.SingleOrDefault(x => x.LineId == line.LineId);
                var accepted = frame.Accepted.Where(x => x.LineId == line.LineId).Sum(x => x.AcceptedBaseQuantity ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable));
                return new InventoryTransferLineViewV2(line.LineId, line.LabelId, BaseTransferText(line.ExpectedLabelVersion), binding.UnitId, binding.ProfileId,
                    BaseTransferText(binding.ProfileVersion), binding.Scale, BaseTransferText(line.PlannedBaseQuantity!.Value),
                    dispatched is null ? null : BaseTransferText(dispatched.ActualBaseQuantity!.Value), BaseTransferText(accepted),
                    dispatched is null ? null : BaseTransferText(header.Status == (int)InventoryTransferStatus.DispatchCancelled ? 0m : dispatched.ActualBaseQuantity!.Value - accepted),
                    frame.Aggregate.Lines.Single(x => x.LineId == line.LineId).Status.ToString(), dispatched is null ? null : BaseBucketViews(frame, line),
                    frame.Accepted.Where(x => x.LineId == line.LineId).OrderBy(x => x.Sequence).Select(x => new InventoryTransferAcceptanceViewV2(
                        x.Sequence, x.AcceptedAtUtc, BaseTransferText(x.AcceptedBaseQuantity!.Value), x.DocumentId, x.DocumentLineId!.Value,
                        BaseTransferText(x.LabelVersionAfterAcceptance!.Value))).ToArray());
            }).ToArray());
    }
    private async Task RequireBaseReceiptDocumentProofAsync(BaseTransferFrame frame, InventoryTransferLineRow source,
        InventoryTransferDocumentReference document, AcceptInventoryTransferLineV2 request, decimal quantity,
        Func<CancellationToken, Task> fence, CancellationToken token)
    {
        if (document.Kind != InventoryTransferReceiptDocumentV1.Kind || document.LineId is not { } documentLineId || request.ExpectedIncomingDocumentVersion != "2")
            throw TransferError(409, InventoryTransferReceiptDocumentV1.NotEffective);
        var rows = await dbContext.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.DocumentId == document.Id).OrderBy(x => x.Version).Take(3).ToArrayAsync(token);
        await RequireFreshAuthorityAsync(fence, token);
        if (rows.Length == 0) throw TransferError(409, InventoryTransferReceiptDocumentV1.NotEffective);
        var proof = InventoryTransferReceiptDocuments.ProjectBase(rows);
        if (proof.Status != "Effective") throw TransferError(409, InventoryTransferReceiptDocumentV1.NotEffective);
        var line = proof.Lines.SingleOrDefault(x => x.DocumentLineId == documentLineId && x.TransferLineId == source.LineId);
        var binding = BaseTransferBinding(source);
        if (proof.CompanyId != frame.Header.CompanyId || proof.TransferId != frame.Header.Id || proof.Status != "Effective"
            || proof.Version != request.ExpectedIncomingDocumentVersion || proof.ReceivedAtUtc != request.AcceptedAtUtc || line is null
            || line.LabelId != source.LabelId || line.UnitId != binding.UnitId || line.UnitProfileId != binding.ProfileId || line.UnitProfileVersion != BaseTransferText(binding.ProfileVersion)
            || line.QuantityScale != binding.Scale || line.ReceivedQuantity != BaseTransferText(quantity)
            || line.DispatchedQuantity != BaseTransferText(frame.Actual.Single(x => x.LineId == source.LineId).ActualBaseQuantity!.Value)
            || JsonSerializer.Serialize(line.Buckets, Json) != JsonSerializer.Serialize(request.Buckets, Json))
            throw TransferError(409, InventoryTransferReceiptDocumentV1.BindingConflict);
        if (frame.Accepted.Any(x => x.DocumentId == document.Id && x.DocumentLineId == documentLineId)) throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
    }
}
