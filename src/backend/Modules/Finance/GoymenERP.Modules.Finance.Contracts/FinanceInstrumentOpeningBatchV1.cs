using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-f2 (YOL-D53, YOL-D54, YOL-D51, DEC-MIG-001, FNS-D23; SINAN-CEVAP 7545199574 item 1,
/// 7555933914 items 4-8, 7551598203, 7561807776): the <c>Cek_Senet</c> sheet of the finance opening template (version 2)
/// as a hash-bound batch. The preparer (<c>finance.opening-balances.propose</c>) previews and submits one file; a different
/// person (<c>finance.opening-balances.approve</c>) approves or rejects the whole file while the Settings opening period is
/// open, and approval records one instrument per line, exactly once, on the line's <c>asOfDate</c> (the opening date):
/// <list type="bullet">
/// <item>a <b>received</b> cheque / note in the portfolio or at the bank: the customer's receivable is written and closed by
/// the instrument at once (Mikro's way, 7545199574 item 1) — the party balance does not move; the instrument stays in the
/// documentary risk and its later collection is a bank inflow only (the customer is never credited twice);</item>
/// <item>a received instrument <b>endorsed</b> to a supplier before the opening: tracking and documentary risk only; neither
/// balance moves (7555933914 item 5); a later dishonour re-opens both;</item>
/// <item>a received instrument <b>bounced / protested</b> before the opening: tracking and documentary risk; its receivable
/// stays open as Mikro carries it (the receivables opening file), nothing closes it (7555933914 item 6, 7551598203);</item>
/// <item>an own <b>given</b> cheque / note: the supplier's opening debt is written and closed by the instrument at once
/// (Mikro's way, 7555933914 item 4) — the balance does not move; its payment at maturity is a bank outflow only.</item>
/// </list>
/// It moves no money and posts nothing.
/// </summary>
public static class FinanceInstrumentOpeningBatchFormatV1
{
    /// <summary>
    /// The exact header of version 2 of the <c>Cek_Senet</c> sheet (its column order). Version 1 had 11 columns; version 2
    /// adds the drawer, branch, receipt / issue date, opening date, the foreign currency rate and TL value (YOL-D103), the
    /// bank account code of an instrument at the bank, the endorsee supplier's code and the own bank account code of a given
    /// instrument (7554676580 item 7, applied as proposed by 7555933914).
    /// </summary>
    public static IReadOnlyList<string> Columns { get; } =
    [
        "sourceSystem", "sourceId", "direction", "instrumentKind", "status", "serialNumber", "drawer", "bankName",
        "branchName", "partyCode", "issuedOrReceivedOn", "asOfDate", "dueOn", "currencyCode", "amount", "kur",
        "tlKarsiligi", "collectionBankAccountCode", "endorseePartyCode", "ownBankAccountCode",
    ];

    public const string Received = "Received";
    public const string Given = "Given";
    public const string Cheque = "Cheque";
    public const string Note = "Note";

    public const string InPortfolio = "InPortfolio";
    public const string AtBank = "AtBank";
    public const string Endorsed = "Endorsed";
    public const string Bounced = "Bounced";
    public const string Protested = "Protested";
    public const string Issued = "Issued";

    public static IReadOnlyList<string> Directions { get; } = [Received, Given];
    public static IReadOnlyList<string> Kinds { get; } = [Cheque, Note];
    public static IReadOnlyList<string> ReceivedStatuses { get; } = [InPortfolio, AtBank, Endorsed, Bounced, Protested];
    public static IReadOnlyList<string> GivenStatuses { get; } = [Issued];

    public const int MaximumFileBytes = 8 * 1024 * 1024;
    public const int MaximumLines = 20_000;

    /// <summary>The lines one approval or continuation records (each in its own transaction).</summary>
    public const int MaximumLinesPerApply = 1000;

    public const int MaximumLinesPerPage = 500;

    /// <summary>
    /// The status a line may carry: a received cheque bounces, a received note is protested; a given instrument is only
    /// opened as issued (a paid, returned or cancelled one is not outstanding on the opening date).
    /// </summary>
    public static bool IsAllowedStatus(string direction, string kind, string status) => (direction, status) switch
    {
        (Received, InPortfolio or AtBank or Endorsed) => kind is Cheque or Note,
        (Received, Bounced) => kind == Cheque,
        (Received, Protested) => kind == Note,
        (Given, Issued) => kind is Cheque or Note,
        _ => false,
    };

    /// <summary>The stored customer instrument status of a received line (<see cref="CustomerInstrumentStatus"/>).</summary>
    public static CustomerInstrumentStatus ReceivedStatusOf(string status) => status switch
    {
        InPortfolio => CustomerInstrumentStatus.InPortfolio,
        AtBank => CustomerInstrumentStatus.AtBankForCollection,
        Endorsed => CustomerInstrumentStatus.Endorsed,
        Bounced => CustomerInstrumentStatus.Bounced,
        Protested => CustomerInstrumentStatus.Protested,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}

/// <summary>
/// P2-f2: what an opening received instrument already did to its customer before the opening (Mikro's way). The party
/// ledger, the risk port and the commands read it from the instrument's opening status, so each amount counts once.
/// </summary>
public static class CustomerInstrumentOpening
{
    /// <summary>
    /// The customer's receivable was closed by the instrument before (or at) the opening — in the portfolio, at the bank or
    /// endorsed: the ERP never credits the customer for it again (a collection is a bank inflow only, an endorsement only
    /// the supplier's debit, and it is never an allocation source); a later dishonour or return re-opens the receivable.
    /// </summary>
    public static bool ClosedReceivable(int? openingStatus) => openingStatus is (int)CustomerInstrumentStatus.InPortfolio
        or (int)CustomerInstrumentStatus.AtBankForCollection or (int)CustomerInstrumentStatus.Endorsed;

    /// <summary>The instrument was endorsed before the opening: the endorsee supplier's debt was closed in Mikro.</summary>
    public static bool EndorsedBeforeOpening(int? openingStatus) => openingStatus == (int)CustomerInstrumentStatus.Endorsed;

    /// <summary>
    /// The receivable re-opened by a dishonour or return of an instrument that closed its receivable before the opening
    /// (SINAN-CEVAP 7591553851 item 2): its party ledger debit is the movement's own row, and the same step writes one open
    /// item (<see cref="FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable"/>) that collections settle and aging
    /// and risk read; the party ledger does not read that open item again.
    /// </summary>
    public static bool ReopenedReceivable(int? openingStatus, int status) => ClosedReceivable(openingStatus)
        && status is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested
            or (int)CustomerInstrumentStatus.ReturnedToCustomer;
}

/// <summary>The stable reason codes of an instrument opening batch, its line issues and its line warnings.</summary>
public static class FinanceInstrumentOpeningBatchCodesV1
{
    public const string FileInvalid = "instrument_opening_batch_file_invalid";
    public const string HeaderInvalid = "instrument_opening_batch_header_invalid";
    public const string TooLarge = "instrument_opening_batch_too_large";
    public const string Empty = "instrument_opening_batch_empty";
    public const string HasIssues = "instrument_opening_batch_has_issues";
    public const string HashMismatch = "instrument_opening_batch_hash_mismatch";
    public const string NotFound = "instrument_opening_batch_not_found";
    public const string VersionConflict = "instrument_opening_batch_version_conflict";
    public const string AlreadyDecided = "instrument_opening_batch_already_decided";
    public const string SelfDecision = "instrument_opening_batch_self_decision";
    public const string ReasonRequired = "instrument_opening_batch_reason_required";
    public const string IdempotencyConflict = "instrument_opening_batch_idempotency_conflict";
    public const string PageInvalid = "instrument_opening_batch_page_invalid";
    public const string ValidationFailed = "instrument_opening_batch_validation_failed";
    public const string SourceAlreadyLoaded = "instrument_opening_batch_source_already_loaded";
    public const string Stale = "instrument_opening_batch_stale";
    public const string ApplyRefused = "instrument_opening_batch_apply_refused";
    public const string NotIncomplete = "instrument_opening_batch_not_incomplete";
    public const string LinesRequired = "instrument_opening_batch_lines_required";
    public const string LinesInvalid = "instrument_opening_batch_lines_invalid";

    /// <summary>FNS-D23: the Settings opening period is not open (closed or unreadable); nothing is submitted, approved or reversed.</summary>
    public const string PeriodNotOpen = "instrument_opening_batch_period_not_open";

    /// <summary>kural + YOL-D152: the opening journal gate could not be read; nothing is submitted or approved.</summary>
    public const string LateGateUnavailable = "instrument_opening_batch_late_gate_unavailable";

    /// <summary>kural + YOL-D152: a late batch's last day (Settings) is not configured or could not be read.</summary>
    public const string LateLastDayUnavailable = "instrument_opening_batch_late_last_day_unavailable";

    /// <summary>kural: a late batch is approved only with a reason in the decision.</summary>
    public const string LateReasonRequired = "instrument_opening_batch_late_reason_required";

    /// <summary>YOL-D264 item 4: the batch waits for a period decision and the opening journal's period is still not open.</summary>
    public const string PeriodDecisionPending = "instrument_opening_batch_period_decision_pending";

    public const string OwnerUnavailable = "instrument_opening_batch_owner_unavailable";
    public const string PermissionUnregistered = "instrument_opening_batch_permission_unregistered";

    // Line issues.
    public const string Required = "required";
    public const string TooLong = "too_long";

    /// <summary>
    /// The source system's name is stored one byte per character: a letter outside ASCII (such as the Turkish dotted capital I)
    /// would be changed without a word and the same document could then be loaded twice under two names.
    /// </summary>
    public const string SourceSystemNotAscii = "source_system_not_ascii";
    public const string ValueInvalid = "value_invalid";
    public const string Duplicate = "duplicate_in_file";
    public const string SourceLoaded = "source_already_loaded";
    public const string DateInvalid = "date_invalid";
    public const string AmountInvalid = "amount_invalid";

    /// <summary>
    /// YOL-D268: an amount text of the shape "12.500" (twelve thousand five hundred or twelve and a half?) is refused,
    /// never read; the screen shows the one direction sentence (BuildingBlocks DecimalEntryText.AmbiguousHint).
    /// </summary>
    public const string AmountAmbiguous = "amount_ambiguous";

    /// <summary>YOL-D103: a TL instrument carries no rate and no TL value (kur and tlKarsiligi stay empty).</summary>
    public const string LiraValueNotAllowed = "lira_value_not_allowed";

    /// <summary>The status does not fit the direction and kind (a received note never bounces, a given one opens only issued).</summary>
    public const string StatusNotAllowed = "status_not_allowed";

    /// <summary>A column that belongs to another direction or status is filled (e.g. a drawer on a given instrument).</summary>
    public const string FieldNotAllowed = "field_not_allowed";

    /// <summary>The receipt / issue date is after the opening date.</summary>
    public const string DateAfterOpening = "date_after_opening";

    public const string PartyUnknown = "party_unknown";
    public const string PartyAmbiguous = "party_ambiguous";
    public const string PartyInactive = "party_inactive";
    public const string AccountInactive = "account_inactive";

    /// <summary>A received line names a Cari without the Customer role here; a given line or an endorsee one without the Supplier role (item 8).</summary>
    public const string PartyRoleMissing = "party_role_missing";

    /// <summary>The endorsee is the instrument's own customer account.</summary>
    public const string EndorseeSameAccount = "endorsee_same_account";

    public const string CurrencyUnknown = "currency_unknown";
    public const string CurrencyAmbiguous = "currency_ambiguous";

    /// <summary>Settings has no active money profile for the currency on the opening date.</summary>
    public const string MoneyProfileUnavailable = "money_profile_unavailable";

    /// <summary>The amount has more decimals than the Settings money profile allows (never rounded).</summary>
    public const string AmountScaleInvalid = "amount_scale_invalid";

    /// <summary>No approved Finance bank account carries this code (YOL-D118).</summary>
    public const string BankAccountUnknown = "bank_account_unknown";

    /// <summary>The bank account is not money-movement eligible, has no IBAN (a given instrument's) or is of another currency.</summary>
    public const string BankAccountIneligible = "bank_account_ineligible";

    /// <summary>Item 8: the same instrument appears twice in the file (received: kind, serial, drawer and bank; given: own bank account, kind and serial).</summary>
    public const string SerialDuplicate = "serial_duplicate_in_file";

    /// <summary>Item 8: an instrument already recorded in the ERP holds this serial (received: any status but an opening reversal; given: issued or paid).</summary>
    public const string SerialInUse = "serial_in_use";

    /// <summary>Item 8: a live line of another batch already carries this instrument.</summary>
    public const string SerialInOpenBatch = "serial_in_open_batch";

    /// <summary>#1307 review B P3: the line's opening date differs from the file's (the first line's): one cut-off per file.</summary>
    public const string AsOfDateMismatch = "as_of_date_mismatch";

    /// <summary>FNS-D310: the file's opening date is not the company's approved opening cut-off.</summary>
    public const string AsOfDateNotCutoff = "as_of_date_not_cutoff";

    public const string LineNotPending = "line_not_pending";
    public const string LineNotBlocked = "line_not_blocked";

    /// <summary>A reversal names a line whose instrument was not recorded (pending, excluded or released) or is already reversed.</summary>
    public const string LineNotApplied = "line_not_applied";

    /// <summary>A reversal names a line whose instrument moved after the opening (a later step is a fact of its own).</summary>
    public const string InstrumentMoved = "instrument_moved";

    // Line warnings (never block).
    /// <summary>The instrument is due before the opening date (an overdue cheque in the portfolio, an endorsed one not marked paid, a given one not yet paid).</summary>
    public const string DueBeforeOpening = "due_before_opening";

    public const string MatchedBySalesCode = "matched_by_sales_code";
    public const string MatchedByPurchaseCode = "matched_by_purchase_code";

    /// <summary>YOL-D105: the file's Mikro TL value differs from amount × rate (FNS-D164 rounding); kept for comparison only.</summary>
    public const string FunctionalAmountDiffers = "functional_amount_differs";
}

public static class FinanceInstrumentOpeningBatchStatusesV1
{
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    /// <summary>YOL-D264 item 4: a late batch approved while the opening journal's period is closed; nothing is recorded.</summary>
    public const string AwaitingPeriodDecision = "AwaitingPeriodDecision";
}

public static class FinanceInstrumentOpeningLineStatesV1
{
    public const string Pending = "Pending";
    public const string Applied = "Applied";
    public const string Excluded = "Excluded";
    public const string Released = "Released";

    /// <summary>The recorded instrument was reversed (an opening entered by mistake); nothing is deleted.</summary>
    public const string Reversed = "Reversed";

    /// <summary>The line of a batch waiting for a period decision (YOL-D264 item 4).</summary>
    public const string AwaitingPeriodDecision = "AwaitingPeriodDecision";
}

public sealed record FinanceInstrumentOpeningIssueV1(int LineNumber, string Field, string Code);

/// <summary>Lines and the exact amount total per direction, status and currency: the batch's own reconciliation figures.</summary>
public sealed record FinanceInstrumentOpeningTotalV1(string Direction, string Status, string CurrencyCode, int Lines, string TotalAmount);

public sealed record FinanceInstrumentOpeningPreviewV1(string FileName, string ContentSha256, int LineCount,
    IReadOnlyList<FinanceInstrumentOpeningTotalV1> Totals, IReadOnlyList<FinanceInstrumentOpeningIssueV1> Issues,
    IReadOnlyList<FinanceInstrumentOpeningIssueV1> Warnings);

public sealed record FinanceInstrumentOpeningBatchViewV1(Guid BatchId, string Status, string FileName, string ContentSha256,
    int LineCount, int WarningCount, IReadOnlyList<FinanceInstrumentOpeningTotalV1> Totals, string SubmittedBy,
    DateTimeOffset SubmittedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version,
    int AppliedLines, int ExcludedLines, int ReversedLines, string? ApplyFailureCode);

public sealed record FinanceInstrumentOpeningLineV1(int LineNumber, string SourceSystem, string SourceId, string Direction,
    string InstrumentKind, string Status, string SerialNumber, string? Drawer, string? BankName, string? BranchName,
    string PartyCodeAsWritten, string PartyCode, string LegalName, Guid PartyId, Guid CompanyAccountId,
    DateOnly IssuedOrReceivedOn, DateOnly AsOfDate, DateOnly DueOn, string CurrencyCode, string Amount, string? ExchangeRate,
    string? FunctionalAmount, string? MikroFunctionalAmount, string? BankAccountName, Guid? BankAccountId,
    string? EndorseePartyCode, string? EndorseeLegalName, Guid InstrumentId, string State, IReadOnlyList<string> Warnings,
    FinanceOpeningLineExclusionV1? Exclusion);

public sealed record FinanceInstrumentOpeningLinesV1(Guid BatchId, long Version, int Total, int Offset,
    IReadOnlyList<FinanceInstrumentOpeningLineV1> Items);

public sealed record FinanceInstrumentOpeningQueueV1(IReadOnlyList<FinanceInstrumentOpeningBatchViewV1> Items)
{
    public const int MaximumItems = 50;
}

public sealed record FinanceInstrumentOpeningBlockV1(string Field, string Code);

public sealed record FinanceInstrumentOpeningPendingLineV1(int LineNumber, string SourceSystem, string SourceId, string Direction,
    string Status, string SerialNumber, string PartyCode, string LegalName, string CurrencyCode, string Amount,
    IReadOnlyList<FinanceInstrumentOpeningBlockV1> Blocks);

public sealed record FinanceInstrumentOpeningPendingLinesV1(Guid BatchId, long Version,
    IReadOnlyList<FinanceInstrumentOpeningPendingLineV1> Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewFinanceInstrumentOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitFinanceInstrumentOpeningBatchV1(
    [property: JsonRequired] string FileName,
    [property: JsonRequired] byte[] Content,
    [property: JsonRequired] string ExpectedContentSha256);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideFinanceInstrumentOpeningBatchV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    string? Reason);

/// <summary>YOL-D55: the approver takes blocked pending lines out of an approved batch, with a reason.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludeFinanceInstrumentOpeningLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

/// <summary>
/// The reversal of recorded opening instruments entered by mistake, by an approver other than the preparer, with a
/// reason, while the opening period is open and only for instruments untouched since the opening: each instrument turns
/// <c>OpeningReversed</c> (no party, risk or bank effect; its serial is free again), nothing is deleted.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReverseFinanceInstrumentOpeningLinesV1(
    [property: JsonRequired] long ExpectedVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] IReadOnlyList<int> LineNumbers,
    [property: JsonRequired] string Reason);

