using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal const string OpeningCutoffDateIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ProposedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CreatedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [UpdatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1";

    internal const string OpeningCutoffDateStatusCheck = "[Status] IN (N'Proposed', N'Approved')";

    /// <summary>
    /// Maker ≠ checker: an approved date names its approver and the proposer of that date, and they differ
    /// (uniqueidentifier: an exact, collation-free comparison). An Approved row's latest proposal IS the approved date.
    /// </summary>
    internal const string OpeningCutoffDateApprovalCheck =
        "(([CutoffDate] IS NULL AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL "
        + "AND [ApprovedProposedByUserId] IS NULL AND [Status] = N'Proposed') OR "
        + "([CutoffDate] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL "
        + "AND [ApprovedProposedByUserId] IS NOT NULL "
        + "AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ApprovedByUserId] <> [ApprovedProposedByUserId])) AND "
        + "([Status] = N'Proposed' OR ([ProposedCutoffDate] = [CutoffDate] "
        + "AND [ProposedByUserId] = [ApprovedProposedByUserId]))";

    internal DbSet<AccountingOpeningCutoffDateRow> OpeningCutoffDates => Set<AccountingOpeningCutoffDateRow>();

    private void ConfigureOpeningCutoffDates(ModelBuilder model)
    {
        var entity = model.Entity<AccountingOpeningCutoffDateRow>();
        entity.ToTable("OpeningCutoffDates", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningCutoffDates_Identity", OpeningCutoffDateIdentityCheck);
            table.HasCheckConstraint("CK_OpeningCutoffDates_Status", OpeningCutoffDateStatusCheck);
            table.HasCheckConstraint("CK_OpeningCutoffDates_Approval", OpeningCutoffDateApprovalCheck);
        });
        // One definition per company: the company is the key.
        entity.HasKey(x => x.CompanyId);
        entity.Property(x => x.CompanyId).ValueGeneratedNever();
        entity.Property(x => x.Status).HasMaxLength(16).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
