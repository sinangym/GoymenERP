using System.Text.Json.Serialization;
namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// S02: the bank transaction confirmation of one bank leg of a
/// Finance source (receipt, payment, transfer leg, credit movement, cheque collection or payment). The person who records the
/// source enters the bank's transaction / slip number (and the line number of a bulk slip) with the bank date; ANOTHER person
/// confirms "I saw it on the bank account". Only a confirmed record lets the source's final step claim the bank transaction
/// (BankTransactionClaims stays the single duplicate lock). A payment instruction approval is never a bank confirmation.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceBankConfirmationStatusV1>))]
public enum FinanceBankConfirmationStatusV1 { Recorded = 1, Confirmed = 2, Rejected = 3 }

/// <summary>
/// A new confirmation of one bank leg. <c>ReferenceNo</c>: the bank's transaction / slip number as printed (normalised by the
/// server: trimmed, upper case, inner spaces removed). <c>LineNo</c>: the line of a bulk slip, or null for a single slip.
/// <c>TransactionOn</c>: the bank date; it must equal the source's own date (the facts are the source's, never typed here).
/// <c>RequestReuse</c>: the recorder says the bank used this number again; the record then waits for ANOTHER person to open it
/// with a reason (<see cref="ReopenFinanceBankConfirmationForReuseV1"/>) before anyone may confirm it.
/// </summary>
/// <remarks>
/// <c>SimilarReason</c> (FNS-D291): when another standing record on the account has
/// the same number on another bulk line, or a look-alike number (FNS-D291), with the same amount and direction, the
/// recorder must give a reason (409 <c>finance_bank_confirmation_similar_reason_required</c> without one); the confirmer sees it
/// with the other record. With another amount or direction nothing is asked (the look-alike is only shown).
/// </remarks>
public sealed record RecordFinanceBankConfirmationV1(Guid ConfirmationId, FinanceBankSourceV1 SourceKind, Guid SourceId,
    Guid BankAccountId, string ReferenceNo, int? LineNo, DateOnly TransactionOn, bool RequestReuse = false,
    string? Amount = null, FinanceBankDirectionV1? Direction = null, string? SimilarReason = null);

/// <summary>The confirmer's decision: "seen on the bank account" (approve) or a rejection with a reason.</summary>
public sealed record DecideFinanceBankConfirmationV1(Guid ConfirmationId, string ExpectedVersion, bool Confirm, string? Reason);

/// <summary>
/// The single exception: the bank really used the same number again. A second person (not the recorder)
/// opens the recorded confirmation for reuse with a mandatory reason; it is marked as a reuse everywhere it is shown.
/// </summary>
public sealed record ReopenFinanceBankConfirmationForReuseV1(Guid ConfirmationId, string ExpectedVersion, string Reason);

/// <summary>
/// inceleme: a CONFIRMED number whose source never took its bank effect (e.g. a virman that was never completed) is revoked by
/// another person than the one who entered it, with a reason. The record becomes rejected and frees the number; who confirmed it,
/// who revoked it and why stay on the record and in the audit trail.
/// </summary>
public sealed record RevokeFinanceBankConfirmationV1(Guid ConfirmationId, string ExpectedVersion, string Reason);

/// <summary>An earlier record of the same number on the same bank account, shown to the confirmer (S02 extra item 1).</summary>
public sealed record FinanceBankConfirmationEarlierUseV1(Guid ConfirmationId, FinanceBankSourceV1 SourceKind, Guid SourceId, int? LineNo,
    DateOnly TransactionOn, string Amount, FinanceBankDirectionV1 Direction, FinanceBankConfirmationStatusV1 Status, bool ReuseOpened);

