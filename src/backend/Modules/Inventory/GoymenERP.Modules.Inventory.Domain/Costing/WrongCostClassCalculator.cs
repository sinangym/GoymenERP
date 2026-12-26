namespace GoymenERP.Modules.Inventory.Domain.Costing;

public enum CostPoolStepKind
{
    /// <summary>Goods came in with a cost of their own.</summary>
    Entry = 1,
    /// <summary>Goods left at the average.</summary>
    Exit = 2,
    /// <summary>Lira came or went without goods: the difference of an invoice.</summary>
    Value = 3,
}

/// <summary>One recorded change of a cost pool.</summary>
/// <param name="Kilograms">Never negative.</param>
/// <param name="RecordedValue">Signed: what the pool's value really changed by, its rounding included.</param>
/// <param name="OwnValue">Signed: the cost of the goods or of the invoice itself.</param>
/// <param name="Wrong">Belongs to the goods that never should have been in this pool.</param>
/// <param name="Correctable">An exit whose cost can still be corrected: a sale.</param>
public sealed record CostPoolStep(Guid Id, CostPoolStepKind Kind, ExactCostRatio Kilograms, ExactCostRatio RecordedValue, ExactCostRatio OwnValue,
    bool Wrong = false, bool Correctable = false);

/// <param name="Adjustment">Signed: what the exit cost too little.</param>
public sealed record CostPoolExitCorrection(Guid Id, decimal PreviousUnitCost, ExactCostRatio UnitCost, ExactCostRatio Adjustment);

/// <param name="Position">The pool as if the goods had never been in it.</param>
/// <param name="MovedKilograms">What is left of the goods; it leaves at its own cost.</param>
/// <param name="RoundingDifference">Stock and corrections together less what the pool was worth; only the rounding of averages.</param>
public sealed record WrongCostClassResult(ExactAverageCostPool Position, ExactCostRatio MovedKilograms, ExactCostRatio MovedValue,
    IReadOnlyList<CostPoolExitCorrection> Corrections, ExactCostRatio RoundingDifference);

/// <summary>
/// URT-D128: goods that came in under the wrong class leave the average as if they had never been in it. The changes since their entry are
/// done again without them; every sale since gets the cost it should have had, the goods' own sales their own cost.
/// </summary>
public static class WrongCostClassCalculator
{
    /// <param name="steps">Every change of the pool from the entry of the goods to now, in order.</param>
    /// <param name="ownUnitCost">The cost of the goods per kilogram, their invoices included.</param>
    /// <returns>Null when the changes do not lead back to a pool that can have been there, or something other than a sale got a wrong cost.</returns>
    public static WrongCostClassResult? Take(ExactAverageCostPool current, IReadOnlyList<CostPoolStep> steps, ExactCostRatio ownUnitCost)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(ownUnitCost);
        if (ownUnitCost.Sign < 0 || steps.Any(step => step.Kilograms.Sign < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(steps), "Quantities and costs are not negative.");
        }

        var zero = ExactCostRatio.Of(0m);
        var kilograms = steps.Aggregate(current.QuantityKg, (sum, step) => sum.Subtract(Signed(step)));
        var value = steps.Aggregate(current.Value, (sum, step) => sum.Subtract(step.RecordedValue));
        if (Start(kilograms, value) is not { } pool)
        {
            return null;
        }

        var (now, moved, corrections) = (pool, zero, new List<CostPoolExitCorrection>());
        foreach (var step in steps)
        {
            if (step.Kind == CostPoolStepKind.Exit)
            {
                if (step.Kilograms.Sign == 0 || now.QuantityKg.CompareTo(step.Kilograms) < 0
                    || !step.RecordedValue.Divide(step.Kilograms).Multiply(-1m).TryToDecimal(out var recorded))
                {
                    return null;
                }

                now = new(now.QuantityKg.Subtract(step.Kilograms), now.AverageCostPerKg);
                ExactCostRatio unit;
                if (step.Wrong)
                {
                    moved = moved.Subtract(step.Kilograms);
                    unit = ownUnitCost;
                }
                else
                {
                    if (pool.QuantityKg.CompareTo(step.Kilograms) < 0)
                    {
                        return null;
                    }

                    unit = ExactCostRatio.Of(pool.AverageCostPerKg);
                    pool = pool.Remove(step.Kilograms);
                }

                var perKilogram = unit.Subtract(ExactCostRatio.Of(recorded));
                if (perKilogram.Sign == 0) continue;
                if (!step.Correctable) return null;
                corrections.Add(new(step.Id, recorded, unit, perKilogram.Multiply(step.Kilograms)));
                continue;
            }

            // The recorded side only has to stay a pool; its average is checked by the exits, which left at it.
            now = new(now.QuantityKg.Add(step.Kilograms), now.AverageCostPerKg);
            if (step.Wrong)
            {
                moved = moved.Add(step.Kilograms);
                continue;
            }

            var after = pool.QuantityKg.Add(step.Kilograms);
            var worth = pool.Value.Add(step.OwnValue);
            if (after.Sign == 0 || worth.Sign < 0) return null;
            pool = new(after, worth.Divide(after).Round(AverageCostPrecision.InternalScale));
        }

        if (moved.Sign < 0 || now.QuantityKg.CompareTo(current.QuantityKg) != 0 || pool.QuantityKg.Add(moved).CompareTo(current.QuantityKg) != 0)
        {
            return null;
        }

        var movedValue = moved.Multiply(ownUnitCost);
        return new(pool, moved, movedValue, corrections, corrections.Aggregate(pool.Value.Add(movedValue), (sum, row) => sum.Add(row.Adjustment))
            .Subtract(current.Value));

        static ExactCostRatio Signed(CostPoolStep step) => step.Kind == CostPoolStepKind.Exit ? step.Kilograms.Multiply(-1m) : step.Kilograms;

        static ExactAverageCostPool? Start(ExactCostRatio kilograms, ExactCostRatio value) => kilograms.Sign < 0 || value.Sign < 0 ? null
            : kilograms.Sign == 0 ? value.Sign == 0 ? new(kilograms, 0m) : null
            : value.Divide(kilograms).TryToDecimal(out var average) && AverageCostPrecision.IsAtInternalScale(average) ? new(kilograms, average) : null;
    }
}
