using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// İP-15 / FNS-D142 (Sinan #1189 7874130749): permission names of the expense claim ("masraf beyanı"). Registered, NOT
/// granted: no role, seed or user receives them here (a human grant gate). Company-wide only. Not Critical.
/// <list type="bullet">
/// <item><see cref="SubmitOwn"/> (ASSUMPTION-IP15-EC-1): a person enters, revises, submits and withdraws claims of the
/// employee linked to their own ERP user, and reads only those.</item>
/// <item><see cref="Manage"/> (ASSUMPTION-IP15-EC-1): finance enters, revises, submits and withdraws claims on behalf of any
/// active employee of the company (Sinan 7874130749: "finans onun adına girer") and reads every claim.</item>
/// <item><see cref="Approve"/> (Sinan 7874130749, the name as decided): decides a submitted claim; used by the approval
/// slice.</item>
/// </list>
/// </summary>
public static class FinanceExpenseClaimPermissionsV1
{
    public const string SubmitOwn = "finance.expense-claims.submit-own";
    public const string Manage = "finance.expense-claims.manage";
    public const string Approve = "finance.expense-claims.approve";
}

/// <summary>
/// The Settings money profile operation of a claim amount: an empty authoring target until a person records its first
/// version; until then an amount is refused. No scale is invented.
/// </summary>
public static class FinanceExpenseClaimMoneyV1
{
    public const string Operation = "finance.expense-claim.v1";
}

/// <summary>Technical bounds of one claim (storage and request shape), not a business policy.</summary>
public static class FinanceExpenseClaimLimitsV1
{
    public const int MaximumLines = 100;
    public const int DescriptionMaximumLength = 500;
    public const int LineDescriptionMaximumLength = 500;
    public const int AmountMaximumLength = 64;
    public const int ReasonMaximumLength = 1000;
}

/// <summary>
/// The states of a claim. A draft is revised freely by its enterer; a submitted claim waits for its first decision and
/// changes no more. <c>FirstApproved</c>: the Settings approval matrix asks for a second step and the first approval is in.
/// <c>Approved</c>: ready for payment ("ödemeye hazır"). <c>Rejected</c>: refused with a reason (terminal). A draft, a
/// submitted or a first-approved claim can be withdrawn (it is kept, never deleted).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceExpenseClaimStatusV1>))]
public enum FinanceExpenseClaimStatusV1
{
    Draft,
    Submitted,
    Withdrawn,
    FirstApproved,
    Approved,
    Rejected,
}

/// <summary>Published problem codes of the expense claim routes.</summary>
public static class FinanceExpenseClaimCodesV1
{
    public const string RequestInvalid = "finance_expense_claim_request_invalid";
    public const string EmployeeInvalid = "finance_expense_claim_employee_invalid";
    public const string OwnEmployeeMissing = "finance_expense_claim_own_employee_missing";
    public const string ExpenseItemInvalid = "finance_expense_claim_expense_item_invalid";
    public const string CostCenterInvalid = "finance_expense_claim_cost_center_invalid";
    public const string MoneyProfileUnavailable = "finance_expense_claim_money_profile_unavailable";
    /// <summary>
    /// A line's spending date is after today's company business day (Europe/Istanbul); Sinan kararı, 20 Aralık 2026,
    /// KARARLAR.md eki ~17.47 UTC (S19 = a).
    /// </summary>
    public const string SpentOnFuture = "finance_expense_claim_spent_on_future";
    public const string AmountScaleInvalid = "finance_expense_claim_amount_scale_invalid";
    public const string ReceiptRequired = "finance_expense_claim_receipt_required";
    public const string ReceiptInvalid = "finance_expense_claim_receipt_invalid";
    /// <summary>
    /// The same receipt content (SHA-256) is already on another line, of this claim or of any other claim of the company
    /// (Sinan, #1189 via the coordinator: a receipt is never used twice, even re-uploaded under another document id).
    /// </summary>
    public const string ReceiptReused = "finance_expense_claim_receipt_reused";
    public const string StatusInvalid = "finance_expense_claim_status_invalid";
    public const string NotFound = "finance_expense_claim_not_found";
    /// <summary>The decider is the claim's employee, its enterer, a reviser, its submitter or the first approver.</summary>
    public const string DeciderExcluded = "finance_expense_claim_decider_excluded";
    /// <summary>The Settings approval matrix names other roles for this step than the decider's approval grant carries.</summary>
    public const string ApproverRoleMismatch = "finance_expense_claim_approver_role_mismatch";
    /// <summary>
    /// A first-approved claim whose second step can no longer be verified: the Settings matrix of its submission day is no
    /// longer the one the first approval recorded (ended, replaced or re-versioned), or no longer asks for the second step.
    /// The claim waits first-approved; nothing is guessed (no fallback to one step or to another matrix).
    /// </summary>
    public const string SecondStepUnverifiable = "finance_expense_claim_second_step_unverifiable";
    public const string Unavailable = "finance_expense_claim_unavailable";
}

