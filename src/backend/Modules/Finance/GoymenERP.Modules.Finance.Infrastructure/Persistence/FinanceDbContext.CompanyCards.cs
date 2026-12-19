using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FNS-D201 (E-42; FNS-D9, DEC-FIN-015): one company credit card of an issuing bank, in one currency. Opened, re-limited and
/// closed only by an approved proposal; only the last four digits of the card number are stored. Never deleted.
/// </summary>
internal sealed class FinanceCompanyCardRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid BankPartyId { get; set; }
    public Guid BankCompanyAccountId { get; set; }
    public Guid PaymentBankAccountId { get; set; }
    public required string Label { get; set; }
    public required string LastFour { get; set; }
    public Guid CurrencyId { get; set; }
    public required string LimitAmountText { get; set; }
    public int Status { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public required string UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long Version { get; set; }
}

/// <summary>A maker-checker proposal to open, re-limit or close a card; only its single decision is ever written.</summary>
internal sealed class FinanceCompanyCardProposalRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CardId { get; set; }
    public int Kind { get; set; }
    public Guid BankPartyId { get; set; }
    public Guid BankCompanyAccountId { get; set; }
    public Guid PaymentBankAccountId { get; set; }
    public required string Label { get; set; }
    public required string LastFour { get; set; }
    public Guid CurrencyId { get; set; }
    public string? LimitAmountText { get; set; }
    public long? CardExpectedVersion { get; set; }
    public required string Reason { get; set; }
    public int Status { get; set; }
    public required string ProposedBy { get; set; }
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
}

/// <summary>One spend (slip); it joins one statement once, or is cancelled before that. No money moves.</summary>
internal sealed class FinanceCompanyCardSpendRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CardId { get; set; }
    public DateOnly SpentOn { get; set; }
    public required string AmountText { get; set; }
    public required string DocumentReference { get; set; }
    public required string SpenderUserId { get; set; }
    // KK-1b: exactly one of the two — an expense slip names its Settings expense type; a supplier invoice paid by card names
    // the supplier's payable open item it closes (SINAN-CEVAP Issue #1189 7872683579 item 2: the supplier debt becomes card debt).
    public Guid? ExpenseItemId { get; set; }
    public Guid? PayableOpenItemId { get; set; }
    public string? Description { get; set; }
    public Guid? StatementId { get; set; }
    public int Status { get; set; }
    public string? CancelReason { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    // KK-1b: the business day a supplier invoice card payment was cancelled (the payable item's amount returns from it).
    public DateOnly? CancelledOn { get; set; }
    public long Version { get; set; }
}

/// <summary>The bank's statement of a card; its total is fixed at creation. A payment link steps its version.</summary>
internal sealed class FinanceCompanyCardStatementRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CardId { get; set; }
    public DateOnly StatementDate { get; set; }
    public DateOnly DueDate { get; set; }
    public string? Reference { get; set; }
    public required string TotalAmountText { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? LastPaymentBy { get; set; }
    public DateTimeOffset? LastPaymentAtUtc { get; set; }
    public long Version { get; set; }
}

/// <summary>One recorded bank expense payment linked to a statement; immutable, one link per payment.</summary>
internal sealed class FinanceCompanyCardStatementPaymentRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid StatementId { get; set; }
    public Guid ExpensePaymentId { get; set; }
    public required string AmountText { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>The immutable idempotency receipt of one company card command.</summary>
internal sealed class FinanceCompanyCardCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public required string CommandName { get; set; }
    public required string KeyHash { get; set; }
    public required string ActorId { get; set; }
    public required string PayloadHash { get; set; }
    public required string ResultJson { get; set; }
}

internal static class FinanceCompanyCardStates
{
    public const int CardActive = 1;
    public const int CardClosed = 2;
    public const int Open = 1;
    public const int ChangeLimit = 2;
    public const int Close = 3;
    public const int Proposed = 1;
    public const int Approved = 2;
    public const int Rejected = 3;
    public const int SpendRecorded = 1;
    public const int SpendCancelled = 2;
}

