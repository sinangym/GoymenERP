using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 / FNS-D146, FNS-D153: the fixed asset card tables — company inside every key, a number and a sequence unique per
/// company, a version's location in the same company, no depreciation/amount column, nothing defaulted; the migration is a
/// pure DDL Up and a forward-fix Down that refuses first (THROW 52612) while any card exists.
/// </summary>
public sealed class OrganizationFixedAssetPersistenceModelTests
{
    [Fact]
    public void A_card_is_keyed_by_company_and_its_number_and_sequence_are_unique_per_company()
    {
        using var context = CreateDbContext();
        var card = Entity<FixedAssetRow>(context);
        Assert.Equal(("organization", "FixedAssets"), (card.GetSchema(), card.GetTableName()));
        Assert.Equal(["CompanyId", "Id"], card.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal([["CompanyId", "Number"], ["CompanyId", "Sequence"]],
            card.GetIndexes().Where(index => index.IsUnique).Select(index => index.Properties.Select(property => property.Name).ToArray())
                .OrderBy(names => names[1], StringComparer.Ordinal).ToArray());
        Assert.Equal(OrganizationDbContext.FixedAssetNumberCheck,
            card.GetCheckConstraints().Single(check => check.Name == "CK_FixedAssets_Number").Sql);
        Assert.Single(card.GetDeclaredQueryFilters());
    }

    [Fact]
    public void A_version_belongs_to_its_card_and_to_a_location_of_the_same_company_and_has_no_money_column()
    {
        using var context = CreateDbContext();
        var version = Entity<FixedAssetVersionRow>(context);
        Assert.Equal(["CompanyId", "FixedAssetId", "Version"], version.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(ValueGenerated.Never, version.FindProperty(nameof(FixedAssetVersionRow.Version))!.ValueGenerated);
        var keys = version.GetForeignKeys().Select(key => (key.PrincipalEntityType.ClrType.Name,
            string.Join(",", key.Properties.Select(property => property.Name)), key.DeleteBehavior)).OrderBy(key => key.Name).ToArray();
        Assert.Equal([("FixedAssetRow", "CompanyId,FixedAssetId", DeleteBehavior.Restrict), ("Location", "CompanyId,LocationId", DeleteBehavior.Restrict)], keys);
        Assert.Equal(OrganizationDbContext.FixedAssetStatusCheck,
            version.GetCheckConstraints().Single(check => check.Name == "CK_FixedAssetVersions_Status").Sql);
        // Sinan #1189 7874116494: the optional acquisition amount is the only money column; no depreciation or book value (YOL-D3).
        Assert.DoesNotContain(version.GetProperties(), property =>
            property.Name.Contains("Depreciation", StringComparison.Ordinal) || property.Name.Contains("BookValue", StringComparison.Ordinal));
        Assert.Equal([nameof(FixedAssetVersionRow.AcquisitionAmountText)],
            version.GetProperties().Where(property => property.Name.Contains("Amount", StringComparison.Ordinal)).Select(property => property.Name));
        Assert.True(version.FindProperty(nameof(FixedAssetVersionRow.ClassId))!.IsNullable);
        Assert.Equal(OrganizationDbContext.FixedAssetAcquisitionCheck,
            version.GetCheckConstraints().Single(check => check.Name == "CK_FixedAssetVersions_Acquisition").Sql);
        foreach (var optional in new[] { nameof(FixedAssetVersionRow.AcquiredOn), nameof(FixedAssetVersionRow.AcquisitionAmountText),
                     nameof(FixedAssetVersionRow.AcquisitionCurrencyId), nameof(FixedAssetVersionRow.MoneyProfileId),
                     nameof(FixedAssetVersionRow.MoneyProfileVersion) })
            Assert.True(version.FindProperty(optional)!.IsNullable, optional);
        Assert.False(version.FindProperty(nameof(FixedAssetVersionRow.LocationId))!.IsNullable);
        Assert.Single(version.GetDeclaredQueryFilters());
        Assert.All(version.GetProperties().Concat(Entity<FixedAssetRow>(context).GetProperties()), property =>
        {
            Assert.Null(property.GetDefaultValueSql());
            Assert.Null(property.FindAnnotation(RelationalAnnotationNames.DefaultValue));
        });
    }

    [Fact]
    public void The_fixed_asset_migration_is_registered_pure_DDL_and_its_Down_refuses_first_with_52612()
    {
        using var context = CreateDbContext();
        Assert.Contains("20261219203049_AddFixedAssets", context.Database.GetMigrations());
        Assert.False(context.Database.HasPendingModelChanges());
        var migration = new AddFixedAssets();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(["FixedAssetVersions", "FixedAssets"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name).Order(StringComparer.Ordinal));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52612", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[organization].[FixedAssets]", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_number_format_status_list_and_permission_are_the_published_ones()
    {
        Assert.Equal("DMB-000001", OrganizationFixedAssetNumberingV1.Format(1));
        Assert.Equal("DMB-999999", OrganizationFixedAssetNumberingV1.Format(999_999));
        Assert.Throws<ArgumentOutOfRangeException>(() => OrganizationFixedAssetNumberingV1.Format(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => OrganizationFixedAssetNumberingV1.Format(1_000_000));
        Assert.Equal(["InUse", "Faulty", "Disposed"], OrganizationFixedAssetStatusesV1.All);
        Assert.False(OrganizationFixedAssetStatusesV1.IsStatus("inuse"));
        Assert.Equal(ErpPermissions.OrganizationFixedAssetsManage, OrganizationFixedAssetPermissionManifestV1.Manage);
        Assert.True(ErpPermissions.IsKnown(OrganizationFixedAssetPermissionManifestV1.Manage));
        Assert.True(ErpPermissions.RequiresCompanyWideScope(OrganizationFixedAssetPermissionManifestV1.Manage));
        Assert.False(ErpPermissions.IsCritical(OrganizationFixedAssetPermissionManifestV1.Manage));
    }

    private static IEntityType Entity<T>(OrganizationDbContext context) =>
        context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))
        ?? throw new InvalidOperationException($"{typeof(T).Name} is not mapped.");

    private static OrganizationDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<OrganizationDbContext>()
            .UseSqlServer("Server=model-only;Database=model-only;Trusted_Connection=True;TrustServerCertificate=True")
            .Options, new CompanyContext(), new OrganizationBootstrapWriteScope());
}
