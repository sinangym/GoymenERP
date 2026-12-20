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
/// İP-15 / FNS-D142 (Sinan #1189 7874130749): the minimal employee list tables — company inside every key, a code unique per
/// company, only code, name, active and an optional ERP user link (minimal personal data), nothing defaulted; the migration
/// is pure DDL and its Down refuses first (THROW 52613) while any employee exists.
/// </summary>
public sealed class OrganizationEmployeePersistenceModelTests
{
    [Fact]
    public void An_employee_is_keyed_by_company_and_its_code_is_unique_per_company()
    {
        using var context = CreateDbContext();
        var employee = Entity<EmployeeRow>(context);
        Assert.Equal(("organization", "Employees"), (employee.GetSchema(), employee.GetTableName()));
        Assert.Equal(["CompanyId", "Id"], employee.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(["CompanyId", "Code"], employee.GetIndexes().Single(index => index.IsUnique).Properties.Select(property => property.Name));
        Assert.Equal(OrganizationDbContext.EmployeeCodeCheck,
            employee.GetCheckConstraints().Single(check => check.Name == "CK_Employees_Code").Sql);
        Assert.Single(employee.GetDeclaredQueryFilters());
    }

    [Fact]
    public void A_version_belongs_to_its_employee_and_carries_only_the_minimal_personal_data()
    {
        using var context = CreateDbContext();
        var version = Entity<EmployeeVersionRow>(context);
        Assert.Equal(["CompanyId", "EmployeeId", "Version"], version.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(ValueGenerated.Never, version.FindProperty(nameof(EmployeeVersionRow.Version))!.ValueGenerated);
        var key = Assert.Single(version.GetForeignKeys());
        Assert.Equal(("EmployeeRow", "CompanyId,EmployeeId", DeleteBehavior.Restrict),
            (key.PrincipalEntityType.ClrType.Name, string.Join(",", key.Properties.Select(property => property.Name)), key.DeleteBehavior));
        Assert.Equal(["Active", "CompanyId", "EmployeeId", "Name", "Reason", "RecordedAtUtc", "RecordedBy", "UserId", "Version"],
            version.GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.True(version.FindProperty(nameof(EmployeeVersionRow.UserId))!.IsNullable);
        Assert.Single(version.GetDeclaredQueryFilters());
        Assert.All(version.GetProperties().Concat(Entity<EmployeeRow>(context).GetProperties()), property =>
        {
            Assert.Null(property.GetDefaultValueSql());
            Assert.Null(property.FindAnnotation(RelationalAnnotationNames.DefaultValue));
        });
    }

    [Fact]
    public void The_employee_migration_is_registered_pure_DDL_and_its_Down_refuses_first_with_52613()
    {
        using var context = CreateDbContext();
        Assert.Contains("20261219212408_AddEmployees", context.Database.GetMigrations());
        Assert.False(context.Database.HasPendingModelChanges());
        var migration = new AddEmployees();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(["EmployeeVersions", "Employees"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name).Order(StringComparer.Ordinal));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52613", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[organization].[Employees]", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_permission_is_company_wide_and_not_critical()
    {
        Assert.Equal(ErpPermissions.OrganizationEmployeesManage, OrganizationEmployeePermissionManifestV1.Manage);
        Assert.True(ErpPermissions.IsKnown(OrganizationEmployeePermissionManifestV1.Manage));
        Assert.True(ErpPermissions.RequiresCompanyWideScope(OrganizationEmployeePermissionManifestV1.Manage));
        Assert.False(ErpPermissions.IsCritical(OrganizationEmployeePermissionManifestV1.Manage));
        Assert.True(OrganizationEmployeeService.IsCode("SOF-01"));
        Assert.False(OrganizationEmployeeService.IsCode("sof 1"));
    }

    private static IEntityType Entity<T>(OrganizationDbContext context) =>
        context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))
        ?? throw new InvalidOperationException($"{typeof(T).Name} is not mapped.");

    private static OrganizationDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<OrganizationDbContext>()
            .UseSqlServer("Server=model-only;Database=model-only;Trusted_Connection=True;TrustServerCertificate=True")
            .Options, new CompanyContext(), new OrganizationBootstrapWriteScope());
}
