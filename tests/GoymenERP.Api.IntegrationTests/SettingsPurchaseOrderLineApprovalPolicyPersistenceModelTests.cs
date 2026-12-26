using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SettingsPurchaseOrderLineApprovalPolicyPersistenceModelTests
{
    [Fact]
    public void Line_approval_policy_migration_is_DDL_without_seed_and_Down_refuses_before_any_history_is_dropped()
    {
        using var context = Context();
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Contains(context.Database.GetMigrations(), name => name.EndsWith("_AddPurchaseOrderLineApprovalPolicies", StringComparison.Ordinal));
        var migration = new AddPurchaseOrderLineApprovalPolicies();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation or InsertDataOperation or UpdateDataOperation or DeleteDataOperation);
        Assert.Equal(["PurchaseOrderLineApprovalPolicies", "PurchaseOrderLineApprovalDepartments"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(operation => operation.Name));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52669", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[settings].[PurchaseOrderLineApprovalPolicies]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void Line_approval_policy_is_company_keyed_exact_precision_filtered_and_has_no_automatic_values()
    {
        using var context = Context();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseOrderLineApprovalPolicyRow))!;
        Assert.Equal(("settings", "PurchaseOrderLineApprovalPolicies"), (entity.GetSchema(), entity.GetTableName()));
        Assert.Equal(["CompanyId", "Version"], entity.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(entity.GetDeclaredQueryFilters());
        Assert.Equal(4, entity.GetCheckConstraints().Count());
        Assert.Equal(SettingsDbContext.PurchaseOrderLineApprovalEnabledCheck,
            entity.GetCheckConstraints().Single(x => x.Name == "CK_PurchaseOrderLineApprovalPolicies_Enabled").Sql);
        Assert.Equal(SettingsDbContext.PurchaseOrderLineApprovalIdentityCheck,
            entity.GetCheckConstraints().Single(x => x.Name == "CK_PurchaseOrderLineApprovalPolicies_Identity").Sql);
        Assert.Equal(SettingsDbContext.PurchaseOrderLineApprovalValuesCheck,
            entity.GetCheckConstraints().Single(x => x.Name == "CK_PurchaseOrderLineApprovalPolicies_Values").Sql);
        Assert.Equal(SettingsDbContext.PurchaseOrderLineApprovalPublicationCheck,
            entity.GetCheckConstraints().Single(x => x.Name == "CK_PurchaseOrderLineApprovalPolicies_Publication").Sql);
        foreach (var name in new[] { "DepartmentLimit", "InvestmentUpperLimit" })
        {
            var property = entity.FindProperty(name)!;
            Assert.Equal((18, 2, true), (property.GetPrecision(), property.GetScale(), property.IsNullable));
            Assert.Null(property.FindAnnotation(RelationalAnnotationNames.DefaultValue));
            Assert.Null(property.FindAnnotation(RelationalAnnotationNames.DefaultValueSql));
        }

        var department = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseOrderLineApprovalDepartmentRow))!;
        Assert.Equal(["CompanyId", "Version", "DepartmentId"], department.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(department.GetDeclaredQueryFilters());
        Assert.Equal(SettingsDbContext.PurchaseOrderLineApprovalDepartmentCheck, Assert.Single(department.GetCheckConstraints()).Sql);
        Assert.Equal(DeleteBehavior.Restrict, Assert.Single(department.GetForeignKeys()).DeleteBehavior);
    }

    [Fact]
    public void A_published_line_approval_version_cannot_be_rewritten_or_deleted_even_before_opening_a_database()
    {
        using var context = Context();
        var row = new PurchaseOrderLineApprovalPolicyRow { CompanyId = TestCompanyIds.CompanyA, Version = 1,
            PolicyId = Guid.NewGuid(), PublishedBy = "SENTETIK",
            PublishedAtUtc = DateTimeOffset.UtcNow, Reason = "SENTETIK" };
        context.Attach(row);
        row.Enabled = true;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        context.ChangeTracker.Clear();
        context.Attach(row); context.Remove(row);
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        context.ChangeTracker.Clear();
        var department = new PurchaseOrderLineApprovalDepartmentRow { CompanyId = TestCompanyIds.CompanyA, Version = 1, DepartmentId = Guid.NewGuid(), Name = "SENTETIK" };
        context.Attach(department); department.ResponsibleUserId = Guid.NewGuid();
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    private static SettingsDbContext Context()
    {
        var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
        return new(new DbContextOptionsBuilder<SettingsDbContext>()
            .UseSqlServer("Server=invalid;Database=SENTETIK;Integrated Security=true;TrustServerCertificate=true").Options, company);
    }
}
