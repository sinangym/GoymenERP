using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryTransferReceiptDocuments : IInventoryTransferReceiptDocumentsV2
{
    private const string BaseDocumentVersion = "inventory.transfer-receipt-document.v2";
    private const string BaseCreateDocumentCommand = "inventory.transfer.receipt-document.create.v2";
    private const string BaseFinalizeDocumentCommand = "inventory.transfer.receipt-document.finalize.v2";
    public async Task<InventoryTransferReceiptDocumentResultV2> CreateBaseAsync(CreateInventoryTransferReceiptDocumentV2 request,
        InventoryCommandMetadata metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await WriteDocumentAsync<InventoryTransferReceiptDocumentViewV2>(BaseCreateDocumentCommand, request.DocumentId, request, metadata, async scope =>
        {
            if (request.DocumentId == Guid.Empty || request.TransferId == Guid.Empty || !Version(request.ExpectedTransferVersion, out var expected)
                || request.ReceivedAtUtc == default || request.ReceivedAtUtc.Offset != TimeSpan.Zero || request.Lines is not { Count: > 0 and <= InventoryTransferApiV1.MaximumLines }
                || request.Lines.Any(x => x is null || x.DocumentLineId == Guid.Empty || x.TransferLineId == Guid.Empty)
                || request.Lines.Select(x => x.DocumentLineId).Distinct().Count() != request.Lines.Count || request.Lines.Select(x => x.TransferLineId).Distinct().Count() != request.Lines.Count)
                throw Error(400, InventoryTransferReceiptDocumentV1.Invalid);
            if (await database.TransferReceiptDocumentVersions.AnyAsync(x => x.DocumentId == request.DocumentId, token)) throw Error(409, InventoryTransferReceiptDocumentV1.VersionConflict);
            var transfer = await RequireBaseTransfer(scope, request.TransferId, expected, token);
            if (transfer.DispatchedAtUtc is null || request.ReceivedAtUtc < transfer.DispatchedAtUtc)
                throw Error(400, InventoryTransferReceiptDocumentV1.Invalid);
            var lines = request.Lines.Select(input =>
            {
                var line = transfer.Lines.SingleOrDefault(x => x.LineId == input.TransferLineId) ?? throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
                RequireBaseDocumentQuantity(line, input.ReceivedQuantity, scope.CompanyId);
                RequireBaseDocumentBuckets(line, input.ReceivedQuantity, input.Buckets);
                return new InventoryTransferReceiptDocumentLineV2(input.DocumentLineId, input.TransferLineId, line.LabelId, line.UnitId, line.UnitProfileId,
                    line.UnitProfileVersion, line.QuantityScale, line.DispatchedQuantity!, input.ReceivedQuantity, input.Buckets);
            }).ToArray();
            var row = new InventoryTransferReceiptDocumentVersionRow { CompanyId = scope.CompanyId, DocumentId = request.DocumentId, TransferId = request.TransferId,
                Version = 1, Status = 1, SourceTransferVersion = expected, ReceivedAtUtc = request.ReceivedAtUtc,
                LinesJson = JsonSerializer.Serialize(lines, Json), RecordedBy = scope.ActorId, RecordedAtUtc = clock.GetUtcNow() };
            database.TransferReceiptDocumentVersions.Add(row); return new(ProjectBase([row]), null);
        }, ValidBaseReplay, true, token);
        return new(result.Document, result.IsReplay, result.OriginalCorrelationId);
    }
    public async Task<InventoryTransferReceiptDocumentResultV2> FinalizeBaseAsync(Guid id, FinalizeInventoryTransferReceiptDocumentV1 request,
        InventoryCommandMetadata metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await WriteDocumentAsync<InventoryTransferReceiptDocumentViewV2>(BaseFinalizeDocumentCommand, id, request, metadata, async scope =>
        {
            if (id == Guid.Empty || request.ExpectedDocumentVersion != "1" || !Version(request.ExpectedTransferVersion, out var version)
                || InventoryTransferReceiptApiV1.NormalizeText(request.Reason) is not { } reason) throw Error(400, InventoryTransferReceiptDocumentV1.Invalid);
            var rows = await database.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Version).Take(3).ToArrayAsync(token);
            if (rows.Length == 0) throw Error(404, InventoryTransferReceiptDocumentV1.NotFound);
            var prior = ProjectBase(rows);
            if (prior.Status != "Draft") throw Error(409, InventoryTransferReceiptDocumentV1.VersionConflict);
            var transfer = await RequireBaseTransfer(scope, prior.TransferId, version, token);
            if (transfer.DispatchedAtUtc is null || prior.ReceivedAtUtc < transfer.DispatchedAtUtc)
                throw Error(400, InventoryTransferReceiptDocumentV1.Invalid);
            foreach (var line in prior.Lines)
            {
                var current = transfer.Lines.SingleOrDefault(x => x.LineId == line.TransferLineId) ?? throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
                if (current.LabelId != line.LabelId || current.UnitId != line.UnitId || current.UnitProfileId != line.UnitProfileId
                    || current.UnitProfileVersion != line.UnitProfileVersion || current.QuantityScale != line.QuantityScale || current.DispatchedQuantity != line.DispatchedQuantity)
                    throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
                RequireBaseDocumentQuantity(current, line.ReceivedQuantity, scope.CompanyId);
                RequireBaseDocumentBuckets(current, line.ReceivedQuantity, line.Buckets);
            }
            var draft = rows[0]; var row = new InventoryTransferReceiptDocumentVersionRow { CompanyId = scope.CompanyId, DocumentId = id,
                Version = 2, PreviousVersion = 1, Status = 2, TransferId = prior.TransferId, SourceTransferVersion = draft.SourceTransferVersion,
                ReceivedAtUtc = draft.ReceivedAtUtc, LinesJson = draft.LinesJson, RecordedBy = scope.ActorId, RecordedAtUtc = clock.GetUtcNow(), FinalizationReason = reason };
            database.TransferReceiptDocumentVersions.Add(row); return new(ProjectBase([draft, row]), prior);
        }, ValidBaseReplay, false, token);
        return new(result.Document, result.IsReplay, result.OriginalCorrelationId);
    }
    private async Task<InventoryTransferViewV2> RequireBaseTransfer(Scope scope, Guid id, long expected, CancellationToken token)
    {
        if (transfers is not IInventoryTransferReaderV2 reader) throw Error(503, InventoryTransferCodesV1.Unavailable);
        var value = await reader.ReadBaseAsync(id, token); await Fence(scope, token);
        if (value is null) throw Error(404, InventoryTransferCodesV1.TransferNotFound);
        if (value.CompanyId != scope.CompanyId || value.TransferId != id) throw Error(503, InventoryTransferCodesV1.Unavailable);
        if (value.Version != expected.ToString(CultureInfo.InvariantCulture)) throw Error(409, InventoryTransferCodesV1.TransferVersionConflict);
        if (value.Status is not ("InTransit" or "PartiallyAccepted")) throw Error(409, InventoryTransferCodesV1.TransferStateConflict);
        return value;
    }
    private static void RequireBaseDocumentQuantity(InventoryTransferLineViewV2 line, string received, Guid company)
    {
        if (line.Status is not ("InTransit" or "PartiallyAccepted") || line.DispatchedQuantity is null || line.RemainingTransitQuantity is null
            || !Version(line.UnitProfileVersion, out var profile) || !BaseDocumentQuantity(received, line.QuantityScale, out var quantity)
            || !BaseDocumentQuantity(line.RemainingTransitQuantity, line.QuantityScale, out var remaining) || quantity > remaining)
            throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
        _ = StockPhysicalQuantityV1.InBaseUnit(new StockBaseUnitBindingV1(company, line.UnitId, line.UnitProfileId, profile, line.QuantityScale), quantity);
    }
    internal static InventoryTransferReceiptDocumentViewV2 ProjectBase(IReadOnlyList<InventoryTransferReceiptDocumentVersionRow> rows)
    {
        if (rows.Count is < 1 or > 2 || rows[0].Version != 1 || rows[0].Status != 1 || rows[0].PreviousVersion is not null
            || rows.Count == 2 && (rows[1].Version != 2 || rows[1].Status != 2 || rows[1].PreviousVersion != 1)) throw Error(503, InventoryTransferCodesV1.Unavailable);
        var first = rows[0]; var last = rows[^1];
        if (rows.Any(x => x.CompanyId != first.CompanyId || x.DocumentId != first.DocumentId || x.TransferId != first.TransferId || x.SourceTransferVersion != first.SourceTransferVersion
            || x.LinesJson != first.LinesJson || x.ReceivedAtUtc != first.ReceivedAtUtc || !Text(x.RecordedBy, 128) || x.RecordedAtUtc == default || x.RecordedAtUtc.Offset != TimeSpan.Zero)
            || first.FinalizationReason is not null || last.Version == 2 && InventoryTransferReceiptApiV1.NormalizeText(last.FinalizationReason) is null)
            throw Error(503, InventoryTransferCodesV1.Unavailable);
        InventoryTransferReceiptDocumentLineV2[]? lines;
        try { lines = JsonSerializer.Deserialize<InventoryTransferReceiptDocumentLineV2[]>(last.LinesJson, Json); }
        catch (JsonException) { throw Error(503, InventoryTransferCodesV1.Unavailable); }
        var view = new InventoryTransferReceiptDocumentViewV2(first.CompanyId, first.DocumentId, first.TransferId, last.Version.ToString(CultureInfo.InvariantCulture),
            last.Status == 1 ? "Draft" : "Effective", first.SourceTransferVersion.ToString(CultureInfo.InvariantCulture), first.ReceivedAtUtc, lines ?? [],
            first.RecordedBy, first.RecordedAtUtc, last.Version == 2 ? last.RecordedBy : null, last.Version == 2 ? last.RecordedAtUtc : null, last.FinalizationReason, BaseDocumentVersion);
        return ValidBaseReplay(view, new(first.CompanyId, first.RecordedBy), first.DocumentId) ? view : throw Error(503, InventoryTransferCodesV1.Unavailable);
    }
    private static bool ValidBaseReplay(InventoryTransferReceiptDocumentViewV2 view, Scope scope, Guid id) => view.CompanyId == scope.CompanyId && view.CompanyId != Guid.Empty
        && view.DocumentId == id && id != Guid.Empty && view.TransferId != Guid.Empty && Version(view.SourceTransferVersion, out _)
        && view.ReceivedAtUtc != default && view.ReceivedAtUtc.Offset == TimeSpan.Zero && view.SourceVersion == BaseDocumentVersion && Text(view.CreatedBy, 128)
        && view.CreatedAtUtc != default && view.CreatedAtUtc.Offset == TimeSpan.Zero && view.Lines is { Count: > 0 and <= InventoryTransferApiV1.MaximumLines }
        && view.Lines.All(x => x is not null && x.DocumentLineId != Guid.Empty && x.TransferLineId != Guid.Empty && x.LabelId != Guid.Empty && x.UnitId != Guid.Empty && x.UnitProfileId != Guid.Empty
            && Version(x.UnitProfileVersion, out _) && x.QuantityScale is >= 0 and <= 28 && BaseDocumentQuantity(x.DispatchedQuantity, x.QuantityScale, out var dispatched)
            && BaseDocumentQuantity(x.ReceivedQuantity, x.QuantityScale, out var received) && received <= dispatched
            && ValidBaseDocumentBuckets(x.Buckets, x.ReceivedQuantity, x.QuantityScale))
        && view.Lines.Select(x => x.DocumentLineId).Distinct().Count() == view.Lines.Count && view.Lines.Select(x => x.TransferLineId).Distinct().Count() == view.Lines.Count
        && (view.Version == "1" && view.Status == "Draft" && view.FinalizedBy is null && view.FinalizedAtUtc is null && view.FinalizationReason is null
            || view.Version == "2" && view.Status == "Effective" && Text(view.FinalizedBy, 128) && view.FinalizedAtUtc is { Offset: var offset } at && offset == TimeSpan.Zero
                && at >= view.CreatedAtUtc && InventoryTransferReceiptApiV1.NormalizeText(view.FinalizationReason) == view.FinalizationReason && view.FinalizationReason is not null);
    private static bool ValidBaseDocumentBuckets(IReadOnlyList<InventoryTransferBaseBucketInputV2>? selected, string received, int scale)
    {
        if (selected is null) return true;
        if (selected.Count is < 1 or > 2 || selected.Any(x => x is null || x.Sequence is < 1 or > 2 || !BaseDocumentQuantity(x.ReceivedQuantity, scale, out _))
            || !selected.Select(x => x.Sequence).SequenceEqual(selected.Select(x => x.Sequence).Distinct().Order())
            || !BaseDocumentQuantity(received, scale, out var total)) return false;
        return selected.Sum(x => decimal.Parse(x.ReceivedQuantity, CultureInfo.InvariantCulture)) == total;
    }
    private static void RequireBaseDocumentBuckets(InventoryTransferLineViewV2 line, string received, IReadOnlyList<InventoryTransferBaseBucketInputV2>? selected)
    {
        if (!ValidBaseDocumentBuckets(selected, received, line.QuantityScale) || line.Buckets is not { Count: > 0 and <= 2 } actual)
            throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
        if (selected is null)
        {
            if (actual.Count > 1 && (line.AcceptedQuantity != "0" || received != line.DispatchedQuantity))
                throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
            return;
        }
        foreach (var input in selected)
        {
            var bucket = actual.SingleOrDefault(x => x.Sequence == input.Sequence);
            if (bucket is null || !decimal.TryParse(bucket.RemainingTransitQuantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var remaining)
                || remaining < 0 || decimal.Parse(input.ReceivedQuantity, CultureInfo.InvariantCulture) > remaining)
                throw Error(409, InventoryTransferReceiptDocumentV1.BindingConflict);
        }
    }
    private static bool BaseDocumentQuantity(string? text, int scale, out decimal value) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
        && value > 0 && value < StockPhysicalQuantityV1.MaximumStorageMagnitudeExclusive && text == value.ToString("0.############################", CultureInfo.InvariantCulture)
        && decimal.Round(value, StockPhysicalQuantityV1.MaximumStorageScale) == value && decimal.Round(value, scale) == value;
}
