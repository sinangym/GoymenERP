using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void The_account_and_opening_line_role_checks_allow_customer_supplier_and_tolling_only()
    {
        // KIM-D114: the roles combine 1, 2 and 4; the former Service flag 8 is outside both checks.
        using var dbContext = CreateContext(ResolvedCompanyContext(Guid.NewGuid()));
        var model = dbContext.GetService<IDesignTimeModel>().Model;
        var accountCheck = Assert.Single(model.FindEntityType(typeof(CompanyPartyAccount))!.GetCheckConstraints(),
            constraint => constraint.Name == "CK_CompanyPartyAccounts_Roles");
        Assert.Equal(CounterpartyDbContext.CompanyPartyAccountRolesCheck, accountCheck.Sql);
        Assert.Equal("[Roles] BETWEEN 0 AND 7", accountCheck.Sql);
        var lineCheck = Assert.Single(model.FindEntityType(typeof(CounterpartyOpeningBatchLineRow))!.GetCheckConstraints(),
            constraint => constraint.Name == "CK_OpeningBatchLines_Identity");
        Assert.Equal(CounterpartyDbContext.OpeningBatchLineIdentityCheck, lineCheck.Sql);
        Assert.Contains("[Roles] BETWEEN 1 AND 7", lineCheck.Sql, StringComparison.Ordinal);
        Assert.Equal(
            CounterpartyDbContext.OpeningBatchLineIdentityCheck,
            CounterpartyDbContext.OpeningBatchLineIdentityWithServiceCheck.Replace("BETWEEN 1 AND 15", "BETWEEN 1 AND 7",
                StringComparison.Ordinal));
    }

    [Fact]
    public void Service_role_migration_first_refuses_with_THROW_52546_and_52547_then_clears_the_flag_and_Down_only_widens_the_checks()
    {
        var migration = new RemoveServicePartyRole();
        // Up: the guard first (KIM-D118: never guess a direction), then the clearing statement, then the narrowed checks.
        Assert.Equal(6, migration.UpOperations.Count);
        var guard = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
        Assert.Contains("THROW 52546", guard, StringComparison.Ordinal);
        Assert.Contains("THROW 52547", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[CompanyPartyAccounts]", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[OpeningBatchLines]", guard, StringComparison.Ordinal);
        Assert.Contains("([Roles] & 8) <> 0 AND ([Roles] & 3) = 0", guard, StringComparison.Ordinal);
        Assert.Contains("STRING_AGG", guard, StringComparison.Ordinal);
        Assert.DoesNotContain("UPDATE", guard, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", guard, StringComparison.OrdinalIgnoreCase);
        var clear = Assert.IsType<SqlOperation>(migration.UpOperations[1]).Sql;
        Assert.Contains("SET [Roles] = [Roles] & ~8,", clear, StringComparison.Ordinal);
        Assert.Contains("[Version] = [Version] + 1", clear, StringComparison.Ordinal);
        Assert.Contains("UPDATE [counterparty].[OpeningBatchLines]", clear, StringComparison.Ordinal);
        Assert.DoesNotContain("THROW", clear, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE", clear, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, migration.UpOperations.Count(operation => operation is SqlOperation));
        Assert.Equal(
            [("CK_OpeningBatchLines_Identity", CounterpartyDbContext.OpeningBatchLineIdentityCheck),
             ("CK_CompanyPartyAccounts_Roles", CounterpartyDbContext.CompanyPartyAccountRolesCheck)],
            migration.UpOperations.OfType<AddCheckConstraintOperation>().Select(added => (added.Name, added.Sql)));

        // Down: no guard and no data change; the checks widen back (the cleared flag is not restored: forward fix).
        Assert.DoesNotContain(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Equal(
            [("CK_OpeningBatchLines_Identity", CounterpartyDbContext.OpeningBatchLineIdentityWithServiceCheck),
             ("CK_CompanyPartyAccounts_Roles", CounterpartyDbContext.CompanyPartyAccountRolesWithServiceCheck)],
            migration.DownOperations.OfType<AddCheckConstraintOperation>().Select(added => (added.Name, added.Sql)));
    }
}
