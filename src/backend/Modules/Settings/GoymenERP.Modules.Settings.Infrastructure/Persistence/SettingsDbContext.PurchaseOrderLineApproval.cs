using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

internal sealed class PurchaseOrderLineApprovalPolicyRow
{
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid PolicyId { get; set; }
    public bool Enabled { get; set; }
    public decimal? DepartmentLimit { get; set; }
    public decimal? InvestmentUpperLimit { get; set; }
    public Guid? SecondManagerUserId { get; set; }
    public string PublishedBy { get; set; } = string.Empty;
    public DateTimeOffset PublishedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<PurchaseOrderLineApprovalDepartmentRow> Departments { get; set; } = [];
}

/// <summary>One department of one policy version; a later version repeats the departments it keeps.</summary>
internal sealed class PurchaseOrderLineApprovalDepartmentRow
{
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid DepartmentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? ResponsibleUserId { get; set; }
}

public sealed partial class SettingsDbContext
{
    internal const string PurchaseOrderLineApprovalIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PolicyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0";
    internal const string PurchaseOrderLineApprovalValuesCheck =
        "([DepartmentLimit] IS NULL OR [DepartmentLimit] >= 0) AND ([InvestmentUpperLimit] IS NULL OR [InvestmentUpperLimit] >= 0) "
        + "AND ([SecondManagerUserId] IS NULL OR [SecondManagerUserId] <> '00000000-0000-0000-0000-000000000000')";
    internal const string PurchaseOrderLineApprovalEnabledCheck =
        "[Enabled] = 0 OR ([DepartmentLimit] IS NOT NULL AND [InvestmentUpperLimit] IS NOT NULL AND [SecondManagerUserId] IS NOT NULL)";
    internal const string PurchaseOrderLineApprovalPublicationCheck =
        "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0";
    internal const string PurchaseOrderLineApprovalDepartmentCheck =
        "[DepartmentId] <> '00000000-0000-0000-0000-000000000000' AND LEN(LTRIM(RTRIM([Name]))) > 0 "
        + "AND ([ResponsibleUserId] IS NULL OR [ResponsibleUserId] <> '00000000-0000-0000-0000-000000000000')";

    internal DbSet<PurchaseOrderLineApprovalPolicyRow> PurchaseOrderLineApprovalPolicies => Set<PurchaseOrderLineApprovalPolicyRow>();

    private void ConfigurePurchaseOrderLineApprovalPolicies(ModelBuilder modelBuilder)
    {
        var row = modelBuilder.Entity<PurchaseOrderLineApprovalPolicyRow>();
        row.ToTable("PurchaseOrderLineApprovalPolicies", Schema, table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Identity", PurchaseOrderLineApprovalIdentityCheck);
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Values", PurchaseOrderLineApprovalValuesCheck);
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Enabled", PurchaseOrderLineApprovalEnabledCheck);
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Publication", PurchaseOrderLineApprovalPublicationCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.Version });
        row.HasIndex(x => new { x.CompanyId, x.PolicyId }).IsUnique();
        row.Property(x => x.DepartmentLimit).HasPrecision(18, 2);
        row.Property(x => x.InvestmentUpperLimit).HasPrecision(18, 2);
        row.Property(x => x.PublishedBy).HasMaxLength(128);
        row.Property(x => x.Reason).HasMaxLength(4000);
        row.HasMany(x => x.Departments).WithOne().HasForeignKey(x => new { x.CompanyId, x.Version }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);

        var department = modelBuilder.Entity<PurchaseOrderLineApprovalDepartmentRow>();
        department.ToTable("PurchaseOrderLineApprovalDepartments", Schema,
            table => table.HasCheckConstraint("CK_PurchaseOrderLineApprovalDepartments_Department", PurchaseOrderLineApprovalDepartmentCheck));
        department.HasKey(x => new { x.CompanyId, x.Version, x.DepartmentId });
        department.HasIndex(x => new { x.CompanyId, x.Version, x.Name }).IsUnique();
        department.Property(x => x.Name).HasMaxLength(100);
        department.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
    }
}
