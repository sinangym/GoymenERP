using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// R47 first-release manual outgoing bank payment. Preparation and approval do not move money;
/// only the separately authorized final record creates the outgoing money event.
/// </summary>
public sealed record ManualBankPaymentPreparation(
    Guid PartyId,
    Guid CompanyAccountId,
    Guid TreasuryAccountId,
    MoneyText Money,
    ProfileReference Profile,
    DateOnly OccurredOn,
    DateOnly? ValueOn,
    string? BankReference,
    string? Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ManualBankPaymentPurpose? Purpose = null,
    // E-35 / FNS-D206: null or Bank is a bank payment (the bank payload keeps null and its hash); Cash is a cash payment
    // (kasa tediye) from an approved, active cash account.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceTreasuryAccountKindV1? TreasuryKind = null);

/// <summary>
/// SINAN-CEVAP 7545246157 (#1189; SAT-D492, SAT-D494): what the part of an outgoing payment that is NOT linked to an invoice
/// is. A supplier payment's unlinked part is an advance given to the supplier (it does not change the customer's risk); a
/// customer advance refund lowers the customer's advance and raises its risk. Every new draft names one; a payment saved before
/// the field (null) keeps the conservative reading: a refund.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ManualBankPaymentPurpose>))]
public enum ManualBankPaymentPurpose
{
    SupplierPayment = 1,
    CustomerAdvanceRefund = 2,
}

public sealed record ManualBankPaymentLinkedDocumentRequest(Guid DocumentId, string ExpectedVersion);

public sealed record ManualBankPaymentLinkedDocument(Guid DocumentId, string Version);

public enum ManualBankPaymentDocumentValidationOutcome
{
    Found,
    Invalid,
    Denied,
    NotFound,
    VersionConflict,
    Unavailable
}

public sealed record ManualBankPaymentDocumentValidationResult(
    ManualBankPaymentDocumentValidationOutcome Outcome,
    ManualBankPaymentLinkedDocument? Reference);

/// <summary>
/// Document-owner seam for R47. The adapter must validate existence, company scope, actor link/read
/// authority and the opaque current version. Finance retains only the canonical identity/version.
/// </summary>
public interface IManualBankPaymentDocumentValidationPort
{
    Task<ManualBankPaymentDocumentValidationResult> ValidateAsync(
        FinanceContext context,
        Guid documentId,
        string expectedVersion,
        CancellationToken cancellationToken);
}

/// <summary>Creates or completely replaces a draft. Null optional values clear their fields.</summary>
public sealed record ManualBankPaymentDraftSaveRequest(
    Guid? PaymentId,
    string? ExpectedVersion,
    ManualBankPaymentPreparation Preparation,
    ManualBankPaymentLinkedDocumentRequest? LinkedDocument);

/// <summary>The approver must be a different actor from the draft preparer.</summary>
public sealed record ApproveManualBankPaymentRequest(Guid PaymentId, string ExpectedVersion);

/// <summary>
/// A-now requires an explicit human confirmation that the bank result occurred. A missing bank
/// reference or document is not a refusal in this version; an unknown result is never recordable.
/// </summary>
public sealed record RecordManualBankPaymentRequest(
    Guid PaymentId,
    string ExpectedVersion,
    bool BankResultConfirmed);

[JsonConverter(typeof(JsonStringEnumConverter<ManualBankPaymentStatus>))]
public enum ManualBankPaymentStatus
{
    Draft = 0,
    Approved = 1,
    Recorded = 2,

    /// <summary>Refund cancel/reject slice (S10 tren): the preparer cancelled the customer refund request (Draft or Approved).</summary>
    Cancelled = 3,

    /// <summary>Refund cancel/reject slice (S10 tren): an approver rejected the customer refund request (Draft) with a reason.</summary>
    Rejected = 4
}

public sealed record ManualBankPaymentView(
    Guid Id,
    Guid CompanyId,
    ManualBankPaymentStatus Status,
    ManualBankPaymentPreparation Preparation,
    ManualBankPaymentLinkedDocument? LinkedDocument,
    string PreparedBy,
    DateTimeOffset PreparedAtUtc,
    string? ApprovedBy,
    DateTimeOffset? ApprovedAtUtc,
    string? RecordedBy,
    DateTimeOffset? RecordedAtUtc,
    bool BankResultConfirmed,
    string Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceDocumentNumberV1? DocumentNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ManualBankPaymentClosureV1? Closure = null,
    // FNS-D253: on the detail of a payment waiting for approval or record, when its supplier owes a refund or that cannot be read.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceSupplierRefundDebtViewV1? SupplierRefundDebt = null);

/// <summary>Who cancelled or rejected the refund request, when, and why (a reject always has a reason).</summary>
public sealed record ManualBankPaymentClosureV1(string ClosedBy, DateTimeOffset ClosedAtUtc, string? Reason);

/// <summary>
/// Refund cancel/reject slice: the preparer cancels a customer refund request still Draft or Approved (an Approved one needs a
/// reason: the bank may already have been instructed). Recorded money is never cancelled (the reversal is its path).
/// </summary>
public sealed record CancelManualBankPaymentRequest(Guid PaymentId, string ExpectedVersion, string? Reason);

/// <summary>Refund cancel/reject slice: a second person (not the preparer or a reviser) rejects a Draft refund request with a reason.</summary>
public sealed record RejectManualBankPaymentRequest(Guid PaymentId, string ExpectedVersion, string Reason);

/// <summary>The stable codes of the refund cancel/reject slice.</summary>
public static class ManualBankPaymentClosureProblemCodesV1
{
    public const string NotRefund = "finance_manual_bank_payment_closure_not_refund";
    public const string NotCancellable = "finance_manual_bank_payment_not_cancellable";
    public const string NotRejectable = "finance_manual_bank_payment_not_rejectable";
    public const string ReasonRequired = "finance_manual_bank_payment_reason_required";
    public const string NotPreparer = "finance_manual_bank_payment_cancel_not_preparer";
    public const string RejecterIsPreparer = "finance_manual_bank_payment_rejecter_is_preparer";
    public const string Closed = "finance_manual_bank_payment_closed";
}

/// <summary>
/// Refund cancel/reject slice (same train as S10 / FNS-D270): status changes only — no deletion; actor, time, reason, audit,
/// expected version and idempotency key; a replay returns the original outcome. The reservation of the request is released
/// in the same save (the refundable measure counts only Draft and Approved requests).
/// </summary>
public interface IManualBankPaymentClosureServiceV1
{
    Task<ManualBankPaymentCommandResult> CancelAsync(FinanceContext context, CommandMetadata metadata,
        CancelManualBankPaymentRequest request, CancellationToken cancellationToken);

    Task<ManualBankPaymentCommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata,
        RejectManualBankPaymentRequest request, CancellationToken cancellationToken);
}

public sealed record ManualBankPaymentPage(
    Guid CompanyId,
    IReadOnlyList<ManualBankPaymentView> Items,
    string? NextCursor);

public sealed record ManualBankPaymentCommandResult(
    CommandOutcome Outcome,
    ManualBankPaymentView? Resource,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

/// <summary>
/// Finance-owned R47 contract. Implementations must fence company/action authority after awaited
/// owner reads and immediately before persistence; successful Record is the sole money effect.
/// </summary>
public interface IManualBankPaymentService
{
    Task<ManualBankPaymentCommandResult> DraftSaveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ManualBankPaymentDraftSaveRequest request,
        CancellationToken cancellationToken);

    Task<ManualBankPaymentCommandResult> ApproveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ApproveManualBankPaymentRequest request,
        CancellationToken cancellationToken);

    Task<ManualBankPaymentCommandResult> RecordAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RecordManualBankPaymentRequest request,
        CancellationToken cancellationToken);

    Task<ReadResult<ManualBankPaymentPage>> ListAuthorizedAsync(
        FinanceContext context,
        string? cursor,
        CancellationToken cancellationToken);

    Task<ReadResult<ManualBankPaymentView>> DetailAuthorizedAsync(
        FinanceContext context,
        Guid paymentId,
        CancellationToken cancellationToken);
}

