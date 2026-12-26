using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>Stored states of a bank confirmation (S02).</summary>
internal static class FinanceBankConfirmationStatuses
{
    public const int Recorded = 1;
    public const int Confirmed = 2;
    public const int Rejected = 3;
}

/// <summary>
/// S02: one bank leg's confirmation. The facts are the source's, frozen when the bank number was entered; the number is the
/// normalised bank transaction / slip number with its bulk line (or none). Version 1 = recorded; version 2 = decided (confirmed or
/// rejected), or reopened for reuse; version 3 = decided after a reuse opening. Never deleted; a decided record never changes.
/// </summary>
internal sealed class FinanceBankConfirmationRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public int SourceKind { get; set; }
    public Guid SourceId { get; set; }
    public Guid BankAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly TransactionOn { get; set; }
    public int Direction { get; set; }
    public string ReferenceNo { get; set; } = string.Empty;
    public int? LineNo { get; set; }
    public int Status { get; set; }
    public bool ReuseRequested { get; set; }
    public bool ReuseOpened { get; set; }
    public string? ReuseReason { get; set; }
    public string? ReuseOpenedBy { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }

    /// <summary>
    /// inceleme: which use of the number this is on the account and line: 0 for the ordinary use, 1, 2, ... for each reuse
    /// the bank made (a reuse is asked only after an earlier use whose source no longer stands). At most one standing (recorded or
    /// confirmed) record per number, line and use: <c>UX_BankConfirmations_StandingUse</c>.
    /// </summary>
    public int UseSequence { get; set; }

    /// <summary>
    /// inceleme: the number without separators (- / . _) and leading zeros; another record with the same loose key but a
    /// different number is shown to the confirmer as a look-alike (never refused on it).
    /// </summary>
    public string LooseKey { get; set; } = string.Empty;

    /// <summary>
    /// inceleme: a confirmation whose source never took its bank effect is revoked by another person with a reason: the record
    /// becomes rejected (the confirmer and the decision time stay), and who revoked it and when are kept here.
    /// </summary>
    public string? RevokedBy { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }

    /// <summary>FNS-D291: the recorder's reason for a same-number-other-line or look-alike record of the same amount and direction.</summary>
    public string? SimilarReason { get; set; }
}

