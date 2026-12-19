using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    /// <summary>İP-08 / M1: the known sub-ledger kinds, and the treasury kinds name exactly one treasury account.</summary>
    internal const string SubledgerControlAccountKindCheck =
        "([SubledgerKind] IN (N'Bank', N'Cash') AND [ScopeId] IS NOT NULL "
        + "AND [ScopeId] <> '00000000-0000-0000-0000-000000000000') OR "
        + "([SubledgerKind] IN (N'Receivable', N'Payable', N'Stock') AND [ScopeId] IS NULL)";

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
