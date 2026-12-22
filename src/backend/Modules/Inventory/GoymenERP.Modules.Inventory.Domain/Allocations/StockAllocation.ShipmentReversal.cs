using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Domain.Allocations;

public sealed partial class StockAllocation
{
    /// <summary>
    /// AG-081: gives back what one definite shipment consumed. A released allocation is never revived, and nothing beyond
    /// the allocated kilograms or pieces can come back.
    /// </summary>
    public void RestoreShipped(Kilograms quantity, PieceCount? pieces = null)
    {
        if (Status == StockAllocationStatus.Released)
        {
            throw new StockAllocationException(StockAllocationFailure.StateConflict);
        }

        if (quantity.Value <= 0m || quantity.Value > Allocated.Value - Remaining.Value)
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

        Remaining = Kilograms.Of(Remaining.Value + quantity.Value);
        Status = StockAllocationStatus.Active;
        Version = checked(Version + 1);
    }
}
