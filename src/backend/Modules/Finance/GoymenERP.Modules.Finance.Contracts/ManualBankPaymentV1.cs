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
/// SINAN-CEVAP Issue #1189 7884498226 (option A): "Kontrol ettim ve onaya gönder". The preparer side sends a draft at its
/// expected version to the approval list; only a submitted draft is approved. Editing a submitted draft returns it to draft.
/// </summary>
public sealed record SubmitManualBankPaymentRequest(Guid PaymentId, string ExpectedVersion);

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

    /// <summary>SINAN-CEVAP 7884498226: checked and sent for approval; waits in Onaylarım.</summary>
    Submitted = 3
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SubmittedBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? SubmittedAtUtc = null);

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
/// The list narrowing (SINAN-CEVAP R21): <paramref name="PreparedByMe"/> keeps the payments the caller prepared;
/// <paramref name="Status"/> keeps one status. Neither selects rows by an id typed by the user.
/// </summary>
public sealed record ManualBankPaymentListFilter(bool PreparedByMe, ManualBankPaymentStatus? Status)
{
    public static ManualBankPaymentListFilter None { get; } = new(false, null);
}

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

    Task<ManualBankPaymentCommandResult> SubmitAsync(
        FinanceContext context,
        CommandMetadata metadata,
        SubmitManualBankPaymentRequest request,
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

    /// <summary>
    /// SINAN-CEVAP R21 (AG-058-54): the same company-scoped, authorized, newest-first page narrowed on the server to the
    /// caller's own prepared payments and/or one status, so a preparer finds a payment returned to draft without its id.
    /// </summary>
    Task<ReadResult<ManualBankPaymentPage>> ListAuthorizedAsync(
        FinanceContext context,
        string? cursor,
        ManualBankPaymentListFilter filter,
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
        // SINAN-CEVAP 7884498226: only a submitted draft is approved (Onaylarım lists only submitted drafts).
        status == ManualBankPaymentStatus.Submitted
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