/// <summary>A receipt (fiş/fatura) uploaded to the claim's own Document Vault owner, pinned to its exact version.</summary>
public sealed record FinanceExpenseClaimReceiptV1(Guid DocumentId, int VersionNo, string Sha256);

/// <summary>
/// One expense line. <c>ExpenseItemId</c>: an active Settings expense type. <c>CostCenterId</c>: an active line/plant
/// ("hat/tesis") cost center (FNS-D145: mandatory on an expense line; Sinan 7872297477: only the line level). <c>Amount</c>:
/// a positive plain decimal text, exact at the claim currency's money profile scale (never rounded). <c>Receipt</c>: may be
/// empty in a draft (the receipt is uploaded to the saved claim first) and is required for every line at submission.
/// </summary>
public sealed record FinanceExpenseClaimLineInputV1(
    Guid ExpenseItemId,
    Guid CostCenterId,
    DateOnly SpentOn,
    string Amount,
    string Description,
    FinanceExpenseClaimReceiptV1? Receipt);

/// <summary>
/// Opens (<c>ExpectedVersion</c> null) or revises (the stored version as decimal text) a draft. <c>EmployeeId</c>: null for
/// the caller's own linked employee (<see cref="FinanceExpenseClaimPermissionsV1.SubmitOwn"/>), or any active employee of the
/// company (<see cref="FinanceExpenseClaimPermissionsV1.Manage"/>). One currency per claim. A revision replaces all lines.
/// </summary>
public sealed record SaveFinanceExpenseClaimDraftV1(
    Guid ClaimId,
    string? ExpectedVersion,
    Guid? EmployeeId,
    Guid CurrencyId,
    string Description,
    IReadOnlyList<FinanceExpenseClaimLineInputV1> Lines);

/// <summary>Submits a draft (every line needs its receipt) or withdraws a draft / undecided claim, against its version.</summary>
public sealed record ChangeFinanceExpenseClaimStateV1(Guid ClaimId, string ExpectedVersion, string Reason);

/// <summary>
/// One decision on a submitted or first-approved claim (Onaylarım). An approval carries no reason; a rejection carries one.
/// </summary>
public sealed record DecideFinanceExpenseClaimV1(Guid ClaimId, string ExpectedVersion, bool Approve, string? Reason);

public sealed record FinanceExpenseClaimLineViewV1(
    int LineNo,
    Guid ExpenseItemId,
    Guid CostCenterId,
    DateOnly SpentOn,
    string Amount,
    string Description,
    FinanceExpenseClaimReceiptV1? Receipt);

/// <summary>
/// One claim as its enterer or finance sees it. <c>Total</c> is the exact sum of the line amounts (decimal text) at the
/// recorded money profile. <c>Version</c> is decimal text.
/// </summary>
public sealed record FinanceExpenseClaimViewV1(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    Guid CurrencyId,
    string Description,
    FinanceExpenseClaimStatusV1 Status,
    string Total,
    string Version,
    string PreparedBy,
    DateTimeOffset PreparedAtUtc,
    DateTimeOffset? SubmittedAtUtc,
    IReadOnlyList<FinanceExpenseClaimLineViewV1> Lines);

public sealed record FinanceExpenseClaimSummaryV1(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    Guid CurrencyId,
    FinanceExpenseClaimStatusV1 Status,
    string Total,
    string Version,
    DateTimeOffset PreparedAtUtc);

public sealed record FinanceExpenseClaimListViewV1(IReadOnlyList<FinanceExpenseClaimSummaryV1> Claims);

public sealed record FinanceExpenseClaimChoiceV1(Guid Id, string Code, string Name);

/// <summary>
/// Sinan, #1189 via the orchestrator (20 December, about 15.15 UTC): the approver sees the lines and receipts of the claim
/// they will decide, read-only. <c>ExpenseItems</c> and <c>CostCenters</c> name only what the lines carry (an entry the
/// owner no longer lists is left out; the screen then shows the identity).
/// </summary>
public sealed record FinanceExpenseClaimDecisionViewV1(
    FinanceExpenseClaimViewV1 Claim,
    IReadOnlyList<FinanceExpenseClaimChoiceV1> ExpenseItems,
    IReadOnlyList<FinanceExpenseClaimChoiceV1> CostCenters);

/// <summary>
/// What the entry screen may offer. <c>Employees</c>: every active employee for <see cref="FinanceExpenseClaimPermissionsV1.Manage"/>,
/// otherwise only the caller's own linked employee (empty when the caller has none). <c>CostCenters</c>: active line/plant
/// cost centers only. <c>Currencies</c>: the Settings money currencies; a profile is still required per currency and date.
/// </summary>
public sealed record FinanceExpenseClaimChoicesV1(
    bool CanManage,
    IReadOnlyList<FinanceExpenseClaimChoiceV1> Employees,
    IReadOnlyList<FinanceExpenseClaimChoiceV1> ExpenseItems,
    IReadOnlyList<FinanceExpenseClaimChoiceV1> CostCenters,
    IReadOnlyList<FinanceExpenseClaimChoiceV1> Currencies);

