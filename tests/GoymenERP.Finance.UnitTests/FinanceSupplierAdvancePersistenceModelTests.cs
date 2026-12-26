using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>AG-043: the supplier advance migration is pure DDL up and refuses its Down while any advance fact exists.</summary>
public sealed class FinanceSupplierAdvancePersistenceModelTests
{
    [Fact]
    public void The_supplier_advance_migration_creates_three_tables_and_its_Down_is_one_THROW_52666_guard_first()
    {
        var migration = new AddSupplierAdvanceOffsets();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(["SupplierAdvanceCommands", "SupplierAdvanceLinks", "SupplierAdvanceOffsetProposals"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(x => x.Name).Order(StringComparer.Ordinal));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52666", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("[DecidedBy] <> [ProposedBy] COLLATE Latin1_General_100_BIN2", FinanceDbContext.SupplierAdvanceProposalStateCheck);
    }
}
