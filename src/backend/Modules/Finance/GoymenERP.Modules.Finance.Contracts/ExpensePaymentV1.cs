using System.Globalization;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Contracts;

// FNS-D25 (SINAN_KARARLARI_2026-11-11_FINANS_F005.md, API-25): a payment that is not tied to a party (tax, social
// security, salary, rent, bank fee, loan interest) is entered for now with ONE expense item and a MANDATORY
// description. The item is kept by identity, not by text, so the records can move to the expense structure once it
// is specified (NEEDS-SPEC; its migration is a separate slice). Preparation and approval move no money; only the
// separately authorized, explicitly confirmed final record is the money fact (FNS-D11: refused, never clipped, when
// the treasury balance would go below zero).
// FNS-D208 (Sinan, 14 December 2026): a payment prepared from now on is recorded first (the balance changes at once, FNS-D11
// at record time), then a person other than its recorder approves it, or rejects it and the rejection writes its own
// reversal on the rejection day (FNS-D213/D215). A draft prepared before this order keeps approve -> record.

[JsonConverter(typeof(JsonStringEnumConverter<ExpensePaymentSourceKind>))]
public enum ExpensePaymentSourceKind
{
    Bank = 0,
    Cash = 1
}

[JsonConverter(typeof(JsonStringEnumConverter<ExpensePaymentStatus>))]
public enum ExpensePaymentStatus
{
    Draft = 0,
    Approved = 1,
    Recorded = 2
}

