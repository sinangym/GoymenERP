using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-e (YOL-D51, YOL-D52, YOL-D54, YOL-D55, YOL-D81, DEC-MIG-001, FNS-D23): the <c>receivables</c> and
/// <c>payables</c> templates of contracts/migration/opening-templates-v1.json as hash-bound batches. The preparer
/// (<c>finance.opening-balances.propose</c>) previews and submits one file; a different person
/// (<c>finance.opening-balances.approve</c>) approves or rejects the whole file while the Settings opening period is open,
/// and approval records one Finance open item per line, in the line's own currency (Sinan, 6 Aralık 2026: a foreign
/// currency invoice stays in its currency; exchange differences and the TL value stay in Mikro, YOL-D3), with its document
/// date as the economic date and its due date, so aging and maturity see it. An invoice line keeps its document's direction;
/// an advance or an overpayment (<c>kalemTuru</c>, YOL-D81) runs the other way. It moves no money and posts nothing.
/// </summary>
public static class FinanceOpenItemOpeningBatchFormatV1
{
    public const string ReceivablesKind = "receivables";
    public const string PayablesKind = "payables";

    /// <summary>
    /// The exact header of version 1 of both templates (the template's column order). YOL-D103/YOL-D105: <c>faturaKuru</c>
    /// (the item's own invoice rate) and <c>tlKarsiligi</c> (Mikro's TL value, for comparison only) come right after
    /// <c>outstandingAmount</c>; both are required on a foreign-currency item and empty on a TL item.
    /// </summary>
    public static IReadOnlyList<string> Columns { get; } =
    [
        "sourceSystem", "sourceId", "partyCode", "kalemTuru", "documentNumber", "documentDate", "dueOn", "currencyCode",
        "originalAmount", "outstandingAmount", "faturaKuru", "tlKarsiligi",
    ];

    public const string ItemInvoice = "Fatura";
    public const string ItemAdvance = "Avans";
    public const string ItemOverpayment = "FazlaOdeme";

    /// <summary>
    /// P2-e3 (YOL-D115, SINAN-CEVAP 7654029844): a customer cheque dishonoured or a note protested before the opening, still on
    /// hand — receivables only. <c>documentNumber</c> is the cheque / note serial number and <c>dueOn</c> (required) the
    /// dishonour / protest day; the currency, rate and TL value rules are those of an invoice.
    /// </summary>
    public const string ItemDishonouredInstrument = "KarsiliksizEvrak";

    /// <summary>Every item kind a template knows (the union of <see cref="ItemKindsOf"/>).</summary>
    public static IReadOnlyList<string> ItemKinds { get; } = [ItemInvoice, ItemAdvance, ItemOverpayment, ItemDishonouredInstrument];

    private static readonly IReadOnlyList<string> ReceivableItemKinds = ItemKinds;
    private static readonly IReadOnlyList<string> PayableItemKinds = [ItemInvoice, ItemAdvance, ItemOverpayment];

    /// <summary>The item kinds one template accepts, in the template's own order (the payables file has no dishonoured instrument).</summary>
    public static IReadOnlyList<string> ItemKindsOf(string templateKind) => templateKind switch
    {
        ReceivablesKind => ReceivableItemKinds,
        PayablesKind => PayableItemKinds,
        _ => throw new ArgumentOutOfRangeException(nameof(templateKind)),
    };

    public const int MaximumFileBytes = 8 * 1024 * 1024;
    public const int MaximumLines = 20_000;

    /// <summary>The lines one approval or continuation records (each in its own transaction).</summary>
    public const int MaximumLinesPerApply = 1000;

    public const int MaximumLinesPerPage = 500;

    /// <summary>The open item source kind of a line: the template and the item kind fix it (and so its direction).</summary>
    public static string SourceKindOf(string templateKind, string itemKind) => (templateKind, itemKind) switch
    {
        (ReceivablesKind, ItemInvoice) => FinanceOpenItemSourceKinds.OpeningReceivableInvoice,
        (ReceivablesKind, ItemAdvance) => FinanceOpenItemSourceKinds.OpeningCustomerAdvance,
        (ReceivablesKind, ItemOverpayment) => FinanceOpenItemSourceKinds.OpeningCustomerOverpayment,
        (ReceivablesKind, ItemDishonouredInstrument) => FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
        (PayablesKind, ItemInvoice) => FinanceOpenItemSourceKinds.OpeningPayableInvoice,
        (PayablesKind, ItemAdvance) => FinanceOpenItemSourceKinds.OpeningSupplierAdvance,
        (PayablesKind, ItemOverpayment) => FinanceOpenItemSourceKinds.OpeningSupplierOverpayment,
        _ => throw new ArgumentOutOfRangeException(nameof(itemKind)),
    };
}

