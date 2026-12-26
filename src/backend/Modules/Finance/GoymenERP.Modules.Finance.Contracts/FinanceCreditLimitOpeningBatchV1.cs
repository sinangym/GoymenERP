using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER YOL-D76 (YOL-D51, YOL-D54, YOL-D55, YOL-D61, YOL-D78, DEC-MIG-001, FNS-D24, FNS-D27, FNS-D56): the
/// <c>customer-credit-limits</c> template of contracts/migration/opening-templates-v1.json as a hash-bound batch. The
/// preparer (<c>finance.credit-limits.propose</c>) previews and submits the file; a different person
/// (<c>finance.credit-limits.approve</c>, Critical) approves or rejects the whole batch, and approval records one approved
/// customer credit limit per line on the customer's account in this company, in the line's own currency (YOL-D78), as the
/// one-step limit change does (FNS-D27, FNS-D56). It moves no money.
/// </summary>
public static class FinanceCreditLimitOpeningBatchFormatV1
{
    public const string TemplateKind = "customer-credit-limits";

    /// <summary>The exact header of version 1 (the template's column order).</summary>
    /// <remarks>
    /// Sinan, 6 Aralık 2026 (açılış şablon oturumu): the seven columns of the "Limitler" sheet, as CSV; the sheet's own
    /// "Kontrol" column is not exported. There is no sourceSystem/sourceId: limits do not come from Mikro (the authorized
    /// people set them in the ERP), so the line's identity is the batch and the customer account.
    /// </remarks>
    public static IReadOnlyList<string> Columns { get; } =
        ["partyCode", "cariUnvan", "calismaSekli", "currencyCode", "creditLimit", "belirleyen", "gerekce"];

    /// <summary>The working terms the preparation sheet names (open account or cash in advance).</summary>
    public static IReadOnlyList<string> WorkingTerms { get; } = ["Vadeli", "Pesin"];

    public const string WorkingTermsCash = "Pesin";

    /// <summary>The limit's decimal places at most (the sheet's rule).</summary>
    public const int AmountScale = 2;

    public const int MaximumFileBytes = 4 * 1024 * 1024;

    /// <summary>One customer per line; a company's customers fit well within this.</summary>
    public const int MaximumLines = 5000;

    /// <summary>
    /// The lines one approval or continuation records (each in its own transaction). A larger approved batch stays
    /// incomplete and any approver but the submitter continues it at the approved version.
    /// </summary>
    public const int MaximumLinesPerApply = 500;

    /// <summary>The line page size limit of the line read.</summary>
    public const int MaximumLinesPerPage = 500;
}

/// <summary>The stable reason codes of a credit limit opening batch, its line issues and its line warnings.</summary>
public static class FinanceCreditLimitOpeningBatchCodesV1
{
    public const string FileInvalid = "credit_limit_opening_batch_file_invalid";
    public const string HeaderInvalid = "credit_limit_opening_batch_header_invalid";
    public const string TooLarge = "credit_limit_opening_batch_too_large";
    public const string Empty = "credit_limit_opening_batch_empty";
    public const string HasIssues = "credit_limit_opening_batch_has_issues";
    public const string HashMismatch = "credit_limit_opening_batch_hash_mismatch";
    public const string NotFound = "credit_limit_opening_batch_not_found";
    public const string VersionConflict = "credit_limit_opening_batch_version_conflict";
    public const string AlreadyDecided = "credit_limit_opening_batch_already_decided";
    public const string SelfDecision = "credit_limit_opening_batch_self_decision";
    public const string ReasonRequired = "credit_limit_opening_batch_reason_required";
    public const string IdempotencyConflict = "credit_limit_opening_batch_idempotency_conflict";
    public const string PageInvalid = "credit_limit_opening_batch_page_invalid";
    public const string ValidationFailed = "credit_limit_opening_batch_validation_failed";

    /// <summary>An account another waiting or approved batch holds (a race of two submissions).</summary>
    public const string SourceAlreadyLoaded = "credit_limit_opening_batch_source_already_loaded";

