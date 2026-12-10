using System.Globalization;

namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410): a service (HZM) line needs no dispatch note; after the
/// order's approval it is invoiced directly, partly if wanted. What it may still take is its CAP minus what active invoices hold;
/// the cap is the line's quantity in the revision the invoice's price basis uses (the current approved revision, or — a newer
/// revision rejected internally or by the customer — the last approved / customer-accepted archive; the caller passes it, the same
/// revision whose prices the invoice takes, never an unapproved quantity).
/// A cancelled or closed order (cancel, force-close, user closure, or a closed line) keeps what active invoices held at that moment
/// (item 4; recorded on the cancellation / closure) and takes NOTHING new: a quantity a later rejected, cancelled or officially
/// cancelled invoice releases (item 5) is not invoiceable again — SINAN-CEVAP on #1189 "Siparişin geri açılması gerekir": only a
/// reopened order could take it, and Sales has no reopen path today, so it is refused.
/// </summary>
public sealed partial class SalesOrderDraft
{
    /// <summary>
    /// The most a service line of this order may ever hold on active invoices; null when the line is not invoiceable: not a current
    /// service line of the order (unknown, removed or a stock line), or the order is cancelled or closed, or the line is closed.
    /// <paramref name="basisQuantity"/> is the line's quantity in the invoice basis revision.
    /// </summary>
    public decimal? ServiceLineInvoiceCap(Guid lineId, decimal basisQuantity)
    {
        var line = lines.FirstOrDefault(candidate => candidate.Id == lineId);
        if (line is null || !line.IsServiceLine || State != SalesDraftState.Draft || Cancellation is not null || ForceClosure is not null
            || UserClosure is not null || lineClosures.Any(item => item.LineId == lineId))
        {
            return null;
        }

        return basisQuantity;
    }

    /// <summary>The current service lines of the order (the ones a dispatch note never carries).</summary>
    public IReadOnlyList<SalesOrderDraftLine> ServiceLines => [.. lines.Where(line => line.IsServiceLine)];

    /// <summary>
    /// The quantities given to <see cref="Cancel"/>: each names a current service line once with a quantity of at least zero (a revision may have lowered the order below it); zero
    /// quantities are dropped. Null or empty is "none invoiced".
    /// </summary>
    private IReadOnlyList<ServiceLineInvoicedQuantity>? RequireInvoicedServiceLines(IReadOnlyList<ServiceLineInvoicedQuantity>? items)
    {
        if (items is null || items.Count == 0)
        {
            return null;
        }

        if (!FitsInvoicedServiceLines(items))
        {
            throw new ArgumentException("İptalde faturalı hizmet miktarı yalnız siparişin hizmet satırını bir kez ve negatif olmayan miktarla adlandırır.",
                nameof(items));
        }

        var kept = items.Where(item => item.Quantity > 0m).OrderBy(item => item.LineId).ToList();
        return kept.Count == 0 ? null : kept;
    }

    private bool FitsInvoicedServiceLines(IReadOnlyList<ServiceLineInvoicedQuantity>? items)
    {
        if (items is null)
        {
            return true;
        }

        var seen = new HashSet<Guid>();
        foreach (var item in items)
        {
            if (item is null || !seen.Add(item.LineId)
                || lines.FirstOrDefault(line => line.Id == item.LineId) is not { IsServiceLine: true }
                || item.Quantity < 0m)
            {
                return false;
            }
        }

        return true;
    }
}
