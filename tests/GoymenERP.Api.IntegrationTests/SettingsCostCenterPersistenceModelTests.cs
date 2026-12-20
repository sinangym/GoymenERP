using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 / FNS-D145: the cost center tables — a cost center keyed by company and id with a code unique per company, a level
/// check, a parent rule (department has none, line has one) and a same-company parent foreign key; insert-only versions keyed
/// by version; both under the company query filter, nothing defaulted or seeded; the migration is a pure DDL Up and a
/// forward-fix Down that refuses first (THROW 52610) while any cost center exists.
/// </summary>
public sealed class SettingsCostCenterPersistenceModelTests
{
    [Fact]
    public void A_cost_center_is_keyed_by_company_and_id_its_code_is_unique_per_company_and_its_parent_is_in_the_same_company()
    {
        using var context = CreateDbContext();
        var entry = Entity<CostCenterRow>(context);

        Assert.Equal(("settings", "CostCenters"), (entry.GetSchema(), entry.GetTableName()));
        Assert.Equal(["CompanyId", "EntryId"], entry.FindPrimaryKey()!.Properties.Select(property => property.Name));
        var unique = Assert.Single(entry.GetIndexes(), index => index.IsUnique);
        Assert.Equal(["CompanyId", "Code"], unique.Properties.Select(property => property.Name));
        var checks = Checks(entry);
        Assert.Equal(6, checks.Count);
        Assert.Equal(SettingsDbContext.CostCenterLevelCheck, checks["CK_SettingsCostCenters_Level"]);
        Assert.Equal(SettingsDbContext.CostCenterParentCheck, checks["CK_SettingsCostCenters_Parent"]);
        Assert.Equal(SettingsDbContext.CostCenterDepartmentKindCheck, checks["CK_SettingsCostCenters_DepartmentKind"]);
        Assert.Equal(["Production", "Warehouse", "Sales", "Purchasing", "FinanceAccounting", "Management", "Maintenance"],
            SettingsCostCenterDepartmentKindsV1.All);
        Assert.Equal(SettingsDbContext.ReferenceListCodeCheck, checks["CK_SettingsCostCenters_Code"]);
        Assert.Contains("[CompanyId] <>", checks["CK_SettingsCostCenters_Identity"], StringComparison.Ordinal);
        Assert.Equal("[Level] IN ('Department','Line')", SettingsDbContext.CostCenterLevelCheck);
        Assert.True(entry.FindProperty(nameof(CostCenterRow.ParentEntryId))!.IsNullable);
        var parent = Assert.Single(entry.GetForeignKeys());
        Assert.Equal(typeof(CostCenterRow), parent.PrincipalEntityType.ClrType);
        Assert.Equal(["CompanyId", "ParentEntryId"], parent.Properties.Select(property => property.Name));
        Assert.Equal(DeleteBehavior.Restrict, parent.DeleteBehavior);
        Assert.Single(entry.GetDeclaredQueryFilters());
    }

    [Fact]
    public void A_cost_center_version_is_keyed_by_company_entry_and_version_and_belongs_to_its_cost_center()
    {
        using var context = CreateDbContext();
        var version = Entity<CostCenterVersionRow>(context);

        Assert.Equal(("settings", "CostCenterVersions"), (version.GetSchema(), version.GetTableName()));
        Assert.Equal(["CompanyId", "EntryId", "Version"],
            version.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(ValueGenerated.Never, version.FindProperty(nameof(CostCenterVersionRow.Version))!.ValueGenerated);
        var foreignKey = Assert.Single(version.GetForeignKeys());
        Assert.Equal(typeof(CostCenterRow), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(["CompanyId", "EntryId"], foreignKey.Properties.Select(property => property.Name));
        Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior);
        Assert.Equal(3, Checks(version).Count);
        Assert.Single(version.GetDeclaredQueryFilters());
    }

    [Fact]
    public void Nothing_is_defaulted_in_either_cost_center_table()
    {
        using var context = CreateDbContext();

        Assert.All(
            Entity<CostCenterRow>(context).GetProperties().Concat(Entity<CostCenterVersionRow>(context).GetProperties()),
            property =>
            {
                Assert.Null(property.GetDefaultValueSql());
                Assert.Null(property.FindAnnotation(RelationalAnnotationNames.DefaultValue));
            });
    }

    [Fact]
    public void The_cost_center_migration_is_the_last_one_its_Up_is_pure_DDL_and_its_Down_refuses_first_with_52610()
    {
        using var context = CreateDbContext();
        Assert.Equal("20261219172444_AddCostCenters", context.Database.GetMigrations().Last());
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new AddCostCenters();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(
            ["CostCenterVersions", "CostCenters"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(created => created.Name).Order(StringComparer.Ordinal));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52610", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[settings].[CostCenters]", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(2, migration.DownOperations.OfType<DropTableOperation>().Count());
    }

    [Fact]
    public void The_level_codes_round_trip_and_nothing_else_is_a_level()
    {
        foreach (var level in Enum.GetValues<SettingsCostCenterLevelV1>())
        {
            Assert.Equal(level, SettingsCostCenterLevelsV1.FromCode(SettingsCostCenterLevelsV1.CodeOf(level)));
        }

        Assert.Null(SettingsCostCenterLevelsV1.FromCode("department"));
        Assert.Null(SettingsCostCenterLevelsV1.FromCode(null));
        Assert.Null(SettingsCostCenterLevelsV1.CodeOf((SettingsCostCenterLevelV1)99));
    }

    [Fact]
    public void The_cost_center_permission_is_registered_company_wide_not_critical_and_owned_by_the_manifest()
    {
        Assert.Equal("settings.cost-centers.manage", SettingsCostCenterPermissionManifestV1.Manage);
        Assert.Equal(ErpPermissions.SettingsCostCentersManage, SettingsCostCenterPermissionManifestV1.Manage);
        Assert.True(ErpPermissions.IsKnown(SettingsCostCenterPermissionManifestV1.Manage));
        Assert.True(ErpPermissions.RequiresCompanyWideScope(SettingsCostCenterPermissionManifestV1.Manage));
        Assert.False(ErpPermissions.IsCritical(SettingsCostCenterPermissionManifestV1.Manage));
    }

    private static IEntityType Entity<T>(SettingsDbContext context) =>
        context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))
        ?? throw new InvalidOperationException($"{typeof(T).Name} is not mapped.");

    private static Dictionary<string, string> Checks(IEntityType entity) =>
        entity.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);

    private static SettingsDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<SettingsDbContext>()
            .UseSqlServer("Server=model-only;Database=model-only;Trusted_Connection=True;TrustServerCertificate=True")
            .Options, new CompanyContext());
}