/// <summary>
/// The full preparation. <paramref name="TreasuryAccountId"/> names a bank account when
/// <paramref name="SourceKind"/> is Bank and a cash account when it is Cash. <paramref name="Description"/> is
/// mandatory (FNS-D25). Null optional values clear their fields on a replacement.
/// </summary>
public sealed record ExpensePaymentPreparation(
    ExpensePaymentSourceKind SourceKind,
    Guid TreasuryAccountId,
    Guid ExpenseItemId,
    MoneyText Money,
    ProfileReference Profile,
    DateOnly OccurredOn,
    DateOnly? ValueOn,
    string? Reference,
    string Description,
    // FNS-D249 (2a): who receives the money — mandatory on every draft saved from FNS-D249 on and at the record; a payment
    // saved before it omits it (its shape and stored answers stay unchanged) and its rejection waits.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExpensePaymentPayeeV1? Payee = null);

[JsonConverter(typeof(JsonStringEnumConverter<ExpensePaymentPayeeKindV1>))]
public enum ExpensePaymentPayeeKindV1
{
    Employee = 1,
    Party = 2
}

/// <summary>
/// FNS-D249 (2a): the payee of a direct expense payment. An <c>Employee</c> names <paramref name="EmployeeId"/> only; a
/// <c>Party</c> names <paramref name="PartyId"/> and its company account <paramref name="PartyAccountId"/> only. When the
/// payment is rejected after its record, the amount does not come back into the account: it becomes this payee's receivable
/// (the employee's on the advance ledger, the party's on its party ledger).
/// </summary>
public sealed record ExpensePaymentPayeeV1(
    ExpensePaymentPayeeKindV1 Kind,
    Guid? EmployeeId,
    Guid? PartyId,
    Guid? PartyAccountId);

/// <summary>Creates or completely replaces a draft.</summary>
public sealed record ExpensePaymentDraftSaveRequest(
    Guid? PaymentId,
    string? ExpectedVersion,
    ExpensePaymentPreparation Preparation);

/// <summary>The approver must be a different actor from the draft preparer.</summary>
public sealed record ApproveExpensePaymentRequest(Guid PaymentId, string ExpectedVersion);

/// <summary>
/// FNS-D208 (Sinan, 14 December 2026): where a record-first payment stands. <see cref="AwaitingRecord"/> is a draft that has not
/// moved money yet; <see cref="Pending"/> is recorded (the balance already changed) and waits for a person other than its
/// recorder; <see cref="Approved"/> is final; <see cref="Rejected"/> was reversed by its own rejection reversal (FNS-D213) or,
/// from FNS-D249 on, became its payee's receivable.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExpensePaymentRecordApprovalStatusV1>))]
public enum ExpensePaymentRecordApprovalStatusV1
{
    AwaitingRecord = 0,
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

/// <summary>
/// FNS-D208/D213/D215: the after-record decision of a record-first payment. <paramref name="DecidedBy"/> is the approver or the
/// rejecter (never the recorder); a rejection keeps its reason and the business day its reversal was booked on.
/// </summary>
public sealed record ExpensePaymentRecordApprovalView(
    ExpensePaymentRecordApprovalStatusV1 Status,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? RejectionReason,
    DateOnly? ReversalOn,
    // FNS-D249: a rejection from FNS-D249 on books no reversal (ReversalOn null): the amount became the payee's receivable on
    // this business day. An earlier rejection omits it.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? ReceivableOn = null);

/// <summary>FNS-D208/D210: another person approves a recorded (record-first) payment at its current version.</summary>
public sealed record ApproveRecordedExpensePaymentRequest(Guid PaymentId, string ExpectedVersion);

/// <summary>
/// FNS-D213/D215: another person rejects a recorded (record-first) payment with a reason. It carries no date: the reversal is
/// booked on the rejection day, the company business day (Europe/Istanbul) of the server clock at the decision.
/// </summary>
public sealed record RejectRecordedExpensePaymentRequest(Guid PaymentId, string ExpectedVersion, string Reason);

/// <summary>
/// FNS-D208/D210/D213/D215: the decision after a record-first expense payment is recorded, under the existing
/// <c>finance.expense-payment.approve</c> permission. Each answer is the payment.
/// </summary>
public interface IExpensePaymentRecordApprovalService
{
    Task<ExpensePaymentCommandResult> ApproveRecordedAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ApproveRecordedExpensePaymentRequest request,
        CancellationToken cancellationToken);

    Task<ExpensePaymentCommandResult> RejectRecordedAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RejectRecordedExpensePaymentRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// The final record. <paramref name="PaymentConfirmed"/> is the actor's explicit statement that the payment left
/// the bank or the cash box; an unconfirmed record is refused.
/// </summary>
public sealed record RecordExpensePaymentRequest(Guid PaymentId, string ExpectedVersion, bool PaymentConfirmed);

public sealed record ExpensePaymentView(
    Guid Id,
    Guid CompanyId,
    ExpensePaymentStatus Status,
    ExpensePaymentPreparation Preparation,
    string PreparedBy,
    DateTimeOffset PreparedAtUtc,
    string? ApprovedBy,
    DateTimeOffset? ApprovedAtUtc,
    string? RecordedBy,
    DateTimeOffset? RecordedAtUtc,
    bool PaymentConfirmed,
    string Version,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] FinanceDocumentNumberV1? DocumentNumber = null,
    // FNS-D208: a payment prepared after the record-first order took effect says where it stands in that order; a payment
    // prepared before it (approve -> record) omits it, so its shape and every stored answer stay unchanged.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ExpensePaymentRecordApprovalView? RecordApproval = null);

public sealed record ExpensePaymentPage(
    Guid CompanyId,
    IReadOnlyList<ExpensePaymentView> Items,
    string? NextCursor);

public sealed record ExpensePaymentCommandResult(
    CommandOutcome Outcome,
    ExpensePaymentView? Resource,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues)
{
    [JsonIgnore] public ExpensePaymentDecisionReceiptV1? DecisionReceipt { get; init; }
}

/// <summary>
/// One expense item. The owner code and optional display name are retained exactly; a legacy item has only its
/// translation code. A payment keeps only <paramref name="Id"/>.
/// </summary>
public sealed record ExpenseItemView(Guid Id, string Code)
{
    // Settings names are owner data, not translation keys. Keep the legacy two-argument constructor/deconstruction/wire.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? DisplayName { get; init; }

    /// <summary>
    /// FNS-D201: the one expense type Settings marks as the company card statement
    /// payment; only an expense payment of this type pays a card statement.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsCardStatementPayment { get; init; }
}

/// <summary>The active expense types the company's payments may choose today (FNS-D51/KIM-D49; no seed).</summary>
public sealed record ExpenseItemCatalogView(Guid CompanyId, IReadOnlyList<ExpenseItemView> Items);

/// <summary>
/// The company's expense types. The runtime asynchronous owner port consumes Settings; the synchronous property
/// remains for explicit legacy/synthetic catalogs. Existing payment identities and historical results are not rewritten.
/// </summary>
public interface IFinanceExpenseItemCatalog
{
    IReadOnlyList<ExpenseItemView> Items { get; }

    /// <summary>Current active owner entries. The default preserves existing explicit synthetic/legacy catalogs.</summary>
    Task<ReadResult<ExpenseItemCatalogView>> ReadAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context); cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ReadResult<ExpenseItemCatalogView>(ReadOutcome.Found,
            new(context.CompanyId, Array.AsReadOnly(Items.ToArray()))));
    }
}

/// <summary>
/// What a draft must name for the chosen source account and occurrence date: the account's currency and the
/// approved Settings money profile effective on that date. Read-only; it moves nothing and chooses no default.
/// </summary>
public sealed record ExpensePaymentDraftContextView(
    Guid CompanyId,
    ExpensePaymentSourceKind SourceKind,
    Guid TreasuryAccountId,
    Guid CurrencyId,
    ProfileReference Profile,
    DateOnly OccurredOn);

public enum TreasuryBalanceOutcome { Unavailable, Sufficient, Insufficient }

