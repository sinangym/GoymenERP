using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D310: the ledger day of opening records. A normal opening line is dated in the party ledger on the
/// opening cut-off day. Once the opening voucher of its currency is approved, or the cut-off month is not open, a line that
/// is still not recorded waits: the preparer (<c>finance.opening-balances.propose</c>) proposes a ledger day with a reason
/// and states that the amount is not already in the opening, and a different person
/// (<c>finance.opening-balances.approve</c>) approves it. The day is never derived from the approval instant. Every line has its own
/// decision: the last day for late opening documents opens no batch-wide way before it and closes none after
/// it; it is pinned on the decision, so that the approver sees whether the line came after it. The month is
/// checked when it is proposed, approved and written; when it has closed meanwhile the line waits for a new proposal and
/// the earlier decision stays as it is. Nothing here records money or creates a voucher.
/// </summary>
public static class FinanceOpeningLateLedgerFormatV1
{
    public const string OpenItems = "openItems";
    public const string Instruments = "instruments";

    public const string Proposed = "Proposed";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    public const int ReasonMaximumLength = 1000;

    /// <summary>The most waiting lines one read lists.</summary>
    public const int MaximumLines = 1000;
}

/// <summary>The codes an opening batch line waits with; the same in both opening batches.</summary>
public static class FinanceOpeningLedgerDayCodesV1
{
    /// <summary>The opening voucher of the currency is approved: the line needs an approved late ledger day.</summary>
    public const string DecisionRequired = "opening_ledger_decision_required";

    /// <summary>The accounting period of the ledger day (the cut-off day, or the approved late day) is not open.</summary>
    public const string PeriodNotOpen = "opening_ledger_period_not_open";

    /// <summary>The opening cut-off moved to or after the approved late ledger day.</summary>
    public const string DayNotAfterCutoff = "opening_ledger_day_not_after_cutoff";
}

public static class FinanceOpeningLateLedgerCodesV1
{
    public const string ValidationFailed = "opening_late_ledger_validation_failed";
    public const string ReasonRequired = "opening_late_ledger_reason_required";

    /// <summary>The preparer did not state that the amount is not already in the approved opening.</summary>
    public const string StatementRequired = "opening_late_ledger_statement_required";

    public const string NotFound = "opening_late_ledger_not_found";
    public const string VersionConflict = "opening_late_ledger_version_conflict";
    public const string IdempotencyConflict = "opening_late_ledger_idempotency_conflict";
    public const string AlreadyProposed = "opening_late_ledger_already_proposed";
    public const string AlreadyDecided = "opening_late_ledger_already_decided";
    public const string SelfDecision = "opening_late_ledger_self_decision";

    /// <summary>The person who prepared the opening batch cannot decide the late day of its lines either.</summary>
    public const string PreparerDecision = "opening_late_ledger_preparer_decision";

    /// <summary>The content changed after the proposal, or the line no longer waits; the proposal can only be rejected.</summary>
    public const string BatchChanged = "opening_late_ledger_batch_changed";

    /// <summary>The line is not a pending line of the batch.</summary>
    public const string LinesInvalid = "opening_late_ledger_lines_invalid";

    /// <summary>The line does not wait for a late ledger day (it can be recorded normally).</summary>
    public const string NotNeeded = "opening_late_ledger_not_needed";

    public const string PeriodNotOpen = "opening_late_ledger_period_not_open";

    /// <summary>No last day for late opening documents is configured (Settings): it cannot be told what the decision stands on.</summary>
    public const string DeadlineNotConfigured = "opening_late_ledger_deadline_not_configured";

    /// <summary>The day is not after the opening cut-off, or it is in the future (Europe/Istanbul business day).</summary>
    public const string DayInvalid = "opening_late_ledger_day_invalid";

    public const string OwnerUnavailable = "opening_late_ledger_owner_unavailable";
}

