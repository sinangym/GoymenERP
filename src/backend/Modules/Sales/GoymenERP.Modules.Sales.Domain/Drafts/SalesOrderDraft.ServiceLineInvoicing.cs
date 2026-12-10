using System.Globalization;

namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410): a service (HZM) line needs no dispatch note; after the
/// order's approval it is invoiced directly, partly if wanted. What it may still take is its CAP minus what active invoices hold:
/// <list type="bullet">
/// <item>an open order: the line's ordered quantity (the current revision's);</item>
/// <item>a cancelled order: what active invoices held at the cancellation (only the uninvoiced rest was cancelled, item 4);</item>
/// <item>a force-closed order: the line's shipped total at the closure — for a service line the invoiced quantity at the closure
/// (the closed remainder is ordered − invoiced, item 4);</item>
/// <item>a line closure (not applicable to a service line today, kept for a stored one): its shipped total at the closure.</item>
/// </list>
/// A rejected or cancelled invoice releases its quantity (item 5); the cap does not move with it.
/// </summary>
public sealed partial class SalesOrderDraft
{
    /// <summary>
    /// The most a service line of this order may ever hold on active invoices; null when the line is not a current service line of
    /// the order (unknown, removed or a stock line).
    /// </summary>
    public decimal? ServiceLineInvoiceCap(Guid lineId)
    {
        var line = lines.FirstOrDefault(candidate => candidate.Id == lineId);
        if (line is null || !line.IsServiceLine)
        {
            return null;
        }

        if (Cancellation is { } cancellation)
        {
            return cancellation.InvoicedServiceLines?.FirstOrDefault(item => item.LineId == lineId)?.Quantity ?? 0m;
        }

        if (ForceClosure is { } closure)
        {
            return closure.Lines.FirstOrDefault(item => item.LineId == lineId) is { } snapshot
                ? decimal.Parse(snapshot.Shipped, NumberStyles.Number, CultureInfo.InvariantCulture)
                : 0m;
        }

        if (lineClosures.FirstOrDefault(item => item.LineId == lineId) is { } lineClosure)
        {
            return decimal.Parse(lineClosure.ShippedAtClosure, NumberStyles.Number, CultureInfo.InvariantCulture);
        }

        return line.Quantity.Value;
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
