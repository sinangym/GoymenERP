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

    [Fact]
    public void Cancellation_dates_and_release_links_are_nullable_without_inventing_history_and_are_company_scoped()
    {
        var migration = new RetainCancellationEconomicDates();
        var columns = migration.UpOperations.OfType<AddColumnOperation>().ToArray();
        Assert.Equal(3, columns.Length);
        Assert.All(columns, column =>
        {
            Assert.Equal("finance", column.Schema);
            Assert.True(column.IsNullable);
            Assert.Null(column.DefaultValue);
            Assert.Null(column.DefaultValueSql);
        });
        var date = Assert.Single(columns, column => column.Table == "InvoiceCancellations");
        Assert.Equal("EconomicDate", date.Name);
        Assert.Equal("date", date.ColumnType);
        foreach (var table in new[] { "Allocations", "PaymentAllocations" })
        {
            var link = Assert.Single(columns, column => column.Table == table);
            Assert.Equal("ReleaseCancellationId", link.Name);
            Assert.Equal("uniqueidentifier", link.ColumnType);
            var fk = Assert.Single(migration.UpOperations.OfType<AddForeignKeyOperation>(), operation => operation.Table == table);
            Assert.Equal("finance", fk.Schema);
            Assert.Equal(new[] { "CompanyId", "OpenItemId", "ReleaseCancellationId" }, fk.Columns);
            Assert.Equal("finance", fk.PrincipalSchema);
            Assert.Equal("InvoiceCancellationItems", fk.PrincipalTable);
            Assert.Equal(new[] { "CompanyId", "OpenItemId", "CancellationId" }, fk.PrincipalColumns);
            Assert.Equal(Microsoft.EntityFrameworkCore.Migrations.ReferentialAction.Restrict, fk.OnDelete);
        }
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(3, migration.UpOperations.OfType<AddCheckConstraintOperation>().Count());
    }

    [Fact]
    public void Cancellation_rollback_refuses_to_discard_dates_or_source_links_before_dropping_constraints()
    {
        var guard = Assert.IsType<SqlOperation>(new RetainCancellationEconomicDates().DownOperations[0]);
        Assert.Contains("THROW 52454", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(3, guard.Sql.Split("UPDLOCK, HOLDLOCK", StringSplitOptions.None).Length - 1);
        Assert.Contains("[finance].[InvoiceCancellations]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[Allocations]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[PaymentAllocations]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[EconomicDate] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ReleaseCancellationId] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
    }
}