    /// <summary>The approval's re-validation no longer matches the stored lines (issues name them); nothing changes.</summary>
    public const string Stale = "credit_limit_opening_batch_stale";

    /// <summary>Applying the approved batch stopped at a line that can no longer be recorded; the batch shows the code.</summary>
    public const string ApplyRefused = "credit_limit_opening_batch_apply_refused";

    /// <summary>YOL-D55: lines are excluded only from an approved batch whose application has not completed.</summary>
    public const string NotIncomplete = "credit_limit_opening_batch_not_incomplete";

    /// <summary>An exclusion names no line, or a line twice.</summary>
    public const string LinesRequired = "credit_limit_opening_batch_lines_required";

    /// <summary>An exclusion names a line that is not pending, or a pending line nothing blocks now; issues name each.</summary>
    public const string LinesInvalid = "credit_limit_opening_batch_lines_invalid";

    /// <summary>The Cari owner or the Settings currency owner could not answer; nothing was written.</summary>
    public const string OwnerUnavailable = "credit_limit_opening_batch_owner_unavailable";

    public const string PermissionUnregistered = "credit_limit_opening_batch_permission_unregistered";

    // Line issues (no batch is stored while any remains).
    public const string Required = "required";
    public const string TooLong = "too_long";
    public const string ValueInvalid = "value_invalid";

    /// <summary>No account of this company carries this Mikro sales code (nor a Cari card this ERP code).</summary>
    public const string PartyUnknown = "party_unknown";

    /// <summary>The code names more than one account (an ERP code and another account's Mikro sales code).</summary>
    public const string PartyAmbiguous = "party_ambiguous";

    public const string PartyInactive = "party_inactive";
    public const string AccountInactive = "account_inactive";

    /// <summary>FNS-D27: a credit limit is a customer's; the account does not carry the Customer role.</summary>
    public const string PartyNotCustomer = "party_not_customer";

    /// <summary>Two lines of the file name the same customer account.</summary>
    public const string PartyDuplicate = "party_duplicate_in_file";

    /// <summary>Another waiting or approved, incomplete batch carries a line for this customer account.</summary>
    public const string PartyInOpenBatch = "party_in_open_batch";

    /// <summary>YOL-D78: the currency is required on every line and must be one of Settings' money currencies (FNS-D24).</summary>
    public const string CurrencyUnknown = "currency_unknown";

    /// <summary>Settings lists the code for more than one currency; the line is refused rather than guessed.</summary>
    public const string CurrencyAmbiguous = "currency_ambiguous";

    /// <summary>The amount is not an exact decimal text ≥ 0 with at most two decimals (no sign, exponent or separator).</summary>
    public const string AmountInvalid = "amount_invalid";

    /// <summary>
    /// YOL-D268: an amount text of the shape "12.500" (twelve thousand five hundred or twelve and a half?) is refused,
    /// never read; the screen shows the one direction sentence (BuildingBlocks DecimalEntryText.AmbiguousHint).
    /// </summary>
    public const string AmountAmbiguous = "amount_ambiguous";

    /// <summary>The account's limit revision moved after the file was stored (another limit change); the line is not recorded.</summary>
    public const string LimitChanged = "limit_changed";

    /// <summary>
    /// Peşin müşteri kuralı: a cash-in-advance (Pesin) customer is given a limit above 0. An ERROR since
    /// 22 December 2026 (it was a warning): a cash customer gets no limit.
    /// </summary>
    public const string CashCustomerHasLimit = "cash_customer_has_limit";

    /// <summary>A "Pesin, 0" line on an account that has a live (approved, set) limit: remove the limit first (0 removes nothing).</summary>
    public const string CashCustomerLiveLimit = "cash_customer_live_limit";

    /// <summary>A "Pesin" line on an account with a pending limit proposal: decide the proposal first.</summary>
    public const string CashCustomerLimitProposalPending = "cash_customer_limit_proposal_pending";

