using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Domain.Allocations;

public sealed partial class StockAllocation
{
    /// <summary>
    /// AG-081: gives back what one definite shipment consumed. A released allocation is never revived, and nothing beyond
    /// the allocated kilograms or pieces can come back.
    /// </summary>
    public void RestoreShipped(Kilograms quantity, PieceCount? pieces = null, Kilograms? weighingRaised = null)
    {
        if (Status == StockAllocationStatus.Released)
        {
            throw new StockAllocationException(StockAllocationFailure.StateConflict);
        }

        if (quantity.Value <= 0m || quantity.Value > Allocated.Value - Remaining.Value)
        {
            throw new StockAllocationException(StockAllocationFailure.Insufficient);
        }

        // SAT-D319: what the shipment added to the reservation for the scale's real weight leaves it again.
        var raised = weighingRaised?.Value ?? 0m;
        if (raised < 0m || raised >= quantity.Value || raised >= Allocated.Value)
        {
            throw new StockAllocationException(StockAllocationFailure.Insufficient);
        }

        if (TracksPieces != pieces.HasValue)
        {
            throw new StockAllocationException(TracksPieces
                ? StockAllocationFailure.PiecesRequired : StockAllocationFailure.PiecesNotTracked);
        }

        if (pieces is { } restored)
        {
            var held = RemainingPieces!.Value.Value;
            if (restored.Value <= 0 || restored.Value > AllocatedPieces!.Value.Value - held)
            {
                throw new StockAllocationException(StockAllocationFailure.PiecesInvalid);
            }

            RemainingPieces = PieceCount.Of(held + restored.Value);
        }

        if (raised > 0m)
        {
            Allocated = Kilograms.Positive(Allocated.Value - raised);
        }

        Remaining = Kilograms.Of(Remaining.Value + quantity.Value - raised);
        Status = StockAllocationStatus.Active;
        Version = checked(Version + 1);
    }
}
