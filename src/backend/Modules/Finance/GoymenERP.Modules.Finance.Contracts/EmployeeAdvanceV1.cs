using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// İP-15 3b-2: the employee work advance ("iş avansı"), kept in a Finance ledger outside Cari.
/// Decisions:
/// <list type="bullet">
/// <item>S28.1 = a: approved by an independent holder of <see cref="FinanceExpenseClaimPermissionsV1.Approve"/>; the
/// preparer, every reviser and the receiving employee's user are excluded.</item>
/// <item>S28.2 = a: while the Settings advance policy (currency, limit, open days) is missing the advance is saved as a
/// draft but not approved; the refusal names what is missing.</item>
/// <item>S34 = a: at approval the remaining amounts of the employee's open advances in the same company and currency plus
/// the new amount (once) must not exceed the limit; equal passes. A concurrent approval of the same employee is seen.</item>
/// </list>
/// Drafts are entered by a holder of <see cref="FinanceExpenseClaimPermissionsV1.Manage"/> (Finance enters for the
/// employee). Nothing is deleted: a draft is withdrawn; an approved advance stays in the ledger.
/// </summary>
public static class FinanceEmployeeAdvanceLimitsV1
{
    public const int DescriptionMaximumLength = 500;
    public const int AmountMaximumLength = 64;
    public const int ReasonMaximumLength = 1000;
}

public static class FinanceEmployeeAdvanceCodesV1
{
    public const string RequestInvalid = "finance_employee_advance_request_invalid";
    public const string NotFound = "finance_employee_advance_not_found";
    public const string StatusInvalid = "finance_employee_advance_status_invalid";
    public const string EmployeeInvalid = "finance_employee_advance_employee_invalid";
    public const string CurrencyInvalid = "finance_employee_advance_currency_invalid";
    public const string DeciderExcluded = "finance_employee_advance_decider_excluded";
    /// <summary>S28.2: the Settings advance policy is not recorded; <see cref="FinanceEmployeeAdvanceCommandResultV1.MissingSettings"/> names it.</summary>
    public const string PolicyMissing = "finance_employee_advance_policy_missing";
    /// <summary>The recorded policy is in another currency: no limit is known for this one, so nothing is approved (fail closed).</summary>
    public const string PolicyCurrencyMismatch = "finance_employee_advance_policy_currency_mismatch";
    /// <summary>S34: open balance + new amount exceeds the limit; <see cref="FinanceEmployeeAdvanceCommandResultV1.Limit"/> shows the three.</summary>
    public const string LimitExceeded = "finance_employee_advance_limit_exceeded";
    /// <summary>No active Settings money profile for the currency on the draft's business day (the claim's own operation).</summary>
    public const string MoneyProfileUnavailable = "finance_employee_advance_money_profile_unavailable";
    /// <summary>The amount has more decimals than the currency's money profile allows (never rounded).</summary>
    public const string AmountScaleInvalid = "finance_employee_advance_amount_scale_invalid";
    public const string Unavailable = "finance_employee_advance_unavailable";
    /// <summary>The advance is not approved, already has a live payment, or (refund/offset) is not paid.</summary>
    public const string PaymentStateInvalid = "finance_employee_advance_payment_state_invalid";
    /// <summary>A payment is the advance amount exactly (no partial payment); a refund is at most the remaining amount.</summary>
    public const string MovementAmountInvalid = "finance_employee_advance_movement_amount_invalid";
    /// <summary>The cash account is not approved/usable or not in the advance's currency.</summary>
    public const string TreasuryAccountInvalid = "finance_employee_advance_treasury_account_invalid";
    /// <summary>The recorder or the decider is the employee receiving the advance, or the decider recorded the movement.</summary>
    public const string ActorExcluded = "finance_employee_advance_actor_excluded";
    /// <summary>The cash account's balance does not cover the payment (FNS-D11; never clipped).</summary>
    public const string BalanceInsufficient = "finance_employee_advance_balance_insufficient";
    /// <summary>A paid advance whose remainder already moved (refund or offset) keeps its payment.</summary>
    public const string PaymentInUse = "finance_employee_advance_payment_in_use";
    /// <summary>Only cash is open in this release; a bank movement needs its bank evidence (a later slice).</summary>
    public const string BankNotAvailable = "finance_employee_advance_bank_not_available";
    /// <summary>The claim is not approved, is in another currency or employee, or was already offset.</summary>
    public const string ClaimNotOffsettable = "finance_employee_advance_claim_not_offsettable";
    /// <summary>The employee has no paid (approved payment) advance with a remainder in the claim's currency.</summary>
    public const string NothingToOffset = "finance_employee_advance_nothing_to_offset";
    /// <summary>The claim is not approved, already has a live payment, or nothing is left to pay after its offset.</summary>
    public const string ClaimPaymentStateInvalid = "finance_expense_claim_payment_state_invalid";
    /// <summary>The employee has a paid, open advance in the claim's currency: offset the claim with it first (409).</summary>
    public const string ClaimOffsetFirst = "finance_expense_claim_offset_first";

