using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

public sealed class FinanceCreditNonCashPersistenceModelTests
{
    [Fact]
    public void Actual_occurrences_remain_company_bound_and_unique_across_credit_accounts_without_a_second_ledger()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var row = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(FinanceCreditMovementRow))!;
        Assert.Equal("finance", row.GetSchema());
        Assert.Equal("CreditMovements", row.GetTableName());
        Assert.Equal(new[] { "CompanyId", "Id" }, row.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.NotEmpty(row.GetDeclaredQueryFilters());
        Assert.True(row.FindProperty(nameof(FinanceCreditMovementRow.Version))!.IsConcurrencyToken);
        Assert.Equal(FinanceDbContext.CreditMovementKindCheck,
            Assert.Single(row.GetCheckConstraints(), check => check.Name == "CK_CreditMovements_Kind").Sql);
        Assert.Equal(FinanceDbContext.CreditMovementBankCheck,
            Assert.Single(row.GetCheckConstraints(), check => check.Name == "CK_CreditMovements_Bank").Sql);
        var occurrence = Assert.Single(row.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { "CompanyId", "SourceIdentityHash" }));
        Assert.True(occurrence.IsUnique);
        Assert.Equal(FinanceDbContext.NonCashOccurrenceIndexFilter, occurrence.GetFilter());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Migration_only_widens_actual_kinds_and_checks_and_refuses_rollback_before_dropping_any_retained_evidence()
    {
        var migration = new AddNonCashCreditActuals();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Empty(migration.UpOperations.OfType<CreateTableOperation>());
        var index = Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>());
        Assert.Equal(new[] { "CompanyId", "SourceIdentityHash" }, index.Columns);
        Assert.True(index.IsUnique);
        Assert.Equal(FinanceDbContext.NonCashOccurrenceIndexFilter, index.Filter);
        Assert.Equal(2, migration.UpOperations.OfType<AddCheckConstraintOperation>().Count());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52362", guard);
        Assert.Contains("[finance].[CreditMovements]", guard);
        Assert.Contains("WHERE [Kind] IN (5,6)", guard);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Empty(migration.DownOperations.OfType<DropTableOperation>());
        Assert.Empty(migration.DownOperations.OfType<DropColumnOperation>());
    }
}