public sealed partial class FinanceDbContext
{
    internal DbSet<FinanceCompanyCardRow> CompanyCards => Set<FinanceCompanyCardRow>();
    internal DbSet<FinanceCompanyCardProposalRow> CompanyCardProposals => Set<FinanceCompanyCardProposalRow>();
    internal DbSet<FinanceCompanyCardSpendRow> CompanyCardSpends => Set<FinanceCompanyCardSpendRow>();
    internal DbSet<FinanceCompanyCardStatementRow> CompanyCardStatements => Set<FinanceCompanyCardStatementRow>();
    internal DbSet<FinanceCompanyCardStatementPaymentRow> CompanyCardStatementPayments => Set<FinanceCompanyCardStatementPaymentRow>();
    internal DbSet<FinanceCompanyCardCommandRow> CompanyCardCommands => Set<FinanceCompanyCardCommandRow>();

    // The last four digits only: exactly four ASCII digits, never a longer number.
    private const string CardLastFourCheck = "LEN([LastFour]) = 4 AND [LastFour] NOT LIKE '%[^0-9]%' AND LEN([Label]) > 0";

    internal static readonly string CompanyCardCheck = "[Id] <> " + DbsEmptyGuid + " AND [CompanyId] <> " + DbsEmptyGuid
        + " AND [BankPartyId] <> " + DbsEmptyGuid + " AND [BankCompanyAccountId] <> " + DbsEmptyGuid + " AND [PaymentBankAccountId] <> " + DbsEmptyGuid + " AND [CurrencyId] <> "
        + DbsEmptyGuid + " AND [Status] IN (1, 2) AND [Version] >= 1 AND " + CardLastFourCheck + " AND "
        + DbsPositiveAmount("LimitAmountText");

    internal static readonly string CompanyCardProposalShapeCheck = "[Id] <> " + DbsEmptyGuid + " AND [CardId] <> " + DbsEmptyGuid
        + " AND [Kind] IN (1, 2, 3) AND [Version] >= 1 AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0 AND " + CardLastFourCheck
        + " AND (([Kind] = 1 AND [CardExpectedVersion] IS NULL AND [LimitAmountText] IS NOT NULL) "
        + "OR ([Kind] = 2 AND [CardExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NOT NULL) "
        + "OR ([Kind] = 3 AND [CardExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NULL)) "
        + "AND ([LimitAmountText] IS NULL OR (" + DbsPositiveAmount("LimitAmountText") + "))";

    internal static readonly string CompanyCardSpendCheck = "[Id] <> " + DbsEmptyGuid + " AND [CardId] <> " + DbsEmptyGuid
        + " AND (([ExpenseItemId] IS NOT NULL AND [ExpenseItemId] <> " + DbsEmptyGuid + " AND [PayableOpenItemId] IS NULL) "
        + "OR ([ExpenseItemId] IS NULL AND [PayableOpenItemId] IS NOT NULL AND [PayableOpenItemId] <> " + DbsEmptyGuid + "))"
        + " AND ([CancelledOn] IS NULL OR [Status] = 2) AND ([PayableOpenItemId] IS NULL OR [Status] = 1 OR [CancelledOn] IS NOT NULL)"
        + " AND [Version] >= 1 AND LEN([DocumentReference]) > 0 "
        + "AND LEN([SpenderUserId]) > 0 AND LEN([CreatedBy]) > 0 AND " + DbsPositiveAmount("AmountText")
        + " AND (([Status] = 1 AND [CancelReason] IS NULL AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL) "
        + "OR ([Status] = 2 AND [StatementId] IS NULL AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0 "
        + "AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL))";

    internal static readonly string CompanyCardStatementCheck = "[Id] <> " + DbsEmptyGuid + " AND [CardId] <> " + DbsEmptyGuid
        + " AND [Version] >= 1 AND [DueDate] >= [StatementDate] AND LEN([CreatedBy]) > 0 AND " + DbsPositiveAmount("TotalAmountText")
        + " AND (([LastPaymentBy] IS NULL AND [LastPaymentAtUtc] IS NULL AND [Version] = 1) OR (LEN([LastPaymentBy]) > 0 AND [LastPaymentAtUtc] IS NOT NULL AND [Version] > 1))";