/// <summary>
/// inceleme: another record on the same bank account whose number differs only in separators or leading zeros (DEK-500,
/// DEK500, 0DEK-500). Never refused on the look-alike alone: the confirmer sees it and decides (FNS-D291); with the same amount and direction the recorder gives a reason first (FNS-D291).
/// </summary>
public sealed record FinanceBankConfirmationSimilarUseV1(Guid ConfirmationId, string ReferenceNo, FinanceBankSourceV1 SourceKind,
    Guid SourceId, int? LineNo, DateOnly TransactionOn, string Amount, FinanceBankDirectionV1 Direction, FinanceBankConfirmationStatusV1 Status);

/// <summary>
/// One confirmation as the screens show it. The facts (account, currency, amount, date, direction) are the source's, frozen when
/// the number was entered. <c>Stale</c>: the source's current facts no longer equal the frozen ones, so the confirmation proves
/// nothing (a new one is needed). <c>EarlierUses</c>: every other record of the same number on the account (every line).
/// <c>UseSequence</c>: 0 for the ordinary use, 1, 2, ... for the bank's reuses. <c>SimilarUses</c>: look-alike numbers (inceleme
/// P2-1). <c>RevokedBy</c>/<c>RevokedAtUtc</c>: a confirmation revoked after it was confirmed.
/// </summary>
public sealed record FinanceBankConfirmationViewV1(Guid Id, string Version, FinanceBankSourceV1 SourceKind, Guid SourceId,
    Guid BankAccountId, Guid CurrencyId, string Amount, DateOnly TransactionOn, FinanceBankDirectionV1 Direction, string ReferenceNo,
    int? LineNo, FinanceBankConfirmationStatusV1 Status, bool ReuseOpened, string? ReuseReason, string? ReuseOpenedBy,
    string RecordedBy, DateTimeOffset RecordedAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? RejectionReason,
    bool Stale, IReadOnlyList<FinanceBankConfirmationEarlierUseV1> EarlierUses, int UseSequence,
    IReadOnlyList<FinanceBankConfirmationSimilarUseV1> SimilarUses, string? RevokedBy, DateTimeOffset? RevokedAtUtc, string? SimilarReason,
    bool SourcePending);

public sealed record FinanceBankConfirmationResultV1(CommandOutcome Outcome, FinanceBankConfirmationViewV1? Resource, string? Code,
    bool Replayed = false, string? OriginalCorrelationId = null);

public sealed record FinanceBankConfirmationReadResultV1<T>(ReadOutcome Outcome, T? Value);

/// <summary>Why a confirmed bank number is in the "eşleşmeyen" list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceBankReconciliationReasonV1>))]
public enum FinanceBankReconciliationReasonV1 { NotOnStatement = 1, FactsDiffer = 2 }

/// <summary>
/// A confirmed number the parsed statement does not show (or shows with another date, amount or direction). <c>StatementLine</c>
/// (S02 P3-c review): for <c>FactsDiffer</c>, the statement line of the number this record explains, with its own date, amount and
/// direction, so both sides of the difference are shown (that line is never listed as missing); null for <c>NotOnStatement</c>.
/// </summary>
public sealed record FinanceBankReconciliationUnmatchedV1(Guid ConfirmationId, FinanceBankSourceV1 SourceKind, Guid SourceId,
    string ReferenceNo, int? LineNo, DateOnly TransactionOn, string Amount, FinanceBankDirectionV1 Direction,
    FinanceBankReconciliationReasonV1 Reason, FinanceBankReconciliationStatementLineV1? StatementLine);

/// <summary>S02 P3-c review: the statement line shown beside a "facts differ" record.</summary>
public sealed record FinanceBankReconciliationStatementLineV1(Guid StatementLineId, Guid ImportId, int LineNumber, DateOnly TransactionOn,
    FinanceBankDirectionV1 Direction, string Amount);

/// <summary>
/// A parsed statement line no standing number answers ("eksik": not entered in the ERP). inceleme (1:1): a line answers one record, so
/// a second line of an entered number is missing too, unless a record of that number with other facts is already listed as unmatched.
/// </summary>
public sealed record FinanceBankReconciliationMissingV1(Guid StatementLineId, Guid ImportId, int LineNumber, DateOnly TransactionOn,
    FinanceBankDirectionV1 Direction, string Amount, string Reference);