/// <summary>The stable reason codes of an open item opening batch, its line issues and its line warnings.</summary>
public static class FinanceOpenItemOpeningBatchCodesV1
{
    public const string FileInvalid = "open_item_opening_batch_file_invalid";
    public const string HeaderInvalid = "open_item_opening_batch_header_invalid";
    public const string KindInvalid = "open_item_opening_batch_kind_invalid";
    public const string TooLarge = "open_item_opening_batch_too_large";
    public const string Empty = "open_item_opening_batch_empty";
    public const string HasIssues = "open_item_opening_batch_has_issues";
    public const string HashMismatch = "open_item_opening_batch_hash_mismatch";
    public const string NotFound = "open_item_opening_batch_not_found";
    public const string VersionConflict = "open_item_opening_batch_version_conflict";
    public const string AlreadyDecided = "open_item_opening_batch_already_decided";
    public const string SelfDecision = "open_item_opening_batch_self_decision";
    public const string ReasonRequired = "open_item_opening_batch_reason_required";
    public const string IdempotencyConflict = "open_item_opening_batch_idempotency_conflict";
    public const string PageInvalid = "open_item_opening_batch_page_invalid";
    public const string ValidationFailed = "open_item_opening_batch_validation_failed";
    public const string SourceAlreadyLoaded = "open_item_opening_batch_source_already_loaded";
    public const string Stale = "open_item_opening_batch_stale";
    public const string ApplyRefused = "open_item_opening_batch_apply_refused";
    public const string NotIncomplete = "open_item_opening_batch_not_incomplete";
    public const string LinesRequired = "open_item_opening_batch_lines_required";
    public const string LinesInvalid = "open_item_opening_batch_lines_invalid";

    /// <summary>FNS-D23: the Settings opening period is not open (closed or unreadable); nothing is submitted or approved.</summary>
    public const string PeriodNotOpen = "open_item_opening_batch_period_not_open";

    public const string OwnerUnavailable = "open_item_opening_batch_owner_unavailable";
    public const string PermissionUnregistered = "open_item_opening_batch_permission_unregistered";

    // Line issues.
    public const string Required = "required";
    public const string TooLong = "too_long";
    public const string ValueInvalid = "value_invalid";
    public const string Duplicate = "duplicate_in_file";
    public const string SourceLoaded = "source_already_loaded";
    public const string DateInvalid = "date_invalid";
    public const string AmountInvalid = "amount_invalid";

    /// <summary>YOL-D105: a TL item carries no invoice rate and no TL value (faturaKuru and tlKarsiligi stay empty).</summary>
    public const string LiraValueNotAllowed = "lira_value_not_allowed";

    /// <summary>The open amount is above the document amount.</summary>
    public const string OutstandingAboveOriginal = "outstanding_above_original";

    public const string PartyUnknown = "party_unknown";
    public const string PartyAmbiguous = "party_ambiguous";
    public const string PartyInactive = "party_inactive";
    public const string AccountInactive = "account_inactive";

    /// <summary>A receivables line names a Cari without the Customer role here (a payables line: without the Supplier role).</summary>
    public const string PartyRoleMissing = "party_role_missing";

    /// <summary>P2-e3: the item kind exists but this template does not accept it (<c>KarsiliksizEvrak</c> in the payables file).</summary>
    public const string ItemKindNotInTemplate = "item_kind_not_in_template";

    public const string CurrencyUnknown = "currency_unknown";
    public const string CurrencyAmbiguous = "currency_ambiguous";

    /// <summary>The same Cari, item kind and document number appear twice in the file.</summary>
    public const string DocumentDuplicate = "document_duplicate_in_file";

    /// <summary>A live line of another batch already carries this Cari, item kind and document number.</summary>
    public const string DocumentInOpenBatch = "document_in_open_batch";

    /// <summary>
    /// The account already has a live party opening balance in this currency (FNS-D23, the single-amount opening): the
    /// opening is recorded once, either as a balance or as open items, never both.
    /// </summary>
    public const string PartyOpeningBalanceExists = "party_opening_balance_exists";

