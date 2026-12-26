namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// URT-D127: what a stock cost does not hold yet. The cost of goods we made is the material that went into them; a difference against it is not
/// a profit. Goods we bought came in at their price, so nothing is missing from theirs.
/// </summary>
public static class InventoryCostComponentsV1
{
    public const string Labour = "labour";
    public const string ProductionOverhead = "production_overhead";
    public const string SubcontractService = "subcontract_service";

    private static readonly IReadOnlyList<string> Made = [Labour, ProductionOverhead, SubcontractService];

    /// <summary>In a fixed order. Null: nobody chose the class of the goods, so neither their cost nor what it lacks is known.</summary>
    public static IReadOnlyList<string>? MissingFrom(string? accountClass) => accountClass switch
    {
        InventoryAccountClassV1.SemiFinished or InventoryAccountClassV1.FinishedProduced => Made,
        InventoryAccountClassV1.Trade or InventoryAccountClassV1.Production => [],
        _ => null,
    };
}
