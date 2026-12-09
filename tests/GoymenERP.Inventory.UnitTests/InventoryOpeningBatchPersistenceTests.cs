using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// P2-b (YOL-D51, DEC-MIG-001): the opening batch tables are company-scoped, a source record enters a company once, a
/// decided batch names a decider other than its submitter, and the migration's Down refuses (52540) before any drop while
/// a batch exists. SENTETIK.
/// </summary>
public sealed class InventoryOpeningBatchPersistenceTests
{
    [Fact]
    public void B5_count_facts_are_nullable_bound_by_one_check_and_their_migration_Down_refuses_while_a_line_carries_them()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var line = model.FindEntityType(typeof(InventoryOpeningBatchLineRow))!;
        foreach (var name in new[] { "MikroStockCode", "PieceCount", "OwnerPartyId", "OwnerCompanyAccountId", "Note" })
            Assert.True(line.FindProperty(name)!.IsNullable, name);
        Assert.False(line.FindProperty("TheoreticalWeight")!.IsNullable);
        var facts = Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_OpeningBatchLines_CountFacts");
        Assert.Equal(InventoryDbContext.OpeningBatchLineCountFactsCheck, facts.Sql);
        Assert.Contains("[TheoreticalWeight] = 0 OR LEN([Note]) > 0", facts.Sql, StringComparison.Ordinal);
        var countLine = model.FindEntityType(typeof(OpeningCountLineRow))!;
        Assert.True(countLine.FindProperty("PieceCount")!.IsNullable);
        Assert.Equal("[PieceCount] IS NULL OR [PieceCount] > 0",
            Assert.Single(countLine.GetCheckConstraints(), check => check.Name == "CK_OpeningCountLines_Pieces").Sql);

        var migration = new AddOpeningCountPiecesAndBatchFacts();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52552", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[inventory].[OpeningCountLines]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    [Fact]
    public void Opening_batches_are_company_scoped_source_unique_and_their_Down_is_a_forward_fix()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var batch = model.FindEntityType(typeof(InventoryOpeningBatchRow))!;
        var line = model.FindEntityType(typeof(InventoryOpeningBatchLineRow))!;
        Assert.Equal(["CompanyId", "Id"], batch.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(["CompanyId", "BatchId", "LineNumber"], line.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Contains(line.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "SourceSystem", "SourceId"]));
        Assert.Contains(line.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "LabelId"]));
        Assert.Single(batch.GetDeclaredQueryFilters());
        Assert.Single(line.GetDeclaredQueryFilters());
        var state = Assert.Single(batch.GetCheckConstraints(), check => check.Name == "CK_OpeningBatches_State");
        Assert.Equal(InventoryDbContext.OpeningBatchStateCheck, state.Sql);
        Assert.Contains("[DecidedBy] <> [SubmittedBy]", state.Sql, StringComparison.Ordinal);

        var migration = new AddInventoryOpeningBatches();
        Assert.Equal(["OpeningBatches", "OpeningBatchLines"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name));
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52540", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[inventory].[OpeningBatches] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(2, migration.DownOperations.OfType<DropTableOperation>().Count());
    }

    private static InventoryDbContext Context()
    {
        var company = new CompanyContext(); company.Set(new("11000000-0000-0000-0000-000000000001"));
        return new(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