    public const string LineNotPending = "line_not_pending";
    public const string LineNotBlocked = "line_not_blocked";

    // Line warnings (never block).
    public const string DueBeforeDocument = "due_before_document";
    public const string MatchedBySalesCode = "matched_by_sales_code";
    public const string MatchedByPurchaseCode = "matched_by_purchase_code";

    /// <summary>An advance or overpayment line carries a due date; it is kept as written.</summary>
    public const string DueOnAdvance = "due_on_advance";

    /// <summary>
    /// P2-e3: a <c>KarsiliksizEvrak</c> line whose Cari has no opening instrument with this serial number (cheque bounced or
    /// note protested, loaded by the instrument opening). Never blocks: the instrument file may come later, or the instrument
    /// may not be on hand any more.
    /// </summary>
    public const string OpeningInstrumentNotFound = "opening_instrument_not_found";

    /// <summary>
    /// P2-e3 (SINAN-CEVAP 7655514554 item 3): the Cari has an opening bounced / protested instrument with this serial number
    /// but its currency or amount differs from the line's document amount (<c>originalAmount</c>, SINAN-CEVAP 7657376509; or more
    /// than one such instrument matches). The line
    /// loads, is not linked to an instrument (the instrument keeps its whole documentary risk) and is listed in the opening
    /// reconciliation report.
    /// </summary>
    public const string OpeningInstrumentMismatch = "opening_instrument_mismatch";

    /// <summary>The line warnings the opening reconciliation report lists (contracts/migration/opening-templates-v1.json).</summary>
    public static IReadOnlyList<string> ReconciliationExceptions { get; } = [OpeningInstrumentNotFound, OpeningInstrumentMismatch];

    /// <summary>
    /// YOL-D105: the file's Mikro TL value differs from the TL value the ERP computes (open amount × invoice rate, FNS-D164
    /// rounding). The ERP value is recorded; the line is not blocked.
    /// </summary>
    public const string FunctionalAmountDiffers = "functional_amount_differs";
}

public static class FinanceOpenItemOpeningBatchStatusesV1
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

public static class FinanceOpenItemOpeningLineStatesV1
{
    public const string Pending = "Pending";
    public const string Applied = "Applied";
    public const string Excluded = "Excluded";
    public const string Released = "Released";
}

public sealed record FinanceOpenItemOpeningIssueV1(int LineNumber, string Field, string Code);

/// <summary>Lines and exact outstanding total per item kind and currency, the batch's own reconciliation figures.</summary>
public sealed record FinanceOpenItemOpeningTotalV1(string ItemKind, string CurrencyCode, int Lines, string TotalOutstanding);

public sealed record FinanceOpenItemOpeningPreviewV1(string TemplateKind, string FileName, string ContentSha256, int LineCount,
    IReadOnlyList<FinanceOpenItemOpeningTotalV1> Totals, IReadOnlyList<FinanceOpenItemOpeningIssueV1> Issues,
    IReadOnlyList<FinanceOpenItemOpeningIssueV1> Warnings);

public sealed record FinanceOpenItemOpeningBatchViewV1(Guid BatchId, string TemplateKind, string Status, string FileName,
    string ContentSha256, int LineCount, int WarningCount, IReadOnlyList<FinanceOpenItemOpeningTotalV1> Totals,
    string SubmittedBy, DateTimeOffset SubmittedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason,
    long Version, int AppliedLines, int ExcludedLines, string? ApplyFailureCode);

public sealed record FinanceOpenItemOpeningLineV1(int LineNumber, string SourceSystem, string SourceId, string PartyCodeAsWritten,
    string PartyCode, string LegalName, Guid PartyId, Guid CompanyAccountId, string ItemKind, string DocumentNumber,
    DateOnly DocumentDate, DateOnly? DueOn, string CurrencyCode, string OriginalAmount, string OutstandingAmount,
    string? ExchangeRate, string? FunctionalAmount, string? MikroFunctionalAmount, Guid OpenItemId, string State,
    IReadOnlyList<string> Warnings);

public sealed record FinanceOpenItemOpeningLinesV1(Guid BatchId, long Version, int Total, int Offset,
    IReadOnlyList<FinanceOpenItemOpeningLineV1> Items);

public sealed record FinanceOpenItemOpeningQueueV1(IReadOnlyList<FinanceOpenItemOpeningBatchViewV1> Items)
{
    public const int MaximumItems = 50;
}

