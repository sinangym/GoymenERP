using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Domain.Locations;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D146, FNS-D153 (YOL-D72): the company's fixed asset cards. Both tables carry the company inside their key and
/// the company query filter and are insert-only (the context write guard refuses an update or delete of a company-owned
/// record). The number is unique per company and so is its sequence; a version's location is a location of the same company
/// (composite foreign key on the location's alternate key). The version primary key is the concurrency fence. No
/// depreciation, book value or ledger column exists (YOL-D3); the optional acquisition amount is text with its money
/// profile snapshot (Sinan #1189 7874116494). Nothing is seeded.
/// </summary>
public sealed partial class OrganizationDbContext
{
    internal const string FixedAssetStatusCheck = "[Status] IN ('InUse','Faulty','Disposed')";
    internal const string FixedAssetNumberCheck =
        "[Sequence] BETWEEN 1 AND 999999 AND LEN([Number]) = 10 AND LEFT([Number], 4) = 'DMB-' "
        + "AND RIGHT([Number], 6) NOT LIKE '%[^0-9]%' AND TRY_CAST(RIGHT([Number], 6) AS int) = [Sequence]";

    /// <summary>The acquisition amount, its currency and its money profile snapshot are all present or all absent; an amount
    /// is a positive plain decimal text and needs its date.</summary>
    internal const string FixedAssetAcquisitionCheck =
        "([AcquisitionAmountText] IS NULL AND [AcquisitionCurrencyId] IS NULL AND [AcquisitionCurrencyCode] IS NULL "
        + "AND [MoneyProfileId] IS NULL AND [MoneyProfileVersion] IS NULL) OR ([AcquisitionAmountText] IS NOT NULL "
        + "AND [AcquisitionCurrencyId] IS NOT NULL AND [AcquisitionCurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN([AcquisitionCurrencyCode]) = 3 AND [MoneyProfileId] IS NOT NULL AND [MoneyProfileVersion] > 0 "
        + "AND [AcquiredOn] IS NOT NULL AND LEN([AcquisitionAmountText]) BETWEEN 1 AND 64 "
        + "AND [AcquisitionAmountText] NOT LIKE '%[^0-9.]%' AND LEFT([AcquisitionAmountText], 1) <> '.' "
        + "AND RIGHT([AcquisitionAmountText], 1) <> '.' "
        + "AND LEN([AcquisitionAmountText]) - LEN(REPLACE([AcquisitionAmountText], '.', '')) <= 1 "
        + "AND [AcquisitionAmountText] LIKE '%[1-9]%')";

    internal DbSet<FixedAssetRow> FixedAssets => Set<FixedAssetRow>();

    internal DbSet<FixedAssetVersionRow> FixedAssetVersions => Set<FixedAssetVersionRow>();

    private void ConfigureFixedAssets(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";
        const string binaryCollation = "Latin1_General_100_BIN2";

        var card = modelBuilder.Entity<FixedAssetRow>();
        card.ToTable("FixedAssets", "organization", table =>
        {
            table.HasCheckConstraint("CK_FixedAssets_Identity", $"[CompanyId] <> {emptyGuid} AND [Id] <> {emptyGuid}");
            table.HasCheckConstraint("CK_FixedAssets_Number", FixedAssetNumberCheck);
            table.HasCheckConstraint("CK_FixedAssets_Created", "LEN(LTRIM(RTRIM([CreatedBy]))) > 0");
        });
        card.HasKey(x => new { x.CompanyId, x.Id });
        card.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
        card.HasIndex(x => new { x.CompanyId, x.Sequence }).IsUnique();
        card.Property(x => x.Number).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        card.Property(x => x.CreatedBy).HasMaxLength(128);
        card.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var version = modelBuilder.Entity<FixedAssetVersionRow>();
        version.ToTable("FixedAssetVersions", "organization", table =>
        {
            table.HasCheckConstraint("CK_FixedAssetVersions_Identity",
                $"[CompanyId] <> {emptyGuid} AND [FixedAssetId] <> {emptyGuid} AND [LocationId] <> {emptyGuid} "
                + $"AND ([ClassId] IS NULL OR [ClassId] <> {emptyGuid}) AND [Version] > 0");
            table.HasCheckConstraint("CK_FixedAssetVersions_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
            table.HasCheckConstraint("CK_FixedAssetVersions_Status", FixedAssetStatusCheck);
            table.HasCheckConstraint("CK_FixedAssetVersions_Optional",
                "([Custodian] IS NULL OR LEN(LTRIM(RTRIM([Custodian]))) > 0) "
                + "AND ([SerialNumber] IS NULL OR LEN(LTRIM(RTRIM([SerialNumber]))) > 0) "
                + "AND ([MikroCode] IS NULL OR LEN(LTRIM(RTRIM([MikroCode]))) > 0)");
            table.HasCheckConstraint("CK_FixedAssetVersions_Acquisition", FixedAssetAcquisitionCheck);
            table.HasCheckConstraint("CK_FixedAssetVersions_Recorded",
                "LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        });
        version.HasKey(x => new { x.CompanyId, x.FixedAssetId, x.Version });
        version.Property(x => x.Version).ValueGeneratedNever();
        version.Property(x => x.Name).HasMaxLength(OrganizationFixedAssetInputLimitsV1.NameMaximumLength);
        version.Property(x => x.Custodian).HasMaxLength(OrganizationFixedAssetInputLimitsV1.CustodianMaximumLength);
        version.Property(x => x.SerialNumber).HasMaxLength(OrganizationFixedAssetInputLimitsV1.SerialNumberMaximumLength);
        version.Property(x => x.MikroCode).HasMaxLength(OrganizationFixedAssetInputLimitsV1.MikroCodeMaximumLength);
        version.Property(x => x.Status).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        version.Property(x => x.AcquisitionAmountText).HasMaxLength(OrganizationFixedAssetAcquisitionV1.AmountMaximumLength)
            .IsUnicode(false).UseCollation(binaryCollation);
        version.Property(x => x.AcquisitionCurrencyCode).HasMaxLength(3).IsUnicode(false).UseCollation(binaryCollation);
        version.Property(x => x.RecordedBy).HasMaxLength(128);
        version.Property(x => x.Reason).HasMaxLength(OrganizationFixedAssetInputLimitsV1.ReasonMaximumLength);
        version.HasIndex(x => new { x.CompanyId, x.LocationId });
        version.HasOne<FixedAssetRow>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FixedAssetId })
            .OnDelete(DeleteBehavior.Restrict);
        version.HasOne<Location>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.LocationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        version.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