/// <param name="AppliedLastDay">The last day for late opening documents as it stood at the proposal; the approver sees this day
/// beside the proposal's own day, and a later change of the setting changes nothing here.</param>
/// <param name="AppliedLastDayVersion">The version of the setting that day was read from; 0 is the agreed default.</param>
/// <param name="LineNumber">The only line the decision covers; every other line of the batch needs its own decision.</param>
/// <param name="ContentSha256">The batch's content as it stood at the proposal.</param>
/// <param name="BatchVersion">The batch's version the proposer read; writing another line of the batch raises it.</param>
public sealed record FinanceOpeningLateLedgerDecisionV1(Guid Id, string BatchKind, Guid BatchId, int Sequence, DateOnly LedgerOn,
    string Reason, bool NotInOpening, string Status, string ProposedBy, DateTimeOffset ProposedAtUtc, string? DecidedBy,
    DateTimeOffset? DecidedAtUtc, string? DecisionReason, long Version, DateOnly AppliedLastDay,
    long AppliedLastDayVersion, int LineNumber, string ContentSha256, long BatchVersion);

/// <summary>Where today stands against the last day for late opening documents (Settings). A late day can be proposed when it is
/// <see cref="Open"/> or <see cref="Passed"/>.</summary>
public static class FinanceOpeningLateLedgerDeadlineStatesV1
{
    public const string Open = "Open";
    public const string Passed = "Passed";
    public const string NotConfigured = "NotConfigured";
    public const string Unavailable = "Unavailable";
}

/// <summary>A pending line that is not recorded because it waits for a ledger day, with the code it waits with.</summary>
public sealed record FinanceOpeningLateLedgerWaitingLineV1(int LineNumber, string DocumentNumber, string PartyCode, string PartyName,
    string Amount, string CurrencyCode, string ReasonCode);

/// <param name="Items">Every decision of the batch, by line number, oldest first.</param>
/// <param name="DeadlineState">One of <see cref="FinanceOpeningLateLedgerDeadlineStatesV1"/>.</param>
/// <param name="LastDay">The current last day; null when it is not configured or could not be read.</param>
/// <param name="WaitingLines">The first <see cref="FinanceOpeningLateLedgerFormatV1.MaximumLines"/> waiting lines, by line number.</param>
/// <param name="WaitingTotal">How many lines wait in all.</param>
public sealed record FinanceOpeningLateLedgerDecisionsV1(string BatchKind, Guid BatchId, long BatchVersion, string ContentSha256,
    IReadOnlyList<FinanceOpeningLateLedgerDecisionV1> Items, string DeadlineState, DateOnly? LastDay,
    IReadOnlyList<FinanceOpeningLateLedgerWaitingLineV1> WaitingLines, int WaitingTotal);

/// <summary>An approved opening batch of which at least one line waits for a ledger day.</summary>
/// <param name="WaitingLines">How many of its lines wait.</param>
/// <param name="OpenProposals">How many of those have a proposal that waits for the approver.</param>
public sealed record FinanceOpeningLateLedgerQueueItemV1(string BatchKind, Guid BatchId, string FileName, int LineCount, int WaitingLines,
    int OpenProposals, string SubmittedBy, DateTimeOffset SubmittedAtUtc, DateTimeOffset ApprovedAtUtc);

/// <param name="Items">The latest approved first, at most <see cref="MaximumItems"/>.</param>
/// <param name="Total">How many batches have a waiting line in all.</param>
public sealed record FinanceOpeningLateLedgerQueueV1(IReadOnlyList<FinanceOpeningLateLedgerQueueItemV1> Items, int Total)
{
    public const int MaximumItems = 50;
}

/// <summary>Who took a line out of an approved opening batch, when and why; the line is never recorded.</summary>
public sealed record FinanceOpeningLineExclusionV1(string Reason, string ExcludedBy, DateTimeOffset ExcludedAtUtc);

