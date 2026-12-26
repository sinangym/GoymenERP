using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// Q-04 B (kural, daraltılmış B; YOL-D51, YOL-D55, YOL-D61, YOL-D83, YOL-D93, YOL-D113, DEC-MIG-001, FNS-D23, FNS-D84,
/// FNS-D85): the <c>cash-bank-opening</c> template of contracts/migration/opening-templates-v1.json as a hash-bound batch.
/// The preparer (<c>finance.opening-balances.propose</c>) previews and submits the file; a different person
/// (<c>finance.opening-balances.approve</c>) approves or rejects the whole file at the hash they saw, and the approval
/// records, per line, the same approved cash or bank opening balance and the same one opening movement the single-amount
/// path records (FNS-D84). Bank credits are not in this file (YOL-D93). A recorded opening is corrected only by the
/// single-amount reversal (FNS-D85); the batch has no reversal of its own.
/// </summary>
public static class FinanceTreasuryOpeningBatchFormatV1
{
    public const string TemplateKind = "cash-bank-opening";

    /// <summary>The exact header of version 1 (the template's column order).</summary>
    public static IReadOnlyList<string> Columns { get; } =
        ["sourceSystem", "sourceId", "targetKind", "accountCode", "currencyCode", "amount", "asOfDate"];

    public const string Cash = "Cash";
    public const string Bank = "Bank";

    /// <summary>How many trailing characters of a resolved account id the preview shows (the account's recognisable tail).</summary>
    public const int AccountIdSuffixLength = 4;

    public const int MaximumFileBytes = 1024 * 1024;

    /// <summary>One line per account and currency; a company's cash and bank accounts fit well within this.</summary>
    public const int MaximumLines = 1000;

    /// <summary>The lines one approval or continuation records (each in its own transaction).</summary>
    public const int MaximumLinesPerApply = 500;

    public const int MaximumLinesPerPage = 500;
}

/// <summary>The stable reason codes of a cash/bank opening batch and its line issues.</summary>
public static class FinanceTreasuryOpeningBatchCodesV1
{
    public const string FileInvalid = "treasury_opening_batch_file_invalid";
    public const string HeaderInvalid = "treasury_opening_batch_header_invalid";
    public const string TooLarge = "treasury_opening_batch_too_large";
    public const string Empty = "treasury_opening_batch_empty";
    public const string HasIssues = "treasury_opening_batch_has_issues";

    /// <summary>The file's SHA-256 is not the one the preparer or the approver saw (a changed byte, YOL-D51).</summary>
    public const string HashMismatch = "treasury_opening_batch_hash_mismatch";

    public const string NotFound = "treasury_opening_batch_not_found";
    public const string VersionConflict = "treasury_opening_batch_version_conflict";
    public const string AlreadyDecided = "treasury_opening_batch_already_decided";

    /// <summary>YOL-D51: the preparer never decides their own file (the schema refuses it too).</summary>
    public const string SelfDecision = "treasury_opening_batch_self_decision";

    public const string ReasonRequired = "treasury_opening_batch_reason_required";
    public const string IdempotencyConflict = "treasury_opening_batch_idempotency_conflict";
    public const string PageInvalid = "treasury_opening_batch_page_invalid";
    public const string ValidationFailed = "treasury_opening_batch_validation_failed";

    /// <summary>A source record or target another live batch holds (a race of two submissions).</summary>
    public const string SourceAlreadyLoaded = "treasury_opening_batch_source_already_loaded";

    /// <summary>The approval's re-check no longer matches the stored lines (issues name them); nothing changes.</summary>
    public const string Stale = "treasury_opening_batch_stale";

    /// <summary>Applying the approved batch stopped at a line that can no longer be recorded; the batch shows the code.</summary>
    public const string ApplyRefused = "treasury_opening_batch_apply_refused";

    public const string NotIncomplete = "treasury_opening_batch_not_incomplete";
    public const string LinesRequired = "treasury_opening_batch_lines_required";
    public const string LinesInvalid = "treasury_opening_batch_lines_invalid";

