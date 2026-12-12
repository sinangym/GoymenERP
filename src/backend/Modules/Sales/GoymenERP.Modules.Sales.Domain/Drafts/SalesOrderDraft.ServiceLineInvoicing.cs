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

    /// <summary>
    /// The service line's quantity in the invoice basis revision (SAT-D103, the revision the invoice owner prices on): the
    /// customer-accepted archive when a newer revision was rejected by the customer; else the current line when the current revision
    /// is approved; else the last approved archive (a rejected or pending re-approval). Null when the line is not a service line of
    /// the order, the basis does not hold it, or no revision was ever approved.
    /// </summary>
    public decimal? ServiceLineBasisQuantity(Guid lineId)
    {
        if (AllLines.FirstOrDefault(candidate => candidate.Id == lineId) is not { IsServiceLine: true } line)
        {
            return null;
        }

        var archived = CustomerAcceptedFallback
            ?? (ApprovalState == InternalApprovalState.Approved ? null : archivedRevisions.LastOrDefault());
        if (archived is null)
        {
            return ApprovalState == InternalApprovalState.Approved && !line.IsRemoved ? line.Quantity.Value : null;
        }

        return archived.Lines.FirstOrDefault(item => item.LineId == lineId) is { } basisLine
            && decimal.TryParse(basisLine.QuantityText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity)
            && quantity > 0m ? quantity : null;
    }

    /// <summary>
    /// Sinan on Issue #1189 (P2-2, "Onaylı miktar faturalanınca tamam"): the quantity a service line is complete at on the invoicing
    /// axes — the basis quantity (<see cref="ServiceLineBasisQuantity"/>) minus what was cancelled or closed: on a cancelled order the
    /// invoiced part the cancellation kept, on a force-closed order the line's kept ("shipped" = invoiced) total, on a closed line
    /// its total at the closure; otherwise the basis quantity. Null when unknown (not a service line, no basis, or a stored
    /// closure figure that does not read). Never a cap: what a line may still take is <see cref="ServiceLineInvoiceCap"/>.
    /// </summary>
    public decimal? ServiceLineInvoiceTarget(Guid lineId)
    {
        if (AllLines.FirstOrDefault(candidate => candidate.Id == lineId) is not { IsServiceLine: true })
        {
            return null;
        }

        if (Cancellation is { } cancellation)
        {
            return cancellation.InvoicedServiceLines?.FirstOrDefault(item => item.LineId == lineId)?.Quantity ?? 0m;
        }

        if (ForceClosure is { } closure)
        {
            return closure.Lines.FirstOrDefault(item => item.LineId == lineId) is { } closed ? Text(closed.Shipped) : null;
        }

        var basis = ServiceLineBasisQuantity(lineId);
        if (basis is null)
        {
            return null;
        }

        return lineClosures.FirstOrDefault(item => item.LineId == lineId) is { } lineClosure ? Text(lineClosure.ShippedAtClosure) : basis;

        static decimal? Text(string value) =>
            decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity) && quantity >= 0m
                ? quantity : null;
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
