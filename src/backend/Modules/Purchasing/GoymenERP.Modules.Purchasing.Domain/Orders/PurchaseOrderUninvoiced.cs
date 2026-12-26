using GoymenERP.BuildingBlocks.Monetary;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>
/// One stored line of an approved order as the advance question reads it. A technical slice names the general line whose price it
/// uses in <see cref="GeneralLineId"/>; <see cref="Committed"/> is the line's own quantity (ordered plus the allowed excess, less its slices).
/// <see cref="Invoiced"/> counts finalised invoices only (<see cref="Invoices.PurchaseInvoiceRealizationRule"/>).
/// <see cref="ReturnedUninvoiced"/> is the part of <see cref="DefinitiveReturned"/> that is known never to have been on one of them.
/// </summary>
public sealed record PurchaseOrderUninvoicedLine(Guid LineId, Guid GeneralLineId, bool IsService, decimal Committed, decimal Accepted,
    decimal Cancelled, decimal Closed, decimal DefinitiveReturned, decimal Invoiced, CommercialLinePriceInput? Price,
    decimal ReturnedUninvoiced = 0m);

/// <summary>
/// FNS-D253: what an approved order still has to be invoiced, for the advance linked to it. The amount is the uninvoiced QUANTITY at the
/// order's own price, so an invoice below the order price never makes room for more advance, and it is what would be PAID for it:
/// net + VAT − withholding by the calculator the order's totals use.
/// <para>
/// The uninvoiced quantity is committed − cancelled − closed − definitively returned − finally invoiced, never below zero. Goods that were
/// invoiced and then returned for good would be subtracted twice, so they are added back; a return whose
/// goods are not known to have had no invoice counts as such goods. The amount can therefore be too high, never too low. Nothing later
/// corrects such a return by itself, so the advance stays held and the answer names the return (OPEN-FNS-D253-1).
/// </para>
/// </summary>
public static class PurchaseOrderUninvoiced
{
    /// <summary>The line's quantity no finalised invoice covers yet.</summary>
    public static decimal Quantity(PurchaseOrderUninvoicedLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var returnedInvoiced = Math.Min(line.Invoiced, Math.Max(0m, line.DefinitiveReturned - line.ReturnedUninvoiced));
        return Math.Max(0m, line.Committed - line.Cancelled - line.Closed - line.DefinitiveReturned - line.Invoiced + returnedInvoiced);
    }

    /// <summary>No finalised invoice is missing and no goods are still to be received.</summary>
    public static bool Complete(IReadOnlyCollection<PurchaseOrderUninvoicedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.All(line => Quantity(line) == 0m && (line.IsService
            || line.Committed - line.Accepted - line.Cancelled - line.Closed - line.DefinitiveReturned <= 0m));
    }

    /// <summary>The general lines that still have something to be invoiced, each with its own and its slices' quantity.</summary>
    public static IReadOnlyList<(Guid GeneralLineId, decimal Quantity)> Remaining(IEnumerable<PurchaseOrderUninvoicedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return [.. lines.GroupBy(line => line.GeneralLineId).Select(group => (group.Key, group.Sum(Quantity))).Where(item => item.Item2 > 0m)];
    }

    /// <summary>
    /// The payable amount in the order's currency; null, never zero, when a line that still has to be invoiced has no price or its VAT
    /// or withholding is not known.
    /// </summary>
    public static decimal? Payable(IReadOnlyCollection<PurchaseOrderUninvoicedLine> lines, IReadOnlyDictionary<Guid, CommercialLineTaxInput> taxes,
        int moneyScale)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(taxes);
        var inputs = new List<CommercialTotalsLineInput>();
        foreach (var (lineId, quantity) in Remaining(lines))
        {
            if (lines.SingleOrDefault(line => line.LineId == lineId)?.Price is not { } price || !taxes.TryGetValue(lineId, out var tax)) return null;
            inputs.Add(new(lineId, quantity, price, tax));
        }

        return inputs.Count == 0 ? 0m : CommercialTaxTotalsCalculator.Calculate(inputs, moneyScale).Document.PayableAmount;
    }
}
