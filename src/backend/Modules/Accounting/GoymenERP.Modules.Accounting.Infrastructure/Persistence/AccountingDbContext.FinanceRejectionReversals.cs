using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal const string FinanceRejectionReversalIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EventId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [RecordedBy] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> [RecordedBy]";
    internal const string FinanceRejectionReversalKindCheck = "[SourceKind] IN ('expense-payment')";
    internal const string FinanceRejectionReversalReasonCheck = "LEN([Reason]) > 0";
    internal const string FinanceRejectionReversalStatusCheck =
        "([Status] IN (1,2) AND [ProposalId] IS NULL) OR ([Status] = 3 AND [ProposalId] IS NOT NULL)";

    internal DbSet<AccountingFinanceRejectionReversalRow> FinanceRejectionReversals => Set<AccountingFinanceRejectionReversalRow>();

    private static readonly string[] FinanceRejectionReversalMutableFields =
    [
        nameof(AccountingFinanceRejectionReversalRow.Status), nameof(AccountingFinanceRejectionReversalRow.ProposalId),
        nameof(AccountingFinanceRejectionReversalRow.UpdatedAtUtc),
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
        });
        entity.HasKey(x => new { x.CompanyId, x.EventId });
        entity.Property(x => x.EventId).ValueGeneratedNever();
        entity.Property(x => x.SourceKind).HasMaxLength(32).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.ReversalOn).HasColumnType("date");
        entity.Property(x => x.Reason).HasMaxLength(1000);
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.CorrelationId).HasMaxLength(128);
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One rejection per source: Finance rejects a recorded payment once (terminal).
        entity.HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.ProposalId }).IsUnique().HasFilter("[ProposalId] IS NOT NULL");
        entity.HasIndex(x => new { x.CompanyId, x.Status });
        entity.HasOne<AccountingJournalReversalProposalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProposalId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
