using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Domain.Allocations;

public sealed partial class StockAllocation
{
    /// <summary>
    /// SAT-D320 (3): when every remaining piece leaves at a scale weight below the reserved kilograms, the reservation is first
    /// lowered to that weight, so <see cref="Consume"/> ends its pieces and kilograms together and the shipment's cancellation
    /// (<see cref="RestoreShipped"/>) gives back exactly what left. The difference is free stock again; no movement is made.
    /// <para>
    /// For a stale version, another label or any other piece count nothing changes and <see cref="Consume"/> answers as before.
    /// The version does not move: lowering and consuming are one step of one command. No shortfall is too large here: the sale
    /// goes with the scale weight (SAT-D320 (3), SAT-D324 (1)) and the caller records the difference.
    /// </para>
    /// </summary>
    public bool LowerToShortWeighing(long expectedVersion, Guid labelId, Kilograms weighed, PieceCount? pieces)
    {
        var shortfall = PhysicalRemaining.IsKilogram ? Remaining.Value - weighed.Value : 0m;
        if (expectedVersion != Version || labelId != LabelId || Status != StockAllocationStatus.Active
            || RemainingPieces is not { } held || pieces is not { } taken || taken.Value != held.Value
            || weighed.Value <= 0m || shortfall <= 0m)
        {
            return false;
        }

        Allocated = Kilograms.Of(Allocated.Value - shortfall);
        Remaining = weighed;
        return true;
    }
}
