using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// Q-04 B (YOL-D51, DEC-MIG-001, FNS-D23): one cash/bank opening balance file submitted as a hash-bound batch and decided by
/// a separate approver. Status 1 = submitted, 2 = approved (its lines recorded as approved <see cref="OpeningBalanceRow"/>s
/// that name the batch in <see cref="OpeningBalanceRow.SourceBatchId"/>), 3 = rejected. Append-only apart from the single
/// decision and the application outcome; nothing is deleted.
/// </summary>
internal sealed class FinanceTreasuryOpeningBatchRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Status { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public int LineCount { get; set; }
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
/// One line of a batch with its source identity (DEC-MIG-001), the account code as written and the approved cash (1) or bank
/// (2) account it resolved to at submission, the line's own currency, exact amount and opening date, and the opening balance
/// id it records on approval (derived from the batch and line, so it is recorded once).
/// </summary>
internal sealed class FinanceTreasuryOpeningBatchLineRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public int LineNumber { get; set; }
    public string SourceSystem { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public int TargetKind { get; set; }
    public string AccountCodeAsWritten { get; set; } = string.Empty;
    public Guid AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public Guid CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string AmountText { get; set; } = string.Empty;
    public DateOnly AsOfDate { get; set; }
    public Guid OpeningBalanceId { get; set; }

    /// <summary>Set by a rejection or a YOL-D55 exclusion: the line no longer holds its source record or target.</summary>
    public bool Released { get; set; }
}

/// <summary>One accepted batch command attempt (ADR-011); only the key's SHA-256 is kept. Append-only.</summary>
internal sealed class FinanceTreasuryOpeningBatchCommandRow : IFinanceTenantRow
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
    /// <summary>YOL-D51: a decided batch carries a decider other than its submitter (binary collation on both columns).</summary>
    internal const string TreasuryOpeningBatchStateCheck =
        "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 "
        + "AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] <> [SubmittedBy])) "
        + "AND ([ApplyFailureCode] IS NULL OR [Status] = 2)";

    /// <summary>A cash (1) or bank (2) line with its identities and an exact positive amount (the opening's own amount rule).</summary>
    internal const string TreasuryOpeningLineCheck =
        "[LineNumber] > 1 AND [TargetKind] IN (1, 2) AND [AccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OpeningBalanceId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([AccountCodeAsWritten]) > 0 AND LEN([AccountName]) > 0 "
        + "AND LEN([CurrencyCode]) > 0 AND " + OpeningBalanceAmountCheck;

    /// <summary>
    /// Q-04 B: an opening balance entered through a batch names the batch and its source record together; one entered on the
    /// single-amount path names neither.
    /// </summary>
    internal const string OpeningBalanceSourceCheck =
        "([SourceBatchId] IS NULL AND [SourceId] IS NULL) OR "
        + "([SourceBatchId] IS NOT NULL AND [SourceBatchId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [SourceId] IS NOT NULL AND LEN([SourceId]) > 0 AND [TargetKind] IN (1, 2))";

    internal DbSet<FinanceTreasuryOpeningBatchRow> TreasuryOpeningBatches => Set<FinanceTreasuryOpeningBatchRow>();
    internal DbSet<FinanceTreasuryOpeningBatchLineRow> TreasuryOpeningBatchLines => Set<FinanceTreasuryOpeningBatchLineRow>();
    internal DbSet<FinanceTreasuryOpeningBatchCommandRow> TreasuryOpeningBatchCommands => Set<FinanceTreasuryOpeningBatchCommandRow>();

    private void ConfigureTreasuryOpeningBatches(ModelBuilder model)
    {
        var batch = model.Entity<FinanceTreasuryOpeningBatchRow>();
        batch.ToTable("TreasuryOpeningBatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_TreasuryOpeningBatches_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_TreasuryOpeningBatches_State", TreasuryOpeningBatchStateCheck);
            table.HasCheckConstraint("CK_TreasuryOpeningBatches_Text",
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

        var line = model.Entity<FinanceTreasuryOpeningBatchLineRow>();
        line.ToTable("TreasuryOpeningBatchLines", Schema, table =>
            table.HasCheckConstraint("CK_TreasuryOpeningBatchLines_Facts", TreasuryOpeningLineCheck));
        line.HasKey(x => new { x.CompanyId, x.BatchId, x.LineNumber });
        line.Property(x => x.SourceSystem).HasMaxLength(32).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.SourceId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.AccountCodeAsWritten).HasMaxLength(200).IsRequired();
        line.Property(x => x.AccountName).HasMaxLength(200).IsRequired();
        line.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
        line.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        line.Property(x => x.AsOfDate).HasColumnType("date");
        // DEC-MIG-001: a source record enters a company once while a live line holds it; a rejected batch's (or an excluded
        // line's) released lines hold nothing, so a corrected file can carry them again.
        line.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId }).IsUnique().HasFilter("[Released] = 0")
            .HasDatabaseName("UX_TreasuryOpeningBatchLines_ActiveSource");
        line.HasIndex(x => new { x.CompanyId, x.OpeningBalanceId }).IsUnique();
        line.HasIndex(x => new { x.CompanyId, x.TargetKind, x.AccountId, x.CurrencyId });
        line.HasOne<FinanceTreasuryOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = model.Entity<FinanceTreasuryOpeningBatchCommandRow>();
        command.ToTable("TreasuryOpeningBatchCommands", Schema, table =>
            table.HasCheckConstraint("CK_TreasuryOpeningBatchCommands_Identity",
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
        command.HasOne<FinanceTreasuryOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // The batch an opening balance came from (Q-04 B). A single-amount opening names none.
        var opening = model.Entity<OpeningBalanceRow>();
        opening.Property(x => x.SourceId).HasMaxLength(128).UseCollation(IdentityCollation);
        opening.ToTable(table => table.HasCheckConstraint("CK_OpeningBalances_Source", OpeningBalanceSourceCheck));
        opening.HasIndex(x => new { x.CompanyId, x.SourceBatchId }).HasFilter("[SourceBatchId] IS NOT NULL")
            .HasDatabaseName("IX_OpeningBalances_SourceBatch");
        opening.HasOne<FinanceTreasuryOpeningBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SourceBatchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
