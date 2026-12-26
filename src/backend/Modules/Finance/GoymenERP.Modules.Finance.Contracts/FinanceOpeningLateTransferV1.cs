namespace GoymenERP.Modules.Finance.Contracts;

// kural + YOL-D152 + YOL-D264, proje kuralı 23.12: the late ("ek") opening batch of open items and
// cheques/notes. Stock and the single-amount opening balances are out of scope. Nothing here is a money, stock, permission
// or retention policy: the last day is a Settings value (IFinanceOpeningLateTransferDeadlineReadPortV1), the gate state is
// Accounting's (IFinanceOpeningJournalGateReadPortV1), and every unreadable answer closes the exception.

/// <summary>What Accounting answered about the company's opening journal gate.</summary>
public enum FinanceOpeningJournalGateStatusV1
{
    /// <summary>An opening journal is posted: the gate is released, a new opening batch is a late batch.</summary>
    Posted = 1,

    /// <summary>No opening journal is posted yet: an opening batch is a normal one.</summary>
    NotPosted = 2,

    /// <summary>Accounting could not be read; <see cref="FinanceOpeningJournalGateAnswerV1.UnavailableCode"/> says why.</summary>
    Unavailable = 3,
}

/// <summary>The accounting period holding the opening journal's accounting date (the December of the cutoff).</summary>
public enum FinanceOpeningJournalPeriodStateV1
{
    Open = 1,

    /// <summary>The period is closed or not open; a late line waits for a period decision (no automatic journal).</summary>
    NotOpen = 2,

    /// <summary>Not posted, or the period could not be read; never read as open.</summary>
    Unknown = 3,
}

/// <param name="Status">The gate state.</param>
/// <param name="PostedAtUtc">When the first opening journal was recorded (only when <see cref="FinanceOpeningJournalGateStatusV1.Posted"/>).</param>
/// <param name="OpeningDate">The posted opening journal's accounting date (the cutoff date).</param>
/// <param name="PeriodState">The state of the accounting period holding <paramref name="OpeningDate"/>.</param>
/// <param name="UnavailableCode">Why the gate could not be read (<see cref="FinanceOpeningCutoffDateUnavailableCodesV1"/>).</param>
public sealed record FinanceOpeningJournalGateAnswerV1(
    FinanceOpeningJournalGateStatusV1 Status,
    DateTimeOffset? PostedAtUtc,
    DateOnly? OpeningDate,
    FinanceOpeningJournalPeriodStateV1 PeriodState,
    string? UnavailableCode)
{
    public static FinanceOpeningJournalGateAnswerV1 NotPosted { get; } =
        new(FinanceOpeningJournalGateStatusV1.NotPosted, null, null, FinanceOpeningJournalPeriodStateV1.Unknown, null);

    public static FinanceOpeningJournalGateAnswerV1 Unavailable(string code) =>
        new(FinanceOpeningJournalGateStatusV1.Unavailable, null, null, FinanceOpeningJournalPeriodStateV1.Unknown, code);
}

/// <summary>
/// Accounting → Finance (host adapter): is the company's opening journal posted, since when, and is its period still open.
/// Until a host adapter is registered Finance answers Unavailable + not_registered, so no batch is assumed normal.
/// </summary>
public interface IFinanceOpeningJournalGateReadPortV1
{
    Task<FinanceOpeningJournalGateAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>How a batch approval stands against the late-transfer rules (derived, never stored).</summary>
public enum FinanceOpeningLateTransferOutcomeV1
{
    /// <summary>Approved before the gate was released: a normal opening batch.</summary>
    NotLate = 1,

    /// <summary>A late batch approved on or before the last day (Europe/Istanbul, inclusive).</summary>
    Late = 2,

    /// <summary>A late batch approved after the last day: a line needs the approved late-day decision (FNS-D310) of its batch, or its exclusion.</summary>
    LateAfterLastDay = 3,

    /// <summary>A late batch while the opening journal's period is not open: no automatic journal, the lines wait.</summary>
    LateAwaitingPeriodDecision = 4,

    /// <summary>The gate state could not be read: refused.</summary>
    GateUnavailable = 5,

