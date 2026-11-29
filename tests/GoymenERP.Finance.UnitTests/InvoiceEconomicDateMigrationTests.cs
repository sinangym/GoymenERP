using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

public sealed class InvoiceEconomicDateMigrationTests
{
    [Fact]
    public void Economic_dates_are_additive_and_unknown_history_is_not_backfilled()
    {
        var migration = new RetainInvoiceEconomicDates();
        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal("finance", column.Schema);
        Assert.Equal("OpenItems", column.Table);
        Assert.Equal("EconomicDate", column.Name);
        Assert.Equal("date", column.ColumnType);
        Assert.True(column.IsNullable);
        Assert.Null(column.DefaultValue);
        Assert.Null(column.DefaultValueSql);
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var check = Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>());
        Assert.Equal("CK_OpenItems_EconomicDate", check.Name);
        Assert.Contains("[EconomicDate] IS NULL", check.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Rollback_refuses_to_discard_verified_dates_before_any_destructive_operation()
    {
        var guard = Assert.IsType<SqlOperation>(new RetainInvoiceEconomicDates().DownOperations[0]);
        Assert.Contains("THROW 52450", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[EconomicDate] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
    }
}