    /// <summary>The account's working terms changed after the file was stored; the line is stale.</summary>
    public const string WorkingTermsChanged = "working_terms_changed";

    /// <summary>A limit line is applied only while the account is Credit (Vadeli); the account is not Credit now.</summary>
    public const string WorkingTermsNotCredit = "working_terms_not_credit";

    public const string LineNotPending = "line_not_pending";
    public const string LineNotBlocked = "line_not_blocked";

    // Line warnings (never block; the reviewer sees them).

    /// <summary>The account already has an approved limit; the line replaces it (the old value is shown).</summary>
    public const string LimitReplaced = "limit_replaced";

    /// <summary>The account has a pending limit proposal; the line's approval supersedes it (FNS-D27a).</summary>
    public const string ProposalSuperseded = "proposal_superseded";

    /// <summary>
    /// Sinan, 6 Aralık 2026: a 0 limit means "limit not set". The line is kept in the batch for the approver to see, but it
    /// records nothing; every definite shipment of such a customer then needs a one-shipment exception approval (FNS-D30,
    /// CreditLimitNotSet).
    /// </summary>
    public const string LimitZeroNotRecorded = "limit_zero_not_recorded";

    /// <summary>The name written in cariUnvan differs from the Cari card's legal name (the card is not changed).</summary>
    public const string LegalNameDiffers = "legal_name_differs";
}

/// <summary>Batch statuses as the API names them.</summary>
public static class FinanceCreditLimitOpeningBatchStatusesV1
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>Line states in the line read.</summary>
public static class FinanceCreditLimitOpeningBatchLineStatesV1
{
    public const string Pending = "Pending";
    public const string Applied = "Applied";
    public const string Excluded = "Excluded";
    public const string Released = "Released";

    /// <summary>A 0 line: kept for the record, never applied (limit not set).</summary>
    public const string NotRecorded = "NotRecorded";
}

/// <summary>One refused cell of the file: its line (1 = header), column and reason code.</summary>
public sealed record FinanceCreditLimitOpeningBatchIssueV1(int LineNumber, string Field, string Code);

/// <summary>One warning of the file: its line, column and code.</summary>
public sealed record FinanceCreditLimitOpeningBatchWarningV1(int LineNumber, string Field, string Code);

/// <summary>Lines and the exact limit total per currency code, the batch's own reconciliation figures.</summary>
public sealed record FinanceCreditLimitOpeningBatchCurrencyTotalV1(string CurrencyCode, int Lines, string TotalLimit);

/// <summary>What the file would record; nothing is written while any issue remains.</summary>
public sealed record FinanceCreditLimitOpeningBatchPreviewV1(string FileName, string ContentSha256, int LineCount,
    int ZeroLines, IReadOnlyList<FinanceCreditLimitOpeningBatchCurrencyTotalV1> Totals, IReadOnlyList<FinanceCreditLimitOpeningBatchIssueV1> Issues,
    IReadOnlyList<FinanceCreditLimitOpeningBatchWarningV1> Warnings);

/// <summary>
/// A stored batch as read back. <paramref name="AppliedLines"/> counts the lines whose limit is recorded (derived, never
/// stored); <paramref name="ExcludedLines"/> the lines an approver excluded with a reason; <paramref name="ZeroLines"/> the
/// 0 lines that record nothing; the application is complete when the three together reach <paramref name="LineCount"/>. <paramref name="ApplyFailureCode"/> is the line refusal that stopped
/// the last application.
/// </summary>
public sealed record FinanceCreditLimitOpeningBatchViewV1(Guid BatchId, string Status, string FileName, string ContentSha256,
    int LineCount, int ZeroLines, int WarningCount, IReadOnlyList<FinanceCreditLimitOpeningBatchCurrencyTotalV1> Totals, string SubmittedBy,
    DateTimeOffset SubmittedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version,
    int AppliedLines, int ExcludedLines, string? ApplyFailureCode);

