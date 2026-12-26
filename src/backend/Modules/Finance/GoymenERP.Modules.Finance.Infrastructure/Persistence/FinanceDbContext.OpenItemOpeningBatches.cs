using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// P2-e (YOL-D51, YOL-D52, DEC-MIG-001): one open receivables or payables file submitted as a hash-bound batch and decided by
/// a separate approver. Status 1 = submitted, 2 = approved (its open items recorded under the admission receipt
/// <see cref="ReceiptId"/>), 3 = rejected. Template kind 1 = receivables, 2 = payables. Append-only apart from the single
/// decision and the application outcome; nothing is deleted. Status 4 (YOL-D264) = a late batch approved while
/// the opening journal's period is not open: decided with its reason, no receipt and no open item, its lines held.
/// </summary>
internal sealed class FinanceOpenItemOpeningBatchRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int TemplateKind { get; set; }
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

    /// <summary>The open item admission receipt (<c>OpenItemSourceBatches</c>) written with the approval; null before it.</summary>
    public Guid? ReceiptId { get; set; }

    public long Version { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string? ApplyFailureCode { get; set; }
}

/// <summary>
/// One open item of a batch with its source identity (DEC-MIG-001), the Cari account it resolved to at submission, its item
/// kind and the open item source kind that fixes its direction, the document facts as written (its own currency, exact
/// amounts) and the open item id it records on approval (derived from the batch and line, so it is recorded once).
/// </summary>
internal sealed class FinanceOpenItemOpeningBatchLineRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string SourceSystem { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string PartyCodeAsWritten { get; set; } = string.Empty;
    public string PartyCode { get; set; } = string.Empty;
    public string LegalName { get; set; } = string.Empty;
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public string ItemKind { get; set; } = string.Empty;
    public string OpenItemSourceKind { get; set; } = string.Empty;
    public string DocumentNumber { get; set; } = string.Empty;
    public DateOnly DocumentDate { get; set; }
    public DateOnly? DueOn { get; set; }
    public Guid CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string OriginalAmountText { get; set; } = string.Empty;
    public string OutstandingAmountText { get; set; } = string.Empty;

    /// <summary>
    /// YOL-D103: a foreign-currency item's own invoice rate as written; null for a TL item. The three exchange facts are
    /// present together or not at all (<c>CK_OpenItemOpeningBatchLines_Exchange</c>).
    /// </summary>
    public string? ExchangeRateText { get; set; }

    /// <summary>YOL-D105, FNS-D164: the TL value the ERP computed (open amount x rate, kurus, half up); recorded on the open item.</summary>
    public string? FunctionalAmountText { get; set; }

    /// <summary>YOL-D105: the file's Mikro TL value, kept for comparison only (a difference is a warning, never the value used).</summary>
    public string? MikroFunctionalAmountText { get; set; }

    public string Warnings { get; set; } = string.Empty;
    public Guid OpenItemId { get; set; }

    /// <summary>
    /// P2-e3 (SINAN-CEVAP 7655514554 item 1): on a <c>KarsiliksizEvrak</c> line, the opening bounced / protested customer
    /// instrument of the same Cari account with this serial number, currency and amount, resolved once when the file is
    /// analysed; null when none matched exactly (a warning). Collections allocated to the line's open item reduce that
    /// instrument's documentary risk, and the full collection settles it (<see cref="FinanceDishonouredInstrumentLink"/>).
    /// </summary>
    public Guid? LinkedInstrumentId { get; set; }

    /// <summary>Set by a rejection or a YOL-D55 exclusion: the line no longer holds its source record or document.</summary>
    public bool Released { get; set; }

    /// <summary>
    /// YOL-D264 item 2: on a late line that brings only the missing part of a document already in the opening, the opening
    /// line it completes (its batch and line number; the completed document's identity). Null on every other line. A live
    /// completion is held once per completed line (<c>UX_OpenItemOpeningBatchLines_Completion</c>, completion sequence 1).
    /// </summary>
    public Guid? CompletesBatchId { get; set; }

    /// <inheritdoc cref="CompletesBatchId"/>
    public int? CompletesLineNumber { get; set; }

    /// <summary>
    /// kural: a completion line's explicit declaration — the amount PAID before the cutoff (exact text, "0" allowed) and its
    /// evidence text. Present on every completion line and on no other (<c>CK_OpenItemOpeningBatchLines_Late</c>). The amount to
    /// add is the line's own open amount; it never exceeds document − paid − the completed line's opening open amount.
    /// </summary>
    public string? PaidBeforeCutoffText { get; set; }

