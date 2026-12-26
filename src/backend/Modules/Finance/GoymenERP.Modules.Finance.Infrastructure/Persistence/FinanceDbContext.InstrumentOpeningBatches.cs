using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// P2-f2 (YOL-D51, YOL-D53, DEC-MIG-001): one <c>Cek_Senet</c> file submitted as a hash-bound batch and decided by a separate
/// approver. Status 1 = submitted, 2 = approved (its instruments recorded line by line), 3 = rejected. Append-only apart
/// from the single decision and the application outcome; nothing is deleted. Status 4 (YOL-D264) = a late batch
/// approved while the opening journal's period is not open: decided with its reason, no instrument recorded, its lines held.
/// </summary>
internal sealed class FinanceInstrumentOpeningBatchRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Status { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public int WarningCount { get; set; }
    public string SubmittedBy { get; set; } = string.Empty;
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string? ApplyFailureCode { get; set; }
}

/// <summary>
/// One instrument of a batch: its source identity (DEC-MIG-001), direction (1 received, 2 given), kind (1 cheque, 2 note),
/// the opening status as written, the Cari account(s) and bank account it resolved to at submission, the instrument facts
/// as written (its own currency, exact amount, the Settings money profile of its opening date) and the instrument id it
/// records on approval (derived from the batch and line, so it is recorded once). <see cref="SerialKey"/> is the SHA-256 of
/// the item 8 identity a live line holds (received: kind, serial, drawer and bank; given: own bank account, kind and serial).
/// </summary>
internal sealed class FinanceInstrumentOpeningBatchLineRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string SourceSystem { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public int Direction { get; set; }
    public int Kind { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string? Drawer { get; set; }
    public string? BankName { get; set; }
    public string? BranchName { get; set; }
    public string PartyCodeAsWritten { get; set; } = string.Empty;
    public string PartyCode { get; set; } = string.Empty;
    public string LegalName { get; set; } = string.Empty;
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public DateOnly IssuedOrReceivedOn { get; set; }
    public DateOnly AsOfDate { get; set; }
    public DateOnly DueOn { get; set; }
    public Guid CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;

    /// <summary>YOL-D103: a foreign-currency instrument's rate as written; null for a TL one (the three present together).</summary>
    public string? ExchangeRateText { get; set; }

    /// <summary>YOL-D105, FNS-D164: the TL value the ERP computed (amount x rate, kurus, half up); kept on the line only.</summary>
    public string? FunctionalAmountText { get; set; }

    /// <summary>YOL-D105: the file's Mikro TL value, for comparison only.</summary>
    public string? MikroFunctionalAmountText { get; set; }

    /// <summary>The collection bank account of an instrument at the bank, or the own bank account of a given one.</summary>
    public Guid? BankAccountId { get; set; }
    public string? BankAccountName { get; set; }
    public string? EndorseePartyCodeAsWritten { get; set; }

    /// <summary>The endorsee account's ERP code at submission (the approval re-resolves it by this code).</summary>
    public string? EndorseePartyCode { get; set; }
    public string? EndorseeLegalName { get; set; }
    public Guid? EndorseePartyId { get; set; }
    public Guid? EndorseeCompanyAccountId { get; set; }
    public string SerialKey { get; set; } = string.Empty;
    public string Warnings { get; set; } = string.Empty;
    public Guid InstrumentId { get; set; }

    /// <summary>Set by a rejection or a YOL-D55 exclusion: the line no longer holds its source record or serial.</summary>
    public bool Released { get; set; }

    /// <summary>
    /// kural, FNS-D310: the approved late-day decision this line was recorded with: who approved it, when and why. Copied
    /// once when the line is recorded; the three are present together or not at all.
    /// </summary>
    public string? LateAcceptedBy { get; set; }

    /// <inheritdoc cref="LateAcceptedBy"/>
    public DateTimeOffset? LateAcceptedAtUtc { get; set; }

    /// <inheritdoc cref="LateAcceptedBy"/>
    public string? LateAcceptanceReason { get; set; }

    /// <summary>Why, by whom and when an exclusion took the line out; null on a rejection, a reversal or a line excluded before.</summary>
    public string? ExcludedReason { get; set; }
    public string? ExcludedBy { get; set; }
    public DateTimeOffset? ExcludedAtUtc { get; set; }
}

/// <summary>One accepted batch command attempt (ADR-011); only the key's SHA-256 is kept. Append-only.</summary>
internal sealed class FinanceInstrumentOpeningBatchCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid BatchId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal const string InstrumentOpeningBatchStateCheck =
        "[Version] >= 1 AND [Status] IN (1, 2, 3, 4) AND [LineCount] > 0 AND [WarningCount] >= 0 "
        + "AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy]) "
        // kural, YOL-D264 item 4: a late batch waiting for a period decision is decided with its reason.
        + "OR ([Status] = 4 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] "
        + "AND [DecisionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([DecisionReason]))) > 0)) "
        + "AND ([ApplyFailureCode] IS NULL OR [Status] = 2)";