/// <summary>The stored answer of one bank confirmation command (idempotency replay).</summary>
internal sealed class FinanceBankConfirmationCommandRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal DbSet<FinanceBankConfirmationRow> BankConfirmations => Set<FinanceBankConfirmationRow>();
    internal DbSet<FinanceBankConfirmationCommandRow> BankConfirmationCommands => Set<FinanceBankConfirmationCommandRow>();

    private void ConfigureBankConfirmations(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";
        var row = modelBuilder.Entity<FinanceBankConfirmationRow>();
        row.ToTable("BankConfirmations", Schema, table =>
        {
            table.HasCheckConstraint("CK_BankConfirmations_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND [SourceId] <> {emptyGuid} AND [BankAccountId] <> {emptyGuid} "
                + $"AND [CurrencyId] <> {emptyGuid} AND [SourceKind] IN (1,2,3,4,5,6,7,8) AND [Direction] IN (1,2)");
            table.HasCheckConstraint("CK_BankConfirmations_Text",
                "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND LEN([ReferenceNo]) > 0 AND LEN([RecordedBy]) > 0 "
                + "AND ([LineNo] IS NULL OR [LineNo] > 0)");
            table.HasCheckConstraint("CK_BankConfirmations_State",
                "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) "
                + "OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL) "
                + "OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([RejectionReason]) > 0)");
            table.HasCheckConstraint("CK_BankConfirmations_Reuse",
                "(([ReuseOpened] = 0 AND [ReuseReason] IS NULL AND [ReuseOpenedBy] IS NULL) "
                + "OR ([ReuseOpened] = 1 AND [ReuseRequested] = 1 AND LEN([ReuseReason]) > 0 AND [ReuseOpenedBy] IS NOT NULL "
                + "AND [ReuseOpenedBy] <> [RecordedBy])) "
                + "AND (([ReuseRequested] = 0 AND [UseSequence] = 0) OR ([ReuseRequested] = 1 AND [UseSequence] > 0))");
            // inceleme: the confirmer is never the one who entered the number; a revocation is a rejection by another person.
            table.HasCheckConstraint("CK_BankConfirmations_People",
                "([Status] <> 2 OR [DecidedBy] <> [RecordedBy]) "
                + "AND (([RevokedBy] IS NULL AND [RevokedAtUtc] IS NULL) "
                + "OR ([Status] = 3 AND [RevokedBy] IS NOT NULL AND [RevokedAtUtc] IS NOT NULL AND [RevokedBy] <> [RecordedBy]))");
        });
        row.HasKey(x => x.Id);
        row.Property(x => x.Id).ValueGeneratedNever();
        row.Property(x => x.Version).IsConcurrencyToken();
        row.Property(x => x.AmountText).HasMaxLength(128).IsUnicode(false).IsRequired();
        row.Property(x => x.TransactionOn).HasColumnType("date");
        row.Property(x => x.ReferenceNo).HasMaxLength(64).UseCollation(IdentityCollation).IsRequired();
        row.Property(x => x.ReuseReason).HasMaxLength(1000);
        row.Property(x => x.ReuseOpenedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        row.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        row.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        row.Property(x => x.RejectionReason).HasMaxLength(1000);
        row.Property(x => x.LooseKey).HasMaxLength(64).UseCollation(IdentityCollation).IsRequired();
        row.Property(x => x.RevokedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        row.Property(x => x.SimilarReason).HasMaxLength(1000);
        // The number's range on one bank account is read under SERIALIZABLE by every record: the index gives the key-range lock
        // that makes a concurrent record of the same number wait for, or lose to, the first.
        row.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.ReferenceNo });
        // inceleme: one standing record per number, line and use (a NULL line is one line here: SQL Server's unique index
        // treats NULLs as equal). Two records racing for the same use lose to the first even outside the service.
        row.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.ReferenceNo, x.LineNo, x.UseSequence })
            .IsUnique().HasFilter("[Status] IN (1, 2)").HasDatabaseName("UX_BankConfirmations_StandingUse");
        row.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.LooseKey });
        row.HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId, x.BankAccountId, x.Status });
        row.HasOne<BankAccountRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BankAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<FinanceBankConfirmationCommandRow>();
        command.ToTable("BankConfirmationCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_BankConfirmationCommands_Content",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 "
                + "AND LEN([ActorId]) > 0 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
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
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>A confirmation is never deleted; its facts and number never change; a decision is made once.</summary>
    private void GuardBankConfirmations()
    {
        if (ChangeTracker.Entries<FinanceBankConfirmationRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceBankConfirmationCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Banka teyidi silinmez; komut cevabı değişmez.");
        foreach (var entry in ChangeTracker.Entries<FinanceBankConfirmationRow>().Where(x => x.State == EntityState.Modified))
        {
            var original = entry.OriginalValues;
            var row = entry.Entity;
            var factsSame = original.GetValue<int>(nameof(row.SourceKind)) == row.SourceKind
                && original.GetValue<Guid>(nameof(row.SourceId)) == row.SourceId
                && original.GetValue<Guid>(nameof(row.BankAccountId)) == row.BankAccountId
                && original.GetValue<Guid>(nameof(row.CurrencyId)) == row.CurrencyId
                && original.GetValue<string>(nameof(row.AmountText)) == row.AmountText
                && original.GetValue<DateOnly>(nameof(row.TransactionOn)) == row.TransactionOn
                && original.GetValue<int>(nameof(row.Direction)) == row.Direction
                && original.GetValue<string>(nameof(row.ReferenceNo)) == row.ReferenceNo
                && original.GetValue<int?>(nameof(row.LineNo)) == row.LineNo
                && original.GetValue<string>(nameof(row.RecordedBy)) == row.RecordedBy
                && original.GetValue<int>(nameof(row.UseSequence)) == row.UseSequence
                && original.GetValue<string>(nameof(row.LooseKey)) == row.LooseKey
                && original.GetValue<string?>(nameof(row.SimilarReason)) == row.SimilarReason;
            var wasRecorded = original.GetValue<int>(nameof(row.Status)) == FinanceBankConfirmationStatuses.Recorded
                // S02 (A): a virman's rejection releases the other leg's confirmed (never claimed) number as well.
                || (row.SourceKind == (int)FinanceBankSourceV1.TreasuryTransfer && row.Status == FinanceBankConfirmationStatuses.Rejected
                    && original.GetValue<int>(nameof(row.Status)) == FinanceBankConfirmationStatuses.Confirmed)
                // inceleme: a confirmed number whose source took no bank effect is revoked (rejected) by another person.
                || (row.RevokedBy is not null && row.Status == FinanceBankConfirmationStatuses.Rejected
                    && original.GetValue<int>(nameof(row.Status)) == FinanceBankConfirmationStatuses.Confirmed
                    && original.GetValue<string?>(nameof(row.RevokedBy)) is null);
            if (!factsSame || !wasRecorded || row.Version != original.GetValue<long>(nameof(row.Version)) + 1)
                throw new InvalidOperationException("Banka teyidinin olguları değişmez; karar bir kez verilir.");
        }
    }
}
