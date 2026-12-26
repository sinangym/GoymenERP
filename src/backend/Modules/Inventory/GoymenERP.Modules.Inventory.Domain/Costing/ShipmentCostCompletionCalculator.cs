namespace GoymenERP.Modules.Inventory.Domain.Costing;

/// <summary>Stock that was in the pool without a cost when the shipment left; <c>UnpricedKg</c> is its part still without one.</summary>
public sealed record ShipmentCostBasisPart(Guid SourceMovementId, int SourceLineNumber, ExactCostRatio UnpricedKg);

/// <summary>
/// The product's stock at the shipment's location immediately before the shipment, a weighing difference left out: what was already
/// priced and which entries were still without a cost. Written with the shipment; it cannot be rebuilt afterwards.
/// </summary>
public sealed record ShipmentCostBasis(decimal PhysicalKg, ExactCostRatio PricedKg, ExactCostRatio PricedValue,
    IReadOnlyList<ShipmentCostBasisPart> Unpriced);

public enum ShipmentCostCompletionStatus
{
    Completed = 1,
    /// <summary>At least one entry of the basis still has no cost; nothing is estimated from the others.</summary>
    Waiting = 2,
    /// <summary>The shipment was cancelled; its goods are back and no cost is written.</summary>
    ShipmentCancelled = 3,
}

/// <param name="Missing">Waiting: the entries that still have no cost.</param>
/// <param name="UnitCost">The average the shipment would have left at, had every entry been priced; rounded as an average is.</param>
/// <param name="PoolDifference">What was taken for the shipment (from the pool or from the late cost itself) less what it should have cost.</param>
/// <param name="Applied">That difference in today's pool; what no stock carries any more is its unabsorbed part.</param>
/// <param name="CostOfSalesAdjustment">
/// Signed: what the cost of sales still gets for this shipment. The late cost's own share is already there, so this is the rest
/// and never the whole shipment value; with the difference unabsorbed it stays in the cost of sales (SAT-D413).
/// </param>
public sealed record ShipmentCostCompletion(ShipmentCostCompletionStatus Status, IReadOnlyList<ShipmentCostBasisPart> Missing,
    decimal? UnitCost = null, ExactCostRatio? ShipmentValue = null, ExactCostRatio? WeighingEntryValue = null,
    ExactCostRatio? PoolDifference = null, ExactAverageCostLateInvoiceDifferenceResult? Applied = null,
    ExactCostRatio? CostOfSalesAdjustment = null);

/// <summary>
/// The cost of a shipment that left while part of the stock had no cost: SAT-D534 for the shipment and
/// SAT-D323 (5) for its weighing difference take the average of the day of the sale; the difference joins today's average the way of
/// SAT-D385/D413. Later receipts never enter, later issues are not valued again.
/// </summary>
public static class ShipmentCostCompletionCalculator
{
    /// <param name="unitCosts">Known cost per kg of an entry's part that was unpriced at the shipment; a missing key = still unknown.</param>
    /// <param name="shippedKg">The shipment's kilograms, a weighing difference included.</param>
    /// <param name="weighingEntryKg">The weighing difference that entered with the shipment without a value; 0 when none.</param>
    /// <param name="recordedPoolValueOut">The positive value the pool really gave out with the shipment.</param>
    /// <param name="recognizedShare">What the late costs themselves already charged to the cost of sales for this shipment.</param>
    public static ShipmentCostCompletion Calculate(ShipmentCostBasis basis,
        IReadOnlyDictionary<(Guid MovementId, int LineNumber), ExactCostRatio> unitCosts, decimal shippedKg, decimal weighingEntryKg,
        ExactCostRatio recordedPoolValueOut, ExactCostRatio recognizedShare, ExactAverageCostPool currentPool, bool shipmentCancelled)
    {
        ArgumentNullException.ThrowIfNull(basis);
        ArgumentNullException.ThrowIfNull(unitCosts);
        ArgumentNullException.ThrowIfNull(recordedPoolValueOut);
        ArgumentNullException.ThrowIfNull(recognizedShare);
        ArgumentNullException.ThrowIfNull(currentPool);
        ArgumentOutOfRangeException.ThrowIfNegative(weighingEntryKg);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(shippedKg, weighingEntryKg);
        RequireReconciled(basis, shippedKg - weighingEntryKg);
        if (recordedPoolValueOut.Sign < 0 || recognizedShare.Sign < 0 || unitCosts.Values.Any(unit => unit.Sign < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(unitCosts), "A cost is never negative.");
        }

        if (shipmentCancelled)
        {
            return new(ShipmentCostCompletionStatus.ShipmentCancelled, []);
        }

        var missing = basis.Unpriced.Where(part => !unitCosts.ContainsKey((part.SourceMovementId, part.SourceLineNumber))).ToArray();
        if (missing.Length > 0)
        {
            return new(ShipmentCostCompletionStatus.Waiting, missing);
        }

        var value = basis.Unpriced.Aggregate(basis.PricedValue, (sum, part) =>
            sum.Add(part.UnpricedKg.Multiply(unitCosts[(part.SourceMovementId, part.SourceLineNumber)])));
        var unit = value.Divide(basis.PhysicalKg).Round(AverageCostPrecision.InternalScale);
        var shipment = ExactCostRatio.Of(shippedKg).Multiply(unit);
        var entry = ExactCostRatio.Of(weighingEntryKg).Multiply(unit);
        var difference = recordedPoolValueOut.Add(recognizedShare).Subtract(shipment.Subtract(entry));
        var applied = AverageCostLateInvoiceDifferenceCalculator.ApplyExact(currentPool, difference);
        return new(ShipmentCostCompletionStatus.Completed, [], unit, shipment, entry, difference, applied,
            recordedPoolValueOut.Add(entry).Subtract(applied.AbsorbedDifference));
    }

    /// <summary>
    /// What one kilogram of a completed shipment really took out of the stock (SAT-D303). The late cost charged its share as money, once
    /// rounded, and <paramref name="roundingLeftInStock"/> (signed) never left; goods that come back must not bring it a second time.
    /// All returns of a shipment together therefore bring back exactly what it took.
    /// </summary>
    public static ExactCostRatio ReturnUnitCost(ExactCostRatio shipmentValue, ExactCostRatio roundingLeftInStock, decimal shippedKg)
    {
        ArgumentNullException.ThrowIfNull(shipmentValue);
        ArgumentNullException.ThrowIfNull(roundingLeftInStock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(shippedKg);
        var taken = shipmentValue.Subtract(roundingLeftInStock);
        return taken.Sign <= 0 ? ExactCostRatio.Of(0m) : taken.Divide(shippedKg);
    }

    private static void RequireReconciled(ShipmentCostBasis basis, decimal shippedFromStockKg)
    {
        var parts = basis.Unpriced.Aggregate(basis.PricedKg, (sum, part) => sum.Add(part.UnpricedKg));
        if (basis.PhysicalKg < shippedFromStockKg || basis.PricedKg.Sign < 0 || basis.PricedValue.Sign < 0
            || basis.PricedKg.Sign == 0 && basis.PricedValue.Sign != 0 || basis.Unpriced.Any(part => part.UnpricedKg.Sign <= 0)
            || basis.Unpriced.Select(part => (part.SourceMovementId, part.SourceLineNumber)).Distinct().Count() != basis.Unpriced.Count
            || parts.CompareTo(ExactCostRatio.Of(basis.PhysicalKg)) != 0)
        {
            throw new ArgumentException("The stock recorded with the shipment does not reconcile.", nameof(basis));
        }
    }
}