public sealed record FinanceInstrumentOpeningDecisionResultV1(FinanceInstrumentOpeningBatchViewV1 Batch, int AppliedLines, int TotalLines);

public sealed record FinanceInstrumentOpeningDecisionOutcomeV1(FinanceInstrumentOpeningDecisionResultV1 Result, bool Replayed,
    string? OriginalCorrelationId);

public sealed record FinanceInstrumentOpeningSubmitResultV1(FinanceInstrumentOpeningBatchViewV1 View, bool Replayed,
    string? OriginalCorrelationId);

public sealed class FinanceInstrumentOpeningBatchException(int status, string code,
    IReadOnlyList<FinanceInstrumentOpeningIssueV1>? issues = null, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<FinanceInstrumentOpeningIssueV1> Issues { get; } = issues ?? [];
}

public static class FinanceInstrumentOpeningBatchHttpCodesV1
{
    public const string Path = "/api/v1/finance/instrument-opening-batches";

    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        FinanceInstrumentOpeningBatchCodesV1.Empty, FinanceInstrumentOpeningBatchCodesV1.FileInvalid,
        FinanceInstrumentOpeningBatchCodesV1.HeaderInvalid, FinanceInstrumentOpeningBatchCodesV1.LateReasonRequired,
        FinanceInstrumentOpeningBatchCodesV1.LinesRequired,
        FinanceInstrumentOpeningBatchCodesV1.PageInvalid, FinanceInstrumentOpeningBatchCodesV1.ReasonRequired,
        FinanceInstrumentOpeningBatchCodesV1.TooLarge, FinanceInstrumentOpeningBatchCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [FinanceInstrumentOpeningBatchCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        FinanceInstrumentOpeningBatchCodesV1.AlreadyDecided, FinanceInstrumentOpeningBatchCodesV1.ApplyRefused,
        FinanceInstrumentOpeningBatchCodesV1.HashMismatch, FinanceInstrumentOpeningBatchCodesV1.IdempotencyConflict,
        FinanceInstrumentOpeningBatchCodesV1.NotIncomplete, FinanceInstrumentOpeningBatchCodesV1.PeriodDecisionPending,
        FinanceInstrumentOpeningBatchCodesV1.PeriodNotOpen,
        FinanceInstrumentOpeningBatchCodesV1.SelfDecision, FinanceInstrumentOpeningBatchCodesV1.SourceAlreadyLoaded,
        FinanceInstrumentOpeningBatchCodesV1.Stale, FinanceInstrumentOpeningBatchCodesV1.VersionConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } =
        [FinanceInstrumentOpeningBatchCodesV1.HasIssues, FinanceInstrumentOpeningBatchCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } =
    [
        FinanceInstrumentOpeningBatchCodesV1.LateGateUnavailable, FinanceInstrumentOpeningBatchCodesV1.LateLastDayUnavailable,
        FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable, FinanceInstrumentOpeningBatchCodesV1.PermissionUnregistered,
    ];
}

/// <summary>
/// P2-f2: the instrument opening batch owner's commands and reads. Preview, submit and the preparer's reads measure
/// <c>finance.opening-balances.propose</c>; the queue, the review reads, the decision, the pending-line read, the exclusion
/// and the reversal measure <c>finance.opening-balances.approve</c> (the same names as every other opening).
/// </summary>
public interface IFinanceInstrumentOpeningBatchServiceV1
{
    Task<FinanceInstrumentOpeningPreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningSubmitResultV1> SubmitAsync(string fileName, byte[] content, string expectedContentSha256,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceInstrumentOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningQueueV1> ListForDecisionAsync(CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeFinanceInstrumentOpeningLinesV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceInstrumentOpeningDecisionOutcomeV1> ReverseLinesAsync(Guid batchId, ReverseFinanceInstrumentOpeningLinesV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);
}
