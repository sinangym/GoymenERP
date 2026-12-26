namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D14/D24/D25, B-28/F2-OB: publication of an already recorded economic fact, not a second
/// movement or a journal instruction. Accounting owns its approved mapping and separate approval.
/// No fee/interest classification is inferred from an expense description. Currency-exchange
/// posting remains outside this v1 source until the FNS-D63 mapping is decided.
/// </summary>
public static class FinanceFinancialMovementEventsV1
{
    public const string SourceName = "finance.outbox.v1";
    public const string ExpensePaymentRecorded = "finance.expense-payment.recorded.v1";

    /// <summary>
    /// FNS-D224 (Sinan, 15 December 2026, FNS-D220's method): a rejected record-first expense payment publishes its
    /// counter accounting event in the same save as its FNS-D213/D215 rejection reversal, dated the rejection day.
    /// </summary>
    public const string ExpensePaymentRejectionReversed = "finance.expense-payment.rejection-reversed.v1";
    public const string CashTransferRecorded = "finance.cash-transfer.recorded.v1";
    public const string CashExchangeRecorded = "finance.cash-exchange.recorded.v1";
    public const string CashExchangeBookValueApproved = "finance.cash-exchange.book-value-approved.v1";

    /// <summary>
    /// FNS-D220: the counter event of a rejected same-currency virman, published in the save that books its reversal on the
    /// rejection day (FNS-D213/D215). The recorded event stays; together they net to zero.
    /// </summary>
    public const string CashTransferRejectionReversed = "finance.cash-transfer.rejection-reversed.v1";

    /// <summary>
    /// FNS-D221/D223: the counter event of a rejected currency exchange, published in the save that books its reversal. It
    /// mirrors the recorded legs, amounts, deal rate and TL references exactly (no new rate, no exchange difference, kural)
    /// and, when the exchange had an approved book value, names that book value, whose counter entry is written in the same save.
    /// </summary>
    public const string CashExchangeRejectionReversed = "finance.cash-exchange.rejection-reversed.v1";

    /// <summary>
    /// İP-15 3b-2 c: an employee advance paid in cash, a refund brought back in cash, and the counter of a rejected one. No
    /// journal consumer exists yet (the account mapping waits for the financial advisor): the event is routed nowhere and the
    /// Work dispatcher counts it as unrouted, visibly, never dropped.
    /// </summary>
    public const string EmployeeAdvancePaymentRecorded = "finance.employee-advance.payment-recorded.v1";
    public const string EmployeeAdvanceRefundRecorded = "finance.employee-advance.refund-recorded.v1";
    public const string EmployeeAdvanceMovementRejectionReversed = "finance.employee-advance.movement-rejection-reversed.v1";
    // kural: "finance.employee-advance.payment-reversed.v1" is removed — a paid
    // advance is never reversed (its money comes back by a refund; a wrong account is fixed by a refund and a new advance).
    /// <summary>
    /// kural FNS-D284: an advance payment rejected after its money left — a cash payment, or a bank payment with its
    /// confirmed bank number. The money stays with the employee: no money movement, no reversal, no new receivable; the advance stays open and is closed later by a refund
    /// or a claim offset. Same body as the other movement events (the movement view, status Rejected, with MoneyKept). A payment
    /// publishes either its <c>movement-rejection-reversed.v1</c> or this, never both. A later rejection of the accounting
    /// voucher made from this event moves no money either.
    /// </summary>
    public const string EmployeeAdvancePaymentRejectedMoneyKept = "finance.employee-advance.payment-rejected-money-kept.v1";
    /// <summary>İP-15 3b-2 d: an approved claim offset against paid advances (no money movement; no consumer yet).</summary>
    public const string EmployeeAdvanceClaimOffset = "finance.employee-advance.claim-offset.v1";
    /// <summary>FNS-D142: an approved claim's uncovered part paid in cash, and the counter of a rejected one (no consumer yet).</summary>
    public const string ExpenseClaimPaymentRecorded = "finance.expense-claim.payment-recorded.v1";
    public const string ExpenseClaimPaymentRejectionReversed = "finance.expense-claim.payment-rejection-reversed.v1";

    /// <summary>
    /// FNS-D249: a recorded payment rejected after its record no longer comes back into
    /// the cash or bank account; the amount becomes the receivable of the person or party who received the money, on the
    /// rejection day, in the same save as the rejection. A payment publishes either its earlier <c>*rejection-reversed.v1</c>
    /// or one of these, never both.
    /// </summary>
    public const string ExpensePaymentRejectedToReceivable = "finance.expense-payment.rejected-to-receivable.v1";
    public const string ExpenseClaimPaymentRejectedToReceivable = "finance.expense-claim-payment.rejected-to-receivable.v1";
    public const int SchemaVersion = 1;
}

