using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D9: the approved revisions on the order's own row, so that every rebuild of the order finds them without another read.</summary>
internal static class PurchaseOrderRevisionHistory
{
    internal static PurchaseOrderAppliedRevision[] Read(PurchaseOrderRow row)
    {
        if (row.RevisionHistoryJson is null) return [];
        PurchaseOrderAppliedRevision[]? history;
        try { history = JsonSerializer.Deserialize<PurchaseOrderAppliedRevision[]>(row.RevisionHistoryJson); }
        catch (JsonException exception) { throw new InvalidOperationException("Sipariş revizyon geçmişi bozuk.", exception); }
        if (history is null || history.Length == 0 || history.Any(item => item?.Plan is not { Prices: not null, IsEmpty: false } || item.OrderVersionAfter > row.Version)
            || history.Zip(history.Skip(1)).Any(pair => pair.First.OrderVersionAfter >= pair.Second.OrderVersionAfter))
            throw new InvalidOperationException("Sipariş revizyon geçmişi eksik veya sırasız.");
        return history;
    }

    internal static string Write(PurchaseOrder order) => JsonSerializer.Serialize(order.OrderRevisions);

    internal static string Text(PurchaseOrderAppliedRevision revision) => JsonSerializer.Serialize(revision);

    /// <summary>The certificate request the line was recorded with: what its earliest revision replaced.</summary>
    internal static (string Request, bool FromRequest) OriginalCertificate(IEnumerable<PurchaseOrderAppliedRevision> revisions, PurchaseOrderLineRow line) =>
        revisions.SelectMany(item => item.Plan.Certificates ?? []).FirstOrDefault(item => item.LineId == line.LineId) is { } first
            ? (first.Previous, first.PreviousFromRequest) : (line.CertificateRequest, line.CertificateFromRequest);

    /// <summary>The price the line was recorded with: what the earliest change of it, by either kind of revision, replaced.</summary>
    internal static PurchaseOrderLinePrice? OriginalPrice(IEnumerable<PurchaseOrderAppliedRevision> revisions, PurchaseSupplierRevisionHistory? supplier,
        Guid lineId, PurchaseOrderLinePrice? stored)
    {
        var first = revisions.FirstOrDefault(item => item.Plan.Prices.Any(price => price.LineId == lineId));
        var reopened = supplier is { Revisions.Length: > 0 } ? supplier.Revisions[0].OrderVersionAfter : (long?)null;
        if (first is not null && (reopened is null || first.OrderVersionAfter < reopened)) return first.Plan.Prices.Single(price => price.LineId == lineId).PreviousPrice;
        return reopened is null ? stored : supplier!.OriginalPrice(lineId);
    }
}