public static class ManualBankPaymentValidator
{
    public static bool IsValidDraftIdentity(ManualBankPaymentDraftSaveRequest request) =>
        request.PaymentId is null
            ? request.ExpectedVersion is null
            : request.PaymentId != Guid.Empty && IsVersion(request.ExpectedVersion);

    public static bool IsValidLinkedDocument(ManualBankPaymentLinkedDocumentRequest? reference) =>
        reference is null || reference.DocumentId != Guid.Empty && IsOpaqueVersion(reference.ExpectedVersion);

    public static bool IsOpaqueVersion(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 128
        && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    public static bool CanApprove(
        ManualBankPaymentStatus status,
        string preparedBy,
        string actorId,
        ApproveManualBankPaymentRequest request) =>
        status == ManualBankPaymentStatus.Draft
        && request.PaymentId != Guid.Empty
        && IsVersion(request.ExpectedVersion)
        && !string.IsNullOrWhiteSpace(preparedBy)
        && !string.IsNullOrWhiteSpace(actorId)
        && !string.Equals(preparedBy, actorId, StringComparison.Ordinal);

    public static IReadOnlyList<ValidationIssue> ValidateRecord(
        ManualBankPaymentStatus status,
        RecordManualBankPaymentRequest request)
    {
        var issues = new List<ValidationIssue>();
        if (request.PaymentId == Guid.Empty)
        {
            issues.Add(new ValidationIssue("paymentId", "identity_required"));
        }

        if (!IsVersion(request.ExpectedVersion))
        {
            issues.Add(new ValidationIssue("expectedVersion", "expected_version_invalid"));
        }

        if (status != ManualBankPaymentStatus.Approved)
        {
            issues.Add(new ValidationIssue("status", "manual_bank_payment_not_approved"));
        }

        if (!request.BankResultConfirmed)
        {
            issues.Add(new ValidationIssue("bankResultConfirmed", "bank_result_not_confirmed"));
        }

        return issues;
    }

    private static bool IsVersion(string? value) =>
        long.TryParse(value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var version)
        && version > 0
        && string.Equals(version.ToString(System.Globalization.CultureInfo.InvariantCulture), value,
            StringComparison.Ordinal);
}

/// <summary>
/// KIM-D64 (AG-034): the manual payments of one party that are prepared or approved but not yet recorded, newest first. The
/// Cari IBAN panel lists them beside a pending IBAN change so the preparer re-checks them; payments carry no payee IBAN, so
/// nothing is changed or blocked here. Same permission and fences as the payment list.
/// </summary>
public interface IManualBankPaymentPartyPendingReadV1
{
    Task<ReadResult<ManualBankPaymentPage>> ListUnrecordedForPartyAsync(
        FinanceContext context,
        Guid partyId,
        string? cursor,
        CancellationToken cancellationToken);
}