/// <summary>
/// A stored line: the code as written, the customer it resolved to, the limit, the account's limit before the file (when
/// one was in force at submission) and the line's state and warnings.
/// </summary>
public sealed record FinanceCreditLimitOpeningBatchLineV1(int LineNumber, string PartyCodeAsWritten, string PartyCode,
    string LegalName, Guid PartyId, Guid CompanyAccountId, string WorkingTerms, string CurrencyCode, string LimitAmount,
    string? PreviousCurrencyCode, string? PreviousLimitAmount, string? DeterminedBy, string? Note, string State,
    IReadOnlyList<string> Warnings);

/// <summary>A page of stored lines in line order.</summary>
public sealed record FinanceCreditLimitOpeningBatchLinesV1(Guid BatchId, long Version, int Total, int Offset,
    IReadOnlyList<FinanceCreditLimitOpeningBatchLineV1> Items);

/// <summary>The approver's queue: batches waiting for a decision and approved ones not complete, newest first.</summary>
public sealed record FinanceCreditLimitOpeningBatchQueueV1(IReadOnlyList<FinanceCreditLimitOpeningBatchViewV1> Items)
{
    public const int MaximumItems = 50;
}

/// <summary>What blocks a pending line now: the field and reason code. An empty list means it waits for its turn.</summary>
public sealed record FinanceCreditLimitOpeningBatchLineBlockV1(string Field, string Code);

/// <summary>A pending line of an approved, incomplete batch with what blocks it now.</summary>
public sealed record FinanceCreditLimitOpeningBatchPendingLineV1(int LineNumber, string PartyCode, string LegalName, string CurrencyCode, string LimitAmount,
    IReadOnlyList<FinanceCreditLimitOpeningBatchLineBlockV1> Blocks);

/// <summary>The pending lines of an approved, incomplete batch, re-checked now, at the batch version read.</summary>
public sealed record FinanceCreditLimitOpeningBatchPendingLinesV1(Guid BatchId, long Version,
    IReadOnlyList<FinanceCreditLimitOpeningBatchPendingLineV1> Items);

/// <summary>The limit file to preview: its name and bytes (base64 in JSON).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewFinanceCreditLimitOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content);

/// <summary>The same file to submit, bound to the content hash its preview showed.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitFinanceCreditLimitOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content,
    [property: JsonRequired] string ExpectedContentSha256);

/// <summary>The approver's decision on the whole batch, bound to the version and content hash it saw.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideFinanceCreditLimitOpeningBatchV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    string? Reason);

/// <summary>
/// YOL-D55/YOL-D61: an approver (never the submitter) excludes blocked pending lines of an approved, incomplete batch with
/// a reason at the version and hash shown; the excluded lines release their source records and accounts, the rest is applied.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludeFinanceCreditLimitOpeningBatchLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

/// <summary>The decision's answer: the batch and how many of its lines are recorded, of the lines to record.</summary>
public sealed record FinanceCreditLimitOpeningBatchDecisionResultV1(FinanceCreditLimitOpeningBatchViewV1 Batch, int AppliedLines,
    int TotalLines);

/// <summary>A decision answer with the replay facts the route turns into <c>Idempotency-Replayed</c> headers.</summary>
public sealed record FinanceCreditLimitOpeningBatchDecisionOutcomeV1(FinanceCreditLimitOpeningBatchDecisionResultV1 Result,
    bool Replayed, string? OriginalCorrelationId);

