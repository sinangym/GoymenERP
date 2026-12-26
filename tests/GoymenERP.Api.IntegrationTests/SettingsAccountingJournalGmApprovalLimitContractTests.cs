using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D136 (S26a): the Settings port of the accounting journal General Manager approval limit — one nullable TL column filled
/// only by its own key, no seed or default, a forward-fix Down, and two registered names that nobody is granted.
/// </summary>
public sealed class SettingsAccountingJournalGmApprovalLimitContractTests
{
    private const string SeedPath = "src/backend/GoymenERP.Api/Seed/identity-seed.json";

    [Fact]
    public void The_migration_adds_one_nullable_amount_column_without_backfill_and_Down_first_refuses_with_52619_under_lock()
    {
        var migration = new AddAccountingJournalGmApprovalLimit();
        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("settings", "CompanyPolicyVersions", "AmountValue", "decimal(19,2)", true),
            (column.Schema, column.Table, column.Name, column.ColumnType, column.IsNullable));
        Assert.Null(column.DefaultValue);
        Assert.Null(column.DefaultValueSql);
        Assert.DoesNotContain(migration.UpOperations,
            operation => operation is SqlOperation or InsertDataOperation or UpdateDataOperation or DeleteDataOperation);

        // İP-15's AddEmployeeAdvancePolicy follows this migration and widens the same two checks; its Down restores exactly this
        // migration's shape, so that is the baseline (the current model is the advance policy's).
        var next = new AddEmployeeAdvancePolicy().DownOperations.OfType<AddCheckConstraintOperation>().ToArray();
        foreach (var check in migration.UpOperations.OfType<AddCheckConstraintOperation>())
        {
            Assert.Equal(next.Single(candidate => candidate.Name == check.Name).Sql, check.Sql);
        }

        Assert.Equal(["CK_SettingsCompanyPolicyVersions_Key", "CK_SettingsCompanyPolicyVersions_Value"],
            migration.UpOperations.OfType<AddCheckConstraintOperation>().Select(check => check.Name).Order(StringComparer.Ordinal));

        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52619", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[settings].[CompanyPolicyVersions]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("'accounting.journal-gm-approval-limit'", guard.Sql, StringComparison.Ordinal);
        Assert.Contains(migration.DownOperations.OfType<DropColumnOperation>(), drop => drop.Name == "AmountValue");
    }

    [Fact]
    public void The_amount_column_is_nullable_exact_unseeded_and_filled_only_by_the_journal_GM_limit_key()
    {
        using var database = Create();
        var row = database.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(CompanyPolicyVersionRow))!;
        var amount = row.FindProperty(nameof(CompanyPolicyVersionRow.AmountValue))!;
        Assert.True(amount.IsNullable);
        Assert.Equal((19, 2), (amount.GetPrecision(), amount.GetScale()));
        Assert.Null(amount.GetDefaultValue());
        Assert.Null(amount.GetDefaultValueSql());
        Assert.Empty(row.GetSeedData());
        Assert.Contains("'accounting.journal-gm-approval-limit'",
            row.GetCheckConstraints().Single(check => check.Name == "CK_SettingsCompanyPolicyVersions_Key").Sql, StringComparison.Ordinal);
        var shape = row.GetCheckConstraints().Single(check => check.Name == "CK_SettingsCompanyPolicyVersions_Value").Sql;
        Assert.StartsWith("([PolicyKey] = 'accounting.journal-gm-approval-limit' AND [AmountValue] IS NOT NULL AND [AmountValue] >= 0 "
            + "AND [PercentValue] IS NULL AND [BooleanValue] IS NULL AND [WholeNumberValue] IS NULL AND [VatApplies] IS NULL", shape,
            StringComparison.Ordinal);
        // Every other key family sits under one "[AmountValue] IS NULL" conjunction.
        Assert.Contains(" OR ([AmountValue] IS NULL AND ((", shape, StringComparison.Ordinal);
        Assert.Equal(1, shape.Split("[AmountValue] IS NULL", StringSplitOptions.None).Length - 1);
        Assert.EndsWith(")))", shape, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_names_are_registered_company_wide_not_critical_and_granted_by_no_seed()
    {
        var seed = File.ReadAllText(Path.Combine(FindRepositoryRoot(), SeedPath));
        Assert.Contains(ErpPermissions.OrganizationLocationsRead, seed, StringComparison.Ordinal);
        Assert.Equal(ErpPermissions.SettingsAccountingJournalGmApprovalLimitManage, SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage);
        Assert.Equal("accounting.journal.gm-approve", ErpPermissions.AccountingJournalGmApprove);
        Assert.Equal(ErpPermissions.AccountingJournalGmApprove, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        foreach (var name in new[] { SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage, ErpPermissions.AccountingJournalGmApprove })
        {
            Assert.Single(ErpPermissions.All, known => known == name);
            Assert.True(ErpPermissions.RequiresCompanyWideScope(name));
            Assert.False(ErpPermissions.IsCritical(name));
            Assert.DoesNotContain(name, seed, StringComparison.Ordinal);
        }

        Assert.NotEqual(ErpPermissions.AccountingJournalReverseApprove, ErpPermissions.AccountingJournalGmApprove);
    }

    private static SettingsDbContext Create() => new(new DbContextOptionsBuilder<SettingsDbContext>()
        .UseSqlServer("Server=model-only;Database=model-only;Trusted_Connection=True;TrustServerCertificate=True").Options,
        new CompanyContext());

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