    /// <summary>The Settings opening period is not open (or its owner did not answer): nothing is submitted, decided or recorded.</summary>
    public const string PeriodNotOpen = "treasury_opening_batch_period_not_open";

    /// <summary>The Settings currency owner or the business day could not answer; nothing was written.</summary>
    public const string OwnerUnavailable = "treasury_opening_batch_owner_unavailable";

    public const string PermissionUnregistered = "treasury_opening_batch_permission_unregistered";

    // Line issues (no batch is stored while any remains).
    public const string Required = "required";
    public const string TooLong = "too_long";
    public const string ValueInvalid = "value_invalid";
    public const string Duplicate = "duplicate_in_file";
    public const string SourceLoaded = "source_already_loaded";
    public const string DateInvalid = "date_invalid";

    /// <summary>The single-amount rule (FNS-D23): an exact decimal text greater than zero; zero and negative are refused.</summary>
    public const string AmountInvalid = "amount_invalid";

    /// <summary>YOL-D268: an amount text of the shape "12.500" is refused, never read as twelve and a half or twelve thousand five hundred.</summary>
    public const string AmountAmbiguous = "amount_ambiguous";

    /// <summary>YOL-D268: the file takes the canonical text; the decimal separator is a dot, a comma is refused.</summary>
    public const string AmountDecimalComma = "amount_decimal_comma";

    /// <summary>The source system is an ASCII code; another letter would be stored as another character.</summary>
    public const string SourceSystemNotAscii = "source_system_not_ascii";

    public const string CurrencyUnknown = "currency_unknown";
    public const string CurrencyAmbiguous = "currency_ambiguous";

    /// <summary>YOL-D118: no Finance bank account of this company carries this short code.</summary>
    public const string BankAccountUnknown = "bank_account_unknown";

    /// <summary>
    /// Q-04 B technical assumption: no cash account of this company carries exactly
    /// this display name (ordinal: no case, space or near-match tolerance).
    /// </summary>
    public const string CashAccountUnknown = "cash_account_unknown";

    /// <summary>The single-amount rule: the account is not approved (proposed, rejected or passive).</summary>
    public const string TargetNotEligible = "opening_target_not_eligible";

    /// <summary>The single-amount rule: the line's currency is not the account's own currency.</summary>
    public const string CurrencyMismatch = "opening_currency_mismatch";

    /// <summary>FNS-D23: a proposed or approved opening already exists for this account and currency.</summary>
    public const string OpeningBalanceExists = "opening_balance_exists";

    /// <summary>Two lines of the file name the same account and currency (one opening per account and currency).</summary>
    public const string TargetDuplicate = "target_duplicate_in_file";

    /// <summary>A pending line of another live batch already holds this account and currency.</summary>
    public const string TargetInOpenBatch = "target_in_open_batch";

    /// <summary>FNS-D86 (ASSUMPTION-FIN-S9-ASOF): the opening date is after today's business day.</summary>
    public const string AsOfDateInFuture = "opening_as_of_date_in_future";

    /// <summary>One cut-off per file: the line's opening date differs from the first line's.</summary>
    public const string AsOfDateMismatch = "as_of_date_mismatch";

    /// <summary>FNS-D42: an active period carry already captured the opening date.</summary>
    public const string PeriodCarried = "opening_balance_period_carried";

    /// <summary>At approval the code no longer resolves to the account it resolved to at submission.</summary>
    public const string AccountChanged = "account_changed";

    public const string LineNotPending = "line_not_pending";
    public const string LineNotBlocked = "line_not_blocked";
}

/// <summary>Batch statuses as the API names them.</summary>
public static class FinanceTreasuryOpeningBatchStatusesV1
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>Line states in the line read.</summary>
public static class FinanceTreasuryOpeningBatchLineStatesV1
{
    public const string Pending = "Pending";
    public const string Applied = "Applied";
    public const string Excluded = "Excluded";
    public const string Released = "Released";
}

/// <summary>One refused cell of the file: its line (1 = header), column and reason code.</summary>
public sealed record FinanceTreasuryOpeningBatchIssueV1(int LineNumber, string Field, string Code);

