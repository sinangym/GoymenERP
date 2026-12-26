using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using static GoymenERP.Inventory.UnitTests.InventoryFixture;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>Storage contracts only. SQL migration/rollback execution is separate mandatory acceptance.</summary>
public sealed partial class InventoryBaseUnitPhysicalModelTests
{
    [Theory]
    [InlineData("Balances")]
    [InlineData("MovementLines")]
    public void The_same_table_preserves_legacy_kg_precision_and_distinct_nullable_base_storage(string name)
    {
        using var context = Context();
        var table = context.GetService<IDesignTimeModel>().Model.GetRelationalModel().FindTable(name, InventoryDbContext.Schema)!;
        Assert.NotNull(table);
        var kilograms = table.FindColumn("QuantityKg")!; var quantity = table.FindColumn("BaseQuantity")!;
        Assert.True(kilograms.IsNullable);
        Assert.True(quantity.IsNullable);
        Assert.Equal("decimal(18,3)", kilograms.StoreType.Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal("decimal(38,18)", quantity.StoreType.Replace(" ", "", StringComparison.Ordinal));
        Assert.NotNull(table.FindColumn("QuantityKind"));
        Assert.NotNull(table.FindColumn("UnitId"));
        Assert.NotNull(table.FindColumn("UnitProfileId"));
        Assert.NotNull(table.FindColumn("UnitProfileVersion"));
        Assert.NotNull(table.FindColumn("QuantityScale"));
    }

    [Theory]
    [InlineData(typeof(BalanceStorageRow), typeof(BaseUnitBalanceRow), "CK_Balances_Quantity")]
    [InlineData(typeof(MovementLineStorageRow), typeof(BaseUnitMovementLineRow), "CK_MovementLines_Quantity")]
    public void Physical_rows_require_the_label_quantity_kind_and_one_exact_quantity_carrier(Type rootType, Type neutralType, string checkName)
    {
        using var context = Context(); var model = context.GetService<IDesignTimeModel>().Model;
        var root = model.FindEntityType(rootType)!; var neutral = model.FindEntityType(neutralType)!;
        Assert.Equal(1, root.FindProperty("QuantityKind")!.GetDefaultValue());
        Assert.Equal(2, neutral.GetDiscriminatorValue());
        var label = Assert.Single(root.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(LabelRow));
        Assert.Equal(["CompanyId", "LabelId", "QuantityKind"], label.Properties.Select(property => property.Name));
        Assert.Equal(["CompanyId", "Id", "StockQuantityKind"], label.PrincipalKey.Properties.Select(property => property.Name));
        Assert.Equal(DeleteBehavior.Restrict, label.DeleteBehavior);
        var sql = Assert.Single(root.GetCheckConstraints(), check => check.Name == checkName).Sql;
        Assert.Contains("[QuantityKind] = 1 AND [QuantityKg] IS NOT NULL", sql, StringComparison.Ordinal);
        Assert.Contains("[QuantityKind] = 2 AND [QuantityKg] IS NULL AND [PieceCount] IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("[BaseQuantity] IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("[BaseQuantity] IS NOT NULL", sql, StringComparison.Ordinal);
        Assert.Contains("ROUND([BaseQuantity], [QuantityScale]) = [BaseQuantity]", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void A_neutral_label_requires_real_product_provenance_and_complete_profile_while_legacy_fields_stay_null()
    {
        using var context = Context();
        var label = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(LabelRow))!;
        Assert.Equal(1, label.FindProperty(nameof(LabelRow.StockQuantityKind))!.GetDefaultValue());
        foreach (var name in new[] { nameof(LabelRow.StockUnitId), nameof(LabelRow.StockUnitProfileId),
            nameof(LabelRow.StockUnitProfileVersion), nameof(LabelRow.StockQuantityScale) })
            Assert.True(label.FindProperty(name)!.IsNullable);
        var sql = Assert.Single(label.GetCheckConstraints(), check => check.Name == "CK_Labels_StockUnit").Sql;
        Assert.Contains("[StockQuantityKind] = 1 AND [StockUnitId] IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("[StockQuantityKind] = 2 AND [ProductVersion] IS NOT NULL", sql, StringComparison.Ordinal);
        Assert.Contains("[StockUnitProfileVersion] IS NOT NULL AND [StockUnitProfileVersion] > 0", sql, StringComparison.Ordinal);
        Assert.Contains("[StockQuantityScale] BETWEEN 0 AND 28", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_existing_cost_pool_and_stamp_never_publish_a_base_price_in_a_kg_field()
    {
        using var context = Context(); var model = context.GetService<IDesignTimeModel>().Model;
        var pool = model.FindEntityType(typeof(ExactCostPoolRow))!;
        Assert.Equal("ExactCostPools", pool.GetTableName());
        Assert.Equal(["CompanyId", "LocationId", "ProductId", "CurrencyId", "CostClass"], pool.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(1, pool.FindProperty(nameof(ExactCostPoolRow.QuantityKind))!.GetDefaultValue());
        Assert.Equal(18, pool.FindProperty(nameof(ExactCostPoolRow.AverageCostPerBaseUnit))!.GetPrecision());
        Assert.Equal(4, pool.FindProperty(nameof(ExactCostPoolRow.AverageCostPerBaseUnit))!.GetScale());
        Assert.True(pool.FindProperty(nameof(ExactCostPoolRow.RowVersion))!.IsConcurrencyToken);
        var poolCheck = Assert.Single(pool.GetCheckConstraints(), check => check.Name == "CK_ExactCostPools_BaseUnit").Sql;
        Assert.Contains("[QuantityKind] = 2 AND [AverageCostPerKg] IS NULL", poolCheck, StringComparison.Ordinal);
        var stamp = model.FindEntityType(typeof(MovementCostStampRow))!;
        var stampCheck = Assert.Single(stamp.GetCheckConstraints(), check => check.Name == "CK_MovementCostStamps_BaseUnit").Sql;
        Assert.Contains("[QuantityKind] = 2 AND [Status] = 2 AND [UnitCostPerKg] IS NULL AND [Amount] IS NULL AND [UnitCostRatioJson] IS NULL", stampCheck, StringComparison.Ordinal);
        Assert.NotNull(stamp.FindProperty(nameof(MovementCostStampRow.BaseUnitCost)));
        Assert.NotNull(stamp.FindProperty(nameof(MovementCostStampRow.BaseAmount)));
    }

    [Theory]
    [InlineData("label-profile")]
    [InlineData("balance-profile")]
    [InlineData("cost-pool-profile")]
    [InlineData("cost-stamp-value")]
    public void Historical_unit_binding_and_immutable_cost_stamp_cannot_be_rewritten_before_any_SQL_connection(string fault)
    {
        using var context = Context();
        switch (fault)
        {
            case "label-profile":
                var label = new LabelRow { Id = Label1, CompanyId = CompanyA, Code = "SYN-BASE", ProductId = BandProduct,
                    ProductVersion = "product-v1", LotId = Lot1, StockQuantityKind = 2, StockUnitId = Guid.NewGuid(),
                    StockUnitProfileId = Guid.NewGuid(), StockUnitProfileVersion = 1, StockQuantityScale = 0, Version = 1 };
                context.Attach(label); label.StockUnitProfileVersion = 2;
                break;
            case "balance-profile":
                var balance = new BaseUnitBalanceRow { Id = Guid.NewGuid(), CompanyId = CompanyA, OwnerKind = 1, OwnerId = CompanyA,
                    CustodianKind = 1, CustodianId = CompanyA, LocationId = Warehouse1, ProductId = BandProduct, LabelId = Label1,
                    Block = 1, BaseQuantity = 2m, UnitId = Guid.NewGuid(), UnitProfileId = Guid.NewGuid(), UnitProfileVersion = 1, QuantityScale = 0 };
                context.Attach(balance); balance.UnitProfileVersion = 2;
                break;
            case "cost-pool-profile":
                var pool = new ExactCostPoolRow { CompanyId = CompanyA, LocationId = Warehouse1, ProductId = BandProduct,
                    CurrencyId = Guid.NewGuid(), QuantityKind = 2, UnitId = Guid.NewGuid(), UnitProfileId = Guid.NewGuid(),
                    UnitProfileVersion = 1, QuantityScale = 0, Version = 1 };
                context.Attach(pool); pool.UnitProfileVersion = 2;
                break;
            default:
                var stamp = new MovementCostStampRow { CompanyId = CompanyA, MovementId = Guid.NewGuid(), LineNumber = 1,
                    CurrencyId = Guid.NewGuid(), QuantityKind = 2, BaseUnitCost = 1m, BaseAmount = 2m };
                context.Attach(stamp); stamp.BaseAmount = 3m;
                break;
        }
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void Base_unit_migration_Down_refuses_every_physical_or_cost_carrier_before_any_destructive_operation()
    {
        var migration = new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.AddInventoryBaseUnitPhysicalQuantities();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52365", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[inventory].[Labels] WITH (UPDLOCK, HOLDLOCK) WHERE [StockQuantityKind] <> 1", guard.Sql, StringComparison.Ordinal);
        foreach (var name in new[] { "MovementLines", "Balances" })
            Assert.Contains($"[inventory].[{name}] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1 OR [QuantityKg] IS NULL", guard.Sql, StringComparison.Ordinal);
        foreach (var name in new[] { "ExactCostPools", "MovementCostStamps" })
            Assert.Contains($"[inventory].[{name}] WITH (UPDLOCK, HOLDLOCK) WHERE [QuantityKind] <> 1", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.UpdateDataOperation>());
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.DeleteDataOperation>());
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.InsertDataOperation>());
        var kg = migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AlterColumnOperation>()
            .Where(operation => operation.Name == "QuantityKg" && operation.Table is "Balances" or "MovementLines").ToArray();
        Assert.Equal(2, kg.Length);
        Assert.All(kg, operation => { Assert.Equal("decimal(18,3)", operation.ColumnType); Assert.True(operation.IsNullable); });
        foreach (var table in new[] { "Balances", "MovementLines", "ExactCostPools", "MovementCostStamps" })
            Assert.Equal(1, Assert.Single(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation>(),
                operation => operation.Table == table && operation.Name == "QuantityKind").DefaultValue);
    }

    private static InventoryDbContext Context()
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        return new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