    private void ConfigureCompanyCards(ModelBuilder model)
    {
        var card = model.Entity<FinanceCompanyCardRow>();
        card.ToTable("CompanyCards", Schema, table => table.HasCheckConstraint("CK_CompanyCards_Shape", CompanyCardCheck));
        card.HasKey(x => new { x.CompanyId, x.Id });
        card.Property(x => x.Id).ValueGeneratedNever();
        card.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        card.Property(x => x.Label).HasMaxLength(100);
        card.Property(x => x.LastFour).HasMaxLength(4).IsUnicode(false).IsFixedLength();
        card.Property(x => x.LimitAmountText).HasMaxLength(64).IsUnicode(false);
        card.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        card.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        card.Property(x => x.Version).IsConcurrencyToken();
        // One active card per bank account, last four digits and currency.
        card.HasIndex(x => new { x.CompanyId, x.BankCompanyAccountId, x.LastFour, x.CurrencyId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_CompanyCards_Active");
        card.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);

        var proposal = model.Entity<FinanceCompanyCardProposalRow>();
        proposal.ToTable("CompanyCardProposals", Schema, table =>
        {
            table.HasCheckConstraint("CK_CompanyCardProposals_Shape", CompanyCardProposalShapeCheck);
            table.HasCheckConstraint("CK_CompanyCardProposals_Decision", DbsProposalDecisionCheck);
        });
        proposal.HasKey(x => new { x.CompanyId, x.Id });
        proposal.Property(x => x.Id).ValueGeneratedNever();
        proposal.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        proposal.Property(x => x.Label).HasMaxLength(100);
        proposal.Property(x => x.LastFour).HasMaxLength(4).IsUnicode(false).IsFixedLength();
        proposal.Property(x => x.LimitAmountText).HasMaxLength(64).IsUnicode(false);
        proposal.Property(x => x.Reason).HasMaxLength(1000);
        proposal.Property(x => x.DecisionReason).HasMaxLength(1000);
        proposal.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        proposal.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        proposal.Property(x => x.Version).IsConcurrencyToken();
        proposal.HasIndex(x => new { x.CompanyId, x.CardId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_CompanyCardProposals_PendingCard");
        proposal.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc });
        proposal.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);

        var spend = model.Entity<FinanceCompanyCardSpendRow>();
        spend.ToTable("CompanyCardSpends", Schema, table => table.HasCheckConstraint("CK_CompanyCardSpends_Shape", CompanyCardSpendCheck));
        spend.HasKey(x => new { x.CompanyId, x.Id });
        spend.Property(x => x.Id).ValueGeneratedNever();
        spend.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        spend.Property(x => x.SpentOn).HasColumnType("date");
        spend.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false);
        spend.Property(x => x.DocumentReference).HasMaxLength(128);
        spend.Property(x => x.SpenderUserId).HasMaxLength(128).UseCollation(IdentityCollation);
        spend.Property(x => x.Description).HasMaxLength(500);
        spend.Property(x => x.CancelReason).HasMaxLength(1000);
        spend.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        spend.Property(x => x.ClosedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        spend.Property(x => x.Version).IsConcurrencyToken();
        spend.HasIndex(x => new { x.CompanyId, x.CardId, x.Status, x.SpentOn });
        spend.HasIndex(x => new { x.CompanyId, x.StatementId });
        spend.Property(x => x.CancelledOn).HasColumnType("date");
        // KK-1b: the supplier payable a card payment closes (company-leading, never deleted).
        spend.HasIndex(x => new { x.CompanyId, x.PayableOpenItemId }).HasFilter("[PayableOpenItemId] IS NOT NULL")
            .HasDatabaseName("IX_CompanyCardSpends_PayableOpenItem");
        spend.HasOne<FinanceOpenItemRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PayableOpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        spend.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        spend.HasOne<FinanceCompanyCardRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CardId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        spend.HasOne<FinanceCompanyCardStatementRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.StatementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var statement = model.Entity<FinanceCompanyCardStatementRow>();
        statement.ToTable("CompanyCardStatements", Schema, table =>
            table.HasCheckConstraint("CK_CompanyCardStatements_Shape", CompanyCardStatementCheck));
        statement.HasKey(x => new { x.CompanyId, x.Id });
        statement.Property(x => x.Id).ValueGeneratedNever();
        statement.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        statement.Property(x => x.StatementDate).HasColumnType("date");
        statement.Property(x => x.DueDate).HasColumnType("date");
        statement.Property(x => x.Reference).HasMaxLength(128);
        statement.Property(x => x.TotalAmountText).HasMaxLength(64).IsUnicode(false);
        statement.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        statement.Property(x => x.LastPaymentBy).HasMaxLength(128).UseCollation(IdentityCollation);
        statement.Property(x => x.Version).IsConcurrencyToken();
        // One statement per card and statement date.
        statement.HasIndex(x => new { x.CompanyId, x.CardId, x.StatementDate }).IsUnique()
            .HasDatabaseName("UX_CompanyCardStatements_CardDate");
        statement.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        statement.HasOne<FinanceCompanyCardRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CardId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var payment = model.Entity<FinanceCompanyCardStatementPaymentRow>();
        payment.ToTable("CompanyCardStatementPayments", Schema, table => table.HasCheckConstraint(
            "CK_CompanyCardStatementPayments_Shape", "[StatementId] <> " + DbsEmptyGuid + " AND [ExpensePaymentId] <> " + DbsEmptyGuid
                + " AND LEN([CreatedBy]) > 0 AND " + DbsPositiveAmount("AmountText")));
        // One link per bank expense payment: the same outflow never pays two statements (no second movement).
        payment.HasKey(x => new { x.CompanyId, x.ExpensePaymentId });
        payment.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        payment.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false);
        payment.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        payment.HasIndex(x => new { x.CompanyId, x.StatementId });
        payment.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne<FinanceCompanyCardStatementRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.StatementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        // ExpensePayments is keyed by Id alone, so the link references that key; the service proves the payment is this
        // company's recorded bank expense payment from the card's payment account, in the same serializable save.
        payment.HasOne<ExpensePaymentRow>().WithMany().HasForeignKey(x => x.ExpensePaymentId).OnDelete(DeleteBehavior.Restrict);