/// <summary>Lines and the exact amount total per target kind and currency code, the batch's own reconciliation figures.</summary>
public sealed record FinanceTreasuryOpeningBatchTotalV1(string TargetKind, string CurrencyCode, int Lines, string TotalAmount);

/// <summary>
/// A line of the file as it resolved: the account's name, its currency and the last
/// <see cref="FinanceTreasuryOpeningBatchFormatV1.AccountIdSuffixLength"/> characters of its id, so the preparer and the
/// approver see which account each code names before anything is recorded.
/// </summary>
public sealed record FinanceTreasuryOpeningBatchResolvedLineV1(int LineNumber, string SourceSystem, string SourceId,
    string TargetKind, string AccountCodeAsWritten, string AccountName, string AccountIdSuffix, string CurrencyCode,
    string Amount, DateOnly AsOfDate);

/// <summary>What the file would record; nothing is written while any issue remains.</summary>
public sealed record FinanceTreasuryOpeningBatchPreviewV1(string FileName, string ContentSha256, int LineCount,
    IReadOnlyList<FinanceTreasuryOpeningBatchTotalV1> Totals, IReadOnlyList<FinanceTreasuryOpeningBatchResolvedLineV1> Lines,
    IReadOnlyList<FinanceTreasuryOpeningBatchIssueV1> Issues);

/// <summary>A stored batch as read back; the applied and excluded counts are derived, never stored.</summary>
public sealed record FinanceTreasuryOpeningBatchViewV1(Guid BatchId, string Status, string FileName, string ContentSha256,
    int LineCount, IReadOnlyList<FinanceTreasuryOpeningBatchTotalV1> Totals, string SubmittedBy, DateTimeOffset SubmittedAtUtc,
    string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version, int AppliedLines, int ExcludedLines,
    string? ApplyFailureCode);

/// <summary>A stored line: the source identity, the code as written, the account it resolved to and the opening it records.</summary>
public sealed record FinanceTreasuryOpeningBatchLineV1(int LineNumber, string SourceSystem, string SourceId, string TargetKind,
    string AccountCodeAsWritten, Guid AccountId, string AccountName, string AccountIdSuffix, string CurrencyCode, string Amount,
    DateOnly AsOfDate, Guid OpeningBalanceId, string State);

/// <summary>A page of stored lines in line order.</summary>
public sealed record FinanceTreasuryOpeningBatchLinesV1(Guid BatchId, long Version, int Total, int Offset,
    IReadOnlyList<FinanceTreasuryOpeningBatchLineV1> Items);

/// <summary>The approver's queue: batches waiting for a decision and approved ones not complete, newest first.</summary>
public sealed record FinanceTreasuryOpeningBatchQueueV1(IReadOnlyList<FinanceTreasuryOpeningBatchViewV1> Items)
{
    public const int MaximumItems = 50;
}

/// <summary>What blocks a pending line now: the field and reason code. An empty list means it waits for its turn.</summary>
public sealed record FinanceTreasuryOpeningBatchBlockV1(string Field, string Code);

/// <summary>A pending line of an approved, incomplete batch with what blocks it now.</summary>
public sealed record FinanceTreasuryOpeningBatchPendingLineV1(int LineNumber, string SourceSystem, string SourceId,
    string TargetKind, string AccountCodeAsWritten, string AccountName, string CurrencyCode, string Amount,
    IReadOnlyList<FinanceTreasuryOpeningBatchBlockV1> Blocks);

/// <summary>The pending lines of an approved, incomplete batch, re-checked now, at the batch version read.</summary>
public sealed record FinanceTreasuryOpeningBatchPendingLinesV1(Guid BatchId, long Version,
    IReadOnlyList<FinanceTreasuryOpeningBatchPendingLineV1> Items);

/// <summary>The file to preview: its name and bytes (base64 in JSON).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewFinanceTreasuryOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content);

/// <summary>The same file to submit, bound to the content hash its preview showed.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitFinanceTreasuryOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content,
    [property: JsonRequired] string ExpectedContentSha256);

/// <summary>The approver's decision on the whole batch, bound to the version and content hash they saw.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideFinanceTreasuryOpeningBatchV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    string? Reason);

