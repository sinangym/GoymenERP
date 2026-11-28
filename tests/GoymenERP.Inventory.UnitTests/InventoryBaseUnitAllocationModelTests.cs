using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Inventory.UnitTests;

public sealed partial class InventoryBaseUnitPhysicalModelTests
{
    [Fact]
    public void AddInventoryBaseUnitAllocations_Down_guards_all_protected_history_before_any_drop()
    {
        var migration = new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.AddInventoryBaseUnitAllocations();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52378", guard, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard, StringComparison.Ordinal);
        Assert.Contains("[inventory].[Allocations]", guard, StringComparison.Ordinal);
        Assert.Contains("[inventory].[AllocationChanges]", guard, StringComparison.Ordinal);
        Assert.DoesNotContain(migration.UpOperations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
    }

    [Fact]
    public void Allocations_reuse_the_same_table_but_base_and_kg_carriers_cannot_alias()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var root = model.FindEntityType(typeof(AllocationStorageRow))!;
        var kg = model.FindEntityType(typeof(AllocationRow))!;
        var basic = model.FindEntityType(typeof(BaseUnitAllocationRow))!;
        Assert.Equal("Allocations", root.GetTableName());
        Assert.Equal(1, root.FindProperty(nameof(AllocationStorageRow.QuantityKind))!.GetDefaultValue());
        Assert.Equal(1, kg.GetDiscriminatorValue()); Assert.Equal(2, basic.GetDiscriminatorValue());
        Assert.Equal(38, basic.FindProperty(nameof(BaseUnitAllocationRow.AllocatedBaseQuantity))!.GetPrecision());
        Assert.Equal(18, basic.FindProperty(nameof(BaseUnitAllocationRow.AllocatedBaseQuantity))!.GetScale());
        var constraint = Assert.Single(root.GetCheckConstraints(), x => x.Name == "CK_Allocations_Quantity").Sql;
        Assert.Contains("[QuantityKind] = 2 AND [AllocatedKg] IS NULL AND [RemainingKg] IS NULL", constraint, StringComparison.Ordinal);
        Assert.Contains("[RemainingBaseQuantity] <= [AllocatedBaseQuantity]", constraint, StringComparison.Ordinal);
        Assert.Contains("ROUND([RemainingBaseQuantity], [QuantityScale])", constraint, StringComparison.Ordinal);
        Assert.Contains(root.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(LabelRow)
            && x.Properties.Select(p => p.Name).SequenceEqual(new[] { "CompanyId", "LabelId", "QuantityKind" }));
        var history = model.FindEntityType(typeof(AllocationChangeStorageRow))!;
        Assert.Equal("AllocationChanges", history.GetTableName());
        Assert.Equal(2, model.FindEntityType(typeof(BaseUnitAllocationChangeRow))!.GetDiscriminatorValue());
    }
}
