using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingProductAccountRuleRow> ProductAccountRules => Set<AccountingProductAccountRuleRow>();
    internal DbSet<AccountingAccountPostingMarkRow> AccountPostingMarks => Set<AccountingAccountPostingMarkRow>();

    private const string EmptyId = "'00000000-0000-0000-0000-000000000000'";

    /// <summary>A pending row has no decision; every other one names a decider who is not the proposer.</summary>
    internal const string TwoPersonRuleDecisionCheck =
        "([Status] = 1 AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL) OR "
        + "([Status] IN (2, 3, 4) AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedByUserId] <> [ProposedByUserId])";

    internal const string ProductAccountRuleCheck =
        "[Id] <> " + EmptyId + " AND [CompanyId] <> " + EmptyId + " AND [ProductId] <> " + EmptyId + " AND [Version] >= 1 AND LEN([Reason]) > 0 "
        + "AND [Role] IN (N'150', N'151', N'152', N'153') AND ([LocationId] IS NULL OR [BranchId] IS NULL) "
        + "AND (([Effect] = 1 AND [AccountId] IS NOT NULL AND [AccountCode] IS NOT NULL) "
        + "OR ([Effect] IN (2, 3) AND [AccountId] IS NULL AND [AccountCode] IS NULL))";

    internal const string AccountPostingMarkCheck =
        "[Id] <> " + EmptyId + " AND [CompanyId] <> " + EmptyId + " AND [AccountId] <> " + EmptyId + " AND [Version] >= 1 AND LEN([Reason]) > 0 "
        + "AND LEN([AccountCode]) > 0";

    private void ConfigureProductAccounts(ModelBuilder model)
    {
        var rule = model.Entity<AccountingProductAccountRuleRow>();
        rule.ToTable("ProductAccountRules", Schema, table =>
        {
            table.HasCheckConstraint("CK_ProductAccountRules_Rule", ProductAccountRuleCheck);
            table.HasCheckConstraint("CK_ProductAccountRules_Decision", TwoPersonRuleDecisionCheck);
        });
        rule.Property(x => x.Role).HasMaxLength(8).UseCollation(IdentityCollation);
        rule.Property(x => x.AccountCode).HasMaxLength(128).UseCollation(IdentityCollation);
        // An approved row runs until the next approved first day of the same subject, so one row per first day is all it
        // takes for two periods never to overlap. NULL warehouse and branch compare equal in this index on purpose.
        rule.HasIndex(x => new { x.CompanyId, x.ProductId, x.Role, x.LocationId, x.BranchId, x.ValidFrom }).IsUnique()
            .HasFilter("[Status] = 2").HasDatabaseName("UX_ProductAccountRules_InForce");
        TwoPersonRule(rule);

        var mark = model.Entity<AccountingAccountPostingMarkRow>();
        mark.ToTable("AccountPostingMarks", Schema, table =>
        {
            table.HasCheckConstraint("CK_AccountPostingMarks_Mark", AccountPostingMarkCheck);
            table.HasCheckConstraint("CK_AccountPostingMarks_Decision", TwoPersonRuleDecisionCheck);
        });
        mark.Property(x => x.AccountCode).HasMaxLength(128).UseCollation(IdentityCollation);
        mark.HasIndex(x => new { x.CompanyId, x.AccountId }).IsUnique().HasFilter("[Status] = 2").HasDatabaseName("UX_AccountPostingMarks_InForce");
        TwoPersonRule(mark);
        rule.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        mark.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static void TwoPersonRule<TRow>(EntityTypeBuilder<TRow> row) where TRow : AccountingTwoPersonRuleRow, IAccountingTenantRow
    {
        row.HasKey(x => new { x.CompanyId, x.Id });
        row.Property(x => x.Reason).HasMaxLength(500);
        row.Property(x => x.DecisionNote).HasMaxLength(500);
        row.Property(x => x.Version).IsConcurrencyToken();
        row.Property(x => x.RowVersion).IsRowVersion();
        row.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}