public sealed record FinanceOpeningLateLedgerResultV1(FinanceOpeningLateLedgerDecisionV1 Decision, bool Replayed,
    string? OriginalCorrelationId);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProposeFinanceOpeningLateLedgerV1(
    [property: JsonRequired] string BatchKind,
    [property: JsonRequired] Guid BatchId,
    [property: JsonRequired] long ExpectedBatchVersion,
    [property: JsonRequired] string ContentSha256,
    [property: JsonRequired] int LineNumber,
    [property: JsonRequired] DateOnly LedgerOn,
    [property: JsonRequired] string Reason,
    [property: JsonRequired] bool NotInOpening);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideFinanceOpeningLateLedgerV1(
    [property: JsonRequired] bool Approve,
    [property: JsonRequired] long ExpectedVersion,
    string? Reason);

public interface IFinanceOpeningLateLedgerServiceV1
{
    Task<FinanceOpeningLateLedgerResultV1> ProposeAsync(ProposeFinanceOpeningLateLedgerV1 request, FinanceContext context,
        CommandMetadata metadata, CancellationToken cancellationToken);

    /// <summary>
    /// Records the decision only. The approver then continues the batch with its own approve decision at the approved version,
    /// as after any stopped application.
    /// </summary>
    Task<FinanceOpeningLateLedgerResultV1> DecideAsync(Guid decisionId, DecideFinanceOpeningLateLedgerV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken);

    Task<FinanceOpeningLateLedgerDecisionsV1> ListAsync(string batchKind, Guid batchId, bool forDecision,
        CancellationToken cancellationToken);

    /// <summary>The approved batches of both kinds with a waiting line, for a person who may propose (whoever prepared them).</summary>
    Task<FinanceOpeningLateLedgerQueueV1> ListWaitingBatchesAsync(CancellationToken cancellationToken);
}

public sealed class FinanceOpeningLateLedgerException(int status, string code, Exception? innerException = null)
    : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public static class FinanceOpeningLateLedgerHttpCodesV1
{
    public const string Path = "/api/v1/finance/opening-late-ledger-days";

    public static IReadOnlyList<string> Status400Codes { get; } =
    [
        FinanceOpeningLateLedgerCodesV1.ReasonRequired, FinanceOpeningLateLedgerCodesV1.StatementRequired,
        FinanceOpeningLateLedgerCodesV1.ValidationFailed,
    ];

    public static IReadOnlyList<string> Status404Codes { get; } = [FinanceOpeningLateLedgerCodesV1.NotFound];

    public static IReadOnlyList<string> Status409Codes { get; } =
    [
        FinanceOpeningLateLedgerCodesV1.AlreadyDecided, FinanceOpeningLateLedgerCodesV1.AlreadyProposed,
        FinanceOpeningLateLedgerCodesV1.BatchChanged, FinanceOpeningLateLedgerCodesV1.DeadlineNotConfigured,
        FinanceOpeningLateLedgerCodesV1.IdempotencyConflict, FinanceOpeningLateLedgerCodesV1.NotNeeded,
        FinanceOpeningLateLedgerCodesV1.PeriodNotOpen, FinanceOpeningLateLedgerCodesV1.PreparerDecision,
        FinanceOpeningLateLedgerCodesV1.SelfDecision, FinanceOpeningLateLedgerCodesV1.VersionConflict,
    ];

    public static IReadOnlyList<string> Status422Codes { get; } =
        [FinanceOpeningLateLedgerCodesV1.DayInvalid, FinanceOpeningLateLedgerCodesV1.LinesInvalid];

    public static IReadOnlyList<string> Status503Codes { get; } = [FinanceOpeningLateLedgerCodesV1.OwnerUnavailable];
}

/// <summary>
/// Whether the accounting month of an opening line's ledger day is open, closed or unreadable; nothing else about the month
/// is answered. The caller needs their own opening-balance permission, not <c>accounting.periods.read</c>: a person allowed
/// to prepare or approve opening lines learns only that a day can or cannot be used. It is read in the caller's SERIALIZABLE
/// transaction, so the month cannot close before that transaction ends. Unavailable only when it could not be read.
/// </summary>
public interface IFinanceOpeningLedgerPeriodPortV1
{
    Task<RecordPeriodAnswer> ReadAsync(FinanceContext context, DateOnly ledgerDay, CancellationToken cancellationToken);
}