    /// <summary>YOL-D264 item 3: a late acceptance carries who, when and a reason (all three or none).</summary>
    internal const string InstrumentOpeningLineLateCheck =
        "([LateAcceptedBy] IS NULL AND [LateAcceptedAtUtc] IS NULL AND [LateAcceptanceReason] IS NULL) "
        + "OR ([LateAcceptedBy] IS NOT NULL AND [LateAcceptedAtUtc] IS NOT NULL AND [LateAcceptanceReason] IS NOT NULL "
        + "AND LEN(LTRIM(RTRIM([LateAcceptedBy]))) > 0 AND LEN(LTRIM(RTRIM([LateAcceptanceReason]))) > 0)";

    /// <summary>
    /// The line's facts: a received line (1) names its drawer, a received cheque its bank, an endorsed one (status
    /// Endorsed) its endorsee and an at-bank one (AtBank) its collection bank account; a given line (2) names its own bank
    /// account and no drawer, drawee bank or endorsee; the receipt / issue date is on or before the opening date.
    /// </summary>
    internal const string InstrumentOpeningLineCheck =
        "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Direction] IN (1, 2) AND [Kind] IN (1, 2) AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 "
        + "AND LEN([SerialNumber]) > 0 AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 "
        + "AND LEN([CurrencyCode]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([SerialKey]) = 64 "
        + "AND [IssuedOrReceivedOn] <= [AsOfDate] "
        + "AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] LIKE '%[1-9]%' "
        + "AND (([Direction] = 1 AND [Drawer] IS NOT NULL AND ([Kind] = 2 OR [BankName] IS NOT NULL) "
        + "AND [StatusText] IN ('InPortfolio', 'AtBank', 'Endorsed', 'Bounced', 'Protested') "
        + "AND (([StatusText] = 'Endorsed' AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL "
        + "AND [EndorseePartyCode] IS NOT NULL "
        + "AND [EndorseeCompanyAccountId] <> [CompanyAccountId]) OR ([StatusText] <> 'Endorsed' AND [EndorseePartyId] IS NULL "
        + "AND [EndorseeCompanyAccountId] IS NULL AND [EndorseePartyCode] IS NULL)) "
        + "AND (([StatusText] = 'AtBank' AND [BankAccountId] IS NOT NULL) OR ([StatusText] <> 'AtBank' AND [BankAccountId] IS NULL))) "
        + "OR ([Direction] = 2 AND [StatusText] = 'Issued' AND [Drawer] IS NULL AND [BankName] IS NULL "
        + "AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL AND [BankAccountId] IS NOT NULL))";

    internal const string InstrumentOpeningLineExchangeCheck =
        "([ExchangeRateText] IS NULL AND [FunctionalAmountText] IS NULL AND [MikroFunctionalAmountText] IS NULL) OR "
        + "([ExchangeRateText] IS NOT NULL AND [FunctionalAmountText] IS NOT NULL AND [MikroFunctionalAmountText] IS NOT NULL "
        + "AND LEN([ExchangeRateText]) > 0 AND [ExchangeRateText] NOT LIKE '%[^0-9.]%' AND [ExchangeRateText] LIKE '%[1-9]%' "
        + "AND LEN([FunctionalAmountText]) > 0 AND [FunctionalAmountText] NOT LIKE '%[^0-9.]%' "
        + "AND LEN([MikroFunctionalAmountText]) > 0 AND [MikroFunctionalAmountText] NOT LIKE '%[^0-9.]%')";

    internal DbSet<FinanceInstrumentOpeningBatchRow> InstrumentOpeningBatches => Set<FinanceInstrumentOpeningBatchRow>();
    internal DbSet<FinanceInstrumentOpeningBatchLineRow> InstrumentOpeningBatchLines => Set<FinanceInstrumentOpeningBatchLineRow>();
    internal DbSet<FinanceInstrumentOpeningBatchCommandRow> InstrumentOpeningBatchCommands => Set<FinanceInstrumentOpeningBatchCommandRow>();