        var command = model.Entity<FinanceCompanyCardCommandRow>();
        command.ToTable("CompanyCardCommands", Schema, table =>
            table.HasCheckConstraint("CK_CompanyCardCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1"));
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.KeyHash });
        command.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        command.Property(x => x.CommandName).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }

    private void GuardCompanyCards()
    {
        foreach (var entry in ChangeTracker.Entries<FinanceCompanyCardProposalRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Property(x => x.Status).OriginalValue != FinanceCompanyCardStates.Proposed
                || entry.Entity.Status is not (FinanceCompanyCardStates.Approved or FinanceCompanyCardStates.Rejected)
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Kart önerisi bir kez karara bağlanır; karar değiştirilemez.");
        }
        foreach (var entry in ChangeTracker.Entries<FinanceCompanyCardRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Property(x => x.Status).OriginalValue != FinanceCompanyCardStates.CardActive
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Kapalı kart değişmez; değişiklik bir sürüm adımıdır.");
        }
        foreach (var entry in ChangeTracker.Entries<FinanceCompanyCardSpendRow>().Where(x => x.State == EntityState.Modified))
        {
            // A recorded spend either joins one statement (once) or is cancelled before that; nothing else changes.
            var joins = entry.Property(x => x.StatementId).OriginalValue is null && entry.Entity.StatementId is not null
                && entry.Entity.Status == FinanceCompanyCardStates.SpendRecorded;
            var cancels = entry.Property(x => x.StatementId).OriginalValue is null && entry.Entity.StatementId is null
                && entry.Entity.Status == FinanceCompanyCardStates.SpendCancelled;
            if (entry.Property(x => x.Status).OriginalValue != FinanceCompanyCardStates.SpendRecorded || !(joins || cancels)
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Kart harcaması bir ekstreye bir kez girer ya da ekstreden önce iptal edilir.");
        }
        foreach (var entry in ChangeTracker.Entries<FinanceCompanyCardStatementRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Kart ekstresi değişmez; ödeme bağlantısı bir sürüm adımıdır.");
        }
        if (ChangeTracker.Entries<FinanceCompanyCardRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceCompanyCardProposalRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceCompanyCardSpendRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceCompanyCardStatementRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceCompanyCardStatementPaymentRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceCompanyCardCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Kart kayıtları silinmez; kapatılır, iptal edilir veya reddedilir.");
    }
}