/// <summary>YOL-D55/YOL-D61: an approver (never the submitter) excludes blocked pending lines with a reason.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludeFinanceTreasuryOpeningLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

/// <summary>The decision's answer: the batch and how many of its lines are recorded, of the lines to record.</summary>
public sealed record FinanceTreasuryOpeningDecisionResultV1(FinanceTreasuryOpeningBatchViewV1 Batch, int AppliedLines, int TotalLines);

/// <summary>A decision answer with the replay facts the route turns into <c>Idempotency-Replayed</c> headers.</summary>
public sealed record FinanceTreasuryOpeningDecisionOutcomeV1(FinanceTreasuryOpeningDecisionResultV1 Result, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A submit answer with the replay facts the route turns into a 200 with <c>Idempotency-Replayed</c> headers.</summary>
public sealed record FinanceTreasuryOpeningSubmitResultV1(FinanceTreasuryOpeningBatchViewV1 View, bool Replayed,
    string? OriginalCorrelationId);

/// <summary>A refusal of the cash/bank opening batch command with its HTTP status, stable code and per-line issues.</summary>
public sealed class FinanceTreasuryOpeningBatchException(int status, string code,
    IReadOnlyList<FinanceTreasuryOpeningBatchIssueV1>? issues = null, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<FinanceTreasuryOpeningBatchIssueV1> Issues { get; } = issues ?? [];
}

/// <summary>The closed problem codes of the cash/bank opening batch routes, per HTTP status (the OpenAPI lists exactly these).</summary>
public static class FinanceTreasuryOpeningBatchHttpCodesV1
{
    public const string Path = "/api/v1/finance/treasury-opening-batches";

    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        FinanceTreasuryOpeningBatchCodesV1.Empty, FinanceTreasuryOpeningBatchCodesV1.FileInvalid,
        FinanceTreasuryOpeningBatchCodesV1.HeaderInvalid, FinanceTreasuryOpeningBatchCodesV1.LinesRequired,
        FinanceTreasuryOpeningBatchCodesV1.PageInvalid, FinanceTreasuryOpeningBatchCodesV1.ReasonRequired,
        FinanceTreasuryOpeningBatchCodesV1.TooLarge, FinanceTreasuryOpeningBatchCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [FinanceTreasuryOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        FinanceTreasuryOpeningBatchCodesV1.AlreadyDecided, FinanceTreasuryOpeningBatchCodesV1.ApplyRefused,
        FinanceTreasuryOpeningBatchCodesV1.HashMismatch, FinanceTreasuryOpeningBatchCodesV1.IdempotencyConflict,
        FinanceTreasuryOpeningBatchCodesV1.NotIncomplete, FinanceTreasuryOpeningBatchCodesV1.PeriodNotOpen,
        FinanceTreasuryOpeningBatchCodesV1.SelfDecision, FinanceTreasuryOpeningBatchCodesV1.SourceAlreadyLoaded,
        FinanceTreasuryOpeningBatchCodesV1.Stale, FinanceTreasuryOpeningBatchCodesV1.VersionConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } =
        [FinanceTreasuryOpeningBatchCodesV1.HasIssues, FinanceTreasuryOpeningBatchCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } =
        [FinanceTreasuryOpeningBatchCodesV1.OwnerUnavailable, FinanceTreasuryOpeningBatchCodesV1.PermissionUnregistered];
}

/// <summary>
/// Q-04 B: the cash/bank opening batch owner's commands and reads as the routes call them. Preview, submit and the preparer's
/// reads measure <c>finance.opening-balances.propose</c>; the queue, the review reads, the decision, the pending-line read and
/// the exclusion measure <c>finance.opening-balances.approve</c> (no new permission name).
/// </summary>
public interface IFinanceTreasuryOpeningBatchServiceV1
{
    Task<FinanceTreasuryOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningSubmitResultV1> SubmitAsync(string fileName, byte[] content, string expectedContentSha256,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceTreasuryOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken);

    Task<FinanceTreasuryOpeningDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeFinanceTreasuryOpeningLinesV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);
}
