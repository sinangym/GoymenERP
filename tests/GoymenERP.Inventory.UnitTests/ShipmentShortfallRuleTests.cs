using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

public sealed class ShipmentShortfallRuleTests
{
    // SAT-D531 on 500 kg reserved. At 3 %: 15 kg is exactly the limit and still passes.
    [Theory]
    [InlineData("3", "495", false)]
    [InlineData("3", "485.001", false)]
    [InlineData("3", "485", false)]
    [InlineData("3", "484.999", true)]
    [InlineData("3", "480", true)]
    [InlineData("3", "50", true)]
    [InlineData("0", "500", false)]
    [InlineData("0", "499.999", true)]
    [InlineData("4", "480", false)]
    [InlineData("100", "0.001", false)]
    public void Only_a_shortfall_above_the_percent_of_the_reserved_kilograms_needs_a_second_person(string rate, string weighed, bool needed) =>
        Assert.Equal(needed, ShipmentShortfallRule.NeedsApproval(Kilograms.Of(500m), Kilograms.Of(D(weighed)), D(rate)));

    [Theory]
    [InlineData("500", "-0.1")]
    [InlineData("500", "100.1")]
    [InlineData("0", "3")]
    public void A_percent_or_a_reservation_outside_the_rule_is_refused(string reserved, string rate) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ShipmentShortfallRule.NeedsApproval(Kilograms.Of(D(reserved)), Kilograms.Zero, D(rate)));

    [Fact]
    public void The_shortfall_migration_only_adds_its_table_and_its_Down_refuses_first()
    {
        var migration = new AddShipmentShortfalls();

        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("ShipmentShortfalls", table.Name);
        Assert.Equal([InventoryDbContext.ShipmentShortfallDecisionCheck, InventoryDbContext.ShipmentShortfallValuesCheck],
            table.CheckConstraints.OrderBy(check => check.Name, StringComparer.Ordinal).Select(check => check.Sql));
        var open = Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>(), index => index.IsUnique);
        Assert.Equal(("UX_ShipmentShortfalls_OpenWeight", "[Status] IN (1, 2)"), (open.Name, open.Filter));
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52679", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
