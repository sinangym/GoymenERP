using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>AG-046: the responsible person of a company account.</summary>
public sealed class CompanyPartyAccountResponsibleTests
{
    [Fact]
    public void An_account_starts_without_a_responsible_person_and_only_a_real_change_moves_its_version()
    {
        var account = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), PartyRole.Customer);
        var user = Guid.NewGuid();

        Assert.Null(account.ResponsibleUserId);
        Assert.False(account.AssignResponsibleUser(null));
        Assert.Equal(1, account.Version);
        Assert.True(account.AssignResponsibleUser(user));
        Assert.False(account.AssignResponsibleUser(user));
        Assert.Equal((user, 2L), (account.ResponsibleUserId, account.Version));
        Assert.True(account.AssignResponsibleUser(null));
        Assert.Null(account.ResponsibleUserId);
        Assert.Equal(3, account.Version);
        Assert.Throws<ArgumentException>(() => account.AssignResponsibleUser(Guid.Empty));
    }

    [Fact]
    public void The_owner_permission_name_is_the_registered_one() =>
        Assert.Equal(ErpPermissions.CounterpartyAccountsResponsibleAssign, CounterpartyAccountResponsiblePermissionsV1.Assign);

    [Fact]
    public void The_migration_only_adds_a_nullable_column_and_Down_first_refuses_with_THROW_52641()
    {
        var migration = new AddCompanyPartyAccountResponsibleUser();
        Assert.Equal(2, migration.UpOperations.Count);
        var column = Assert.IsType<AddColumnOperation>(migration.UpOperations[0]);
        Assert.Equal(("ResponsibleUserId", "CompanyPartyAccounts", true), (column.Name, column.Table, column.IsNullable));
        Assert.IsType<CreateIndexOperation>(migration.UpOperations[1]);
        Assert.Contains("THROW 52641", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }
}
