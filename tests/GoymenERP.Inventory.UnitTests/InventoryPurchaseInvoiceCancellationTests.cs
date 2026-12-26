using System.Reflection;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryPurchaseInvoiceCancellationTests
{
    [Fact]
    public void Every_cancellation_code_has_its_own_message()
    {
        var codes = typeof(InventoryPurchaseInvoiceCancellationCodesV1).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!).ToArray();

        Assert.Equal(codes.Order(), InventoryPurchaseInvoiceCancellationCodesV1.Messages.Keys.Order());
        Assert.Equal(codes.Length, InventoryPurchaseInvoiceCancellationCodesV1.Messages.Values.Distinct().Count());
    }

    [Fact]
    public void The_reversal_migration_adds_one_table_and_its_Down_refuses_first()
    {
        var migration = new AddPurchaseInvoiceCostReversals();

        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("PurchaseInvoiceCostReversals", table.Name);
        Assert.Equal(InventoryDbContext.PurchaseInvoiceCostReversalCheck, Assert.Single(table.CheckConstraints).Sql);
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52715", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_correction_migration_adds_one_table_and_its_Down_refuses_first()
    {
        var migration = new AddShipmentCostCorrections();

        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("ShipmentCostCorrections", table.Name);
        // The cost classes added a third kind of correction; that migration carries the check in force.
        Assert.Equal("CK_ShipmentCostCorrections_State", Assert.Single(table.CheckConstraints).Name);
        Assert.Equal(InventoryDbContext.ShipmentCostCorrectionCheck, new SeparateCostPoolsByClass().UpOperations.OfType<AddCheckConstraintOperation>()
            .Single(check => check.Name == "CK_ShipmentCostCorrections_State").Sql);
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52721", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
}
