using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Sales.UnitTests;

public sealed partial class SalesPersistenceModelTests
{
    /// <summary>
    /// B2c-1 (SINAN-CEVAP 2026-12-09 on Issue #1189; KIM-D108): the draft, quote and request lines keep a service (HZM)
    /// product's missing stock unit as four null columns, all set or all null by the declared check; the migration is
    /// pure DDL in Up and its Down refuses with 52553 first while such a line exists (forward fix).
    /// </summary>
    [Fact]
    public void Service_lines_store_no_stock_unit_under_an_all_or_none_check_and_the_migration_down_refuses_with_52553_first()
    {
        using var context = Context();
        foreach (var (type, table) in new[] { (typeof(DraftLineRow), "DraftLines"), (typeof(QuoteLineRow), "QuoteLines"),
                     (typeof(RequestLineRow), "RequestLines") })
        {
            var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(type)!;
            Assert.All(new[] { "StockUnitCompanyId", "StockUnitId", "StockUnitProfileId", "StockUnitProfileVersion" },
                name => Assert.True(entity.FindProperty(name)!.IsNullable, $"{table}.{name}"));
            Assert.Equal(SalesStockUnitColumns.AllOrNoneConstraint,
                Assert.Single(entity.GetCheckConstraints(), check => check.Name == $"CK_{table}_StockUnit").Sql);
        }

        var migration = new AllowServiceLineWithoutStockUnit();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(12, migration.UpOperations.OfType<AlterColumnOperation>().Count());
        Assert.All(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            check => Assert.Equal(SalesStockUnitColumns.AllOrNoneConstraint, check.Sql));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52553,", guard.Sql, StringComparison.Ordinal);
        Assert.All(new[] { "[sales].[DraftLines]", "[sales].[QuoteLines]", "[sales].[RequestLines]" },
            table => Assert.Contains(table, guard.Sql, StringComparison.Ordinal));
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void A_stored_stock_unit_binding_is_restored_whole_or_as_null_and_a_partial_one_is_a_fault()
    {
        Assert.Null(SalesStockUnitColumns.Restore(null, null, null, null));
        var company = Guid.NewGuid();
        var unit = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var binding = SalesStockUnitColumns.Restore(company, unit, profile, "4")!;
        Assert.Equal((company, unit, profile, "4"), (binding.CompanyId, binding.UnitId, binding.ProfileId, binding.ProfileVersion));
        Assert.Throws<InvalidOperationException>(() => SalesStockUnitColumns.Restore(company, null, profile, "4"));
        Assert.Throws<InvalidOperationException>(() => SalesStockUnitColumns.Restore(null, null, null, "4"));
    }
}
