using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Domain.Allocations;

public sealed partial class StockAllocation
{
    /// <summary>
    /// SAT-D322: the whole rest of the allocation leaves at a scale weight above its reserved kilograms, and the missing stock has
    /// just entered as a weighing difference. The reservation is raised to that weight, so <see cref="Consume"/> ends it. As in
    /// <see cref="LowerToShortWeighing"/> the version does not move and anything that does not match changes nothing.
    /// </summary>
    public bool RaiseToWeighed(long expectedVersion, Guid labelId, Kilograms weighed, PieceCount? pieces)
    {
        if (!CanRaiseToWeighed(expectedVersion, labelId, weighed, pieces))
        {
            return false;
        }

        Allocated = Kilograms.Of(Allocated.Value + (weighed.Value - Remaining.Value));
        Remaining = weighed;
        return true;
    }

    public bool CanRaiseToWeighed(long expectedVersion, Guid labelId, Kilograms weighed, PieceCount? pieces) =>
        PhysicalRemaining.IsKilogram && expectedVersion == Version && labelId == LabelId && Status == StockAllocationStatus.Active
        && RemainingPieces?.Value == pieces?.Value && Remaining.Value > 0m && weighed.Value > Remaining.Value;

    /// <summary>
    /// Undoes <see cref="RaiseToWeighed"/> after <see cref="RestoreShipped"/> of the same cancelled shipment; the raised kilograms
    /// left stock again, so they cannot stay reserved.
    /// </summary>
    public void LowerRaised(Kilograms raised)
    {
        if (Status != StockAllocationStatus.Active || raised.Value <= 0m || raised.Value >= Remaining.Value)
        {
            throw new StockAllocationException(StockAllocationFailure.StateConflict);
        }

        Allocated = Kilograms.Of(Allocated.Value - raised.Value);
        Remaining = Kilograms.Of(Remaining.Value - raised.Value);
    }
}
