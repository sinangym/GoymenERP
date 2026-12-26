namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <param name="Position">Today's stock at the cost it had before the invoice.</param>
/// <param name="StockValueEffect">Signed: what the stock lost.</param>
/// <param name="PreviousUnitCost">The cost per kg before the invoice; the goods sold since get it as well.</param>
/// <param name="CostOfSalesAdjustments">Signed, in the order of the sales: what each sold part cost too much.</param>
public sealed record CancelledInvoiceCost(ExactAverageCostPool Position, ExactCostRatio StockValueEffect, decimal PreviousUnitCost,
    IReadOnlyList<ExactCostRatio> CostOfSalesAdjustments);

/// <summary>
/// SAT-D544: an invoice that was wrong leaves the cost of goods that came from its own receipts only. What is still in stock goes back
/// to the cost before the invoice; what was sold at the wrong cost is corrected separately and never put on the remaining goods.
/// </summary>
public static class CancelledInvoiceCostCalculator
{
    /// <param name="recordedInvoiceEffect">The value the invoice really added to the stock.</param>
    /// <param name="soldKilograms">The sales after the invoice; nothing else may have moved the stock since.</param>
    public static CancelledInvoiceCost ReturnToPreviousCost(ExactAverageCostPool current, ExactCostRatio recordedInvoiceEffect,
        IReadOnlyList<decimal> soldKilograms)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(recordedInvoiceEffect);
        ArgumentNullException.ThrowIfNull(soldKilograms);
        if (soldKilograms.Any(kilograms => kilograms <= 0m))
        {
            throw new ArgumentOutOfRangeException(nameof(soldKilograms), "A sale has a positive quantity.");
        }

        var held = soldKilograms.Aggregate(current.QuantityKg, (sum, kilograms) => sum.Add(ExactCostRatio.Of(kilograms)));
        if (held.Sign <= 0)
        {
            throw new ArgumentException("The invoice added its value to a stock that was not there.", nameof(current));
        }

        // Both averages were recorded at the same precision, so the difference per kilogram is one of that precision again.
        var perKilogram = recordedInvoiceEffect.Divide(held);
        var previous = ExactCostRatio.Of(current.AverageCostPerKg).Subtract(perKilogram);
        if (previous.Sign < 0 || !previous.TryToDecimal(out var unit) || !AverageCostPrecision.IsAtInternalScale(unit))
        {
            throw new ArgumentException("The invoice's recorded effect does not belong to this stock.", nameof(recordedInvoiceEffect));
        }

        var position = new ExactAverageCostPool(current.QuantityKg, unit);
        return new(position, position.Value.Subtract(current.Value), unit,
            [.. soldKilograms.Select(kilograms => perKilogram.Multiply(-kilograms))]);
    }

    /// <summary>
    /// What was in stock before each sale, for goods whose only cost was the cancelled invoice: they wait again, and every sale needs
    /// the stock of its own day when the right cost comes.
    /// </summary>
    /// <param name="receivedKilograms">Per receipt.</param>
    /// <param name="sales">In order: the receipt the goods came from and the kilograms.</param>
    public static IReadOnlyList<IReadOnlyDictionary<Guid, decimal>> StockBeforeSales(IReadOnlyDictionary<Guid, decimal> receivedKilograms,
        IReadOnlyList<(Guid ReceiptId, decimal Kilograms)> sales)
    {
        ArgumentNullException.ThrowIfNull(receivedKilograms);
        ArgumentNullException.ThrowIfNull(sales);
        var left = receivedKilograms.ToDictionary();
        var before = new List<IReadOnlyDictionary<Guid, decimal>>();
        foreach (var (receiptId, kilograms) in sales)
        {
            if (kilograms <= 0m || !left.TryGetValue(receiptId, out var available) || available < kilograms)
            {
                throw new ArgumentException("A sale took more than its receipt brought.", nameof(sales));
            }

            before.Add(left.Where(row => row.Value > 0m).ToDictionary());
            left[receiptId] = available - kilograms;
        }

        return before;
    }
}