/// <summary>A submit answer with the replay facts the route turns into a 200 with <c>Idempotency-Replayed</c> headers.</summary>
public sealed record FinanceCreditLimitOpeningBatchSubmitResultV1(FinanceCreditLimitOpeningBatchViewV1 View, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A refusal of the opening batch command with its HTTP status, stable code and per-line issues.</summary>
public sealed class FinanceCreditLimitOpeningBatchException(int status, string code,
    IReadOnlyList<FinanceCreditLimitOpeningBatchIssueV1>? issues = null, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<FinanceCreditLimitOpeningBatchIssueV1> Issues { get; } = issues ?? [];
}

/// <summary>The closed problem codes of the opening batch routes, per HTTP status (the OpenAPI lists exactly these).</summary>
public static class FinanceCreditLimitOpeningBatchHttpCodesV1
{
    public const string Path = "/api/v1/finance/credit-limit-opening-batches";

    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        FinanceCreditLimitOpeningBatchCodesV1.Empty, FinanceCreditLimitOpeningBatchCodesV1.FileInvalid,
        FinanceCreditLimitOpeningBatchCodesV1.HeaderInvalid, FinanceCreditLimitOpeningBatchCodesV1.LinesRequired,
        FinanceCreditLimitOpeningBatchCodesV1.PageInvalid, FinanceCreditLimitOpeningBatchCodesV1.ReasonRequired,
        FinanceCreditLimitOpeningBatchCodesV1.TooLarge, FinanceCreditLimitOpeningBatchCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [FinanceCreditLimitOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        FinanceCreditLimitOpeningBatchCodesV1.AlreadyDecided, FinanceCreditLimitOpeningBatchCodesV1.ApplyRefused,
        FinanceCreditLimitOpeningBatchCodesV1.HashMismatch, FinanceCreditLimitOpeningBatchCodesV1.IdempotencyConflict,
        FinanceCreditLimitOpeningBatchCodesV1.NotIncomplete, FinanceCreditLimitOpeningBatchCodesV1.SelfDecision,
        FinanceCreditLimitOpeningBatchCodesV1.SourceAlreadyLoaded, FinanceCreditLimitOpeningBatchCodesV1.Stale,
        FinanceCreditLimitOpeningBatchCodesV1.VersionConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } =
        [FinanceCreditLimitOpeningBatchCodesV1.HasIssues, FinanceCreditLimitOpeningBatchCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } =
        [FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable, FinanceCreditLimitOpeningBatchCodesV1.PermissionUnregistered];
}

/// <summary>A customer account a template code names, as the Cari owner answered it (owner facts only).</summary>
public sealed record FinanceOpeningPartyCodeV1(string Code, FinanceOpeningPartyCodeMatchV1 MatchedBy, Guid PartyId,
    string PartyCode, string LegalName, bool PartyIsActive, Guid CompanyAccountId, bool AccountIsActive, bool IsCustomer,
    bool IsSupplier)
{
    public bool MatchedBySalesCode => MatchedBy == FinanceOpeningPartyCodeMatchV1.SalesCode;
}

/// <summary>Which code of the Cari matched: the ERP code, or the Mikro sales or purchase code on this company's account.</summary>
public enum FinanceOpeningPartyCodeMatchV1
{
    PartyCode = 1,
    SalesCode = 2,
    PurchaseCode = 3,
}

/// <summary>
/// The host adapter that turns template Cari codes into customer accounts through the Counterparty owner (YOL-D76). A code
/// with no owner record is absent from the answer; a code may answer more than one account (ambiguous). An unavailable or
/// refusing owner throws <see cref="FinanceCreditLimitOpeningBatchException"/> (503 / 403).
/// </summary>
public interface IFinanceOpeningPartyCodePortV1
{
    Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);
}

/// <summary>
/// YOL-D76: the credit limit opening batch owner's commands and reads as the routes call them. Preview, submit and the
/// preparer's reads measure <c>finance.credit-limits.propose</c>; the queue, the review reads, the decision, the
/// pending-line read and the exclusion measure <c>finance.credit-limits.approve</c>.
/// </summary>
public interface IFinanceCreditLimitOpeningBatchServiceV1
{
    Task<FinanceCreditLimitOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content, string expectedContentSha256,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceCreditLimitOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken);

    Task<FinanceCreditLimitOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId,
        ExcludeFinanceCreditLimitOpeningBatchLinesV1 request, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken);
}
