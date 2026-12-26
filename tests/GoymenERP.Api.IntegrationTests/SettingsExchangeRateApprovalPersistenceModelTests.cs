using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SettingsExchangeRateApprovalPersistenceModelTests
{
    [Fact]
    public void The_approval_migration_is_DDL_without_seed_and_Down_refuses_before_any_history_is_dropped()
    {
        using var context = Context();
        Assert.False(context.Database.HasPendingModelChanges());
        var migration = new AddExchangeRateApprovals();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation or InsertDataOperation or UpdateDataOperation or DeleteDataOperation);
        Assert.Equal(["ExchangeRateApprovalDuties", "ExchangeRateApprovals"], migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name));
        Assert.Contains("THROW 52719", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_half_day_approval_migration_is_one_table_and_Down_refuses_before_any_history_is_dropped()
    {
        var migration = new AddExchangeRateHalfDayApprovals();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation or InsertDataOperation or UpdateDataOperation or DeleteDataOperation);
        Assert.Equal(["ExchangeRateHalfDayApprovals"], migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name));
        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52772", down, StringComparison.Ordinal);
        // No decision can slip in between the check and the drop.
        Assert.Contains("[ExchangeRateHalfDayApprovals] WITH (UPDLOCK, HOLDLOCK)", down, StringComparison.Ordinal);
    }

    [Fact]
    public void The_duties_setup_migration_adds_one_table_and_the_proposer_and_Down_refuses_first()
    {
        var migration = new AddExchangeRateDutiesSetups();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation or InsertDataOperation or UpdateDataOperation or DeleteDataOperation);
        Assert.Equal(["ExchangeRateDutiesSetups"], migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name));
        Assert.Equal(("ProposedBy", true), migration.UpOperations.OfType<AddColumnOperation>().Select(column => (column.Name, column.IsNullable)).Single());
        Assert.Contains("THROW 52785", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Approvals_and_duties_are_company_filtered_keyed_once_per_record_and_immutable()
    {
        using var context = Context();
        Assert.Equal(["CompanyId", "RecordId"], context.Model.FindEntityType(typeof(ExchangeRateApprovalRow))!.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.All(new[] { typeof(ExchangeRateApprovalRow), typeof(ExchangeRateHalfDayApprovalRow), typeof(ExchangeRateApprovalDutiesRow),
                typeof(ExchangeRateDutiesSetupRow) },
            type => Assert.Single(context.Model.FindEntityType(type)!.GetDeclaredQueryFilters()));
        var row = new ExchangeRateApprovalDutiesRow { CompanyId = TestCompanyIds.CompanyA, Version = 1, FinanceApproverUserId = Guid.NewGuid(),
            GeneralApproverUserId = Guid.NewGuid(), SecondManagerUserId = Guid.NewGuid(), PublishedBy = "SENTETIK", Reason = "SENTETIK" };
        context.Attach(row);
        row.Reason = "SENTETIK 2";
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        foreach (var decided in new[] { false, true })
        {
            using var other = Context();
            var setup = new ExchangeRateDutiesSetupRow { CompanyId = TestCompanyIds.CompanyA, Id = Guid.NewGuid(), Kind = "Initial", StartedBy = "SENTETIK",
                Reason = "SENTETIK", Decision = decided ? "Rejected" : null };
            other.Attach(setup);
            (setup.Decision, setup.Reason) = decided ? ("Approved", setup.Reason) : (setup.Decision, "SENTETIK 2");
            Assert.Throws<InvalidOperationException>(() => other.SaveChanges());
        }
    }

    [Fact]
    public void The_approval_names_are_registered_company_wide_and_not_critical()
    {
        foreach (var name in new[] { SettingsExchangeRatePermissionManifestV1.Approve, SettingsExchangeRatePermissionManifestV1.ApprovalDutiesManage,
            SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart, SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove })
        {
            Assert.Contains(name, ErpPermissions.All);
            Assert.True(ErpPermissions.RequiresCompanyWideScope(name));
            Assert.DoesNotContain(name, ErpPermissions.Critical);
        }
    }

    private static SettingsDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(TestCompanyIds.CompanyA);
        return new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlServer("Server=none;Database=none").Options, company);
    }
}
