using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    /// <summary>
    /// S26c: a draft waiting for the General Manager (4) or rejected by them (3) names no approver, period or journal (the
    /// manager's approval and the period sit on the step row); 1 and 2 are unchanged.
    /// </summary>
    internal const string NormalJournalDraftStatusCheck =
        "([Status] IN (1, 3, 4) AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [PeriodId] IS NULL AND [PostedJournalId] IS NULL) OR "
        + "([Status] = 2 AND [ApprovedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ApprovedAtUtc] IS NOT NULL AND [PeriodId] IS NOT NULL AND [PeriodId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PostedJournalId] = [Id])";

    internal const string NormalJournalDraftGeneralManagerStepIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ManagerApprovedBy] <> '00000000-0000-0000-0000-000000000000' AND [PeriodId] <> '00000000-0000-0000-0000-000000000000'";

    internal DbSet<AccountingNormalJournalDraftGeneralManagerStepRow> NormalJournalDraftGeneralManagerSteps =>
        Set<AccountingNormalJournalDraftGeneralManagerStepRow>();

    private static readonly string[] NormalJournalDraftGeneralManagerStepMutableFields =
    [
        nameof(AccountingNormalJournalDraftGeneralManagerStepRow.Status), nameof(AccountingNormalJournalDraftGeneralManagerStepRow.DecidedBy),
        nameof(AccountingNormalJournalDraftGeneralManagerStepRow.DecidedAtUtc),
        nameof(AccountingNormalJournalDraftGeneralManagerStepRow.DecisionReason),
    ];

    private void ConfigureNormalJournalDraftGeneralManagerSteps(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingNormalJournalDraftGeneralManagerStepRow>();
        entity.ToTable("NormalJournalDraftGeneralManagerSteps", Schema, table =>
        {
            // The same facts, status and maker/checker rules as the reversal step (S26b), one rule for every journal.
            table.HasCheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_Identity", NormalJournalDraftGeneralManagerStepIdentityCheck);
            table.HasCheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_Facts", JournalReversalGeneralManagerStepFactsCheck);
            table.HasCheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_Status", JournalReversalGeneralManagerStepStatusCheck);
            table.HasCheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_MakerChecker", JournalReversalGeneralManagerStepMakerCheckerCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.DraftId });
        entity.Property(x => x.LimitTl).HasPrecision(19, 2);
        entity.Property(x => x.TotalDebit).HasPrecision(38, 18);
        entity.Property(x => x.DecisionReason).HasMaxLength(1024);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.Status });
        entity.HasOne<NormalJournalDraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<PeriodRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PeriodId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
