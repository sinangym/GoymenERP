using System.Globalization;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// hubvogal H-12 (purchase order list "toplam kg" and receipt badge): the order's quantities summed per unit and its receipt
/// state, both read from the stored lines. Units are never converted (S-3, 14 December 2026): a piece or measure line is summed
/// only with lines of the same Settings unit, never turned into kilograms. A technical line keeps its general line's unit, so the
/// committed, accepted and remaining shares of every line add up per unit; the ordered total is the general lines' own quantity.
/// </summary>
public static class PurchaseOrderReceiptViews
{
    public static IReadOnlyList<PurchaseOrderQuantityTotalView> QuantityTotals(PurchaseOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var totals = new List<(Guid UnitId, string UnitKind, decimal Ordered, decimal Accepted, decimal Remaining)>();
        foreach (var line in order.Lines)
        {
            var kind = line.Quantity.Unit.ToString();
            var index = totals.FindIndex(total => total.UnitId == line.UnitId && string.Equals(total.UnitKind, kind, StringComparison.Ordinal));
            if (index < 0)
            {
                totals.Add((line.UnitId, kind, 0m, 0m, 0m));
                index = totals.Count - 1;
            }

            var current = totals[index];
            totals[index] = current with
            {
                Ordered = current.Ordered + (line.Kind == PurchaseOrderLineKind.General ? line.Quantity.Value : 0m),
                Accepted = current.Accepted + line.AcceptedQuantity.Value,
                Remaining = current.Remaining + line.RemainingQuantity.Value,
            };
        }

        return [.. totals.Select(total => new PurchaseOrderQuantityTotalView(total.UnitId, total.UnitKind, Text(total.Ordered),
            Text(total.Accepted), Text(total.Remaining)))];
    }

    /// <summary>
    /// The receipt badge: <c>None</c> while nothing is accepted; <c>Partial</c> while something is accepted and a line still expects
    /// supply; <c>Complete</c> when every line is fully accepted; <c>ClosedShort</c> when nothing is expected any more but part of a
    /// line was cancelled, closed short or definitively returned instead of kept. Uygulama ayrıntısı (geri alınabilir): the labels only describe the
    /// stored shares; no stock, money or approval rule reads them.
    /// </summary>
    public static string ReceiptState(PurchaseOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (!order.Lines.Any(line => !line.AcceptedQuantity.IsZero)) return PurchaseOrderReceiptStatesV1.None;
        if (order.Lines.Any(line => !line.RemainingQuantity.IsZero)) return PurchaseOrderReceiptStatesV1.Partial;
        return order.Lines.Any(line => !line.CancelledQuantity.IsZero || !line.ClosedQuantity.IsZero
            || !line.DefinitiveReturnQuantity.IsZero)
            ? PurchaseOrderReceiptStatesV1.ClosedShort
            : PurchaseOrderReceiptStatesV1.Complete;
    }

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