    /// <summary>
    /// FNS-D258 inceleme: a foreign-currency advance is not paid or refunded through a
    /// bank until its TL amount, rate, rate day, kind and source are recorded with it (6A, FNS-D259/267); cash stays open.
    /// </summary>
    public const string ForeignBankClosed = "finance_employee_advance_foreign_bank_closed";

    /// <summary>FNS-D252: an advance with a live payment (pending or approved) is not cancelled; reverse or reject it first.</summary>
    public const string CancelPaymentLive = "finance_employee_advance_cancel_payment_live";

    /// <summary>FNS-D252: only an approved cash payment with nothing of it used (remainder = amount) is reversed.</summary>
    public const string ReversalNotAllowed = "finance_employee_advance_reversal_not_allowed";
    /// <summary>
    /// kural: a paid advance is never reversed — the cash or the bank rises only with
    /// money that really came back. Its money comes back only by a refund (partial allowed), approved by an independent person;
    /// a payment from the wrong account is fixed in two steps: first the refund, then a new advance paid from the right account.
    /// </summary>
    public const string ReversalUseRefund = "finance_employee_advance_reversal_use_refund";

    /// <summary>
    /// FNS-D252: a person who already handled this advance or payment (prepared, revised, approved, recorded,
    /// decided or reversed it, or receives it) does not cancel or reverse it; another authorised person must. Names nobody. A rule
    /// refusal, not a missing permission.
    /// </summary>
    public const string EarlierHandlerExcluded = "finance_employee_advance_earlier_handler_excluded";

    /// <summary>FNS-D252: a bank payment's reversal needs the independent bank confirmation (FNS-D240); closed until that path exists.</summary>
    public const string BankReversalClosed = "finance_employee_advance_bank_reversal_closed";
    /// <summary>
    /// inceleme (FNS-D142 "avans beyanla kapanır, eksik ödenir"): an advance payment of the employee in the claim's
    /// currency waits for its decision; the claim's cash payment waits until it is decided (409), so the employee is never
    /// paid the advance and the full claim both.
    /// </summary>
    public const string ClaimAdvancePaymentPending = "finance_expense_claim_advance_payment_pending";

    /// <summary>
    /// FNS-D249: while a receivable opened by the rejection of
    /// this claim's own payment is still open, the claim is not paid again (409); the receivable is refunded first.
    /// </summary>
    public const string ClaimReceivableOpen = "finance_expense_claim_receivable_open";
    /// <summary>FNS-D285: the receivable is not the one this claim's own rejected payment opened (or it is closed already).</summary>
    public const string ReceivableNotThisClaim = "finance_employee_advance_receivable_not_this_claim";
    /// <summary>
    /// FNS-D284: after a payment rejected with its money kept, a refund — the only way the
    /// money comes back, e.g. "para verilmedi" — carries its reason (written to history); a payment carries none.
    /// </summary>
    public const string RefundReasonRequired = "finance_employee_advance_refund_reason_required";
    /// <summary>
    /// inceleme (FNS-D285): a refund of the receivable still waits for its decision; the claim is offset against it only after
    /// that refund is decided (otherwise its rejection would leave that part locked).
    /// </summary>
    public const string ReceivableRefundPending = "finance_employee_advance_receivable_refund_pending";
}

/// <summary>The names of the Settings advance policy parts a refusal may list (S28.2).</summary>
public static class FinanceEmployeeAdvanceSettingsV1
{
    public const string Currency = "currency";
    public const string Limit = "limit";
    public const string OpenDays = "openDays";
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvanceStatusV1>))]
public enum FinanceEmployeeAdvanceStatusV1
{
    Draft = 0,
    Approved = 1,
    Withdrawn = 2,