public sealed record TreasuryBalanceAnswer(TreasuryBalanceOutcome Outcome, string? Code)
{
    public const string UnavailableCode = "finance_treasury_balance_unavailable";
    public const string InsufficientCode = "finance_treasury_balance_insufficient";
}

/// <summary>
/// FNS-D11 / FNS-D22: before the final record the treasury account's CURRENT balance (at record time) must cover the
/// outgoing amount; a balance that would go below zero is refused with an explicit code, never clipped. FNS-D87: a bank
/// account never goes below zero — credit use (KMH/flexible commercial accounts included) is managed in separate credit
/// accounts, not as a negative bank balance — so an implementation grants no overdraft limit on a bank account. The
/// guard answers both the expense payment and the manual bank payment record. The implementation must protect the answer against
/// concurrent records in the same database transaction (version or lock). Until a balance source exists the
/// registered answer is <see cref="TreasuryBalanceOutcome.Unavailable"/> and the record is refused (fail-closed).
/// </summary>
public interface IFinanceTreasuryBalanceGuard
{
    Task<TreasuryBalanceAnswer> CheckOutgoingAsync(
        FinanceContext context,
        ExpensePaymentSourceKind sourceKind,
        Guid treasuryAccountId,
        MoneyText money,
        CancellationToken cancellationToken);

    /// <summary>
    /// FNS-D214 (with FNS-D11): an outflow booked on <paramref name="day"/> must be covered by the account's balance on that
    /// day (every movement dated on or before it) and by its balance with every recorded movement, so neither that day's
    /// cash book nor its latest balance goes below zero. The default answers <see cref="TreasuryBalanceOutcome.Unavailable"/>
    /// (fail-closed) for a guard that cannot read a dated balance.
    /// </summary>
    Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(
        FinanceContext context,
        ExpensePaymentSourceKind sourceKind,
        Guid treasuryAccountId,
        MoneyText money,
        DateOnly day,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Unavailable,
            TreasuryBalanceAnswer.UnavailableCode));
    }
}

/// <summary>
/// Finance-owned FNS-D25 contract. Implementations must fence company/action authority after awaited owner reads
/// and immediately before persistence; a successful Record is the sole money effect.
/// </summary>
public interface IExpensePaymentService
{
    Task<ExpensePaymentCommandResult> DraftSaveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ExpensePaymentDraftSaveRequest request,
        CancellationToken cancellationToken);

    Task<ExpensePaymentCommandResult> ApproveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ApproveExpensePaymentRequest request,
        CancellationToken cancellationToken);

    Task<ExpensePaymentCommandResult> RecordAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RecordExpensePaymentRequest request,
        CancellationToken cancellationToken);

    Task<ReadResult<ExpensePaymentPage>> ListAuthorizedAsync(
        FinanceContext context,
        string? cursor,
        CancellationToken cancellationToken);

    Task<ReadResult<ExpensePaymentView>> DetailAuthorizedAsync(
        FinanceContext context,
        Guid paymentId,
        CancellationToken cancellationToken);

    /// <summary>The items a draft may name; the draft-read permission is fenced before and after.</summary>
    Task<ReadResult<ExpenseItemCatalogView>> ExpenseItemsAuthorizedAsync(
        FinanceContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// The currency and money profile a draft names for an eligible source account on a date, under the draft-save
    /// permission (fenced before and after). An ineligible or unknown account is NotFound; a missing or
    /// non-matching Settings profile is Unavailable (a setup gap, never a default).
    /// </summary>
    Task<ReadResult<ExpensePaymentDraftContextView>> DraftContextAuthorizedAsync(
        FinanceContext context,
        ExpensePaymentSourceKind sourceKind,
        Guid treasuryAccountId,
        DateOnly occurredOn,
        CancellationToken cancellationToken);
}

public static class ExpensePaymentValidator
{
    public const int DescriptionMaximumLength = 1000;
    public const int ReferenceMaximumLength = 128;

    public static bool IsValidDraftIdentity(ExpensePaymentDraftSaveRequest request) =>
        request.PaymentId is null
            ? request.ExpectedVersion is null
            : request.PaymentId != Guid.Empty && IsVersion(request.ExpectedVersion);

