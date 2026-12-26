using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal const string JournalReversalProposalStatusCheck =
        "([Status] = 1 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR "
        + "([Status] = 2 AND [ReversalJournalId] IS NOT NULL AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR "
        + "([Status] = 3 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecisionReason]) > 0) OR "
        + "([Status] = 4 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL)";

    internal const string JournalReversalGeneralManagerStepIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposalId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ManagerApprovedBy] <> '00000000-0000-0000-0000-000000000000'";

    internal const string JournalReversalGeneralManagerStepFactsCheck =
        "[TotalDebit] >= 0 AND (([LimitTl] IS NULL AND [LimitVersion] = 0) OR ([LimitTl] IS NOT NULL AND [LimitTl] >= 0 AND [LimitVersion] >= 1))";

    internal const string JournalReversalGeneralManagerStepStatusCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR "
        + "([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR "
        + "([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecisionReason]) > 0)";

    internal const string JournalReversalGeneralManagerStepMakerCheckerCheck =
        "[DecidedBy] IS NULL OR ([DecidedBy] <> '00000000-0000-0000-0000-000000000000' AND [DecidedBy] <> [ManagerApprovedBy])";

    internal DbSet<AccountingJournalReversalGeneralManagerStepRow> JournalReversalGeneralManagerSteps =>
        Set<AccountingJournalReversalGeneralManagerStepRow>();

    private static readonly string[] JournalReversalGeneralManagerStepMutableFields =
    [
        nameof(AccountingJournalReversalGeneralManagerStepRow.Status), nameof(AccountingJournalReversalGeneralManagerStepRow.DecidedBy),
        nameof(AccountingJournalReversalGeneralManagerStepRow.DecidedAtUtc), nameof(AccountingJournalReversalGeneralManagerStepRow.DecisionReason),
    ];

    private void ConfigureJournalReversalGeneralManagerSteps(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AccountingJournalReversalGeneralManagerStepRow>();
        entity.ToTable("JournalReversalGeneralManagerSteps", Schema, table =>
        {
            table.HasCheckConstraint("CK_JournalReversalGeneralManagerSteps_Identity", JournalReversalGeneralManagerStepIdentityCheck);
            table.HasCheckConstraint("CK_JournalReversalGeneralManagerSteps_Facts", JournalReversalGeneralManagerStepFactsCheck);
            table.HasCheckConstraint("CK_JournalReversalGeneralManagerSteps_Status", JournalReversalGeneralManagerStepStatusCheck);
            table.HasCheckConstraint("CK_JournalReversalGeneralManagerSteps_MakerChecker", JournalReversalGeneralManagerStepMakerCheckerCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.ProposalId });
        entity.Property(x => x.LimitTl).HasPrecision(19, 2);
        entity.Property(x => x.TotalDebit).HasPrecision(38, 18);
        entity.Property(x => x.DecisionReason).HasMaxLength(1024);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.Status });
        entity.HasOne<AccountingJournalReversalProposalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProposalId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
