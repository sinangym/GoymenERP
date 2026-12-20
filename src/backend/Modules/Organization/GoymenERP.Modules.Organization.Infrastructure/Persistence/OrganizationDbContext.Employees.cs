using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D142 (Sinan #1189 7874130749): the company's minimal employee list (code, name, optional ERP user link,
/// active). Both tables carry the company in their key and the company query filter and are insert-only (the context write
/// guard refuses updates and deletes of company-owned records). The code is unique per company and immutable. Nothing is
/// seeded; only SENTETIK data appears in tests.
/// </summary>
public sealed partial class OrganizationDbContext
{
    internal const string EmployeeCodeCheck =
        "LEN([Code]) BETWEEN 1 AND 32 AND [Code] NOT LIKE '%[^A-Z0-9._-]%' AND LEFT([Code], 1) LIKE '[A-Z0-9]'";

    internal DbSet<EmployeeRow> Employees => Set<EmployeeRow>();

    internal DbSet<EmployeeVersionRow> EmployeeVersions => Set<EmployeeVersionRow>();

    private void ConfigureEmployees(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";
        const string binaryCollation = "Latin1_General_100_BIN2";

        var employee = modelBuilder.Entity<EmployeeRow>();
        employee.ToTable("Employees", "organization", table =>
        {
            table.HasCheckConstraint("CK_Employees_Identity", $"[CompanyId] <> {emptyGuid} AND [Id] <> {emptyGuid}");
            table.HasCheckConstraint("CK_Employees_Code", EmployeeCodeCheck);
            table.HasCheckConstraint("CK_Employees_Created", "LEN(LTRIM(RTRIM([CreatedBy]))) > 0");
        });
        employee.HasKey(x => new { x.CompanyId, x.Id });
        employee.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        employee.Property(x => x.Code).HasMaxLength(OrganizationEmployeeInputLimitsV1.CodeMaximumLength).IsUnicode(false)
            .UseCollation(binaryCollation);
        employee.Property(x => x.CreatedBy).HasMaxLength(128);
        employee.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var version = modelBuilder.Entity<EmployeeVersionRow>();
        version.ToTable("EmployeeVersions", "organization", table =>
        {
            table.HasCheckConstraint("CK_EmployeeVersions_Identity",
                $"[CompanyId] <> {emptyGuid} AND [EmployeeId] <> {emptyGuid} AND ([UserId] IS NULL OR [UserId] <> {emptyGuid}) "
                + "AND [Version] > 0");
            table.HasCheckConstraint("CK_EmployeeVersions_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
            table.HasCheckConstraint("CK_EmployeeVersions_Recorded",
                "LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        });
        version.HasKey(x => new { x.CompanyId, x.EmployeeId, x.Version });
        version.Property(x => x.Version).ValueGeneratedNever();
        version.Property(x => x.Name).HasMaxLength(OrganizationEmployeeInputLimitsV1.NameMaximumLength);
        version.Property(x => x.RecordedBy).HasMaxLength(128);
        version.Property(x => x.Reason).HasMaxLength(OrganizationEmployeeInputLimitsV1.ReasonMaximumLength);
        version.HasIndex(x => new { x.CompanyId, x.UserId });
        version.HasOne<EmployeeRow>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);
        version.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