    /// <summary>
    /// The shape rules that need no owner read: identities, a known source kind, the mandatory description
    /// (FNS-D25), text lengths and the value date not before the occurrence date.
    /// </summary>
    public static IReadOnlyList<ValidationIssue> ValidateShape(ExpensePaymentPreparation preparation)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        var issues = new List<ValidationIssue>();
        if (!Enum.IsDefined(preparation.SourceKind))
            issues.Add(new ValidationIssue("sourceKind", "expense_payment_source_invalid"));
        if (preparation.TreasuryAccountId == Guid.Empty || preparation.Money.CurrencyId == Guid.Empty)
            issues.Add(new ValidationIssue("identity", "identity_required"));
        if (preparation.ExpenseItemId == Guid.Empty)
            issues.Add(new ValidationIssue("expenseItemId", "expense_item_required"));
        if (string.IsNullOrWhiteSpace(preparation.Description))
            issues.Add(new ValidationIssue("description", "expense_payment_description_required"));
        else if (preparation.Description.Length > DescriptionMaximumLength)
            issues.Add(new ValidationIssue("description", "expense_payment_description_too_long"));
        if (preparation.Reference is { } reference
            && (string.IsNullOrWhiteSpace(reference) || reference.Length > ReferenceMaximumLength))
            issues.Add(new ValidationIssue("reference", "expense_payment_reference_invalid"));
        if (preparation.ValueOn is { } valueOn && valueOn < preparation.OccurredOn)
            issues.Add(new ValidationIssue("valueOn", "value_date_before_occurred_date"));
        return issues;
    }

    public static bool CanApprove(
        ExpensePaymentStatus status,
        string preparedBy,
        string actorId,
        ApproveExpensePaymentRequest request) =>
        status == ExpensePaymentStatus.Draft
        && request.PaymentId != Guid.Empty
        && IsVersion(request.ExpectedVersion)
        && !string.IsNullOrWhiteSpace(preparedBy)
        && !string.IsNullOrWhiteSpace(actorId)
        && !string.Equals(preparedBy, actorId, StringComparison.Ordinal);

    public static IReadOnlyList<ValidationIssue> ValidateRecord(
        ExpensePaymentStatus status,
        RecordExpensePaymentRequest request) => ValidateRecord(status, request, recordFirst: false);

    /// <summary>
    /// FNS-D208: a record-first payment is recorded straight from its draft (its approval comes after the record); a payment
    /// prepared before that order still needs its approval first.
    /// </summary>
    public static IReadOnlyList<ValidationIssue> ValidateRecord(
        ExpensePaymentStatus status,
        RecordExpensePaymentRequest request,
        bool recordFirst)
    {
        var issues = new List<ValidationIssue>();
        if (request.PaymentId == Guid.Empty)
            issues.Add(new ValidationIssue("paymentId", "identity_required"));
        if (!IsVersion(request.ExpectedVersion))
            issues.Add(new ValidationIssue("expectedVersion", "expected_version_invalid"));
        if (recordFirst ? status != ExpensePaymentStatus.Draft : status != ExpensePaymentStatus.Approved)
            issues.Add(new ValidationIssue("status", recordFirst ? "expense_payment_not_draft" : "expense_payment_not_approved"));
        if (!request.PaymentConfirmed)
            issues.Add(new ValidationIssue("paymentConfirmed", "expense_payment_not_confirmed"));
        return issues;
    }

    /// <summary>
    /// The approved Settings money profile must be the one the client named, for this company, currency and
    /// operation, active and effective on the occurrence date; the amount must be an exact positive decimal under
    /// the profile's scale (never rounded). A missing profile is a provider gap, not a validation failure.
    /// </summary>
    public static IReadOnlyList<ValidationIssue> ValidateMoneyProfile(
        ExpensePaymentPreparation preparation,
        Guid companyId,
        MoneyProfileV1? profile,
        string operation)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        var issues = new List<ValidationIssue>();
        if (profile is null)
        {
            issues.Add(new ValidationIssue("profile", "settings_provider_unavailable"));
            return issues;
        }

        if (profile.Profile is null || profile.Profile.ProfileId == Guid.Empty || profile.Profile.Version <= 0)
        {
            issues.Add(new ValidationIssue("profile", "settings_profile_invalid"));
            return issues;
        }

        if (profile.CompanyId != companyId || profile.CurrencyId != preparation.Money.CurrencyId
            || !string.Equals(profile.Operation, operation, StringComparison.Ordinal) || !profile.IsActive
            || preparation.Profile is null
            || profile.Profile.ProfileId.ToString("D") != preparation.Profile.ProfileId
            || profile.Profile.Version.ToString(CultureInfo.InvariantCulture) != preparation.Profile.Version
            || preparation.OccurredOn < profile.EffectiveFrom
            || (profile.EffectiveThrough is { } through && preparation.OccurredOn > through))
            issues.Add(new ValidationIssue("profile", "profile_mismatch"));
        try
        {
            _ = ExactPositiveDecimalV1.Parse(preparation.Money.Amount, profile.Scale);
        }
        catch (SettingsPrerequisiteException exception)
        {
            issues.Add(new ValidationIssue("money.amount", exception.Code));
        }

        return issues;
    }

    private static bool IsVersion(string? value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
        && version > 0
        && string.Equals(version.ToString(CultureInfo.InvariantCulture), value, StringComparison.Ordinal);
}
