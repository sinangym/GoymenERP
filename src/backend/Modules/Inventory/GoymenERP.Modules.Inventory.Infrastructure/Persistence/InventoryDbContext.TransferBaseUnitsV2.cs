namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryDbContext
{
    // Same tables and original KG columns. SQL NULL, not zero, is the discriminated absence of kilograms.
    private static string TransferPhysicalQuantityCheck(string kg, string physical) =>
        $"([QuantityKind]=1 AND [{kg}] IS NOT NULL AND [{kg}]>0 AND [{physical}] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR "
        + $"([QuantityKind]=2 AND [{kg}] IS NULL AND [{physical}] IS NOT NULL AND [{physical}]>0 AND [{physical}]<100000000000000000000 "
        + "AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' "
        + $"AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([{physical}],[QuantityScale])=[{physical}])";
}
