namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryDbContext
{
    private const string AllocationBaseBindingCheck =
        "[UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL "
        + "AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 "
        + "AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28";
    private const string AllocationKgBindingCheck = "[UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL";
    internal const string AllocationPhysicalQuantityCheck =
        "([QuantityKind] = 1 AND [AllocatedKg] IS NOT NULL AND [RemainingKg] IS NOT NULL AND [AllocatedKg] > 0 AND [RemainingKg] >= 0 AND [RemainingKg] <= [AllocatedKg] "
        + "AND (([Status] = 1 AND [RemainingKg] > 0) OR ([Status] IN (2, 3) AND [RemainingKg] = 0)) "
        + "AND [AllocatedBaseQuantity] IS NULL AND [RemainingBaseQuantity] IS NULL AND " + AllocationKgBindingCheck + ") OR "
        + "([QuantityKind] = 2 AND [AllocatedKg] IS NULL AND [RemainingKg] IS NULL AND [ReleasedKg] IS NULL AND [AllocatedPieces] IS NULL AND [RemainingPieces] IS NULL "
        + "AND [AllocatedBaseQuantity] IS NOT NULL AND [RemainingBaseQuantity] IS NOT NULL AND [AllocatedBaseQuantity] > 0 AND [RemainingBaseQuantity] >= 0 AND [RemainingBaseQuantity] <= [AllocatedBaseQuantity] "
        + "AND (([Status] = 1 AND [RemainingBaseQuantity] > 0) OR ([Status] IN (2, 3) AND [RemainingBaseQuantity] = 0)) AND [IsSubstitute] = 0 "
        + "AND [DemandKind] IS NOT NULL AND [DemandKind] = 'sales.order-line' AND " + AllocationBaseBindingCheck
        + " AND ROUND([AllocatedBaseQuantity], [QuantityScale]) = [AllocatedBaseQuantity] AND ROUND([RemainingBaseQuantity], [QuantityScale]) = [RemainingBaseQuantity])";

    internal const string AllocationChangePhysicalQuantityCheck = "[SourceVersion] >= 1 AND (([QuantityKind] = 1 AND [SourceRemainingKg] IS NOT NULL AND [TargetRemainingKg] IS NOT NULL "
        + "AND [SourceRemainingKg] > 0 AND [TargetRemainingKg] > 0 AND [SourceRemainingBaseQuantity] IS NULL AND [TargetRemainingBaseQuantity] IS NULL AND " + AllocationKgBindingCheck + ") OR "
        + "([QuantityKind] = 2 AND [SourceRemainingKg] IS NULL AND [TargetRemainingKg] IS NULL AND [SourceRemainingBaseQuantity] IS NOT NULL AND [TargetRemainingBaseQuantity] IS NOT NULL "
        + "AND [SourceRemainingBaseQuantity] > 0 AND [TargetRemainingBaseQuantity] > 0 AND " + AllocationBaseBindingCheck
        + " AND ROUND([SourceRemainingBaseQuantity], [QuantityScale]) = [SourceRemainingBaseQuantity] AND ROUND([TargetRemainingBaseQuantity], [QuantityScale]) = [TargetRemainingBaseQuantity]))";
}
