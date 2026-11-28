using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryTransferReceiptDocuments
{
    public async Task<InventoryTransferReceiptDocumentViewV2?> ReadBaseAsync(Guid documentId, CancellationToken token = default)
    {
        var scope = Capture();
        try
        {
            await Fence(scope, token);
            if (documentId == Guid.Empty) throw Error(400, InventoryTransferReceiptDocumentV1.Invalid);
            var rows = await database.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.DocumentId == documentId)
                .OrderBy(x => x.Version).Take(3).ToArrayAsync(token);
            await Fence(scope, token); if (rows.Length == 0) return null;
            var view = ProjectBase(rows);
            var source = await ReadBaseDocumentTransfer(scope, view.TransferId, token);
            RequireBaseDocumentSource(view, source);
            await RequireBaseDocumentReadFrame(scope, source, [view], token);
            return view;
        }
        catch (OperationCanceledException) { throw; }
        catch (InventoryTransferException) { await Fence(scope, token); throw; }
        catch { await Fence(scope, token); throw Error(503, InventoryTransferCodesV1.Unavailable); }
    }
    public async Task<InventoryTransferReceiptDocumentsV2> ListBaseAsync(Guid transferId, string? cursor = null, CancellationToken token = default)
    {
        var scope = Capture();
        try
        {
            await Fence(scope, token);
            if (transferId == Guid.Empty) throw Error(400, InventoryTransferReceiptDocumentV1.Invalid);
            var source = await ReadBaseDocumentTransfer(scope, transferId, token);
            Guid? after = null;
            if (cursor is not null)
            {
                if (cursors is not { IsAvailable: true }) throw Error(503, InventoryTransferCodesV1.Unavailable);
                after = cursors.Unprotect(scope.CompanyId, scope.ActorId, transferId, cursor);
            }
            var query = database.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.TransferId == transferId && x.Version == 1);
            if (after.HasValue) query = query.Where(x => x.DocumentId.CompareTo(after.Value) > 0);
            var ids = await query.Select(x => x.DocumentId).OrderBy(x => x).Take(51).ToArrayAsync(token);
            var selected = ids.Take(50).ToArray();
            var rows = await database.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.TransferId == transferId && selected.Contains(x.DocumentId))
                .OrderBy(x => x.DocumentId).ThenBy(x => x.Version).ToArrayAsync(token);
            var result = rows.GroupBy(x => x.DocumentId).Select(x => ProjectBase(x.ToArray())).ToArray();
            if (result.Length != selected.Length) throw Error(503, InventoryTransferCodesV1.Unavailable);
            foreach (var view in result) RequireBaseDocumentSource(view, source);
            await RequireBaseDocumentReadFrame(scope, source, result, token);
            var more = ids.Length > 50; string? next = null;
            if (more)
            {
                if (cursors is not { IsAvailable: true }) throw Error(503, InventoryTransferCodesV1.Unavailable);
                next = cursors.Protect(scope.CompanyId, scope.ActorId, transferId, selected[^1]);
            }
            await Fence(scope, token);
            return new(scope.CompanyId, transferId, result, more, next);
        }
        catch (OperationCanceledException) { throw; }
        catch (InventoryTransferException) { await Fence(scope, token); throw; }
        catch { await Fence(scope, token); throw Error(503, InventoryTransferCodesV1.Unavailable); }
    }
    private async Task<InventoryTransferViewV2> ReadBaseDocumentTransfer(Scope scope, Guid id, CancellationToken token)
    {
        if (transfers is not IInventoryTransferReaderV2 reader) throw Error(503, InventoryTransferCodesV1.Unavailable);
        var value = await reader.ReadBaseAsync(id, token); await Fence(scope, token);
        if (value is null) throw Error(404, InventoryTransferCodesV1.TransferNotFound);
        if (value.CompanyId != scope.CompanyId || value.TransferId != id) throw Error(503, InventoryTransferCodesV1.Unavailable);
        return value;
    }
    private static void RequireBaseDocumentSource(InventoryTransferReceiptDocumentViewV2 document, InventoryTransferViewV2 source)
    {
        if (document.CompanyId != source.CompanyId || document.TransferId != source.TransferId
            || !Version(document.SourceTransferVersion, out var originalVersion) || !Version(source.Version, out var currentVersion)
            || originalVersion > currentVersion || source.DispatchedAtUtc is null || document.ReceivedAtUtc < source.DispatchedAtUtc)
            throw Error(503, InventoryTransferCodesV1.Unavailable);
        foreach (var line in document.Lines)
        {
            var actual = source.Lines.SingleOrDefault(x => x.LineId == line.TransferLineId);
            if (actual is null || actual.LabelId != line.LabelId || actual.UnitId != line.UnitId || actual.UnitProfileId != line.UnitProfileId
                || actual.UnitProfileVersion != line.UnitProfileVersion || actual.QuantityScale != line.QuantityScale || actual.DispatchedQuantity != line.DispatchedQuantity)
                throw Error(503, InventoryTransferCodesV1.Unavailable);
            // History is displayed as history: already accepted quantities are not checked against today's remaining amount.
            if (line.Buckets is not null && (actual.Buckets is null || line.Buckets.Any(x => !actual.Buckets.Any(bucket => bucket.Sequence == x.Sequence))))
                throw Error(503, InventoryTransferCodesV1.Unavailable);
        }
    }
    private async Task RequireBaseDocumentReadFrame(Scope scope, InventoryTransferViewV2 source,
        IReadOnlyList<InventoryTransferReceiptDocumentViewV2> documents, CancellationToken token)
    {
        var ids = documents.Select(x => x.DocumentId).ToArray();
        var versions = await database.TransferReceiptDocumentVersions.AsNoTracking().Where(x => ids.Contains(x.DocumentId))
            .GroupBy(x => x.DocumentId).Select(x => new { Id = x.Key, Version = x.Max(row => row.Version) }).ToArrayAsync(token);
        if (versions.Length != documents.Count || documents.Any(x => !versions.Any(row => row.Id == x.DocumentId
                && row.Version.ToString(CultureInfo.InvariantCulture) == x.Version)))
            throw Error(409, InventoryTransferReceiptDocumentV1.VersionConflict);
        var current = await ReadBaseDocumentTransfer(scope, source.TransferId, token);
        if (current.Version != source.Version) throw Error(409, InventoryTransferCodesV1.TransferVersionConflict);
        await Fence(scope, token);
    }
}