    /// <summary>FNS-D252: an approved advance never paid, cancelled by a second person with a reason (no money moved).</summary>
    Cancelled = 3,
}

/// <summary>FNS-D258: an advance is a work advance or a travel advance; the kind is a label only (no rule of its own).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvancePurposeV1>))]
public enum FinanceEmployeeAdvancePurposeV1
{
    Business = 1,
    Travel = 2,
}

public sealed record SaveFinanceEmployeeAdvanceDraftV1(Guid AdvanceId, string? ExpectedVersion, Guid EmployeeId, Guid CurrencyId,
    string Amount, string Description, FinanceEmployeeAdvancePurposeV1 Purpose = FinanceEmployeeAdvancePurposeV1.Business);

public sealed record ApproveFinanceEmployeeAdvanceV1(Guid AdvanceId, string ExpectedVersion);

public sealed record WithdrawFinanceEmployeeAdvanceV1(Guid AdvanceId, string ExpectedVersion, string Reason);

/// <summary>
/// FNS-D252: cancel an approved advance that has no live payment (never paid, or its payment rejected or reversed). A second
/// person — never its preparer, a reviser of its draft or the employee (stored link and link now) — with the advance approve
/// permission and a reason. No money moves; the advance leaves the open balance (S34) at once.
/// </summary>
public sealed record CancelFinanceEmployeeAdvanceV1(Guid AdvanceId, string ExpectedVersion, string Reason);

/// <summary>
/// FNS-D252: reverse an approved cash payment of an advance made from the wrong account while nothing of it was used (no
/// offset, refund or claim settlement: the remainder equals the amount). A second person — never the payment's recorder nor
/// the employee — with the expense payment approve permission and a reason. The amount comes back to the same account on
/// the reversal day; the advance waits for a payment again (or is cancelled). A bank payment's reversal needs the independent
/// bank confirmation (FNS-D240) and is refused until that path exists.
/// </summary>
public sealed record ReverseFinanceEmployeeAdvancePaymentV1(Guid MovementId, string ExpectedVersion, string Reason);

/// <summary>
/// One advance. <c>Remaining</c> is the part not yet offset (equal to <c>Amount</c> until offsets exist); <c>DueOn</c> is the
/// approval business day plus the policy's open days (S28.4 warns after it, never blocks). The policy fields are the
/// version the approval read.
/// </summary>
public sealed record FinanceEmployeeAdvanceViewV1(
    Guid Id,
    string Version,
    Guid EmployeeId,
    Guid CurrencyId,
    string Amount,
    string Remaining,
    string Description,
    FinanceEmployeeAdvanceStatusV1 Status,
    string PreparedBy,
    DateTimeOffset PreparedAtUtc,
    string? ApprovedBy,
    DateTimeOffset? ApprovedAtUtc,
    DateOnly? ApprovedOn,
    DateOnly? DueOn,
    string? PolicyVersion,
    string? PolicyLimit,
    string? OpenBalanceAtApproval,
    FinanceEmployeeAdvancePurposeV1 Purpose = FinanceEmployeeAdvancePurposeV1.Business,
    // FNS-D249: set only on an employee receivable — the rejected payment it came from. Such a row has no policy fields
    // (no due day); it closes like a paid advance (a claim's offset or a refund).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceEmployeeReceivableSourceV1? ReceivableSource = null,
    // FNS-D252: set only on a cancelled advance.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceEmployeeAdvanceCancellationV1? Cancellation = null);

/// <summary>FNS-D252: who cancelled an approved, unpaid advance, when and why.</summary>
public sealed record FinanceEmployeeAdvanceCancellationV1(string CancelledBy, DateTimeOffset CancelledAtUtc, string Reason);

[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeReceivableSourceKindV1>))]
public enum FinanceEmployeeReceivableSourceKindV1
{
    ClaimPayment = 1,
    ExpensePayment = 2,
}

/// <summary>FNS-D249: the payment whose rejection opened an employee receivable (a claim's cash payment or a direct expense payment).</summary>
public sealed record FinanceEmployeeReceivableSourceV1(FinanceEmployeeReceivableSourceKindV1 Kind, Guid PaymentId);

/// <summary>S34 refusal detail: the open balance, the new amount and the limit, shown together; excess = total − limit.</summary>
public sealed record FinanceEmployeeAdvanceLimitCheckV1(string OpenBalance, string Amount, string Limit, string Total, string Excess);

