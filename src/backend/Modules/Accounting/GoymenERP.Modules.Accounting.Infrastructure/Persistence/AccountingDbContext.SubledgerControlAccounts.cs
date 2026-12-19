using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    /// <summary>İP-08 / M1: the known sub-ledger kinds, and the treasury kinds name exactly one treasury account.</summary>
    internal const string SubledgerControlAccountKindCheck =
        "([SubledgerKind] IN (N'Bank', N'Cash') AND [ScopeId] IS NOT NULL "
        + "AND [ScopeId] <> '00000000-0000-0000-0000-000000000000') OR "
        + "([SubledgerKind] IN (N'Party', N'Stock') AND [ScopeId] IS NULL)";

    /// <summary>
    /// FNS-D140 maker-checker: a waiting change names its preparer and differs from the approved state; an active row has
    /// an approval; the approver of the last change is never its preparer (uniqueidentifier: an exact comparison).
    /// </summary>
    internal const string SubledgerControlAccountApprovalCheck =
        "(([PendingIsActive] IS NULL AND [RequestedByUserId] IS NULL AND [RequestedAtUtc] IS NULL) OR "
        + "([PendingIsActive] IS NOT NULL AND [PendingIsActive] <> [IsActive] AND [RequestedByUserId] IS NOT NULL "
        + "AND [RequestedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [RequestedAtUtc] IS NOT NULL)) AND "
        + "(([ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedRequestedByUserId] IS NULL AND [IsActive] = 0) OR "
        + "([ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedRequestedByUserId] IS NOT NULL "
        + "AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ApprovedByUserId] <> [ApprovedRequestedByUserId]))";

    internal const string SubledgerControlAccountIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [AccountId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CreatedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [UpdatedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND ([CurrencyId] IS NULL OR [CurrencyId] <> '00000000-0000-0000-0000-000000000000') "
        + "AND LEN([AccountCode]) > 0 AND [Version] >= 1";

    internal DbSet<AccountingSubledgerControlAccountRow> SubledgerControlAccounts => Set<AccountingSubledgerControlAccountRow>();

    private void ConfigureSubledgerControlAccounts(ModelBuilder model)
    {
        var entity = model.Entity<AccountingSubledgerControlAccountRow>();
        entity.ToTable("SubledgerControlAccounts", Schema, table =>
        {
            table.HasCheckConstraint("CK_SubledgerControlAccounts_Identity", SubledgerControlAccountIdentityCheck);
            table.HasCheckConstraint("CK_SubledgerControlAccounts_Kind", SubledgerControlAccountKindCheck);
            table.HasCheckConstraint("CK_SubledgerControlAccounts_Approval", SubledgerControlAccountApprovalCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AccountCode).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.SubledgerKind).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One ACTIVE row per account of the company, under any race.
        entity.HasIndex(x => new { x.CompanyId, x.AccountId })
            .IsUnique()
            .HasFilter("[IsActive] = 1")
            .HasDatabaseName("UX_SubledgerControlAccounts_ActiveAccount");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