public sealed record FinanceOpenItemOpeningBlockV1(string Field, string Code);

public sealed record FinanceOpenItemOpeningPendingLineV1(int LineNumber, string SourceSystem, string SourceId, string PartyCode,
    string LegalName, string ItemKind, string DocumentNumber, string CurrencyCode, string OutstandingAmount,
    IReadOnlyList<FinanceOpenItemOpeningBlockV1> Blocks);

public sealed record FinanceOpenItemOpeningPendingLinesV1(Guid BatchId, long Version,
    IReadOnlyList<FinanceOpenItemOpeningPendingLineV1> Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewFinanceOpenItemOpeningBatchV1(
    [property: JsonRequired] string TemplateKind,
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitFinanceOpenItemOpeningBatchV1(
    [property: JsonRequired] string TemplateKind,
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content,
    [property: JsonRequired] string ExpectedContentSha256);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideFinanceOpenItemOpeningBatchV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    string? Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludeFinanceOpenItemOpeningLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

public sealed record FinanceOpenItemOpeningDecisionResultV1(FinanceOpenItemOpeningBatchViewV1 Batch, int AppliedLines, int TotalLines);

public sealed record FinanceOpenItemOpeningDecisionOutcomeV1(FinanceOpenItemOpeningDecisionResultV1 Result, bool Replayed,
    string? OriginalCorrelationId);

public sealed record FinanceOpenItemOpeningSubmitResultV1(FinanceOpenItemOpeningBatchViewV1 View, bool Replayed,
    string? OriginalCorrelationId);

public sealed class FinanceOpenItemOpeningBatchException(int status, string code,
    IReadOnlyList<FinanceOpenItemOpeningIssueV1>? issues = null, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<FinanceOpenItemOpeningIssueV1> Issues { get; } = issues ?? [];
}

public static class FinanceOpenItemOpeningBatchHttpCodesV1
{
    public const string Path = "/api/v1/finance/open-item-opening-batches";

    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        FinanceOpenItemOpeningBatchCodesV1.Empty, FinanceOpenItemOpeningBatchCodesV1.FileInvalid,
        FinanceOpenItemOpeningBatchCodesV1.HeaderInvalid, FinanceOpenItemOpeningBatchCodesV1.KindInvalid,
        FinanceOpenItemOpeningBatchCodesV1.LinesRequired, FinanceOpenItemOpeningBatchCodesV1.PageInvalid,
        FinanceOpenItemOpeningBatchCodesV1.ReasonRequired, FinanceOpenItemOpeningBatchCodesV1.TooLarge,
        FinanceOpenItemOpeningBatchCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [FinanceOpenItemOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        FinanceOpenItemOpeningBatchCodesV1.AlreadyDecided, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused,
        FinanceOpenItemOpeningBatchCodesV1.HashMismatch, FinanceOpenItemOpeningBatchCodesV1.IdempotencyConflict,
        FinanceOpenItemOpeningBatchCodesV1.NotIncomplete, FinanceOpenItemOpeningBatchCodesV1.PeriodNotOpen,
        FinanceOpenItemOpeningBatchCodesV1.SelfDecision, FinanceOpenItemOpeningBatchCodesV1.SourceAlreadyLoaded,
        FinanceOpenItemOpeningBatchCodesV1.Stale, FinanceOpenItemOpeningBatchCodesV1.VersionConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } =
        [FinanceOpenItemOpeningBatchCodesV1.HasIssues, FinanceOpenItemOpeningBatchCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } =
        [FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable, FinanceOpenItemOpeningBatchCodesV1.PermissionUnregistered];
}

/// <summary>
/// P2-e: the open item opening batch owner's commands and reads. Preview, submit and the preparer's reads measure
/// <c>finance.opening-balances.propose</c>; the queue, the review reads, the decision, the pending-line read and the
/// exclusion measure <c>finance.opening-balances.approve</c>.
/// </summary>
public interface IFinanceOpenItemOpeningBatchServiceV1
{
    Task<FinanceOpenItemOpeningPreviewV1> PreviewAsync(string templateKind, string fileName, byte[] content,
        CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningSubmitResultV1> SubmitAsync(string templateKind, string fileName, byte[] content,
        string expectedContentSha256, FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceOpenItemOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningQueueV1> ListForDecisionAsync(CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken);

    Task<FinanceOpenItemOpeningDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeFinanceOpenItemOpeningLinesV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);
}