public sealed record FinanceEmployeeAdvanceCommandResultV1(
    CommandOutcome Outcome,
    FinanceEmployeeAdvanceViewV1? Resource,
    string? Code,
    bool Replayed = false,
    string? OriginalCorrelationId = null,
    FinanceEmployeeAdvanceLimitCheckV1? Limit = null,
    IReadOnlyList<string>? MissingSettings = null);

/// <summary>S28.4: one advance in the ledger list; <c>OverdueDays</c> counts the business days past <c>DueOn</c> while a remainder is open.</summary>
/// <summary>
/// FNS-D258 (ASSUMPTION-FNS-D258-STAGE-1, a reversible screen label): where an advance stands, derived from the advance and its
/// movements (no stored column). <c>AwaitingPayment</c>: approved, not paid; <c>Given</c>: paid, the payment waits for the second
/// person; <c>Open</c>: paid and approved, nothing settled; <c>PartlySettled</c>: part offset or refunded; <c>Closed</c>: settled
/// to zero by claims, or by claims and refunds together; <c>Refunded</c>: the WHOLE amount came back as money
/// (refunds only, no claim offset).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvanceStageV1>))]
public enum FinanceEmployeeAdvanceStageV1
{
    Draft = 0,
    Withdrawn = 1,
    AwaitingPayment = 2,
    Given = 3,
    Open = 4,
    PartlySettled = 5,
    Closed = 6,
    Refunded = 7,

    /// <summary>FNS-D252: approved, never paid, cancelled by a second person.</summary>
    Cancelled = 8,
}

public sealed record FinanceEmployeeAdvanceListItemV1(FinanceEmployeeAdvanceViewV1 Advance, int? OverdueDays,
    FinanceEmployeeAdvanceStageV1 Stage = FinanceEmployeeAdvanceStageV1.Draft,
    // kural: what claims closed (offset) and what came back as money are shown apart. inceleme N3 (FNS-D258): RefundTotal
    // counts only refunds a second person approved ("parayla geri alındığında"); refunds still waiting are PendingRefundTotal.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OffsetTotal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefundTotal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PendingRefundTotal = null);

/// <summary>
/// What the approver sees before deciding (S28.2, S34, S28.4): the missing policy parts (empty when recorded), the limit
/// figures (null while the policy is missing or in another currency), and the employee's overdue open balance in the same
/// currency with its largest overdue day count. A warning only: overdue never refuses an approval.
/// </summary>
public sealed record FinanceEmployeeAdvanceApprovalCheckV1(
    Guid AdvanceId,
    IReadOnlyList<string> MissingSettings,
    bool PolicyCurrencyMismatch,
    FinanceEmployeeAdvanceLimitCheckV1? Limit,
    bool LimitExceeded,
    string OverdueBalance,
    int? OverdueDays);

[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvanceMovementKindV1>))]
public enum FinanceEmployeeAdvanceMovementKindV1
{
    Payment = 1,
    Refund = 2,

    /// <summary>FNS-D249: the opening of an employee receivable from a rejected payment (no money moved; approved when written).</summary>
    Receivable = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvanceMovementStatusV1>))]
public enum FinanceEmployeeAdvanceMovementStatusV1
{
    /// <summary>Recorded first (the balance moved at once); waits for another person's approval.</summary>
    Pending = 1,
    Approved = 2,
    /// <summary>Rejected: the record stays as history and its reversal moves the amount back on the rejection day.</summary>
    Rejected = 3,

    /// <summary>
    /// FNS-D252: an approved payment from the wrong account reversed by a second person before any use; the record stays as
    /// history and the amount comes back to the same account on <c>ReversalOn</c>.
    /// </summary>
    Reversed = 4,
}