/// <summary>
/// S02 condition 4 report: a number entered for a bank movement of the range and still waiting for another person's confirmation
/// (no final financial effect yet, FNS-D240 (4)); listed under its own heading, apart from the unmatched ones.
/// <para>S02 P3-c review: <c>StatementLine</c> is the statement line the waiting record holds (null when none), shown beside it;
/// <c>FactsDiffer</c> says the line's date, amount or direction is not the record's (always false without a line). A waiting record of
/// another day that holds a line of the range is listed too, so the line is never hidden.</para>
/// </summary>
public sealed record FinanceBankReconciliationPendingV1(Guid ConfirmationId, FinanceBankSourceV1 SourceKind, Guid SourceId,
    string ReferenceNo, int? LineNo, DateOnly TransactionOn, string Amount, FinanceBankDirectionV1 Direction, string RecordedBy,
    FinanceBankReconciliationStatementLineV1? StatementLine, bool FactsDiffer);

/// <summary>inceleme: why a parsed statement line could not be compared.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceBankReconciliationUncheckedReasonV1>))]
public enum FinanceBankReconciliationUncheckedReasonV1 { NoReference = 1, InvalidReference = 2 }

/// <summary>
/// inceleme: a parsed statement line of the range that could not be compared ("kontrol edilemedi"): no reference, or one the
/// number rules cannot read (non-ASCII, too long, other characters). Listed and counted, never silently left out.
/// </summary>
public sealed record FinanceBankReconciliationUncheckedV1(Guid StatementLineId, Guid ImportId, int LineNumber, DateOnly TransactionOn,
    FinanceBankDirectionV1 Direction, string Amount, string? Reference, FinanceBankReconciliationUncheckedReasonV1 Reason);

/// <summary>A number seen more than once: on several statement lines, or on several standing records (the bank's reuse).</summary>
public sealed record FinanceBankReconciliationDuplicateV1(string ReferenceNo, int StatementLineCount, int ConfirmationCount);

/// <summary>
/// S02 item 4: the day's (or a short range's) reconciliation of one bank account between its confirmed bank numbers and its parsed
/// statement lines. Read only; it changes nothing and matches nothing.
/// </summary>
public sealed record FinanceBankReconciliationV1(Guid BankAccountId, DateOnly From, DateOnly To,
    IReadOnlyList<FinanceBankReconciliationUnmatchedV1> Unmatched, IReadOnlyList<FinanceBankReconciliationMissingV1> Missing,
    IReadOnlyList<FinanceBankReconciliationDuplicateV1> Duplicates, IReadOnlyList<FinanceBankReconciliationPendingV1> Pending,
    IReadOnlyList<FinanceBankReconciliationUncheckedV1> Unchecked, int UncheckedCount,
    IReadOnlyList<FinanceBankReconciliationWithoutRecordV1> WithoutRecord, IReadOnlyList<FinanceBankReconciliationOtherDayV1> OtherDay);

/// <summary>
/// inceleme S02 P3-3: a parsed statement line of the range whose number was confirmed for another day ("başka günün teyidi"). It is
/// neither missing nor matched: both dates (and the record's amount and direction) are shown so a person can see whether the bank
/// booked it on another day or the number was entered on the wrong day. Read only.
/// </summary>
public sealed record FinanceBankReconciliationOtherDayV1(Guid StatementLineId, Guid ImportId, int LineNumber, DateOnly TransactionOn,
    FinanceBankDirectionV1 Direction, string Amount, string Reference, Guid ConfirmationId, DateOnly ConfirmedOn,
    FinanceBankDirectionV1 ConfirmedDirection, string ConfirmedAmount);

