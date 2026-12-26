namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// ASSUMPTION-URTD125-1 (after ALS-D157): how far the cost of bought goods is settled. It covers the purchase price only, of the goods
/// themselves or of what they were made from; a missing service or labour is told by <see cref="InventoryCostComponentsV1"/>.
/// </summary>
public static class InventoryCostStatusV1
{
    /// <summary>Every receipt behind the goods is invoiced.</summary>
    public const string Final = "Final";

    /// <summary>A receipt behind them is not wholly invoiced and stands at its order price; the invoice brings the difference.</summary>
    public const string Provisional = "Provisional";

    /// <summary>The invoice is here, but its goods are on the way or outside (a subcontractor, an outside store); it is applied when they are here.</summary>
    public const string Arriving = "Arriving";

    /// <summary>A receipt behind them has neither an invoice nor an order price: there is no amount.</summary>
    public const string Pending = "Pending";

    /// <summary>A later price of the purchase cannot be followed to the goods it belongs to; somebody has to look at it (ALS-D176).</summary>
    public const string DistributionReview = "DistributionReview";
}