    /// <inheritdoc cref="PaidBeforeCutoffText"/>
    public string? PaidEvidence { get; set; }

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
internal sealed class FinanceOpenItemOpeningBatchCommandRow : IFinanceTenantRow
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
    internal const string OpenItemOpeningBatchStateCheck =
        "[Version] >= 1 AND [Status] IN (1, 2, 3, 4) AND [TemplateKind] IN (1, 2) AND [LineCount] > 0 AND [WarningCount] >= 0 "
        + "AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [ReceiptId] IS NULL) "
        + "OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] "
        + "AND [ReceiptId] IS NOT NULL) "
        + "OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] "
        + "AND [ReceiptId] IS NULL) "
        // kural, YOL-D264 item 4: a late batch waiting for a period decision is decided with its reason, without a receipt.
        + "OR ([Status] = 4 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] "
        + "AND [DecisionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([DecisionReason]))) > 0 AND [ReceiptId] IS NULL)) "
        + "AND ([ApplyFailureCode] IS NULL OR [Status] = 2)";

    /// <summary>
    /// YOL-D264 items 2 and 3: a completion names another batch's line (both columns or neither); a late acceptance carries
    /// who, when and a reason (all three or none).
    /// </summary>
    internal const string OpenItemOpeningLineLateCheck =
        "(([CompletesBatchId] IS NULL AND [CompletesLineNumber] IS NULL AND [PaidBeforeCutoffText] IS NULL AND [PaidEvidence] IS NULL) "
        + "OR ([CompletesBatchId] IS NOT NULL AND [CompletesLineNumber] IS NOT NULL AND [CompletesBatchId] <> [BatchId] "
        // kural: a completion line carries its paid-before-cutoff declaration and its evidence, both filled.
        + "AND [PaidBeforeCutoffText] IS NOT NULL AND LEN([PaidBeforeCutoffText]) > 0 AND [PaidBeforeCutoffText] NOT LIKE '%[^0-9.]%' "
        + "AND [PaidEvidence] IS NOT NULL AND LEN(LTRIM(RTRIM([PaidEvidence]))) > 0)) "
        + "AND (([LateAcceptedBy] IS NULL AND [LateAcceptedAtUtc] IS NULL AND [LateAcceptanceReason] IS NULL) "
        + "OR ([LateAcceptedBy] IS NOT NULL AND [LateAcceptedAtUtc] IS NOT NULL AND [LateAcceptanceReason] IS NOT NULL "
        + "AND LEN(LTRIM(RTRIM([LateAcceptedBy]))) > 0 AND LEN(LTRIM(RTRIM([LateAcceptanceReason]))) > 0))";

    internal const string OpenItemOpeningLineCheck =
        "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ItemKind] IN ('Fatura', 'Avans', 'FazlaOdeme', 'KarsiliksizEvrak') AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 "
        // P2-e3 (YOL-D115): a dishonoured cheque / protested note is a receivable with its dishonour / protest day as due date.
        + "AND ([ItemKind] <> 'KarsiliksizEvrak' OR ([DueOn] IS NOT NULL "
        + "AND [OpenItemSourceKind] = 'opening.dishonoured-instrument-receivable.v1')) "
        // P2-e3: only a dishonoured instrument line links an instrument.
        + "AND ([LinkedInstrumentId] IS NULL OR [ItemKind] = 'KarsiliksizEvrak') "
        + "AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND LEN([OpenItemSourceKind]) > 0 "
        + "AND LEN([DocumentNumber]) > 0 AND LEN([CurrencyCode]) > 0 "
        + "AND LEN([OriginalAmountText]) > 0 AND [OriginalAmountText] NOT LIKE '%[^0-9.]%' AND [OriginalAmountText] LIKE '%[1-9]%' "
        + "AND LEN([OutstandingAmountText]) > 0 AND [OutstandingAmountText] NOT LIKE '%[^0-9.]%' AND [OutstandingAmountText] LIKE '%[1-9]%'";

    internal const string OpenItemOpeningLineExchangeCheck =
        "([ExchangeRateText] IS NULL AND [FunctionalAmountText] IS NULL AND [MikroFunctionalAmountText] IS NULL) OR "
        + "([ExchangeRateText] IS NOT NULL AND [FunctionalAmountText] IS NOT NULL AND [MikroFunctionalAmountText] IS NOT NULL "
        + "AND LEN([ExchangeRateText]) > 0 AND [ExchangeRateText] NOT LIKE '%[^0-9.]%' AND [ExchangeRateText] LIKE '%[1-9]%' "
        + "AND LEN([FunctionalAmountText]) > 0 AND [FunctionalAmountText] NOT LIKE '%[^0-9.]%' "
        + "AND LEN([MikroFunctionalAmountText]) > 0 AND [MikroFunctionalAmountText] NOT LIKE '%[^0-9.]%')";

    internal DbSet<FinanceOpenItemOpeningBatchRow> OpenItemOpeningBatches => Set<FinanceOpenItemOpeningBatchRow>();
    internal DbSet<FinanceOpenItemOpeningBatchLineRow> OpenItemOpeningBatchLines => Set<FinanceOpenItemOpeningBatchLineRow>();
    internal DbSet<FinanceOpenItemOpeningBatchCommandRow> OpenItemOpeningBatchCommands => Set<FinanceOpenItemOpeningBatchCommandRow>();