    /// <summary>The last day is not configured or could not be read (or the business day could not be told): refused.</summary>
    LastDayUnavailable = 6,
}

/// <summary>The late-transfer rule, the same for the open item and the cheque/note batches. Pure; no clock, no I/O.</summary>
public static class FinanceOpeningLateTransferRulesV1
{
    /// <summary>
    /// The outcome of an approval at <paramref name="approvedAtUtc"/> whose Europe/Istanbul day is <paramref name="approvalDay"/>
    /// (null when the zone could not be resolved). Order: gate unreadable → refused; approved before the opening journal was
    /// recorded → normal; the opening journal's period not open → waits for a period decision; the last day not configured or
    /// unreadable → refused; approval day ≤ last day → late; else late after the last day.
    /// </summary>
    public static FinanceOpeningLateTransferOutcomeV1 Evaluate(FinanceOpeningJournalGateAnswerV1? gate,
        FinanceOpeningLateTransferDeadlineAnswerV1? deadline, DateTimeOffset approvedAtUtc, DateOnly? approvalDay)
    {
        if (gate is null || gate.Status == FinanceOpeningJournalGateStatusV1.Unavailable
            || gate.Status == FinanceOpeningJournalGateStatusV1.Posted && gate.PostedAtUtc is null
            || !Enum.IsDefined(gate.Status))
        {
            return FinanceOpeningLateTransferOutcomeV1.GateUnavailable;
        }

        if (gate.Status == FinanceOpeningJournalGateStatusV1.NotPosted || approvedAtUtc < gate.PostedAtUtc!.Value)
        {
            return FinanceOpeningLateTransferOutcomeV1.NotLate;
        }

        if (gate.PeriodState != FinanceOpeningJournalPeriodStateV1.Open)
        {
            return FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision;
        }

        if (deadline is not { Status: FinanceOpeningLateTransferDeadlineStatusV1.Found, LastDay: { } lastDay }
            || approvalDay is not { } day)
        {
            return FinanceOpeningLateTransferOutcomeV1.LastDayUnavailable;
        }

        return day <= lastDay ? FinanceOpeningLateTransferOutcomeV1.Late : FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay;
    }

    /// <summary>A late batch (any late outcome) needs a decision reason.</summary>
    public static bool IsLate(FinanceOpeningLateTransferOutcomeV1 outcome) => outcome is FinanceOpeningLateTransferOutcomeV1.Late
        or FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay or FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision;
}

/// <summary>The stable line codes of the late transfer, shared by both batches.</summary>
public static class FinanceOpeningLateTransferCodesV1
{
    /// <summary>A late line approved after the last day waits for the approved late-day decision (FNS-D310) of its batch, or its exclusion.</summary>
    public const string AfterLastDay = "late_transfer_after_last_day";

    /// <summary>The opening journal's period is not open: the line waits for a period decision; nothing is recorded.</summary>
    public const string PeriodDecisionPending = "late_transfer_period_decision_pending";

    /// <summary>
    /// ASSUMPTION-GECDEVIR-6: the batch counts as late at apply time (its approval raced the opening journal) but carries no
    /// decision reason; nothing is recorded until an approver supplies the reason (the continuation decision with a reason).
    /// </summary>
    public const string ReasonRequired = "late_transfer_reason_required";

    /// <summary>The gate or the last day could not be read when the line was about to be recorded.</summary>
    public const string Unavailable = "late_transfer_unavailable";

    /// <summary>The document is already in the opening in full: a late line brings nothing more.</summary>
    public const string DocumentAlreadyInOpening = "document_already_in_opening";

    /// <summary>The missing part of this document was already brought once by a late line.</summary>
    public const string DocumentAlreadyCompleted = "document_already_completed";

    /// <summary>
    /// The amount to add is above document − paid before the cutoff − opening open amount. A corrected new total is not an
    /// amount to add: it is a correction of the opening amount (a separate path, not available yet).
    /// </summary>
    public const string CompletionAboveMissing = "completion_above_missing";

    /// <summary>A completion line carries no paid-before-cutoff declaration (never assumed 0).</summary>
    public const string CompletionPaidRequired = "completion_paid_declaration_required";

    /// <summary>The paid-before-cutoff declaration is not an exact non-negative amount.</summary>
    public const string CompletionPaidInvalid = "completion_paid_declaration_invalid";

    /// <summary>A completion line carries no evidence text for its declaration.</summary>
    public const string CompletionEvidenceRequired = "completion_evidence_required";

    /// <summary>Paid before the cutoff plus the opening open amount is above the document amount: the declaration cannot hold.</summary>
    public const string CompletionDeclarationAboveDocument = "completion_declaration_above_document";

    /// <summary>The declaration columns are filled on a line that does not complete a document already in the opening.</summary>
    public const string CompletionDeclarationNotAllowed = "completion_declaration_not_allowed";

    /// <summary>
    /// Warning on every accepted completion: the opening record implies another paid amount (document − opening open amount)
    /// than the one declared; the approver acknowledges it line by line.
    /// </summary>
    public const string CompletionPaidDiffersFromOpening = "completion_paid_differs_from_opening";

    /// <summary>The late line names the same document with another document amount or currency.</summary>
    public const string CompletionMismatch = "completion_document_mismatch";
}

/// <summary>What the opening screens show: whether a new batch is a late one, its last day and the period state.</summary>
public sealed record FinanceOpeningLateTransferViewV1(string Outcome, bool Late, DateOnly? LastDay, bool? PeriodOpen,
    DateOnly? OpeningDate);

public static class FinanceOpeningLateTransferHttpV1
{
    public const string Path = "/api/v1/finance/opening-late-transfer";
    public const string Unavailable = "opening_late_transfer_unavailable";
}

/// <summary>
/// Reads the late-transfer state for the screens: <c>finance.opening-balances.propose</c> (preparer) or
/// <c>finance.opening-balances.approve</c> (approver). Unreadable gate or last day answers the outcome, never a guess.
/// </summary>
public interface IFinanceOpeningLateTransferServiceV1
{
    Task<FinanceOpeningLateTransferViewV1> ReadAsync(bool forDecision, CancellationToken cancellationToken);
}

public sealed class FinanceOpeningLateTransferException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
