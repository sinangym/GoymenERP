using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// YOL-D151: the purpose chosen once per Mikro stock code for the opening (FNS-D149's two purchase purposes). One row per
/// code (company scoped); a change rewrites the row under its version. The account is never stored here: it comes from the
/// active posting account mapping when the gate compares.
/// </summary>
internal sealed class AccountingOpeningStockPurposeRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public string MikroCode { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public long Version { get; set; }
    public Guid ChosenByUserId { get; set; }
    public DateTimeOffset ChosenAtUtc { get; set; }
}

/// <summary>
/// YOL-D151 proje rule (1): every choice and change of a code's purpose, kept in its own append-only table (never
/// read back from audit). The opening approval refuses anyone listed here; a change after the draft makes it stale.
/// </summary>
internal sealed class AccountingOpeningStockPurposeChangeRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public string MikroCode { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string? PreviousPurpose { get; set; }
    public long Version { get; set; }
    public Guid ChosenByUserId { get; set; }
    public DateTimeOffset ChosenAtUtc { get; set; }
}

public sealed partial class AccountingDbContext
{
    private const string PurposeValues = "(N'" + AccountingOpeningStockPurposesV1.ProductionInput + "', N'"
        + AccountingOpeningStockPurposesV1.Resale + "')";

    internal const string OpeningStockPurposeCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([MikroCode]) > 0 "
        + "AND [MikroCode] = LTRIM(RTRIM([MikroCode])) "
        + "AND [Purpose] IN " + PurposeValues + " "
        + "AND [Version] >= 1 AND [ChosenByUserId] <> '00000000-0000-0000-0000-000000000000'";

    internal const string OpeningStockPurposeChangeCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN([MikroCode]) > 0 AND [MikroCode] = LTRIM(RTRIM([MikroCode])) "
        + "AND [Purpose] IN " + PurposeValues + " "
        + "AND ([PreviousPurpose] IS NULL OR ([PreviousPurpose] IN " + PurposeValues + " AND [PreviousPurpose] <> [Purpose])) "
        + "AND [Version] >= 1 AND [ChosenByUserId] <> '00000000-0000-0000-0000-000000000000'";

    internal DbSet<AccountingOpeningStockPurposeRow> OpeningStockPurposes => Set<AccountingOpeningStockPurposeRow>();

    internal DbSet<AccountingOpeningStockPurposeChangeRow> OpeningStockPurposeChanges => Set<AccountingOpeningStockPurposeChangeRow>();

    private void ConfigureOpeningStockPurposes(ModelBuilder model)
    {
        var entity = model.Entity<AccountingOpeningStockPurposeRow>();
        entity.ToTable("OpeningStockPurposes", Schema, table =>
            table.HasCheckConstraint("CK_OpeningStockPurposes_Values", OpeningStockPurposeCheck));
        entity.HasKey(x => new { x.CompanyId, x.MikroCode });
        entity.Property(x => x.MikroCode).HasMaxLength(AccountingOpeningStockPurposesV1.MaximumMikroCodeLength)
            .UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Purpose).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var change = model.Entity<AccountingOpeningStockPurposeChangeRow>();
        change.ToTable("OpeningStockPurposeChanges", Schema, table =>
            table.HasCheckConstraint("CK_OpeningStockPurposeChanges_Values", OpeningStockPurposeChangeCheck));
        change.HasKey(x => new { x.CompanyId, x.Id });
        change.Property(x => x.Id).ValueGeneratedNever();
        change.Property(x => x.MikroCode).HasMaxLength(AccountingOpeningStockPurposesV1.MaximumMikroCodeLength)
            .UseCollation(IdentityCollation).IsRequired();
        change.Property(x => x.Purpose).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        change.Property(x => x.PreviousPurpose).HasMaxLength(32).UseCollation(IdentityCollation);
        // One history row per code version, under any race.
        change.HasIndex(x => new { x.CompanyId, x.MikroCode, x.Version }).IsUnique()
            .HasDatabaseName("UX_OpeningStockPurposeChanges_CodeVersion");
        change.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        change.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