public sealed record FinanceExpenseClaimCommandResultV1(
    CommandOutcome Outcome,
    FinanceExpenseClaimViewV1? Resource,
    string? Code,
    bool Replayed = false,
    string? OriginalCorrelationId = null);

public sealed record FinanceExpenseClaimReadResultV1<T>(ReadOutcome Outcome, T? Value);

/// <summary>
/// The expense claim service. Every read and command is authorized first in the server-resolved company and re-measured
/// before every save. A command carries an Idempotency-Key (the stored terminal answer replays; another body under the key is
/// an idempotency conflict), the expected version for an existing claim, and writes one audit event per real change.
/// </summary>
public interface IFinanceExpenseClaimServiceV1
{
    Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimListViewV1>> ListAsync(FinanceContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// The approver's read-only view (Sinan, 20 December 15.15): only under a fresh <see cref="FinanceExpenseClaimPermissionsV1.Approve"/>
    /// measurement (re-measured before the answer), only for a claim of the caller's company that waits for a decision
    /// (Submitted or FirstApproved; any other state is NotFound), and never for a person who may not decide it. No write.
    /// </summary>
    Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>> GetForDecisionAsync(FinanceContext context,
        Guid claimId, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimViewV1>> GetAsync(FinanceContext context, Guid claimId,
        CancellationToken cancellationToken);

    Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimChoicesV1>> ChoicesAsync(FinanceContext context,
        CancellationToken cancellationToken);

    Task<FinanceExpenseClaimCommandResultV1> SaveDraftAsync(FinanceContext context, CommandMetadata metadata,
        SaveFinanceExpenseClaimDraftV1 request, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimCommandResultV1> SubmitAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimCommandResultV1> WithdrawAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken);

    /// <summary>
    /// Sinan, #1189 via the orchestrator (20 December, "Taslağa döndür"): the claim's owner or a manager (the same reach as
    /// withdraw) returns a Submitted or FirstApproved claim to Draft with a reason. Its submission and first approval
    /// (approver and the recorded matrix) are cleared, so the claim is revised or resubmitted under the matrix of its new
    /// submission day and the approval starts over; the history (command receipts, audit events, revisers) is kept and its
    /// receipts stay on the claim (the receipt lock does not loosen). Withdraw remains the closing step.
    /// </summary>
    Task<FinanceExpenseClaimCommandResultV1> ReturnToDraftAsync(FinanceContext context, CommandMetadata metadata,
        ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken);

    /// <summary>
    /// Approves or rejects a waiting claim under <see cref="FinanceExpenseClaimPermissionsV1.Approve"/> (Sinan 7874130749). The
    /// decider is never the claim's employee user, its enterer, a reviser, its submitter or (second step) the first
    /// approver. The second step and the roles of each step come from the Settings approval matrix; an unconfigured matrix
    /// means one step.
    /// </summary>
    Task<FinanceExpenseClaimCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceExpenseClaimV1 request, CancellationToken cancellationToken);
}

/// <summary>One employee as Finance sees it through the Organization owner (minimal data).</summary>
public sealed record FinanceExpenseClaimEmployeeV1(Guid Id, string Code, string Name, Guid? UserId, bool Active);

public enum FinanceExpenseClaimEmployeeOutcomeV1
{
    Found,
    NotFound,
    Inactive,
    Unavailable,
}

public sealed record FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1 Outcome,
    FinanceExpenseClaimEmployeeV1? Employee);

/// <summary>
/// The consumer port Finance asks for employees of the server-resolved company (the host adapts the Organization employee
/// reader). It carries no authority; Finance authorizes its own read first. Another company is refused by the owner.
/// </summary>
public interface IFinanceExpenseClaimEmployeePortV1
{
    Task<FinanceExpenseClaimEmployeeAnswerV1> GetAsync(Guid companyId, Guid employeeId, CancellationToken cancellationToken);

    Task<FinanceExpenseClaimEmployeeAnswerV1> FindByUserAsync(Guid companyId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Every active employee by code, or null when the owner cannot answer (fail closed).</summary>
    Task<IReadOnlyList<FinanceExpenseClaimEmployeeV1>?> ListActiveAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>The currencies a claim may be entered in (the host adapts the Settings money currencies).</summary>
public interface IFinanceExpenseClaimCurrencyPortV1
{
    IReadOnlyList<FinanceExpenseClaimChoiceV1> Currencies { get; }
}

/// <summary>
/// The consumer port Finance asks whether a receipt is a downloadable document version of THIS claim's vault owner
/// (<c>finance.expense-claim</c>) in the company, with the exact hash (the host adapts the Document Vault).
/// </summary>
public interface IFinanceExpenseClaimReceiptPortV1
{
    Task<ReadOutcome> CheckAsync(FinanceContext context, Guid claimId, FinanceExpenseClaimReceiptV1 receipt,
        CancellationToken cancellationToken);
}
