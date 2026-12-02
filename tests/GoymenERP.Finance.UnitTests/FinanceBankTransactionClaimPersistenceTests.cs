using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

public sealed class FinanceBankTransactionClaimPersistenceTests
{
    [Fact]
    public void Shared_claim_has_company_account_identity_key_permanent_source_slot_and_current_generated_snapshot()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var model = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(FinanceBankTransactionClaimRow))!;
        Assert.Equal("finance", model.GetSchema()); Assert.Equal("BankTransactionClaims", model.GetTableName());
        Assert.Equal(new[] { "CompanyId", "BankAccountId", "IdentityHash" }, model.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.NotEmpty(model.GetDeclaredQueryFilters());
        var source = Assert.Single(model.GetIndexes());
        Assert.True(source.IsUnique); Assert.Null(source.GetFilter());
        Assert.Equal(new[] { "CompanyId", "SourceKind", "SourceId", "BankAccountId" }, source.Properties.Select(x => x.Name));
        var account = Assert.Single(model.GetForeignKeys());
        Assert.Equal(new[] { "CompanyId", "BankAccountId" }, account.Properties.Select(x => x.Name));
        Assert.Equal(new[] { "CompanyId", "Id" }, account.PrincipalKey.Properties.Select(x => x.Name));
        Assert.Equal("BankAccounts", account.PrincipalEntityType.GetTableName()); Assert.Equal(DeleteBehavior.Restrict, account.DeleteBehavior);
        Assert.Equal(FinanceDbContext.IdentityCollation, model.FindProperty("IdentityHash")!.GetCollation());
        Assert.Equal(64, model.FindProperty("IdentityHash")!.GetMaxLength());
        Assert.Equal(3, model.GetCheckConstraints().Count());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Migration_adds_only_empty_claim_surface_and_first_down_operation_guards_all_retained_claims()
    {
        var migration = new AddVerifiedBankTransactionClaims();
        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("BankTransactionClaims", table.Name); Assert.Equal("finance", table.Schema);
        Assert.Equal(new[] { "CompanyId", "BankAccountId", "IdentityHash" }, table.PrimaryKey!.Columns);
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<UpdateDataOperation>());
        Assert.Empty(migration.UpOperations.OfType<DropTableOperation>());
        Assert.True(Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>()).IsUnique);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52363", guard); Assert.Contains("[finance].[BankTransactionClaims]", guard);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard);
        var drop = Assert.IsType<DropTableOperation>(migration.DownOperations[1]);
        Assert.Equal("BankTransactionClaims", drop.Name); Assert.Equal("finance", drop.Schema);
        Assert.Equal(2, migration.DownOperations.Count);
    }
}
