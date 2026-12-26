using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal const string FinanceRejectionReversalIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EventId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [RecordedBy] <> '00000000-0000-0000-0000-000000000000' "
        + "AND ([RejectedBy] <> [RecordedBy] OR [SourceKind] IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset'))";
    internal const string FinanceRejectionReversalKindCheck =
        "[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value', "
        + "'party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset', 'employee-advance')";
    // S9p: exactly the party kinds name their reversal movement and both versions; the reverser is both preparer columns
    // and the original's recorder is known once a proposal stands (status 3 or 5).
    internal const string FinanceRejectionReversalPartyCheck =
        "([SourceKind] IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset') "
        + "AND [ParentEventId] IS NULL AND [ReversalSourceId] IS NOT NULL "
        + "AND [ReversalSourceId] <> '00000000-0000-0000-0000-000000000000' AND [ReversalSourceId] <> [SourceId] "
        + "AND [ReversalSourceVersion] > 0 AND [OriginalSourceVersion] > 0 AND [RejectedBy] = [RecordedBy] "
        + "AND ([OriginalRecordedBy] IS NULL OR [OriginalRecordedBy] <> '00000000-0000-0000-0000-000000000000') "
        + "AND [ReversalAmount] > 0 AND [ReversalCurrencyId] IS NOT NULL "
        + "AND [ReversalCurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND ([Status] NOT IN (3,5) OR [OriginalRecordedBy] IS NOT NULL) "
        + "AND ([OriginalPreparedBy] IS NULL OR [SourceKind] = 'party-bank-receipt' "
        + "AND [OriginalPreparedBy] <> '00000000-0000-0000-0000-000000000000') "
        + "AND ([Status] NOT IN (3,5) OR [SourceKind] <> 'party-bank-receipt' OR [OriginalPreparedBy] IS NOT NULL) "
        + "AND ([ReversesRecordedBy] IS NULL OR [ReversesRecordedBy] <> '00000000-0000-0000-0000-000000000000') "
        + "AND ([ReversesPreparedBy] IS NULL OR [ReversesPreparedBy] <> '00000000-0000-0000-0000-000000000000') "
        + "AND ([ReversalPreparedBy] IS NULL OR [ReversalPreparedBy] <> '00000000-0000-0000-0000-000000000000')) OR "
        + "([SourceKind] NOT IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset') "
        + "AND [ReversalSourceId] IS NULL AND [ReversalSourceVersion] IS NULL AND [OriginalSourceVersion] IS NULL "
        + "AND [OriginalRecordedBy] IS NULL AND [OriginalPreparedBy] IS NULL AND [ReversesRecordedBy] IS NULL "
        + "AND [ReversesPreparedBy] IS NULL AND [ReversalPreparedBy] IS NULL AND [ReversalAmount] IS NULL "
        + "AND [ReversalCurrencyId] IS NULL)";
    // S9b: only an exchange's approved book value is a part row of another event, and it is never its own parent.
    internal const string FinanceRejectionReversalParentCheck =
        "([ParentEventId] IS NULL AND [SourceKind] <> 'cash-exchange-book-value') OR "
        + "([ParentEventId] IS NOT NULL AND [SourceKind] = 'cash-exchange-book-value' AND [ParentEventId] <> [EventId])";
    internal const string FinanceRejectionReversalReasonCheck = "LEN([Reason]) > 0";
    internal const string FinanceRejectionReversalStatusCheck =
        "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR "
        // FNS-D252: an employee advance whose rejected movement has no original journal ends at 6 too (no new status).
        + "([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] IN ('cash-exchange', 'employee-advance'))";

    internal DbSet<AccountingFinanceRejectionReversalRow> FinanceRejectionReversals => Set<AccountingFinanceRejectionReversalRow>();

    private static readonly string[] FinanceRejectionReversalMutableFields =
    [
        nameof(AccountingFinanceRejectionReversalRow.Status), nameof(AccountingFinanceRejectionReversalRow.ProposalId),
        nameof(AccountingFinanceRejectionReversalRow.UpdatedAtUtc), nameof(AccountingFinanceRejectionReversalRow.OriginalRecordedBy),
        nameof(AccountingFinanceRejectionReversalRow.OriginalPreparedBy),
    ];

    private void ConfigureFinanceRejectionReversals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingFinanceRejectionReversalRow>();
        entity.ToTable("FinanceRejectionReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_FinanceRejectionReversals_Identity", FinanceRejectionReversalIdentityCheck);
            table.HasCheckConstraint("CK_FinanceRejectionReversals_Kind", FinanceRejectionReversalKindCheck);
            table.HasCheckConstraint("CK_FinanceRejectionReversals_Reason", FinanceRejectionReversalReasonCheck);
            table.HasCheckConstraint("CK_FinanceRejectionReversals_Status", FinanceRejectionReversalStatusCheck);
            table.HasCheckConstraint("CK_FinanceRejectionReversals_Parent", FinanceRejectionReversalParentCheck);
            table.HasCheckConstraint("CK_FinanceRejectionReversals_Party", FinanceRejectionReversalPartyCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.EventId });
        entity.Property(x => x.EventId).ValueGeneratedNever();
        entity.Property(x => x.SourceKind).HasMaxLength(32).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.ReversalOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000);
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.CorrelationId).HasMaxLength(128);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.ReversalAmount).HasPrecision(38, 18);
        // One rejection per source: Finance rejects a recorded payment once (terminal).
        entity.HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.ProposalId }).IsUnique().HasFilter("[ProposalId] IS NOT NULL");
        entity.HasIndex(x => new { x.CompanyId, x.Status });
        // S9p: one row per Finance reversal movement, whatever event id carried it.
        entity.HasIndex(x => new { x.CompanyId, x.ReversalSourceId }).IsUnique().HasFilter("[ReversalSourceId] IS NOT NULL");
        entity.HasOne<AccountingFinanceRejectionReversalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ParentEventId }).HasPrincipalKey(x => new { x.CompanyId, x.EventId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<AccountingJournalReversalProposalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProposalId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    internal const string FinanceRejectionReplayCountsCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ReadCount] >= 0 AND [HandledCount] >= 0 "
        + "AND [RefusedCount] >= 0 AND [HandledCount] + [RefusedCount] <= [ReadCount]";
    internal const string FinanceRejectionReplayCompletionCheck =
        "[CompletedAtUtc] IS NULL OR [CompletedAtUtc] >= [StartedAtUtc]";

    internal DbSet<AccountingFinanceRejectionReplayRow> FinanceRejectionReplays => Set<AccountingFinanceRejectionReplayRow>();

    private static readonly string[] FinanceRejectionReplayMutableFields =
    [
        nameof(AccountingFinanceRejectionReplayRow.Position), nameof(AccountingFinanceRejectionReplayRow.ReadCount),
        nameof(AccountingFinanceRejectionReplayRow.HandledCount), nameof(AccountingFinanceRejectionReplayRow.RefusedCount),
        nameof(AccountingFinanceRejectionReplayRow.CompletedAtUtc), nameof(AccountingFinanceRejectionReplayRow.UpdatedAtUtc),
    ];

    /// <summary>S9b / FNS-D227/D229: one row per company; the re-read of Finance's outbox is done once it is completed.</summary>
    private void ConfigureFinanceRejectionReplays(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingFinanceRejectionReplayRow>();
        entity.ToTable("FinanceRejectionReplays", Schema, table =>
        {
            table.HasCheckConstraint("CK_FinanceRejectionReplays_Counts", FinanceRejectionReplayCountsCheck);
            table.HasCheckConstraint("CK_FinanceRejectionReplays_Completion", FinanceRejectionReplayCompletionCheck);
        });
        entity.HasKey(x => x.CompanyId);
        entity.Property(x => x.CompanyId).ValueGeneratedNever();
        entity.Property(x => x.Position).HasMaxLength(256).UseCollation(IdentityCollation);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
