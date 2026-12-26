using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// İP-15 3b-2: one employee work advance of one employee in one currency, in the Finance advance ledger (outside Cari).
/// The header carries the state and the version (the concurrency token). <see cref="EmployeeUserId"/> keeps the ERP user
/// linked to the employee when the draft was last saved (S28.1 exclusion). The policy fields are the Settings advance
/// policy version the approval read, frozen with it.
/// </summary>
internal sealed class FinanceEmployeeAdvanceRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid? EmployeeUserId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string RemainingText { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>FNS-D258: 1 work advance, 2 travel advance (a label only).</summary>
    public int Purpose { get; set; } = 1;
    public int Status { get; set; }
    public string PreparedBy { get; set; } = string.Empty;
    public DateTimeOffset PreparedAtUtc { get; set; }
    public string LastSavedBy { get; set; } = string.Empty;
    public DateTimeOffset LastSavedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateOnly? ApprovedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public long? PolicyVersion { get; set; }
    public string? PolicyLimitText { get; set; }
    public int? PolicyOpenDays { get; set; }
    public string? OpenBalanceAtApprovalText { get; set; }
    public string? WithdrawnBy { get; set; }
    public DateTimeOffset? WithdrawnAtUtc { get; set; }
    public string? WithdrawReason { get; set; }

    // FNS-D252: an approved, unpaid advance cancelled by a second person.
    public string? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>
    /// FNS-D249: set only on an employee RECEIVABLE — an approved row opened by the rejection of a payment made to the employee
    /// (<see cref="FinanceEmployeeReceivableSources"/>), whose amount the employee owes. It carries no advance policy (no due
    /// day, limit or open days) and closes like a paid advance: by a later claim's offset or a refund.
    /// </summary>
    public int? ReceivableSourceKind { get; set; }
    public Guid? ReceivableSourceId { get; set; }
}

/// <summary>FNS-D249: what a receivable row came from (one receivable per rejected payment, unique in the database).</summary>
internal static class FinanceEmployeeReceivableSources
{
    public const int ClaimPayment = 1;
    public const int ExpensePayment = 2;
}