/// <summary>
/// İP-15 3b-2 c: the cash paid to the employee for an approved advance (Payment, exactly the advance amount, one live per
/// advance) or brought back from the employee (Refund, at most the remainder, partial allowed). Recorded first with the
/// expense payment record permission, then approved or rejected by another person with the expense payment approve
/// permission. <c>AccountingPending</c>: no journal source exists for it yet (the mapping waits for the financial
/// advisor); the event is published and visible, no journal is produced.
/// </summary>
public sealed record FinanceEmployeeAdvanceMovementViewV1(
    Guid Id,
    Guid AdvanceId,
    string Version,
    FinanceEmployeeAdvanceMovementKindV1 Kind,
    ExpensePaymentSourceKind SourceKind,
    Guid TreasuryAccountId,
    Guid CurrencyId,
    string Amount,
    DateOnly OccurredOn,
    string DocumentNumber,
    FinanceEmployeeAdvanceMovementStatusV1 Status,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? RejectionReason,
    DateOnly? ReversalOn,
    bool AccountingPending,
    // FNS-D252: set only on a reversed payment.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceEmployeeAdvancePaymentReversalV1? Reversal = null,
    // inceleme B5 (FNS-D258): a bank movement's confirmed bank number (and bulk line), the one its bank claim took;
    // shown on the movement list only (events and command answers leave it out).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BankReferenceNo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BankLineNo = null,
    // kural FNS-D284: set only on a rejected payment whose money stayed with the employee (no reversal; ReversalOn is null).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceEmployeeAdvanceMoneyKeptV1? MoneyKept = null,
    // FNS-D284: the reason a refund was recorded with (history), when it has one.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecordReason = null);

/// <summary>
/// kural FNS-D284 (FNS-D249): the payment was rejected after the money had left — a cash payment (the
/// cash left at its record) or a bank payment with its confirmed bank number. Nothing comes back into the account and no new
/// receivable is opened: the advance itself stays open on the employee (its remainder, once) and is not paid again; money comes
/// back only through a refund that another person approves. <c>On</c> is the rejection day.
/// </summary>
public sealed record FinanceEmployeeAdvanceMoneyKeptV1(DateOnly On, FinanceEmployeeAdvanceMoneyKeptBasisV1 Basis);

/// <summary>FNS-D284: why the money counts as given.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvanceMoneyKeptBasisV1>))]
public enum FinanceEmployeeAdvanceMoneyKeptBasisV1
{
    /// <summary>A bank payment whose bank number was confirmed (the money left the account).</summary>
    BankNumberConfirmed = 1,
    /// <summary>A cash payment: the cash left the till at its record (FNS-D249's rule; no "given / not given" choice).</summary>
    CashPaymentRecorded = 2,
}

/// <summary>FNS-D252: who reversed an approved payment from the wrong account, when and why (the day is the movement's ReversalOn).</summary>
public sealed record FinanceEmployeeAdvancePaymentReversalV1(string ReversedBy, DateTimeOffset ReversedAtUtc, string Reason);

/// <summary>
/// inceleme (FNS-D258): <c>sourceKind</c> must be sent — Bank is the enum's zero value, so a client that omits the field would
/// otherwise open a bank movement; a body without it is malformed (400).
/// </summary>
public sealed record RecordFinanceEmployeeAdvanceMovementV1(Guid MovementId, Guid AdvanceId, string ExpectedAdvanceVersion,
    FinanceEmployeeAdvanceMovementKindV1 Kind, [property: JsonRequired] ExpensePaymentSourceKind SourceKind, Guid TreasuryAccountId,
    string Amount, DateOnly OccurredOn,
    // FNS-D284: a refund's reason (required after a payment rejected with its money kept, e.g. "para verilmedi"); never on a payment.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);

public sealed record DecideFinanceEmployeeAdvanceMovementV1(Guid MovementId, string ExpectedVersion, bool Approve, string? Reason);

public sealed record FinanceEmployeeAdvanceMovementResultV1(
    CommandOutcome Outcome,
    FinanceEmployeeAdvanceMovementViewV1? Resource,
    FinanceEmployeeAdvanceViewV1? Advance,
    string? Code,
    bool Replayed = false,
    string? OriginalCorrelationId = null);

/// <summary>
/// The payload of the payment/refund events (FinanceFinancialMovementEventsV1 pattern). FNS-D249 inceleme (e), agreed with #1441:
/// a CLOSING event (a refund, or the reversal of a rejected refund) always names what it closes in <c>ReceivableSource</c>; a
/// payment event never carries it. Additive, SchemaVersion 1.
/// </summary>
public sealed record FinanceEmployeeAdvanceMovementEventV1(Guid EventId, Guid EmployeeId, FinanceEmployeeAdvanceMovementViewV1 Movement,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceEmployeeAdvanceClosingSourceV1? ReceivableSource = null);

/// <summary>FNS-D249 (e): what a closing event closes — a work or travel advance, or an employee receivable from a rejected payment.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceEmployeeAdvanceClosingSourceKindV1>))]
public enum FinanceEmployeeAdvanceClosingSourceKindV1
{
    /// <summary>A work or travel advance (closes to the employee advance account); <c>PaymentId</c> is null.</summary>
    EmployeeAdvance = 1,
    /// <summary>A receivable from a rejected claim cash payment; <c>PaymentId</c> is that payment.</summary>
    ClaimPayment = 2,
    /// <summary>A receivable from a rejected direct expense payment; <c>PaymentId</c> is that payment.</summary>
    ExpensePayment = 3,
}

/// <summary>FNS-D249 (e): the closing source; <c>PaymentId</c> is null exactly for <c>EmployeeAdvance</c> (written as null).</summary>
public sealed record FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1 Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] Guid? PaymentId);

