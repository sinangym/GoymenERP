using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void The_purchase_integration_code_is_an_optional_column_unique_in_the_company_beside_the_sales_code()
    {
        // KIM-D92: each of the account's two Mikro codes has its own filtered unique index in the company.
        using var dbContext = CreateContext(ResolvedCompanyContext(Guid.NewGuid()));
        var account = dbContext.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(CompanyPartyAccount))!;
        var column = account.FindProperty(nameof(CompanyPartyAccount.ExternalPurchaseIntegrationCode))!;
        Assert.True(column.IsNullable);
        Assert.Equal(CompanyPartyAccount.ExternalIntegrationCodeMaximumLength, column.GetMaxLength());
        var purchase = Assert.Single(account.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode");
        Assert.True(purchase.IsUnique);
        Assert.Equal("[ExternalPurchaseIntegrationCode] IS NOT NULL", purchase.GetFilter());
        Assert.Equal(["CompanyId", "ExternalPurchaseIntegrationCode"], purchase.Properties.Select(property => property.Name));
        var sales = Assert.Single(account.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CompanyPartyAccounts_ExternalIntegrationCode");
        Assert.True(sales.IsUnique);
        Assert.Equal(["CompanyId", "ExternalIntegrationCode"], sales.Properties.Select(property => property.Name));
    }

    [Fact]
    public void The_purchase_integration_code_migration_moves_codes_by_role_after_the_index_and_Down_first_refuses_with_THROW_52545()
    {
        var migration = new AddCompanyPartyAccountPurchaseIntegrationCode();
        // Up: the column, its index, then one statement that moves the stored codes by role (KIM-D102).
        Assert.Equal(3, migration.UpOperations.Count);
        var added = Assert.IsType<AddColumnOperation>(migration.UpOperations[0]);
        Assert.Equal(("ExternalPurchaseIntegrationCode", "counterparty", "CompanyPartyAccounts", true, 128),
            (added.Name, added.Schema, added.Table, added.IsNullable, added.MaxLength));
        var index = Assert.IsType<CreateIndexOperation>(migration.UpOperations[1]);
        Assert.Equal("UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode", index.Name);
        Assert.True(index.IsUnique);
        Assert.Equal("[ExternalPurchaseIntegrationCode] IS NOT NULL", index.Filter);
        var move = Assert.IsType<SqlOperation>(migration.UpOperations[2]).Sql;
        Assert.Single(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Contains("UPDATE [counterparty].[CompanyPartyAccounts]", move, StringComparison.Ordinal);
        Assert.Contains("[Roles] & 2 = 2", move, StringComparison.Ordinal);
        Assert.Contains("CASE WHEN [Roles] & 1 = 1 THEN [ExternalIntegrationCode] ELSE NULL END", move, StringComparison.Ordinal);
        Assert.Contains("[Version] = [Version] + 1", move, StringComparison.Ordinal);
        Assert.DoesNotContain("THROW", move, StringComparison.Ordinal);

        // Down: the guard first (a stored purchase code would be lost), then the drops; exactly one SQL operation.
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52545", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[CompanyPartyAccounts]", guard, StringComparison.Ordinal);
        Assert.Contains("[ExternalPurchaseIntegrationCode] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.IsType<DropIndexOperation>(migration.DownOperations[1]);
        Assert.IsType<DropColumnOperation>(migration.DownOperations[2]);
    }
}