    private void ConfigureInstrumentOpeningBatches(ModelBuilder model)
    {
        var batch = model.Entity<FinanceInstrumentOpeningBatchRow>();
        batch.ToTable("InstrumentOpeningBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_InstrumentOpeningBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_InstrumentOpeningBatches_State", InstrumentOpeningBatchStateCheck);
            table.HasCheckConstraint("CK_InstrumentOpeningBatches_Text",
                "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        batch.HasKey(x => new { x.CompanyId, x.Id });
        batch.Property(x => x.Id).ValueGeneratedNever();
        batch.Property(x => x.FileName).HasMaxLength(260).IsRequired();
        batch.Property(x => x.ContentSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        batch.Property(x => x.SubmittedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        batch.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        batch.Property(x => x.DecisionReason).HasMaxLength(1000);
        batch.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        batch.Property(x => x.ApplyFailureCode).HasMaxLength(64).IsUnicode(false);
        batch.Property(x => x.Version).IsConcurrencyToken();
        batch.HasIndex(x => new { x.CompanyId, x.Status, x.SubmittedAtUtc });
        batch.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        batch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = model.Entity<FinanceInstrumentOpeningBatchLineRow>();
        line.ToTable("InstrumentOpeningBatchLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_InstrumentOpeningBatchLines_Facts", InstrumentOpeningLineCheck);
            table.HasCheckConstraint("CK_InstrumentOpeningBatchLines_Exchange", InstrumentOpeningLineExchangeCheck);
            table.HasCheckConstraint("CK_InstrumentOpeningBatchLines_Late", InstrumentOpeningLineLateCheck);
            table.HasCheckConstraint("CK_InstrumentOpeningBatchLines_Exclusion", OpeningLineExclusionCheck);
        });
        line.HasKey(x => new { x.CompanyId, x.BatchId, x.LineNumber });
        line.Property(x => x.SourceSystem).HasMaxLength(32).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.SourceId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.StatusText).HasMaxLength(16).IsUnicode(false).IsRequired();
        line.Property(x => x.SerialNumber).HasMaxLength(64).IsRequired();
        line.Property(x => x.Drawer).HasMaxLength(200);
        line.Property(x => x.BankName).HasMaxLength(200);
        line.Property(x => x.BranchName).HasMaxLength(200);
        line.Property(x => x.PartyCodeAsWritten).HasMaxLength(128).IsRequired();
        line.Property(x => x.PartyCode).HasMaxLength(32).IsRequired();
        line.Property(x => x.LegalName).HasMaxLength(300).IsRequired();
        line.Property(x => x.IssuedOrReceivedOn).HasColumnType("date");
        line.Property(x => x.AsOfDate).HasColumnType("date");
        line.Property(x => x.DueOn).HasColumnType("date");
        line.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
        line.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        line.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        line.Property(x => x.ExchangeRateText).HasMaxLength(FinanceOpenItemExchange.RateMaximumLength).IsUnicode(false)
            .UseCollation(IdentityCollation);
        line.Property(x => x.FunctionalAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        line.Property(x => x.MikroFunctionalAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        line.Property(x => x.BankAccountName).HasMaxLength(200);
        line.Property(x => x.EndorseePartyCodeAsWritten).HasMaxLength(128);
        line.Property(x => x.EndorseePartyCode).HasMaxLength(32);
        line.Property(x => x.EndorseeLegalName).HasMaxLength(300);
        line.Property(x => x.SerialKey).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        line.Property(x => x.Warnings).HasMaxLength(200).IsUnicode(false).IsRequired();
        line.Property(x => x.LateAcceptedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        line.Property(x => x.LateAcceptanceReason).HasMaxLength(1000);
        line.Property(x => x.ExcludedReason).HasMaxLength(1000);
        line.Property(x => x.ExcludedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        // DEC-MIG-001: a source record enters a company once; item 8: an instrument (its serial key) likewise. A rejected
        // batch's (or an excluded line's) released lines hold neither, so a corrected file can carry them again.
        line.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId }).IsUnique().HasFilter("[Released] = 0")
            .HasDatabaseName("UX_InstrumentOpeningBatchLines_ActiveSource");
        line.HasIndex(x => new { x.CompanyId, x.Direction, x.SerialKey }).IsUnique().HasFilter("[Released] = 0")
            .HasDatabaseName("UX_InstrumentOpeningBatchLines_ActiveSerial");
        line.HasIndex(x => new { x.CompanyId, x.InstrumentId }).IsUnique();
        line.HasOne<FinanceInstrumentOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = model.Entity<FinanceInstrumentOpeningBatchCommandRow>();
        command.ToTable("InstrumentOpeningBatchCommands", Schema, table =>
            table.HasCheckConstraint("CK_InstrumentOpeningBatchCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 "
                + "AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1"));
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        command.HasOne<FinanceInstrumentOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
