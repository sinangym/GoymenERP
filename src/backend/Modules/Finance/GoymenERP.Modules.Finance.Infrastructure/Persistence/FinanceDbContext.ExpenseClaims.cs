using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D142: expense claims. Every table carries the company in its key or foreign key and the company query
/// filter. Lines are insert-only per revision; the header's version is the concurrency token. Nothing is seeded.
/// </summary>
public sealed partial class FinanceDbContext
{
    internal const string ExpenseClaimStatusCheck = "[Status] IN (0, 1, 2)";

    internal DbSet<FinanceExpenseClaimRow> ExpenseClaims => Set<FinanceExpenseClaimRow>();

    internal DbSet<FinanceExpenseClaimLineRow> ExpenseClaimLines => Set<FinanceExpenseClaimLineRow>();

    internal DbSet<FinanceExpenseClaimCommandRow> ExpenseClaimCommands => Set<FinanceExpenseClaimCommandRow>();

    private void ConfigureExpenseClaims(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";

        var claim = modelBuilder.Entity<FinanceExpenseClaimRow>();
        claim.ToTable("ExpenseClaims", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpenseClaims_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND [EmployeeId] <> {emptyGuid} "
                + $"AND [CurrencyId] <> {emptyGuid} AND ([EmployeeUserId] IS NULL OR [EmployeeUserId] <> {emptyGuid})");
            table.HasCheckConstraint("CK_ExpenseClaims_Text",
                "LEN([TotalText]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([LastSavedBy]) > 0 "
                + "AND LEN(LTRIM(RTRIM([Description]))) > 0");
            table.HasCheckConstraint("CK_ExpenseClaims_Version", "[Version] >= 1 AND [LinesRevision] >= 1");
            table.HasCheckConstraint("CK_ExpenseClaims_Status", ExpenseClaimStatusCheck);
            table.HasCheckConstraint("CK_ExpenseClaims_Submitted",
                "([Status] = 0 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) "
                + "OR ([Status] = 1 AND [SubmittedBy] IS NOT NULL AND [SubmittedAtUtc] IS NOT NULL) OR [Status] = 2");
            table.HasCheckConstraint("CK_ExpenseClaims_Withdrawn",
                "([Status] = 2 AND [WithdrawnBy] IS NOT NULL AND [WithdrawnAtUtc] IS NOT NULL "
                + "AND [WithdrawReason] IS NOT NULL AND LEN(LTRIM(RTRIM([WithdrawReason]))) > 0) "
                + "OR ([Status] <> 2 AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL AND [WithdrawReason] IS NULL)");
        });
        claim.HasKey(x => x.Id);
        claim.HasAlternateKey(x => new { x.CompanyId, x.Id });
        claim.Property(x => x.Id).ValueGeneratedNever();
        claim.Property(x => x.Version).IsConcurrencyToken();
        claim.Property(x => x.Description).HasMaxLength(500).IsRequired();
        claim.Property(x => x.TotalText).HasMaxLength(64).IsUnicode(false).IsRequired();
        claim.Property(x => x.PreparedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        claim.Property(x => x.LastSavedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        claim.Property(x => x.SubmittedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        claim.Property(x => x.WithdrawnBy).HasMaxLength(128).UseCollation(IdentityCollation);
        claim.Property(x => x.WithdrawReason).HasMaxLength(1000);
        claim.HasIndex(x => new { x.CompanyId, x.PreparedAtUtc, x.Id });
        claim.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.Status });
        claim.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        claim.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<FinanceExpenseClaimLineRow>();
        line.ToTable("ExpenseClaimLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpenseClaimLines_Identity",
                $"[CompanyId] <> {emptyGuid} AND [ClaimId] <> {emptyGuid} AND [ExpenseItemId] <> {emptyGuid} "
                + $"AND [CostCenterId] <> {emptyGuid} AND [Revision] >= 1 AND [LineNo] >= 1");
            table.HasCheckConstraint("CK_ExpenseClaimLines_Text",
                "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 "
                + "AND LEN(LTRIM(RTRIM([Description]))) > 0");
            table.HasCheckConstraint("CK_ExpenseClaimLines_Receipt",
                "([ReceiptDocumentId] IS NULL AND [ReceiptVersionNo] IS NULL AND [ReceiptSha256] IS NULL) "
                + $"OR ([ReceiptDocumentId] IS NOT NULL AND [ReceiptDocumentId] <> {emptyGuid} "
                + "AND [ReceiptVersionNo] IS NOT NULL AND [ReceiptVersionNo] >= 1 AND [ReceiptSha256] IS NOT NULL AND LEN([ReceiptSha256]) = 64)");
        });
        line.HasKey(x => new { x.CompanyId, x.ClaimId, x.Revision, x.LineNo });
        // Sinan (#1189, via the coordinator): one receipt content (hash) backs at most one claim line in the company; the
        // save checks it under SERIALIZABLE and this index gives the range lock.
        line.HasIndex(x => new { x.CompanyId, x.ReceiptSha256 });
        line.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).IsRequired();
        line.Property(x => x.Description).HasMaxLength(500).IsRequired();
        line.Property(x => x.SpentOn).HasColumnType("date");
        line.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        line.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        line.Property(x => x.ReceiptSha256).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        line.HasOne<FinanceExpenseClaimRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ClaimId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<FinanceExpenseClaimCommandRow>();
        command.ToTable("ExpenseClaimCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpenseClaimCommands_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND ([ClaimId] IS NULL OR [ClaimId] <> {emptyGuid})");
            table.HasCheckConstraint("CK_ExpenseClaimCommands_Content",
                "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 "
                + "AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
        });
        command.HasKey(x => x.Id);
        command.Property(x => x.Id).ValueGeneratedNever();
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false).IsRequired();
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ResultJson).IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash }).IsUnique();
        command.HasIndex(x => new { x.CompanyId, x.ClaimId, x.ActorId });
        command.HasOne<FinanceExpenseClaimRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ClaimId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// A claim moves one version at a time: a draft revision (lines in a new revision equal to the new version), submit
    /// (Draft → Submitted) or withdraw (Draft/Submitted → Withdrawn). Its identity, employee and preparer never change;
    /// lines and command receipts are append-only; nothing is deleted.
    /// </summary>
    private void GuardExpenseClaims()
    {
        foreach (var entry in ChangeTracker.Entries<FinanceExpenseClaimRow>().Where(x => x.State == EntityState.Modified))
        {
            var from = entry.Property(x => x.Status).OriginalValue;
            var to = entry.Entity.Status;
            var oneStep = entry.Entity.Version == entry.Property(x => x.Version).OriginalValue + 1;
            var revised = entry.Entity.LinesRevision != entry.Property(x => x.LinesRevision).OriginalValue;
            var allowed = (from, to) switch
            {
                (FinanceExpenseClaimStatuses.Draft, FinanceExpenseClaimStatuses.Draft) => revised
                    && entry.Entity.LinesRevision == entry.Entity.Version,
                (FinanceExpenseClaimStatuses.Draft, FinanceExpenseClaimStatuses.Submitted)
                    or (FinanceExpenseClaimStatuses.Draft, FinanceExpenseClaimStatuses.Withdrawn)
                    or (FinanceExpenseClaimStatuses.Submitted, FinanceExpenseClaimStatuses.Withdrawn) => !revised,
                _ => false,
            };
            if (!oneStep || !allowed)
                throw new InvalidOperationException("Masraf beyanı yalnız taslak düzeltme, gönderme veya geri çekme adımıyla değişir.");
        }

        if (ChangeTracker.Entries<FinanceExpenseClaimRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceExpenseClaimLineRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceExpenseClaimCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Masraf beyanı satırları ve komut kayıtları değişmez; beyan silinmez.");
    }
}
