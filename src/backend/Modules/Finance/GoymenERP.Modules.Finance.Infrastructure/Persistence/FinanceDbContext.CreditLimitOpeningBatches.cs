using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// YOL-D76 (YOL-D51, DEC-MIG-001): one customer credit limit file submitted as a hash-bound batch and decided by a separate
/// approver. Status 1 = submitted, 2 = approved (its limits recorded as approved <see cref="PartyCreditLimitRow"/>s), 3 =
/// rejected. Append-only apart from the single decision and the application outcome; nothing is deleted.
/// </summary>
internal sealed class FinanceCreditLimitOpeningBatchRow : IFinanceTenantRow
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

    /// <summary>The line refusal code when applying an approved batch stopped; cleared when a later attempt completes.</summary>
    public string? ApplyFailureCode { get; set; }
}

/// <summary>
/// One customer limit of a batch (its identity is the batch, the line and the customer account; limits do not come from a
/// source system), the customer account it resolved to at submission,
/// the limit as written (currency of the line, YOL-D78; exact amount text, FNS-D24), the account's limit revision and
/// previous limit at submission, and the limit record id it records on approval (derived from the batch and line, so a
/// resumed application never records it twice).
/// </summary>
internal sealed class FinanceCreditLimitOpeningBatchLineRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string PartyCodeAsWritten { get; set; } = string.Empty;
    public string PartyCode { get; set; } = string.Empty;
    public string LegalName { get; set; } = string.Empty;
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public string? LegalNameAsWritten { get; set; }
    public string WorkingTerms { get; set; } = string.Empty;
    public Guid CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string AmountText { get; set; } = string.Empty;
    public long BaseRevision { get; set; }
    public string? PreviousCurrencyCode { get; set; }
    public string? PreviousAmountText { get; set; }

    /// <summary>The sheet's "belirleyen" (who set the limit) and "gerekce" (why), kept for the audit trail.</summary>
    public string? DeterminedBy { get; set; }

    public string? Note { get; set; }

    /// <summary>A 0 line (Sinan, 6 Aralık 2026: limit not set): kept for the record, never applied, holds no account.</summary>
    public bool IsZero { get; set; }

    /// <summary>The line's warning codes joined by a comma (never blocking).</summary>
    public string Warnings { get; set; } = string.Empty;

    public Guid LimitId { get; set; }

    /// <summary>
    /// Peşin müşteri kuralı (22 Aralık 2026): the account's working terms revision at submission ("0" before any record).
    /// The approval re-checks it: a working terms change in between makes the line stale.
    /// </summary>
    public long WorkingTermsBaseRevision { get; set; }

    /// <summary>
    /// Set when the batch is rejected, or when an approver excludes the pending line from an approved batch with a reason
    /// (YOL-D55): the line no longer holds its account, so a corrected file can carry it again, and an approved batch never
    /// records it.
    /// </summary>
    public bool Released { get; set; }
}

/// <summary>One accepted batch command attempt (ADR-011); only the key's SHA-256 is kept. Append-only.</summary>
internal sealed class FinanceCreditLimitOpeningBatchCommandRow : IFinanceTenantRow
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
    internal const string CreditLimitOpeningBatchStateCheck =
        "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [WarningCount] >= 0 "
        + "AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy])) "
        + "AND ([ApplyFailureCode] IS NULL OR [Status] = 2)";

    internal DbSet<FinanceCreditLimitOpeningBatchRow> CreditLimitOpeningBatches => Set<FinanceCreditLimitOpeningBatchRow>();
    internal DbSet<FinanceCreditLimitOpeningBatchLineRow> CreditLimitOpeningBatchLines => Set<FinanceCreditLimitOpeningBatchLineRow>();
    internal DbSet<FinanceCreditLimitOpeningBatchCommandRow> CreditLimitOpeningBatchCommands =>
        Set<FinanceCreditLimitOpeningBatchCommandRow>();

    private void ConfigureCreditLimitOpeningBatches(ModelBuilder model)
    {
        var batch = model.Entity<FinanceCreditLimitOpeningBatchRow>();
        batch.ToTable("CreditLimitOpeningBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_CreditLimitOpeningBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CreditLimitOpeningBatches_State", CreditLimitOpeningBatchStateCheck);
            table.HasCheckConstraint("CK_CreditLimitOpeningBatches_Text",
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

        var line = model.Entity<FinanceCreditLimitOpeningBatchLineRow>();
        line.ToTable("CreditLimitOpeningBatchLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_CreditLimitOpeningBatchLines_Identity",
                "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LimitId] <> '00000000-0000-0000-0000-000000000000' AND [BaseRevision] >= 0");
            table.HasCheckConstraint("CK_CreditLimitOpeningBatchLines_Text",
                "LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 "
                + "AND [WorkingTerms] IN ('Vadeli', 'Pesin') AND LEN([CurrencyCode]) > 0 AND LEN([AmountText]) > 0 "
                + "AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' "
                + "AND ([IsZero] = 0 OR ([IsZero] = 1 AND [AmountText] NOT LIKE '%[1-9]%')) "
                + "AND ([IsZero] = 1 OR [AmountText] LIKE '%[1-9]%') "
                + "AND (([PreviousCurrencyCode] IS NULL AND [PreviousAmountText] IS NULL) "
                + "OR ([PreviousCurrencyCode] IS NOT NULL AND [PreviousAmountText] IS NOT NULL))");
        });
        line.HasKey(x => new { x.CompanyId, x.BatchId, x.LineNumber });
        line.Property(x => x.PartyCodeAsWritten).HasMaxLength(128).IsRequired();
        line.Property(x => x.PartyCode).HasMaxLength(32).IsRequired();
        line.Property(x => x.LegalName).HasMaxLength(300).IsRequired();
        line.Property(x => x.LegalNameAsWritten).HasMaxLength(300);
        line.Property(x => x.WorkingTerms).HasMaxLength(16).IsUnicode(false).IsRequired();
        line.Property(x => x.DeterminedBy).HasMaxLength(128);
        line.Property(x => x.Note).HasMaxLength(500);
        line.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
        line.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.PreviousCurrencyCode).HasMaxLength(16);
        line.Property(x => x.PreviousAmountText).HasMaxLength(64).IsUnicode(false);
        line.Property(x => x.Warnings).HasMaxLength(200).IsUnicode(false).IsRequired();
        // A customer account enters the opening once, whichever waiting or approved batch carries a limit for it. A rejected
        // batch's (or an excluded line's) released lines and 0 lines hold none, so a corrected file can carry it again.
        line.HasIndex(x => new { x.CompanyId, x.CompanyAccountId }).IsUnique().HasFilter("[Released] = 0 AND [IsZero] = 0")
            .HasDatabaseName("UX_CreditLimitOpeningBatchLines_ActiveAccount");
        line.HasIndex(x => new { x.CompanyId, x.LimitId }).IsUnique();
        line.HasOne<FinanceCreditLimitOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = model.Entity<FinanceCreditLimitOpeningBatchCommandRow>();
        command.ToTable("CreditLimitOpeningBatchCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_CreditLimitOpeningBatchCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 "
                + "AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        command.HasOne<FinanceCreditLimitOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