/// <summary>
/// proje kuralı (23 December 2026, with the virman decision (b)): a number of the range confirmed by another person whose source
/// has not recorded its bank movement with it ("kaydı olmayan teyit"; e.g. a virman whose record was never committed). It is
/// revoked by another person than its recorder or used by its source; it never moves money by itself.
/// </summary>
public sealed record FinanceBankReconciliationWithoutRecordV1(Guid ConfirmationId, FinanceBankSourceV1 SourceKind, Guid SourceId,
    string ReferenceNo, int? LineNo, DateOnly TransactionOn, string Amount, FinanceBankDirectionV1 Direction, string ConfirmedBy,
    bool SourcePending);

/// <summary>Typed refusal codes of the confirmation commands.</summary>
public static class FinanceBankConfirmationCodesV1
{
    public const string RequestInvalid = "finance_bank_confirmation_request_invalid";
    public const string SourceNotFound = "finance_bank_confirmation_source_not_found";
    public const string SourceNotBank = "finance_bank_confirmation_source_not_bank";
    public const string SourceFinal = "finance_bank_confirmation_source_already_final";
    public const string DateMismatch = "finance_bank_confirmation_date_mismatch";
    public const string LegOpen = "finance_bank_confirmation_leg_open";
    /// <summary>The number is already used on this bank account (any date, amount, direction, kind or module).</summary>
    public const string NumberUsed = "finance_bank_confirmation_number_used";
    /// <summary>The bank's reuse is refused while another record of the number still has a live (not reversed) source.</summary>
    public const string NumberLive = "finance_bank_confirmation_number_live";
    /// <summary>The same number with and without a line number (S02 extra item 1): refused, only the reuse exception opens it.</summary>
    public const string LineMismatch = "finance_bank_confirmation_line_mismatch";
    public const string StateInvalid = "finance_bank_confirmation_state_invalid";
    public const string ActorExcluded = "finance_bank_confirmation_actor_excluded";
    public const string ReasonRequired = "finance_bank_confirmation_reason_required";
    public const string Stale = "finance_bank_confirmation_source_changed";
    public const string NotFound = "finance_bank_confirmation_not_found";
    /// <summary>inceleme: a reuse is asked only for a number with an earlier confirmed use; a fresh number is entered plainly.</summary>
    public const string ReuseNotNeeded = "finance_bank_confirmation_reuse_not_needed";
    /// <summary>inceleme: the source already took its bank effect with this number; the confirmation is not revoked.</summary>
    public const string RevokeFinal = "finance_bank_confirmation_revoke_source_final";
    /// <summary>FNS-D291: the same number on another line or a look-alike, same amount and direction: give a reason (409).</summary>
    public const string SimilarReasonRequired = "finance_bank_confirmation_similar_reason_required";
    public const string Unavailable = "finance_bank_confirmation_unavailable";
}

/// <summary>
/// The bank confirmation owner (S02). Every command: the source kind's own permission (record side to enter the number, approve
/// side to decide; no new permission name), expected version, Idempotency-Key, SERIALIZABLE, one audit event per change.
/// </summary>
public interface IFinanceBankConfirmationServiceV1
{
    Task<FinanceBankConfirmationResultV1> RecordAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceBankConfirmationV1 request, CancellationToken cancellationToken);

    Task<FinanceBankConfirmationResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceBankConfirmationV1 request, CancellationToken cancellationToken);

    Task<FinanceBankConfirmationResultV1> ReopenForReuseAsync(FinanceContext context, CommandMetadata metadata,
        ReopenFinanceBankConfirmationForReuseV1 request, CancellationToken cancellationToken);

    Task<FinanceBankConfirmationResultV1> RevokeAsync(FinanceContext context, CommandMetadata metadata,
        RevokeFinanceBankConfirmationV1 request, CancellationToken cancellationToken);

    Task<FinanceBankConfirmationReadResultV1<FinanceBankReconciliationV1>> ReconcileAsync(FinanceContext context, Guid bankAccountId,
        DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<FinanceBankConfirmationReadResultV1<IReadOnlyList<FinanceBankConfirmationViewV1>>> ListAsync(FinanceContext context,
        FinanceBankSourceV1? sourceKind, Guid? sourceId, CancellationToken cancellationToken);
}