/// <summary>
/// FNS-D249: the TL side of a rejected payment's receivable. <c>NotApplicable</c>: the payment is in TL and
/// <see cref="Amount"/> equals it (the party-payment event's state name). <c>Missing</c>: a foreign-currency payment has no
/// documented TL amount in Finance; Accounting waits and never estimates a rate. <see cref="Amount"/> is null then.
/// </summary>
public sealed record FinanceReceivableTlEquivalentV1(string State, string? Amount)
{
    public const string NotApplicable = "NotApplicable";
    public const string Missing = "Missing";
}

/// <summary>FNS-D249: the cash or bank account the rejected payment left; it is not moved again.</summary>
public sealed record FinanceReceivableTreasuryV1(ExpensePaymentSourceKind SourceKind, Guid AccountId);

/// <summary>
/// FNS-D249 (2a): a direct expense payment rejected after its record — its exact amount is now the receivable of
/// <see cref="Payee"/> (an employee: <see cref="ReceivableAdvanceId"/> names the advance-ledger row; a party: its party ledger).
/// <see cref="PaymentVersion"/> is the recorded payment's version, which Accounting's first voucher names. The cost centre and
/// department are null until a direct payment records them (Q21).
/// </summary>
public sealed record FinanceExpensePaymentRejectedToReceivableV1(
    Guid EventId,
    Guid CompanyId,
    Guid PaymentId,
    string PaymentVersion,
    ExpensePaymentPayeeV1 Payee,
    Guid? ReceivableAdvanceId,
    Guid CurrencyId,
    string Amount,
    FinanceReceivableTlEquivalentV1 TlEquivalent,
    DateOnly RejectedOn,
    string RejectedBy,
    string Reason,
    FinanceReceivableTreasuryV1 OriginalTreasury,
    Guid ExpenseItemId,
    Guid? CostCenterId,
    Guid? DepartmentId,
    string? DepartmentKind);

/// <summary>
/// FNS-D249 (1): an expense claim's payment rejected after its record — its exact amount is now the employee's receivable
/// (<see cref="ReceivableAdvanceId"/>). <see cref="Lines"/> are the lines frozen when the payment was recorded (S49).
/// </summary>
public sealed record FinanceExpenseClaimPaymentRejectedToReceivableV1(
    Guid EventId,
    Guid CompanyId,
    Guid PaymentId,
    string PaymentVersion,
    Guid ClaimId,
    Guid EmployeeId,
    Guid ReceivableAdvanceId,
    Guid CurrencyId,
    string Amount,
    FinanceReceivableTlEquivalentV1 TlEquivalent,
    DateOnly RejectedOn,
    string RejectedBy,
    string Reason,
    FinanceReceivableTreasuryV1 OriginalTreasury,
    IReadOnlyList<FinanceExpenseClaimLineFactV1> Lines);

/// <summary>The exact owner snapshot, including preparation, distinct approval and final record provenance.</summary>
public sealed record FinanceExpensePaymentRecordedV1(Guid EventId, ExpensePaymentView Source);

/// <summary>
/// FNS-D224: the counter of an expense payment that was published at record (FNS-D208 record-first) and then rejected by
/// another person. <c>Source.RecordApproval</c> is <c>Rejected</c> and carries the rejecter, the reason and the reversal's
/// business day (FNS-D215). It names the same payment and amount; it is not a second payment and not a journal instruction.
/// </summary>
public sealed record FinanceExpensePaymentRejectionReversedV1(Guid EventId, ExpensePaymentView Source);

/// <summary>One same-currency transfer snapshot containing both account legs; never two money events.</summary>
public sealed record FinanceCashTransferRecordedV1(Guid EventId, CashTransferView Source);

/// <summary>Actual two-leg exchange; TCMB references are not Accounting carrying values or journal instructions.</summary>
public sealed record FinanceCashExchangeRecordedV1(Guid EventId, CashTransferView Source);

/// <summary>Separately approved, document-backed source-leg carrying value; never another treasury movement.</summary>
public sealed record FinanceCashExchangeBookValueApprovedV1(Guid EventId, CashTransferView Source,
    CashExchangeBookValueViewV1 BookValue);

/// <summary>
/// FNS-D220: a rejected same-currency virman's counter fact. <see cref="Source"/> is the transfer as decided: its legs and
/// amounts are the recorded ones; its approval names the rejecter, the reason and the reversal day.
/// </summary>
public sealed record FinanceCashTransferRejectionReversedV1(Guid EventId, CashTransferView Source);

/// <summary>
/// FNS-D221/D223: a rejected currency exchange's counter fact. <see cref="Source"/> is the exchange as decided (recorded legs,
/// rate, exchange snapshot; its approval names the rejecter, the reason and the reversal day). <see cref="ReversedBookValue"/>
/// is the approved book value turned around by the same rejection, or null when none was approved.
/// </summary>
public sealed record FinanceCashExchangeRejectionReversedV1(Guid EventId, CashTransferView Source,
    CashExchangeBookValueViewV1? ReversedBookValue);