/// <summary>The terminal answer of one advance command under its Idempotency-Key (replayed for the same key).</summary>
internal sealed class FinanceEmployeeAdvanceCommandRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? AdvanceId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// İP-15 3b-2 c: one cash payment to the employee or refund from the employee for one advance. Recorded first (the treasury
/// ledger reads it at once), then approved or rejected by another person; a rejection keeps the row and its reversal moves
/// the amount back on <see cref="ReversalOn"/>. Kind, account, amount and date never change.
/// </summary>
internal sealed class FinanceEmployeeAdvanceMovementRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AdvanceId { get; set; }
    public long Version { get; set; }
    public int Kind { get; set; }
    public int SourceKind { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public string DocumentNumberFormatVersion { get; set; } = string.Empty;
    public int Status { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public DateOnly? ReversalOn { get; set; }

    // FNS-D252: an approved payment from the wrong account reversed by a second person before any use.
    public string? ReversedBy { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public string? ReversalReason { get; set; }

    /// <summary>FNS-D284: the rejection day of a payment whose money stayed with the employee (status MoneyKept only).</summary>
    public DateOnly? MoneyKeptOn { get; set; }

    /// <summary>FNS-D284: a refund's reason at its record (history; e.g. "para verilmedi" after a payment's money was kept).</summary>
    public string? RecordReason { get; set; }
}

/// <summary>
/// FNS-D142: the cash payment of an approved claim's part no advance covered. Recorded first, decided once by another
/// person; a rejection keeps the row and its reversal moves the amount back on <see cref="ReversalOn"/>.
/// </summary>
internal sealed class FinanceExpenseClaimCashPaymentRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ClaimId { get; set; }
    public long Version { get; set; }
    public int SourceKind { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public string DocumentNumberFormatVersion { get; set; } = string.Empty;
    public int Status { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public DateOnly? ReversalOn { get; set; }

    /// <summary>
    /// FNS-D249: the rejection day of a payment rejected from FNS-D249 on — the amount became the employee's receivable that
    /// day and did not come back into the cash account (<see cref="ReversalOn"/> stays null). Exactly one of the two is set on
    /// a rejected payment.
    /// </summary>
    public DateOnly? ReceivableOn { get; set; }
    /// <summary>S49: the claim lines this payment carries, frozen at record time (with each line's department).</summary>
    public string LinesJson { get; set; } = string.Empty;
}

/// <summary>İP-15 3b-2 d: one advance's part of one claim's offset. Insert-only; a claim is offset once.</summary>
internal sealed class FinanceEmployeeAdvanceOffsetRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ClaimId { get; set; }
    public Guid AdvanceId { get; set; }
    public int Sequence { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

internal static class FinanceEmployeeAdvanceMovementKinds
{
    public const int Payment = 1;
    public const int Refund = 2;

    /// <summary>
    /// FNS-D249: the opening of an employee receivable from a rejected payment (approved when written, no treasury effect: no
    /// money moved). The treasury ledger skips it; the receivable then closes like a paid advance.
    /// </summary>
    public const int Receivable = 3;
}

internal static class FinanceEmployeeAdvanceMovementStatuses
{
    public const int Pending = 1;
    public const int Approved = 2;
    public const int Rejected = 3;

    /// <summary>FNS-D252: an approved payment reversed (wrong account, unused); version 3.</summary>
    public const int Reversed = 4;

    /// <summary>
    /// kural FNS-D284 (FNS-D249): a payment rejected after its money left — a cash payment, or a bank
    /// payment with its confirmed bank number — the money stays with the employee. Version 2, rejected with its reason, no reversal (<c>ReversalOn</c> null),
    /// <c>MoneyKeptOn</c> set. It stays the advance's live payment: the advance is not paid again and stays open on the employee.
    /// </summary>
    public const int MoneyKept = 5;

    /// <summary>FNS-D284: the payment stands as money given to the employee (approved, or rejected with the money kept).</summary>
    public static bool IsPaid(int status) => status is Approved or MoneyKept;
}

internal static class FinanceEmployeeAdvanceStatuses
{
    public const int Draft = 0;
    public const int Approved = 1;
    public const int Withdrawn = 2;

    /// <summary>FNS-D252: approved, never paid, cancelled by a second person.</summary>
    public const int Cancelled = 3;
}

/// <summary>
/// İP-15 3b-2: the employee advance ledger. Every table carries the company in its key or foreign key and the company query
/// filter. Nothing is seeded or deleted.
/// </summary>
public sealed partial class FinanceDbContext
{
    internal DbSet<FinanceEmployeeAdvanceRow> EmployeeAdvances => Set<FinanceEmployeeAdvanceRow>();

    internal DbSet<FinanceEmployeeAdvanceCommandRow> EmployeeAdvanceCommands => Set<FinanceEmployeeAdvanceCommandRow>();

    internal DbSet<FinanceEmployeeAdvanceMovementRow> EmployeeAdvanceMovements => Set<FinanceEmployeeAdvanceMovementRow>();

    internal DbSet<FinanceEmployeeAdvanceOffsetRow> EmployeeAdvanceOffsets => Set<FinanceEmployeeAdvanceOffsetRow>();

    internal DbSet<FinanceExpenseClaimCashPaymentRow> ExpenseClaimCashPayments => Set<FinanceExpenseClaimCashPaymentRow>();

    private void ConfigureEmployeeAdvances(ModelBuilder modelBuilder)
    {
        const string emptyGuid = "'00000000-0000-0000-0000-000000000000'";

        var advance = modelBuilder.Entity<FinanceEmployeeAdvanceRow>();
        advance.ToTable("EmployeeAdvances", Schema, table =>
        {
            table.HasCheckConstraint("CK_EmployeeAdvances_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND [EmployeeId] <> {emptyGuid} "
                + $"AND [CurrencyId] <> {emptyGuid} AND ([EmployeeUserId] IS NULL OR [EmployeeUserId] <> {emptyGuid})");
            table.HasCheckConstraint("CK_EmployeeAdvances_Purpose", "[Purpose] IN (1, 2)");
            table.HasCheckConstraint("CK_EmployeeAdvances_Text",
                "LEN([AmountText]) > 0 AND LEN([RemainingText]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([LastSavedBy]) > 0 "
                + "AND LEN(LTRIM(RTRIM([Description]))) > 0");
            table.HasCheckConstraint("CK_EmployeeAdvances_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_EmployeeAdvances_Status", "[Status] IN (0, 1, 2, 3)");
            // The approval fields are set exactly in the Approved state, all together (NULL-safe: every branch explicit).
            // FNS-D249: an employee receivable is approved without an advance policy (no due day, limit or open days).
            table.HasCheckConstraint("CK_EmployeeAdvances_Approved",
                "([Status] IN (1, 3) AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedOn] IS NOT NULL "
                + "AND (([ReceivableSourceKind] IS NULL "
                + "AND [DueOn] IS NOT NULL AND [DueOn] > [ApprovedOn] AND [PolicyVersion] IS NOT NULL AND [PolicyVersion] >= 1 "
                + "AND [PolicyLimitText] IS NOT NULL AND LEN([PolicyLimitText]) > 0 AND [PolicyOpenDays] IS NOT NULL "
                + "AND [PolicyOpenDays] >= 1 AND [OpenBalanceAtApprovalText] IS NOT NULL AND LEN([OpenBalanceAtApprovalText]) > 0) "
                + "OR ([ReceivableSourceKind] IS NOT NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL "
                + "AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL))) "
                + "OR ([Status] NOT IN (1, 3) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedOn] IS NULL "
                + "AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL "
                + "AND [OpenBalanceAtApprovalText] IS NULL)");
            table.HasCheckConstraint("CK_EmployeeAdvances_Receivable",
                "([ReceivableSourceKind] IS NULL AND [ReceivableSourceId] IS NULL) "
                + $"OR ([ReceivableSourceKind] IN ({FinanceEmployeeReceivableSources.ClaimPayment}, {FinanceEmployeeReceivableSources.ExpensePayment}) "
                + $"AND [ReceivableSourceId] IS NOT NULL AND [ReceivableSourceId] <> {emptyGuid} AND [Status] = 1 AND [Purpose] = 1)");
            table.HasCheckConstraint("CK_EmployeeAdvances_Withdrawn",
                "([Status] = 2 AND [WithdrawnBy] IS NOT NULL AND [WithdrawnAtUtc] IS NOT NULL "
                + "AND [WithdrawReason] IS NOT NULL AND LEN(LTRIM(RTRIM([WithdrawReason]))) > 0) "
                + "OR ([Status] <> 2 AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL AND [WithdrawReason] IS NULL)");
            // FNS-D252: a cancellation names its person, time and reason; never on a receivable; nothing of it was used.
            table.HasCheckConstraint("CK_EmployeeAdvances_Cancelled",
                "([Status] = 3 AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL AND [CancelReason] IS NOT NULL "
                + "AND LEN(LTRIM(RTRIM([CancelReason]))) > 0 AND [ReceivableSourceKind] IS NULL AND [RemainingText] = [AmountText]) "
                + "OR ([Status] <> 3 AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancelReason] IS NULL)");
        });
        advance.HasKey(x => x.Id);
        advance.HasAlternateKey(x => new { x.CompanyId, x.Id });
        advance.Property(x => x.Id).ValueGeneratedNever();
        advance.Property(x => x.Version).IsConcurrencyToken();
        advance.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).IsRequired();
        advance.Property(x => x.RemainingText).HasMaxLength(64).IsUnicode(false).IsRequired();
        advance.Property(x => x.Description).HasMaxLength(500).IsRequired();
        advance.Property(x => x.Purpose).HasDefaultValue(1);
        advance.Property(x => x.PreparedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        advance.Property(x => x.LastSavedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        advance.Property(x => x.ApprovedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        advance.Property(x => x.ApprovedOn).HasColumnType("date");
        advance.Property(x => x.DueOn).HasColumnType("date");
        advance.Property(x => x.PolicyLimitText).HasMaxLength(64).IsUnicode(false);
        advance.Property(x => x.OpenBalanceAtApprovalText).HasMaxLength(64).IsUnicode(false);
        advance.Property(x => x.WithdrawnBy).HasMaxLength(128).UseCollation(IdentityCollation);
        advance.Property(x => x.WithdrawReason).HasMaxLength(1000);
        advance.Property(x => x.CancelledBy).HasMaxLength(128).UseCollation(IdentityCollation);
        advance.Property(x => x.CancelReason).HasMaxLength(1000);
        advance.HasIndex(x => new { x.CompanyId, x.PreparedAtUtc, x.Id });
        // S34: the approval reads this range (one employee, one currency, approved) under SERIALIZABLE; the index gives the
        // key-range lock that makes a concurrent approval of the same employee wait for, or lose to, the first.
        advance.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.CurrencyId, x.Status });
        // FNS-D249: one receivable per rejected payment, whatever retries or races happen.
        advance.HasIndex(x => new { x.CompanyId, x.ReceivableSourceKind, x.ReceivableSourceId }, "UX_EmployeeAdvances_ReceivableSource")
            .IsUnique().HasFilter("[ReceivableSourceId] IS NOT NULL");
        advance.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        advance.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<FinanceEmployeeAdvanceCommandRow>();
        command.ToTable("EmployeeAdvanceCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_EmployeeAdvanceCommands_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND ([AdvanceId] IS NULL OR [AdvanceId] <> {emptyGuid})");
            table.HasCheckConstraint("CK_EmployeeAdvanceCommands_Content",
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
        command.HasIndex(x => new { x.CompanyId, x.AdvanceId, x.ActorId });
        command.HasOne<FinanceEmployeeAdvanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AdvanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var movement = modelBuilder.Entity<FinanceEmployeeAdvanceMovementRow>();
        movement.ToTable("EmployeeAdvanceMovements", Schema, table =>
        {
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND [AdvanceId] <> {emptyGuid} "
                + $"AND [TreasuryAccountId] <> {emptyGuid} AND [CurrencyId] <> {emptyGuid}");
            // FNS-D258: cash or bank (a bank movement claims its confirmed bank number under S02).
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_Kind",
                $"[Kind] IN (1, 2, 3) AND [SourceKind] IN ({ExpensePaymentSourceKinds.Cash}, {ExpensePaymentSourceKinds.Bank}) AND [Version] IN (1, 2, 3)");
            // FNS-D249: a receivable opening is written decided (approved) and never pending or rejected.
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_Receivable", "[Kind] <> 3 OR ([Status] = 2 AND [Version] = 2)");
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_Text",
                "LEN([AmountText]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([DocumentNumberFormatVersion]) > 0 AND LEN([RecordedBy]) > 0");
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_Decision",
                "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL "
                + "AND [ReversalOn] IS NULL) "
                + "OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
                + "AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) "
                + "OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
                + "AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 "
                // kural: a rejected refund never entered the account, so it has no reversal day (earlier ones keep theirs).
                + "AND (([ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn]) OR ([Kind] = 2 AND [ReversalOn] IS NULL))) "
                // FNS-D252: an approved cash payment reversed (version 3): the approval stays, no rejection reason, a reversal day.
                + "OR ([Status] = 4 AND [Version] = 3 AND [Kind] = 1 "
                + $"AND [SourceKind] = {ExpensePaymentSourceKinds.Cash} AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
                + "AND [RejectionReason] IS NULL AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn]) "
                // FNS-D284: a payment (cash or bank) rejected with its money kept by the employee: a reason, no reversal day.
                + "OR ([Status] = 5 AND [Version] = 2 AND [Kind] = 1 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
                + "AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NULL)");
            // FNS-D284: only a refund carries a record reason, never blank.
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_RecordReason",
                "[RecordReason] IS NULL OR ([Kind] = 2 AND LEN(LTRIM(RTRIM([RecordReason]))) > 0)");
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_MoneyKept",
                "([Status] = 5 AND [MoneyKeptOn] IS NOT NULL AND [MoneyKeptOn] >= [OccurredOn]) OR ([Status] <> 5 AND [MoneyKeptOn] IS NULL)");
            table.HasCheckConstraint("CK_EmployeeAdvanceMovements_Reversed",
                "([Status] = 4 AND [ReversedBy] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL AND [ReversalReason] IS NOT NULL "
                + "AND LEN(LTRIM(RTRIM([ReversalReason]))) > 0) "
                + "OR ([Status] <> 4 AND [ReversedBy] IS NULL AND [ReversedAtUtc] IS NULL AND [ReversalReason] IS NULL)");
        });
        movement.HasKey(x => x.Id);
        movement.Property(x => x.Id).ValueGeneratedNever();
        movement.Property(x => x.Version).IsConcurrencyToken();
        movement.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).IsRequired();
        movement.Property(x => x.OccurredOn).HasColumnType("date");
        movement.Property(x => x.ReversalOn).HasColumnType("date");
        movement.Property(x => x.MoneyKeptOn).HasColumnType("date");
        movement.Property(x => x.RecordReason).HasMaxLength(1000);
        movement.Property(x => x.DocumentNumber).HasMaxLength(64).IsRequired();
        movement.Property(x => x.DocumentNumberFormatVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        movement.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        movement.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        movement.Property(x => x.RejectionReason).HasMaxLength(1000);
        movement.Property(x => x.ReversedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        movement.Property(x => x.ReversalReason).HasMaxLength(1000);
        // The treasury ledger reads one account's movements; the advance's movements decide its payment state.
        movement.HasIndex(x => new { x.CompanyId, x.SourceKind, x.TreasuryAccountId });
        movement.HasIndex(x => new { x.CompanyId, x.AdvanceId, x.Kind, x.Status });
        movement.HasIndex(x => new { x.CompanyId, x.DocumentNumber }).IsUnique();
        movement.HasOne<FinanceEmployeeAdvanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AdvanceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        movement.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var offset = modelBuilder.Entity<FinanceEmployeeAdvanceOffsetRow>();
        offset.ToTable("EmployeeAdvanceOffsets", Schema, table =>
        {
            table.HasCheckConstraint("CK_EmployeeAdvanceOffsets_Identity",
                $"[CompanyId] <> {emptyGuid} AND [ClaimId] <> {emptyGuid} AND [AdvanceId] <> {emptyGuid} AND [Sequence] >= 1");
            table.HasCheckConstraint("CK_EmployeeAdvanceOffsets_Text", "LEN([AmountText]) > 0 AND LEN([RecordedBy]) > 0");
        });
        // A claim is offset once: its parts are numbered 1..n under the claim; an advance appears once per claim.
        offset.HasKey(x => new { x.CompanyId, x.ClaimId, x.Sequence });
        offset.HasIndex(x => new { x.CompanyId, x.ClaimId, x.AdvanceId }).IsUnique();
        offset.HasIndex(x => new { x.CompanyId, x.AdvanceId });
        offset.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).IsRequired();
        offset.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        offset.HasOne<FinanceEmployeeAdvanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AdvanceId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        offset.HasOne<FinanceExpenseClaimRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ClaimId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        offset.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var claimPayment = modelBuilder.Entity<FinanceExpenseClaimCashPaymentRow>();
        claimPayment.ToTable("ExpenseClaimCashPayments", Schema, table =>
        {
            table.HasCheckConstraint("CK_ExpenseClaimCashPayments_Identity",
                $"[Id] <> {emptyGuid} AND [CompanyId] <> {emptyGuid} AND [ClaimId] <> {emptyGuid} "
                + $"AND [TreasuryAccountId] <> {emptyGuid} AND [CurrencyId] <> {emptyGuid} AND [SourceKind] = {ExpensePaymentSourceKinds.Cash}");
            table.HasCheckConstraint("CK_ExpenseClaimCashPayments_Text",
                "LEN([AmountText]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([DocumentNumberFormatVersion]) > 0 AND LEN([RecordedBy]) > 0 "
                + "AND ISJSON([LinesJson]) = 1");
            // FNS-D249: a rejection is either the earlier reversal (ReversalOn) or, from FNS-D249 on, the employee's receivable
            // (ReceivableOn) — exactly one of them.
            table.HasCheckConstraint("CK_ExpenseClaimCashPayments_Decision",
                "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL "
                + "AND [ReversalOn] IS NULL AND [ReceivableOn] IS NULL) "
                + "OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
                + "AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL AND [ReceivableOn] IS NULL) "
                + "OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
                + "AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 "
                + "AND (([ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn] AND [ReceivableOn] IS NULL) "
                + "OR ([ReversalOn] IS NULL AND [ReceivableOn] IS NOT NULL AND [ReceivableOn] >= [OccurredOn])))");
        });
        claimPayment.HasKey(x => x.Id);
        claimPayment.Property(x => x.Id).ValueGeneratedNever();
        claimPayment.Property(x => x.Version).IsConcurrencyToken();
        claimPayment.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false).IsRequired();
        claimPayment.Property(x => x.OccurredOn).HasColumnType("date");
        claimPayment.Property(x => x.ReversalOn).HasColumnType("date");
        claimPayment.Property(x => x.ReceivableOn).HasColumnType("date");
        claimPayment.Property(x => x.DocumentNumber).HasMaxLength(64).IsRequired();
        claimPayment.Property(x => x.DocumentNumberFormatVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        claimPayment.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        claimPayment.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        claimPayment.Property(x => x.LinesJson).IsRequired();
        claimPayment.Property(x => x.RejectionReason).HasMaxLength(1000);
        claimPayment.HasIndex(x => new { x.CompanyId, x.SourceKind, x.TreasuryAccountId });
        claimPayment.HasIndex(x => new { x.CompanyId, x.ClaimId, x.Status });
        claimPayment.HasIndex(x => new { x.CompanyId, x.DocumentNumber }).IsUnique();
        claimPayment.HasOne<FinanceExpenseClaimRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ClaimId }).HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        claimPayment.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// An advance moves one version at a time: a draft revision, approval (Draft → Approved) or withdrawal (Draft →
    /// Withdrawn). Its identity, employee and preparer never change; command receipts are append-only; nothing is deleted.
    /// </summary>
    private void GuardEmployeeAdvances()
    {
        foreach (var entry in ChangeTracker.Entries<FinanceEmployeeAdvanceRow>().Where(x => x.State == EntityState.Modified))
        {
            var from = entry.Property(x => x.Status).OriginalValue;
            var to = entry.Entity.Status;
            var oneStep = entry.Entity.Version == entry.Property(x => x.Version).OriginalValue + 1;
            var allowed = (from, to) is (FinanceEmployeeAdvanceStatuses.Draft, FinanceEmployeeAdvanceStatuses.Draft)
                or (FinanceEmployeeAdvanceStatuses.Draft, FinanceEmployeeAdvanceStatuses.Approved)
                or (FinanceEmployeeAdvanceStatuses.Draft, FinanceEmployeeAdvanceStatuses.Withdrawn)
                // İP-15 3b-2 c/d: an approved advance changes only its remainder (refund, offset, their reversal).
                or (FinanceEmployeeAdvanceStatuses.Approved, FinanceEmployeeAdvanceStatuses.Approved)
                // FNS-D252: an approved, unpaid advance is cancelled once.
                or (FinanceEmployeeAdvanceStatuses.Approved, FinanceEmployeeAdvanceStatuses.Cancelled);
            if (!oneStep || !allowed)
                throw new InvalidOperationException("İş avansı yalnız taslak düzeltme, onay veya geri çekme adımıyla değişir.");
        }

        foreach (var entry in ChangeTracker.Entries<FinanceExpenseClaimCashPaymentRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Property(x => x.Status).OriginalValue != FinanceEmployeeAdvanceMovementStatuses.Pending
                || entry.Entity.Status is not (FinanceEmployeeAdvanceMovementStatuses.Approved or FinanceEmployeeAdvanceMovementStatuses.Rejected)
                || entry.Property(x => x.Version).OriginalValue != 1 || entry.Entity.Version != 2
                || entry.Property(x => x.LinesJson).OriginalValue != entry.Entity.LinesJson)
                throw new InvalidOperationException("Masraf beyanı ödemesi yalnız bir kez onaylanır ya da reddedilir.");
        }

        if (ChangeTracker.Entries<FinanceExpenseClaimCashPaymentRow>().Any(x => x.State == EntityState.Deleted))
            throw new InvalidOperationException("Masraf beyanı ödemesi silinmez.");

        // A movement is decided once: Pending (version 1) to Approved or Rejected (version 2); FNS-D252: an approved payment may
        // then be reversed once (version 3) keeping its approval. Its facts never change.
        foreach (var entry in ChangeTracker.Entries<FinanceEmployeeAdvanceMovementRow>().Where(x => x.State == EntityState.Modified))
        {
            var from = entry.Property(x => x.Status).OriginalValue;
            var fromVersion = entry.Property(x => x.Version).OriginalValue;
            var decided = from == FinanceEmployeeAdvanceMovementStatuses.Pending && fromVersion == 1 && entry.Entity.Version == 2
                && entry.Entity.Status is FinanceEmployeeAdvanceMovementStatuses.Approved or FinanceEmployeeAdvanceMovementStatuses.Rejected
                    or FinanceEmployeeAdvanceMovementStatuses.MoneyKept;
            var reversed = from == FinanceEmployeeAdvanceMovementStatuses.Approved && fromVersion == 2 && entry.Entity.Version == 3
                && entry.Entity.Status == FinanceEmployeeAdvanceMovementStatuses.Reversed
                && entry.Property(x => x.DecidedBy).OriginalValue == entry.Entity.DecidedBy
                && entry.Property(x => x.DecidedAtUtc).OriginalValue == entry.Entity.DecidedAtUtc;
            var facts = entry.Property(x => x.AmountText).OriginalValue == entry.Entity.AmountText
                && entry.Property(x => x.TreasuryAccountId).OriginalValue == entry.Entity.TreasuryAccountId
                && entry.Property(x => x.OccurredOn).OriginalValue == entry.Entity.OccurredOn
                && entry.Property(x => x.Kind).OriginalValue == entry.Entity.Kind;
            if (!(decided || reversed) || !facts)
                throw new InvalidOperationException("İş avansı ödemesi veya iadesi yalnız bir kez onaylanır ya da reddedilir.");
        }

        if (ChangeTracker.Entries<FinanceEmployeeAdvanceRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceEmployeeAdvanceCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceEmployeeAdvanceMovementRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinanceEmployeeAdvanceOffsetRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("İş avansı komut kayıtları değişmez; avans silinmez.");
    }
}
