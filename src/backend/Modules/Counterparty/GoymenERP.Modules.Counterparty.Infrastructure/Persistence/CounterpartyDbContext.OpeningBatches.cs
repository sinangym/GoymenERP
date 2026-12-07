using GoymenERP.Modules.Counterparty.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-c (YOL-D51, DEC-MIG-001): one Cari opening file submitted as a hash-bound batch and decided by
/// a separate approver. Status 1 = submitted, 2 = approved (its groups applied in this company), 3 = rejected. Append-only
/// apart from the single decision and the apply outcome; nothing is deleted.
/// </summary>
internal sealed class CounterpartyOpeningBatchRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Status { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public int GroupCount { get; set; }
    public int CreateCount { get; set; }
    public int LinkCount { get; set; }
    public int MapCount { get; set; }
    public int WarningCount { get; set; }
    public string SubmittedBy { get; set; } = string.Empty;
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>The store's refusal code when applying an approved batch stopped; cleared when a later attempt completes.</summary>
    public string? ApplyFailureCode { get; set; }
}

/// <summary>
/// One Cari line of an opening batch with its source identity (DEC-MIG-001), the file's values and the plan: the line's
/// tax number group (<see cref="GroupNumber"/> = the group's first line), the group's action and the party and account the
/// group opens, links or maps. Created and linked identities are derived from the batch and group, so a resumed apply
/// reuses them.
/// </summary>
internal sealed class CounterpartyOpeningBatchLineRow
{
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string SourceSystem { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string? IntegrationCode { get; set; }
    public int PartyKind { get; set; }
    public string LegalName { get; set; } = string.Empty;
    public string? TradeName { get; set; }
    public string? TaxIdentityNumber { get; set; }
    public string? TaxOffice { get; set; }
    public string? ForeignTaxCountryCode { get; set; }
    public string? ForeignTaxNumber { get; set; }
    public PartyRole Roles { get; set; }
    public string? AddressPurpose { get; set; }
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? District { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? CountryCode { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public int GroupNumber { get; set; }

    /// <summary>1 = create, 2 = link, 3 = map (<see cref="Application.Contracts.CounterpartyOpeningBatchActionsV1"/>).</summary>
    public int Action { get; set; }

    public Guid PartyId { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>The warning codes of the line, comma separated (never a refusal).</summary>
    public string? Warnings { get; set; }

    /// <summary>
    /// Set when the batch is rejected, or when an approver excludes the pending line from an approved batch with a reason
    /// (YOL-D55/YOL-D61): the line no longer holds its source record, so a corrected file can carry it again, and an
    /// approved batch never applies it.
    /// </summary>
    public bool Released { get; set; }
}

/// <summary>
/// DEC-MIG-001 (P2-c): the source record a Cari came from, per company: written once, in the transaction that applies its
/// group, and never changed. Later opening slices (P2-e invoices, P2-f cheques) find the Cari through it.
/// </summary>
internal sealed class CounterpartyPartySourceIdentityRow
{
    public Guid CompanyId { get; set; }
    public string SourceSystem { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public Guid PartyId { get; set; }
    public Guid CompanyPartyAccountId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string? IntegrationCode { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class CounterpartyDbContext
{
    /// <summary>
    /// A line's text facts. KIM-D77: a foreign number never comes without a country; the country alone (number unknown) is
    /// allowed.
    /// </summary>
    internal const string OpeningBatchLineTextCheck =
        "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN(LTRIM(RTRIM([LegalName]))) > 0 "
        + "AND ([TaxOffice] IS NULL OR [TaxIdentityNumber] IS NOT NULL) "
        + "AND ([ForeignTaxNumber] IS NULL OR [ForeignTaxCountryCode] IS NOT NULL)";

    /// <summary>The line's text facts as they stood before KIM-D77: both foreign identity columns or neither.</summary>
    internal const string OpeningBatchLineTextPairCheck =
        "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN(LTRIM(RTRIM([LegalName]))) > 0 "
        + "AND ([TaxOffice] IS NULL OR [TaxIdentityNumber] IS NOT NULL) "
        + "AND (([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) "
        + "OR ([ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NOT NULL))";

    /// <summary>A line's identity facts. KIM-D114: the line's roles combine Customer, Supplier and Tolling only (1..7).</summary>
    internal const string OpeningBatchLineIdentityCheck =
        "[LineNumber] > 1 AND [GroupNumber] > 1 AND [GroupNumber] <= [LineNumber] AND [Action] IN (1, 2, 3) "
        + "AND [PartyKind] IN (1, 2) AND [Roles] BETWEEN 1 AND 7 "
        + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [AccountId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>The line's identity facts as they stood before KIM-D114 (the Service flag 8 allowed).</summary>
    internal const string OpeningBatchLineIdentityWithServiceCheck =
        "[LineNumber] > 1 AND [GroupNumber] > 1 AND [GroupNumber] <= [LineNumber] AND [Action] IN (1, 2, 3) "
        + "AND [PartyKind] IN (1, 2) AND [Roles] BETWEEN 1 AND 15 "
        + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [AccountId] <> '00000000-0000-0000-0000-000000000000'";

    internal const string OpeningBatchStateCheck =
        "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [GroupCount] > 0 "
        + "AND [CreateCount] >= 0 AND [LinkCount] >= 0 AND [MapCount] >= 0 AND [WarningCount] >= 0 "
        + "AND [CreateCount] + [LinkCount] + [MapCount] = [GroupCount] AND [GroupCount] <= [LineCount] "
        + "AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) "
        + "AND ([ApplyFailureCode] IS NULL OR [Status] = 2)";

    internal DbSet<CounterpartyOpeningBatchRow> OpeningBatches => Set<CounterpartyOpeningBatchRow>();
    internal DbSet<CounterpartyOpeningBatchLineRow> OpeningBatchLines => Set<CounterpartyOpeningBatchLineRow>();
    internal DbSet<CounterpartyPartySourceIdentityRow> PartySourceIdentities => Set<CounterpartyPartySourceIdentityRow>();

    private void ConfigureOpeningBatches(ModelBuilder model)
    {
        var batch = model.Entity<CounterpartyOpeningBatchRow>();
        batch.ToTable("OpeningBatches", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_OpeningBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpeningBatches_State", OpeningBatchStateCheck);
            table.HasCheckConstraint("CK_OpeningBatches_Text",
                "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        batch.HasKey(x => new { x.CompanyId, x.Id });
        batch.Property(x => x.Id).ValueGeneratedNever();
        batch.Property(x => x.FileName).HasMaxLength(260).IsRequired();
        batch.Property(x => x.ContentSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        batch.Property(x => x.SubmittedBy).HasMaxLength(128).IsRequired();
        batch.Property(x => x.DecidedBy).HasMaxLength(128);
        batch.Property(x => x.DecisionReason).HasMaxLength(1000);
        batch.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        batch.Property(x => x.ApplyFailureCode).HasMaxLength(64).IsUnicode(false);
        batch.Property(x => x.Version).IsConcurrencyToken();
        batch.HasIndex(x => new { x.CompanyId, x.ContentSha256 });
        batch.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        batch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = model.Entity<CounterpartyOpeningBatchLineRow>();
        line.ToTable("OpeningBatchLines", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_OpeningBatchLines_Identity", OpeningBatchLineIdentityCheck);
            table.HasCheckConstraint("CK_OpeningBatchLines_Text", OpeningBatchLineTextCheck);
            table.HasCheckConstraint("CK_OpeningBatchLines_TaxIdentityNumber",
                TaxIdentityNumberFormatSql("TaxIdentityNumber", nullable: true));
        });
        line.HasKey(x => new { x.CompanyId, x.BatchId, x.LineNumber });
        line.Property(x => x.SourceSystem).HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        line.Property(x => x.SourceId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        line.Property(x => x.IntegrationCode).HasMaxLength(128);
        line.Property(x => x.LegalName).HasMaxLength(250).IsRequired();
        line.Property(x => x.TradeName).HasMaxLength(200);
        line.Property(x => x.TaxIdentityNumber).HasMaxLength(11).IsUnicode(false);
        line.Property(x => x.TaxOffice).HasMaxLength(100);
        line.Property(x => x.ForeignTaxCountryCode).HasMaxLength(2).IsUnicode(false).IsFixedLength();
        line.Property(x => x.ForeignTaxNumber).HasMaxLength(50);
        line.Property(x => x.Roles).HasConversion<int>();
        line.Property(x => x.AddressPurpose).HasMaxLength(32).IsUnicode(false);
        line.Property(x => x.AddressLine1).HasMaxLength(250);
        line.Property(x => x.AddressLine2).HasMaxLength(250);
        line.Property(x => x.District).HasMaxLength(100);
        line.Property(x => x.City).HasMaxLength(100);
        line.Property(x => x.PostalCode).HasMaxLength(20);
        line.Property(x => x.CountryCode).HasMaxLength(2).IsUnicode(false).IsFixedLength();
        line.Property(x => x.Phone).HasMaxLength(32);
        line.Property(x => x.Email).HasMaxLength(254);
        line.Property(x => x.Warnings).HasMaxLength(400).IsUnicode(false);
        // DEC-MIG-001: a source record enters a company once, whichever waiting or approved batch carries it; released
        // lines (a rejected batch, an excluded line) no longer hold it.
        line.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId }).IsUnique().HasFilter("[Released] = 0")
            .HasDatabaseName("UX_OpeningBatchLines_ActiveSource");
        line.HasIndex(x => new { x.CompanyId, x.BatchId, x.GroupNumber });
        line.HasOne<CounterpartyOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var source = model.Entity<CounterpartyPartySourceIdentityRow>();
        source.ToTable("PartySourceIdentities", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartySourceIdentities_Text",
                "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 "
                + "AND [LineNumber] > 1");
        });
        source.HasKey(x => new { x.CompanyId, x.SourceSystem, x.SourceId });
        source.Property(x => x.SourceSystem).HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2")
            .IsRequired();
        source.Property(x => x.SourceId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        source.Property(x => x.IntegrationCode).HasMaxLength(128);
        source.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        source.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        source.HasIndex(x => new { x.CompanyId, x.BatchId, x.LineNumber }).IsUnique();
        source.HasIndex(x => new { x.CompanyId, x.CompanyPartyAccountId });
        source.HasOne<CompanyPartyAccount>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CompanyPartyAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        source.HasOne<CounterpartyOpeningBatchLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BatchId, x.LineNumber })
            .OnDelete(DeleteBehavior.Restrict);
        source.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static readonly string[] MutableOpeningBatchProperties =
    [
        nameof(CounterpartyOpeningBatchRow.Status),
        nameof(CounterpartyOpeningBatchRow.DecidedBy),
        nameof(CounterpartyOpeningBatchRow.DecidedAtUtc),
        nameof(CounterpartyOpeningBatchRow.DecisionReason),
        nameof(CounterpartyOpeningBatchRow.Version),
        nameof(CounterpartyOpeningBatchRow.ApplyFailureCode),
    ];

    /// <summary>
    /// P2-c (YOL-D51, DEC-MIG-001): the opening batch tables are written in the active company only and never deleted. A
    /// batch changes only its decision, version and apply outcome; a line only becomes released, once; a recorded source
    /// identity never changes.
    /// </summary>
    private void GuardOpeningBatches()
    {
        foreach (var entry in ChangeTracker.Entries<CounterpartyOpeningBatchRow>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (entry.State == EntityState.Added)
            {
                if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId || entry.Entity.Status != 1
                    || entry.Entity.Version != 1)
                    throw new InvalidOperationException("Cari açılış partisi yalnız etkin şirkette, gönderilmiş ve ilk sürümle eklenir.");
                continue;
            }

            if (entry.State != EntityState.Modified || !companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId
                || entry.Properties.Any(property => property.IsModified
                    && !MutableOpeningBatchProperties.Contains(property.Metadata.Name, StringComparer.Ordinal)))
                throw new InvalidOperationException("Cari açılış partisi silinmez; yalnız kararı ve uygulama sonucu değişir.");
        }

        foreach (var entry in ChangeTracker.Entries<CounterpartyOpeningBatchLineRow>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (entry.State == EntityState.Added)
            {
                if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId || entry.Entity.Released)
                    throw new InvalidOperationException("Cari açılış satırı yalnız etkin şirkette ve serbest bırakılmamış eklenir.");
                continue;
            }

            if (entry.State != EntityState.Modified || !companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId
                || entry.Property(x => x.Released).OriginalValue || !entry.Entity.Released
                || entry.Properties.Any(property => property.IsModified
                    && property.Metadata.Name != nameof(CounterpartyOpeningBatchLineRow.Released)))
                throw new InvalidOperationException("Cari açılış satırı silinmez; yalnız bir kez serbest bırakılır.");
        }

        foreach (var entry in ChangeTracker.Entries<CounterpartyPartySourceIdentityRow>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (entry.State != EntityState.Added || !companyContext.IsResolved
                || entry.Entity.CompanyId != companyContext.CompanyId)
                throw new InvalidOperationException("Cari kaynak kimliği yalnız etkin şirkette eklenir ve değişmez.");
        }
    }
}
