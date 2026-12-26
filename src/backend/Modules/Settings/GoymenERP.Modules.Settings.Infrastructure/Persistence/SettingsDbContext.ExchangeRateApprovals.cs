using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// The one immutable decision on a manual rate record (primary key: the record, so two decisions can never both be written). It keeps
/// the rate it replaced and the published duty it was given under.
/// </summary>
internal sealed class ExchangeRateApprovalRow
{
    public Guid CompanyId { get; set; }
    public Guid RecordId { get; set; }
    public DateOnly Date { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string Decision { get; set; } = string.Empty;
    public string Duty { get; set; } = string.Empty;
    public long DutiesVersion { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public string DecidedBy { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string? Reason { get; set; }
    public decimal NewRate { get; set; }
    public decimal? PreviousRate { get; set; }
    public string? PreviousProvenance { get; set; }
    public Guid? PreviousRecordId { get; set; }
}

/// <summary>FNS-D283: the one immutable decision on a manual full/half-day mark, given under the same duties as a manual rate's.</summary>
internal sealed class ExchangeRateHalfDayApprovalRow
{
    public Guid CompanyId { get; set; }
    public Guid RecordId { get; set; }
    public DateOnly Date { get; set; }
    public string Decision { get; set; } = string.Empty;
    public string Duty { get; set; } = string.Empty;
    public long DutiesVersion { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public string DecidedBy { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string? Reason { get; set; }
    public string PreviousState { get; set; } = string.Empty;
    public string NewState { get; set; } = string.Empty;
}

/// <summary>One immutable version of who holds the exchange-rate approval duties. No row: nobody, and no manual rate is used.</summary>
internal sealed class ExchangeRateApprovalDutiesRow
{
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid FinanceApproverUserId { get; set; }
    public Guid GeneralApproverUserId { get; set; }
    public Guid SecondManagerUserId { get; set; }
    public string PublishedBy { get; set; } = string.Empty;
    public DateTimeOffset PublishedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;

    /// <summary>The last day (Europe/Istanbul) of a temporary assignment; null = permanent.</summary>
    public DateOnly? TemporaryUntil { get; set; }

    /// <summary>Who started the approved setup or recovery behind this version (FNS-D298); null = published by the general duty's person.</summary>
    public string? ProposedBy { get; set; }
}

/// <summary>FNS-D298: one started first setup or recovery of the duties and its one decision. Undecided: nothing is in force from it.</summary>
internal sealed class ExchangeRateDutiesSetupRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public long BaseVersion { get; set; }
    public Guid FinanceApproverUserId { get; set; }
    public Guid GeneralApproverUserId { get; set; }
    public Guid SecondManagerUserId { get; set; }
    public string StartedBy { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? Decision { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
}

public sealed partial class SettingsDbContext
{
    internal DbSet<ExchangeRateApprovalRow> ExchangeRateApprovals => Set<ExchangeRateApprovalRow>();

    internal DbSet<ExchangeRateHalfDayApprovalRow> ExchangeRateHalfDayApprovals => Set<ExchangeRateHalfDayApprovalRow>();

    internal DbSet<ExchangeRateApprovalDutiesRow> ExchangeRateApprovalDuties => Set<ExchangeRateApprovalDutiesRow>();

    internal DbSet<ExchangeRateDutiesSetupRow> ExchangeRateDutiesSetups => Set<ExchangeRateDutiesSetupRow>();

    private void ConfigureExchangeRateApprovals(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";
        const string binaryCollation = "Latin1_General_100_BIN2";

        var duties = modelBuilder.Entity<ExchangeRateApprovalDutiesRow>();
        duties.ToTable("ExchangeRateApprovalDuties", Schema, table =>
        {
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovalDuties_Identity", $"[CompanyId] <> {emptyGuid} AND [Version] > 0");
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovalDuties_People",
                $"[FinanceApproverUserId] <> {emptyGuid} AND [GeneralApproverUserId] <> {emptyGuid} AND [SecondManagerUserId] <> {emptyGuid}");
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovalDuties_Publication",
                "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0");
            // There is always a permanent version to return to.
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovalDuties_Temporary", "[TemporaryUntil] IS NULL OR [Version] > 1");
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovalDuties_Proposer",
                "[ProposedBy] IS NULL OR (LEN(LTRIM(RTRIM([ProposedBy]))) > 0 AND [ProposedBy] <> [PublishedBy] AND [TemporaryUntil] IS NULL)");
        });
        duties.HasKey(x => new { x.CompanyId, x.Version });
        duties.Property(x => x.PublishedBy).HasMaxLength(128);
        duties.Property(x => x.ProposedBy).HasMaxLength(128);
        duties.Property(x => x.Reason).HasMaxLength(1000);
        duties.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);

        var setup = modelBuilder.Entity<ExchangeRateDutiesSetupRow>();
        setup.ToTable("ExchangeRateDutiesSetups", Schema, table =>
        {
            table.HasCheckConstraint("CK_SettingsExchangeRateDutiesSetups_Identity",
                $"[CompanyId] <> {emptyGuid} AND [Id] <> {emptyGuid} AND (([Kind] = 'Initial' AND [BaseVersion] = 0) OR ([Kind] = 'Recovery' AND [BaseVersion] > 0))");
            table.HasCheckConstraint("CK_SettingsExchangeRateDutiesSetups_People",
                $"[FinanceApproverUserId] <> {emptyGuid} AND [GeneralApproverUserId] <> {emptyGuid} AND [SecondManagerUserId] <> {emptyGuid} "
                + "AND [StartedBy] <> CONVERT(nvarchar(36), [FinanceApproverUserId]) AND [StartedBy] <> CONVERT(nvarchar(36), [GeneralApproverUserId])");
            table.HasCheckConstraint("CK_SettingsExchangeRateDutiesSetups_Start",
                "LEN(LTRIM(RTRIM([StartedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[StartedAtUtc]) = 0");
            // The second line of defence: whatever the service does, nobody approves what they started or are named in.
            table.HasCheckConstraint("CK_SettingsExchangeRateDutiesSetups_Decision",
                "([Decision] IS NULL AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Decision] IS NOT NULL "
                + "AND [DecidedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([DecidedBy]))) > 0 AND [DecidedAtUtc] IS NOT NULL AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0 "
                + "AND (([Decision] = 'Rejected' AND LEN(LTRIM(RTRIM(ISNULL([DecisionReason], N'')))) > 0) OR ([Decision] = 'Approved' "
                + "AND [DecidedBy] <> [StartedBy] AND [DecidedBy] <> CONVERT(nvarchar(36), [FinanceApproverUserId]) "
                + "AND [DecidedBy] <> CONVERT(nvarchar(36), [GeneralApproverUserId]) AND [DecidedBy] <> CONVERT(nvarchar(36), [SecondManagerUserId]))))");
        });
        setup.HasKey(x => new { x.CompanyId, x.Id });
        // One waiting setup per company, and one approval per version: a second one never follows from the same state.
        setup.HasIndex(x => x.CompanyId).IsUnique().HasFilter("[Decision] IS NULL").HasDatabaseName("UX_SettingsExchangeRateDutiesSetups_Waiting");
        setup.HasIndex(x => new { x.CompanyId, x.BaseVersion }).IsUnique().HasFilter("[Decision] = 'Approved'")
            .HasDatabaseName("UX_SettingsExchangeRateDutiesSetups_Approved");
        setup.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        setup.Property(x => x.StartedBy).HasMaxLength(128);
        setup.Property(x => x.Reason).HasMaxLength(ExchangeRateInputLimitsV1.ReasonMaximumLength);
        setup.Property(x => x.Decision).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation).IsConcurrencyToken();
        setup.Property(x => x.DecidedBy).HasMaxLength(128);
        setup.Property(x => x.DecisionReason).HasMaxLength(ExchangeRateInputLimitsV1.ReasonMaximumLength);
        setup.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);

        var approval = modelBuilder.Entity<ExchangeRateApprovalRow>();
        approval.ToTable("ExchangeRateApprovals", Schema, table =>
        {
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovals_Currency",
                "LEN([CurrencyCode]) = 3 AND [CurrencyCode] NOT LIKE '%[^A-Z]%' AND [CurrencyCode] <> 'TRY'");
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovals_Decision",
                "[Decision] IN ('Approved', 'Rejected') AND [Duty] IN ('Finance', 'General')");
            // The second line of defence: whatever the service does, nobody decides their own entry.
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovals_Independent",
                "LEN(LTRIM(RTRIM([DecidedBy]))) > 0 AND LEN(LTRIM(RTRIM([ChangedBy]))) > 0 AND [DecidedBy] <> [ChangedBy] "
                + "AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0");
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovals_RejectionReason",
                "[Decision] <> 'Rejected' OR LEN(LTRIM(RTRIM(ISNULL([Reason], N'')))) > 0");
            table.HasCheckConstraint("CK_SettingsExchangeRateApprovals_Rates",
                "[NewRate] > 0 AND (([PreviousRate] IS NULL AND [PreviousProvenance] IS NULL AND [PreviousRecordId] IS NULL)"
                + " OR ([PreviousRate] IS NOT NULL AND [PreviousRate] > 0 AND [PreviousProvenance] IN ('Official', 'Manual') AND [PreviousProvenance] IS NOT NULL"
                + " AND [PreviousRecordId] IS NOT NULL))");
        });
        approval.HasKey(x => new { x.CompanyId, x.RecordId });
        approval.HasIndex(x => new { x.CompanyId, x.Date });
        approval.Property(x => x.CurrencyCode).HasMaxLength(3).IsUnicode(false).UseCollation(binaryCollation);
        approval.Property(x => x.Decision).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        approval.Property(x => x.Duty).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        approval.Property(x => x.ChangedBy).HasMaxLength(128);
        approval.Property(x => x.DecidedBy).HasMaxLength(128);
        approval.Property(x => x.Reason).HasMaxLength(ExchangeRateInputLimitsV1.ReasonMaximumLength);
        approval.Property(x => x.NewRate).HasPrecision(28, 10);
        approval.Property(x => x.PreviousRate).HasPrecision(28, 10);
        approval.Property(x => x.PreviousProvenance).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        approval.HasOne<ExchangeRateRecordRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecordId })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasOne<ExchangeRateApprovalDutiesRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DutiesVersion })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);

        var halfDay = modelBuilder.Entity<ExchangeRateHalfDayApprovalRow>();
        halfDay.ToTable("ExchangeRateHalfDayApprovals", Schema, table =>
        {
            table.HasCheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_Decision",
                "[Decision] IN ('Approved', 'Rejected') AND [Duty] IN ('Finance', 'General')");
            // The second line of defence: whatever the service does, nobody decides their own mark.
            table.HasCheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_Independent",
                "LEN(LTRIM(RTRIM([DecidedBy]))) > 0 AND LEN(LTRIM(RTRIM([ChangedBy]))) > 0 AND [DecidedBy] <> [ChangedBy] "
                + "AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0");
            table.HasCheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_RejectionReason",
                "[Decision] <> 'Rejected' OR LEN(LTRIM(RTRIM(ISNULL([Reason], N'')))) > 0");
            table.HasCheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_States",
                "[NewState] IN ('FullDay', 'HalfDay') AND [PreviousState] IN ('FullDay', 'HalfDay', 'Undetermined')");
        });
        halfDay.HasKey(x => new { x.CompanyId, x.RecordId });
        halfDay.HasIndex(x => new { x.CompanyId, x.Date });
        halfDay.Property(x => x.Decision).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        halfDay.Property(x => x.Duty).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        halfDay.Property(x => x.ChangedBy).HasMaxLength(128);
        halfDay.Property(x => x.DecidedBy).HasMaxLength(128);
        halfDay.Property(x => x.Reason).HasMaxLength(ExchangeRateInputLimitsV1.ReasonMaximumLength);
        halfDay.Property(x => x.PreviousState).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        halfDay.Property(x => x.NewState).HasMaxLength(16).IsUnicode(false).UseCollation(binaryCollation);
        halfDay.HasOne<ExchangeRateRecordRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecordId })
            .OnDelete(DeleteBehavior.Restrict);
        halfDay.HasOne<ExchangeRateApprovalDutiesRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DutiesVersion })
            .OnDelete(DeleteBehavior.Restrict);
        halfDay.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
    }
}