/// <summary>One advance's part of an offset (S28.3: oldest open advance first).</summary>
public sealed record FinanceEmployeeAdvanceOffsetPartV1(Guid AdvanceId, string Amount, string RemainingAfter,
    // FNS-D249 (e): what this part closes (always set when written by the offset).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceEmployeeAdvanceClosingSourceV1? ReceivableSource = null);

/// <summary>
/// İP-15 3b-2 d (S28.3 = a): an approved expense claim offset against the employee's paid advances in the same company and
/// currency, oldest first; the excess moves to the next. No money moves. <c>Offset</c> is the claim part covered by
/// advances; <c>Unoffset</c> stays for the claim's own payment. <c>AccountingPending</c>: no journal yet.
/// </summary>
public sealed record FinanceEmployeeAdvanceOffsetViewV1(Guid ClaimId, Guid EmployeeId, Guid CurrencyId, string ClaimTotal,
    string Offset, string Unoffset, IReadOnlyList<FinanceEmployeeAdvanceOffsetPartV1> Parts, string RecordedBy,
    DateTimeOffset RecordedAtUtc, bool AccountingPending, IReadOnlyList<FinanceExpenseClaimLineFactV1> Lines,
    DateOnly? OffsetOn = null);

public sealed record OffsetFinanceExpenseClaimV1(Guid ClaimId, string ExpectedClaimVersion);

/// <summary>
/// kural FNS-D285: the open rest of a valid (approved) claim is offset ONCE against the receivable
/// that the rejection of this very claim's own payment opened (same employee, same claim, same currency), approved by an
/// independent person; no money moves. <c>ExpectedReceivableVersion</c> is the receivable's (an advance row) version.
/// </summary>
public sealed record OffsetFinanceExpenseClaimWithReceivableV1(Guid ClaimId, string ExpectedClaimVersion, Guid ReceivableId,
    string ExpectedReceivableVersion);

public sealed record FinanceEmployeeAdvanceOffsetResultV1(CommandOutcome Outcome, FinanceEmployeeAdvanceOffsetViewV1? Resource,
    string? Code, bool Replayed = false, string? OriginalCorrelationId = null);

/// <summary>The offset event (expense debit / employee advance credit for <c>Offset</c>; no money movement).</summary>
public sealed record FinanceEmployeeAdvanceOffsetEventV1(Guid EventId, FinanceEmployeeAdvanceOffsetViewV1 Offset);

/// <summary>
/// One claim line as the claim stores it (gross amount; no VAT split or document number is recorded on a claim).
/// S49 (Muhasebe alan isteği, 22 Aralık 2026): <c>DepartmentId</c> and <c>DepartmentKind</c> are the line's cost center
/// department ("bölüm": the department itself, or a line's department) and its FNS-D145 kind code, read from the Settings
/// cost center owner when the offset or payment is recorded (or decided) and frozen in the event; the accounting main
/// account is derived from the kind (FNS-D149). Both are immutable in Settings (a line's department and a department's kind
/// never change). Null when the owner could not answer: the event is still written and accounting waits.
/// </summary>
public sealed record FinanceExpenseClaimLineFactV1(int LineNo, Guid ExpenseItemId, Guid CostCenterId, DateOnly SpentOn, string Amount,
    Guid? ReceiptDocumentId, Guid? DepartmentId = null, string? DepartmentKind = null);

/// <summary>
/// FNS-D142 ("finans öder; iş avansı beyanla kapanır; artan iade, eksik ödenir"): the cash payment of an approved claim's
/// part no advance covered — exactly the claim total less its offset, once (one live payment per claim), record-first then
/// another person's approval or rejection (a rejection's reversal on its day). After the payment no offset is made.
/// <c>Lines</c> are the part of the claim lines this payment carries (lines consumed in order; the offset carries the rest).
/// </summary>
public sealed record FinanceExpenseClaimPaymentViewV1(Guid Id, Guid ClaimId, Guid EmployeeId, string Version, Guid TreasuryAccountId,
    Guid CurrencyId, string Amount, DateOnly OccurredOn, string DocumentNumber, FinanceEmployeeAdvanceMovementStatusV1 Status,
    string RecordedBy, DateTimeOffset RecordedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? RejectionReason,
    DateOnly? ReversalOn, IReadOnlyList<FinanceExpenseClaimLineFactV1> Lines, bool AccountingPending,
    // FNS-D249: a rejection from FNS-D249 on books no reversal: the amount became the employee's receivable this day.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateOnly? ReceivableOn = null);

public sealed record RecordFinanceExpenseClaimPaymentV1(Guid PaymentId, Guid ClaimId, string ExpectedClaimVersion,
    ExpensePaymentSourceKind SourceKind, Guid TreasuryAccountId, string Amount, DateOnly OccurredOn);

public sealed record FinanceExpenseClaimPaymentResultV1(CommandOutcome Outcome, FinanceExpenseClaimPaymentViewV1? Resource, string? Code,
    bool Replayed = false, string? OriginalCorrelationId = null);

public sealed record FinanceExpenseClaimPaymentEventV1(Guid EventId, FinanceExpenseClaimPaymentViewV1 Payment);

public interface IFinanceEmployeeAdvanceServiceV1
{
    Task<FinanceExpenseClaimPaymentResultV1> RecordClaimPaymentAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceExpenseClaimPaymentV1 request, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimPaymentResultV1> DecideClaimPaymentAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceEmployeeAdvanceMovementV1 request, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceExpenseClaimPaymentViewV1>>> ListClaimPaymentsAsync(FinanceContext context,
        Guid? claimId, CancellationToken cancellationToken);

    Task<FinanceEmployeeAdvanceOffsetResultV1> OffsetClaimAsync(FinanceContext context, CommandMetadata metadata,
        OffsetFinanceExpenseClaimV1 request, CancellationToken cancellationToken);

    /// <summary>FNS-D285: offsets the claim's open rest against the receivable of its own rejected payment, once.</summary>
    Task<FinanceEmployeeAdvanceOffsetResultV1> OffsetClaimWithReceivableAsync(FinanceContext context, CommandMetadata metadata,
        OffsetFinanceExpenseClaimWithReceivableV1 request, CancellationToken cancellationToken);

    Task<FinanceEmployeeAdvanceMovementResultV1> RecordMovementAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceEmployeeAdvanceMovementV1 request, CancellationToken cancellationToken);

    Task<FinanceEmployeeAdvanceMovementResultV1> DecideMovementAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceEmployeeAdvanceMovementV1 request, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceMovementViewV1>>> ListMovementsAsync(FinanceContext context,
        Guid? advanceId, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>> ListAsync(FinanceContext context,
        Guid? employeeId, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>> ApprovalCheckAsync(FinanceContext context,
        Guid advanceId, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>> GetAsync(FinanceContext context, Guid advanceId,
        CancellationToken cancellationToken);

    Task<FinanceEmployeeAdvanceCommandResultV1> SaveDraftAsync(FinanceContext context, CommandMetadata metadata,
        SaveFinanceEmployeeAdvanceDraftV1 request, CancellationToken cancellationToken);

    Task<FinanceEmployeeAdvanceCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata,
        ApproveFinanceEmployeeAdvanceV1 request, CancellationToken cancellationToken);

    Task<FinanceEmployeeAdvanceCommandResultV1> WithdrawAsync(FinanceContext context, CommandMetadata metadata,
        WithdrawFinanceEmployeeAdvanceV1 request, CancellationToken cancellationToken);

    /// <summary>FNS-D252.</summary>
    Task<FinanceEmployeeAdvanceCommandResultV1> CancelAsync(FinanceContext context, CommandMetadata metadata,
        CancelFinanceEmployeeAdvanceV1 request, CancellationToken cancellationToken);

    /// <summary>FNS-D252.</summary>
    Task<FinanceEmployeeAdvanceMovementResultV1> ReversePaymentAsync(FinanceContext context, CommandMetadata metadata,
        ReverseFinanceEmployeeAdvancePaymentV1 request, CancellationToken cancellationToken);
}
