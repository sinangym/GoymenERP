using GoymenERP.Modules.Organization.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Organization.UnitTests;

/// <summary>K04-2: old external warehouses stay undecided; the Down refuses while a kind was chosen.</summary>
public sealed class LocationExternalKindMigrationTests
{
    [Fact]
    public void Old_warehouses_stay_undecided_and_the_Down_refuses_first()
    {
        var migration = new AddLocationExternalKind();

        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("Locations", "ExternalKind", true, null), (column.Table, column.Name, column.IsNullable, column.DefaultValue));
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52717", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
}
