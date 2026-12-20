using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D145 (YOL-D72): the company's two-level cost centers (department → line/plant). Both tables carry the company
/// inside their key and the company query filter; rows are insert-only. The code is unique within the company (binary
/// collation) and immutable; a line's parent is a department of the same company (composite foreign key) and a department has
/// no parent (check). The version primary key on (company, entry, version) is the concurrency fence. Nothing is seeded.
/// </summary>
public sealed partial class SettingsDbContext
{
    internal const string CostCenterLevelCheck =
        "[Level] IN ('" + SettingsCostCenterLevelsV1.DepartmentCode + "','" + SettingsCostCenterLevelsV1.LineCode + "')";

    internal const string CostCenterParentCheck =
        "([Level] = '" + SettingsCostCenterLevelsV1.DepartmentCode + "' AND [ParentEntryId] IS NULL) OR ([Level] = '"
        + SettingsCostCenterLevelsV1.LineCode + "' AND [ParentEntryId] IS NOT NULL AND [ParentEntryId] <> [EntryId])";

    /// <summary>
    /// A department carries one of the seven FNS-D145 kinds; a line carries none (it is its department's). The explicit
    /// <c>IS NOT NULL</c> matters: a CHECK passes when its predicate is UNKNOWN, and <c>NULL IN (…)</c> is UNKNOWN.
    /// </summary>
    internal static readonly string CostCenterDepartmentKindCheck =
        "([Level] = '" + SettingsCostCenterLevelsV1.DepartmentCode + "' AND [DepartmentKind] IS NOT NULL AND [DepartmentKind] IN ("
        + string.Join(",", SettingsCostCenterDepartmentKindsV1.All.Select(kind => "'" + kind + "'")) + ")) OR ([Level] = '"
        + SettingsCostCenterLevelsV1.LineCode + "' AND [DepartmentKind] IS NULL)";

    internal DbSet<CostCenterRow> CostCenters => Set<CostCenterRow>();

    internal DbSet<CostCenterVersionRow> CostCenterVersions => Set<CostCenterVersionRow>();

    private void ConfigureCostCenters(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";
        const string binaryCollation = "Latin1_General_100_BIN2";

        var entry = modelBuilder.Entity<CostCenterRow>();
        entry.ToTable("CostCenters", Schema, table =>
        {
            table.HasCheckConstraint("CK_SettingsCostCenters_Identity",
                $"[CompanyId] <> {emptyGuid} AND [EntryId] <> {emptyGuid}");
            table.HasCheckConstraint("CK_SettingsCostCenters_Level", CostCenterLevelCheck);
            table.HasCheckConstraint("CK_SettingsCostCenters_Parent", CostCenterParentCheck);
            table.HasCheckConstraint("CK_SettingsCostCenters_DepartmentKind", CostCenterDepartmentKindCheck);
            table.HasCheckConstraint("CK_SettingsCostCenters_Code", ReferenceListCodeCheck);
            table.HasCheckConstraint("CK_SettingsCostCenters_Created", "LEN(LTRIM(RTRIM([CreatedBy]))) > 0");
        });
        entry.HasKey(x => new { x.CompanyId, x.EntryId });
        entry.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        entry.HasIndex(x => new { x.CompanyId, x.ParentEntryId });
        entry.Property(x => x.Level).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        entry.Property(x => x.DepartmentKind).HasMaxLength(32).IsUnicode(false).UseCollation(binaryCollation);
        entry.Property(x => x.Code).HasMaxLength(SettingsReferenceListInputLimitsV1.CodeMaximumLength).IsUnicode(false)
            .UseCollation(binaryCollation);
        entry.Property(x => x.CreatedBy).HasMaxLength(128);
        entry.HasOne<CostCenterRow>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ParentEntryId })
            .OnDelete(DeleteBehavior.Restrict);
        entry.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);

        var version = modelBuilder.Entity<CostCenterVersionRow>();
        version.ToTable("CostCenterVersions", Schema, table =>
        {
            table.HasCheckConstraint("CK_SettingsCostCenterVersions_Identity",
                $"[CompanyId] <> {emptyGuid} AND [EntryId] <> {emptyGuid} AND [Version] > 0");
            table.HasCheckConstraint("CK_SettingsCostCenterVersions_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
            table.HasCheckConstraint("CK_SettingsCostCenterVersions_Recorded",
                "LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        });
        version.HasKey(x => new { x.CompanyId, x.EntryId, x.Version });
        version.Property(x => x.Version).ValueGeneratedNever();
        version.Property(x => x.Name).HasMaxLength(SettingsReferenceListInputLimitsV1.NameMaximumLength);
        version.Property(x => x.RecordedBy).HasMaxLength(128);
        version.Property(x => x.Reason).HasMaxLength(SettingsReferenceListInputLimitsV1.ReasonMaximumLength);
        version.HasOne<CostCenterRow>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.EntryId })
            .OnDelete(DeleteBehavior.Restrict);
        version.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
    }
}
