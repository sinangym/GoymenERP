using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// S02: the bank confirmation tables are company-scoped, their state is checked by the database, the number is indexed by its
/// account, and the migration is pure DDL up with a forward-fix Down that refuses first (THROW 52659) while rows exist.
/// </summary>
public sealed class FinanceBankConfirmationPersistenceModelTests
{
    [Fact]
    public void Confirmations_are_company_scoped_state_checked_and_indexed_by_account_and_number()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(FinanceBankConfirmationRow))!;
        Assert.Equal(("BankConfirmations", "finance"), (row.GetTableName(), row.GetSchema()));
        Assert.NotNull(row.GetDeclaredQueryFilters().SingleOrDefault());
        Assert.Contains(row.GetIndexes(), index => index.Properties.Select(x => x.Name)
            .SequenceEqual([nameof(FinanceBankConfirmationRow.CompanyId), nameof(FinanceBankConfirmationRow.BankAccountId),
                nameof(FinanceBankConfirmationRow.ReferenceNo)]));
        Assert.Contains(row.GetCheckConstraints(), check => check.Name!.EndsWith("_State", StringComparison.Ordinal));
        var command = model.FindEntityType(typeof(FinanceBankConfirmationCommandRow))!;
        Assert.Contains(command.GetIndexes(), index => index.IsUnique && index.Properties.Select(x => x.Name)
            .SequenceEqual([nameof(FinanceBankConfirmationCommandRow.CompanyId), nameof(FinanceBankConfirmationCommandRow.CommandName),
                nameof(FinanceBankConfirmationCommandRow.IdempotencyKeyHash)]));
    }

    [Fact]
    public void The_migration_is_pure_ddl_up_and_its_down_refuses_first_with_52659()
    {
        var migration = new AddBankConfirmations();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52659", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[BankConfirmations] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[BankConfirmationCommands] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.All(migration.DownOperations.Skip(1), operation => Assert.IsType<DropTableOperation>(operation));
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Guid.Parse("5b0e7a3c-1d2f-4e6a-9b8c-7d6e5f4a3b21"));
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;")
            .Options;
        return new FinanceDbContext(options, company);
    }
}