    private void ConfigureOpenItemOpeningBatches(ModelBuilder model)
    {
        var batch = model.Entity<FinanceOpenItemOpeningBatchRow>();
        batch.ToTable("OpenItemOpeningBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpenItemOpeningBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpenItemOpeningBatches_State", OpenItemOpeningBatchStateCheck);
            table.HasCheckConstraint("CK_OpenItemOpeningBatches_Text",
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
        batch.HasOne<FinanceOpenItemSourceBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReceiptId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        batch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = model.Entity<FinanceOpenItemOpeningBatchLineRow>();
        line.ToTable("OpenItemOpeningBatchLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpenItemOpeningBatchLines_Facts", OpenItemOpeningLineCheck);
            table.HasCheckConstraint("CK_OpenItemOpeningBatchLines_Exchange", OpenItemOpeningLineExchangeCheck);
            table.HasCheckConstraint("CK_OpenItemOpeningBatchLines_Late", OpenItemOpeningLineLateCheck);
            table.HasCheckConstraint("CK_OpenItemOpeningBatchLines_Exclusion", OpeningLineExclusionCheck);
        });
        line.HasKey(x => new { x.CompanyId, x.BatchId, x.LineNumber });
        line.Property(x => x.SourceSystem).HasMaxLength(32).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.SourceId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.PartyCodeAsWritten).HasMaxLength(128).IsRequired();
        line.Property(x => x.PartyCode).HasMaxLength(32).IsRequired();
        line.Property(x => x.LegalName).HasMaxLength(300).IsRequired();
        line.Property(x => x.ItemKind).HasMaxLength(16).IsUnicode(false).IsRequired();
        line.Property(x => x.OpenItemSourceKind).HasMaxLength(128).IsUnicode(false).IsRequired();
        line.Property(x => x.DocumentNumber).HasMaxLength(64).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.DocumentDate).HasColumnType("date");
        line.Property(x => x.DueOn).HasColumnType("date");
        line.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
        line.Property(x => x.OriginalAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.OutstandingAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.ExchangeRateText).HasMaxLength(FinanceOpenItemExchange.RateMaximumLength).IsUnicode(false)
            .UseCollation(IdentityCollation);
        line.Property(x => x.FunctionalAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        line.Property(x => x.MikroFunctionalAmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        line.Property(x => x.Warnings).HasMaxLength(200).IsUnicode(false).IsRequired();
        line.Property(x => x.LateAcceptedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        line.Property(x => x.LateAcceptanceReason).HasMaxLength(1000);
        line.Property(x => x.PaidBeforeCutoffText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        line.Property(x => x.PaidEvidence).HasMaxLength(500);
        line.Property(x => x.ExcludedReason).HasMaxLength(1000);
        line.Property(x => x.ExcludedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        // DEC-MIG-001: a source record enters a company once; a Cari's document of one item kind likewise. A rejected
        // batch's (or an excluded line's) released lines hold neither, so a corrected file can carry them again. YOL-D264 item
        // 2: a late completion line holds the document through the line it completes (once, below), not a second time here.
        line.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId }).IsUnique()
            .HasFilter("[Released] = 0 AND [CompletesBatchId] IS NULL")
            .HasDatabaseName("UX_OpenItemOpeningBatchLines_ActiveSource");
        line.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.OpenItemSourceKind, x.DocumentNumber }).IsUnique()
            .HasFilter("[Released] = 0 AND [CompletesBatchId] IS NULL").HasDatabaseName("UX_OpenItemOpeningBatchLines_ActiveDocument");
        // YOL-D264 item 2: the missing part of a document is brought once (completion sequence 1 per completed line).
        line.HasIndex(x => new { x.CompanyId, x.CompletesBatchId, x.CompletesLineNumber }).IsUnique()
            .HasFilter("[CompletesBatchId] IS NOT NULL AND [Released] = 0")
            .HasDatabaseName("UX_OpenItemOpeningBatchLines_Completion");
        line.HasOne<FinanceOpenItemOpeningBatchLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CompletesBatchId, x.CompletesLineNumber })
            .HasPrincipalKey(x => new { x.CompanyId, x.BatchId, x.LineNumber }).OnDelete(DeleteBehavior.Restrict);
        line.HasIndex(x => new { x.CompanyId, x.OpenItemId }).IsUnique();
        // P2-e3: an instrument is linked to at most one live line.
        line.HasIndex(x => new { x.CompanyId, x.LinkedInstrumentId }).IsUnique()
            .HasFilter("[LinkedInstrumentId] IS NOT NULL AND [Released] = 0")
            .HasDatabaseName("UX_OpenItemOpeningBatchLines_LinkedInstrument");
        line.HasOne<CustomerInstrumentRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LinkedInstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        line.HasOne<FinanceOpenItemOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = model.Entity<FinanceOpenItemOpeningBatchCommandRow>();
        command.ToTable("OpenItemOpeningBatchCommands", Schema, table =>
            table.HasCheckConstraint("CK_OpenItemOpeningBatchCommands_Identity",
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
        command.HasOne<FinanceOpenItemOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
