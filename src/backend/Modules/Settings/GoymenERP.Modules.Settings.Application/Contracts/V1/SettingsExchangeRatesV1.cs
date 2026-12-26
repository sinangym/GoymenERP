using System.Security.Cryptography;
using System.Text;

namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// DEC-FIN-010 / OPEN-012 (partial) exchange-rate record names. Registered, NOT granted: no role, seed or user receives them
/// here (a human grant gate). Company-wide only. Not Critical.
/// </summary>
public static class SettingsExchangeRatePermissionManifestV1
{
    /// <summary>Read the company's rate record (day, TCMB bulletin status, half-day status, rates) and a rate-day resolution.</summary>
    public const string Read = "settings.exchange-rates.read";

    /// <summary>
    /// SAT-D169 / SAT-D188: the reasoned manual rate correction. Intended holders: Muhasebe, Muhasebe Müdürü, Genel Müdür and
    /// Admin (EK28); the grant is a human gate. The correction's size limit is open (OPEN-012).
    /// </summary>
    public const string Correct = "settings.exchange-rates.correct";

    /// <summary>
    /// Running the import from the configured official sources for a day range. The sources are disabled by default; enabling
    /// the outbound connection in any environment is a human gate (KUR_GUNU, EK24).
    /// </summary>
    public const string Import = "settings.exchange-rates.import";

    /// <summary>
    /// EK31 SAT-D198: marking a day full or half day with a reason when the automatic official source could not determine it.
    /// Intended holders: Muhasebe, Muhasebe Müdürü, Genel Müdür, Admin; the grant is a human gate.
    /// </summary>
    public const string MarkHalfDay = "settings.exchange-rates.half-day.mark";

    /// <summary>
    /// The independent second approval of a manually entered or changed rate. The name alone decides nothing: the caller must
    /// also be the person the approval duties require for that rate (<see cref="ExchangeRateApprovalRuleV1"/>).
    /// </summary>
    public const string Approve = "settings.exchange-rates.approve";

    /// <summary>Read and publish who holds the exchange-rate approval duties of the company.</summary>
    public const string ApprovalDutiesManage = "settings.exchange-rates.approval-duties.manage";

    /// <summary>FNS-D298: start the first setup, or the recovery, of the approval duties; it takes effect only when somebody else approves it.</summary>
    public const string ApprovalDutiesSetupStart = "settings.exchange-rates.approval-duties.setup-start";

    /// <summary>FNS-D298: decide a started setup or recovery; never one's own and never one that names the decider.</summary>
    public const string ApprovalDutiesSetupApprove = "settings.exchange-rates.approval-duties.setup-approve";
}

public static class ExchangeRateProblemCodesV1
{
    public const string RequestInvalid = "exchange_rate_request_invalid";
    public const string CommandMetadataInvalid = "exchange_rate_command_metadata_invalid";
    public const string ReasonRequired = "exchange_rate_reason_required";
    public const string ReasonTooLong = "exchange_rate_reason_too_long";
    public const string IdempotencyConflict = "exchange_rate_idempotency_conflict";
    public const string VersionConflict = "exchange_rate_version_conflict";

    /// <summary>SAT-D55 / KUR_GUNU: a manual rate is only a value change on a day TCMB officially published.</summary>
    public const string DayNotPublished = "exchange_rate_day_not_published";

    /// <summary>SAT-D198: the automatic source already gave the day a definite half-day answer; a manual mark never overrides it.</summary>
    public const string HalfDayDetermined = "exchange_rate_half_day_determined";

    /// <summary>SAT-D198: a manual half-day mark is only for today or a past day; a future day waits for the automatic source.</summary>
    public const string MarkFutureDay = "exchange_rate_mark_future_day";

    /// <summary>Re-verification reopens only a day whose official bulletin answer is final (Published / NoBulletin).</summary>
    public const string DayNotFinal = "exchange_rate_day_not_final";

    /// <summary>A rate with more decimals or digits than the record stores (a storage limit, never rounded).</summary>
    public const string ValueDoesNotFit = "exchange_rate_value_does_not_fit";

    /// <summary>
    /// The official bulletin source is not enabled in this environment (the default; enabling it is a human gate). Internal only
    /// (service answer, logs and service tests): like every 503, the platform writes it on the wire as the code-less
    /// <c>service_unavailable</c>, so it is not part of the OpenAPI contract; the list read's <c>bulletinSourceEnabled</c> tells
    /// the screen why.
    /// </summary>
    public const string SourceDisabled = "exchange_rate_source_disabled";

    /// <summary>The record is not the latest undecided manual rate of its day and currency.</summary>
    public const string ApprovalNotPending = "exchange_rate_approval_not_pending";

    /// <summary>The company has not published who gives the second approval; the manual rate stays unused.</summary>
    public const string ApprovalDutiesNotDefined = "exchange_rate_approval_duties_not_defined";

    /// <summary>Every person of the approval duties entered or changed this rate; the manual rate stays unused.</summary>
    public const string NoIndependentApprover = "exchange_rate_no_independent_approver";

    /// <summary>The caller is not the person whose independent approval this rate needs.</summary>
    public const string ApproverNotEligible = "exchange_rate_approver_not_eligible";

    /// <summary>A person named in the approval duties is not an active member of the company.</summary>
    public const string ApprovalPersonNotActive = "exchange_rate_approval_person_not_active";

    /// <summary>The duties are set up and the general duty's person can still act, so neither the first setup nor a recovery is open.</summary>
    public const string DutiesSetupNotOpen = "exchange_rate_duties_setup_not_open";

    /// <summary>A started setup or recovery still waits for its decision.</summary>
    public const string DutiesSetupPending = "exchange_rate_duties_setup_pending";

    /// <summary>The setup or recovery is unknown or already decided.</summary>
    public const string DutiesSetupNotPending = "exchange_rate_duties_setup_not_pending";

    /// <summary>The decider started this setup or is named in it.</summary>
    public const string DutiesSetupNotIndependent = "exchange_rate_duties_setup_not_independent";

    /// <summary>Only the general manager duty's permanent person changes the approval duties (KLN-D162).</summary>
    public const string DutiesPublisherNotEligible = "exchange_rate_duties_publisher_not_eligible";

    /// <summary>The publisher of the duties may not take the finance duty.</summary>
    public const string DutiesSelfAppointment = "exchange_rate_duties_self_appointment";

    /// <summary>A temporary assignment needs permanent duties to return to and a last day that has not passed.</summary>
    public const string DutiesTemporaryInvalid = "exchange_rate_duties_temporary_invalid";

    /// <summary>
    /// A resolution answer, not an HTTP problem ("kur bekliyor"): the day has no official rate of the currency and its manual rate
    /// still waits for the independent second approval.
    /// </summary>
    public const string AwaitingApproval = "exchange_rate_awaiting_approval";

    public const string AccessDenied = "settings_access_denied";
    public const string ProviderUnavailable = "settings_provider_unavailable";
}

/// <summary>What the record knows about a day's TCMB bulletin (KUR_GUNU implementation note).</summary>
public static class ExchangeRateBulletinStatesV1
{
    /// <summary>TCMB published a bulletin: the day is a business day (SAT-D55).</summary>
    public const string Published = "Published";

    /// <summary>TCMB's own source definitely says there is no bulletin (e.g. the dated file does not exist).</summary>
    public const string NoBulletin = "NoBulletin";

    /// <summary>An attempt without a definite answer (network error, timeout, unexpected answer), or a day an authorized
    /// person asked to re-verify.</summary>
    public const string Unverified = "Unverified";

    /// <summary>
    /// TCMB answered "the dated file does not exist" (404) once. Not final: a 404 becomes <see cref="NoBulletin"/> only when it
    /// is seen again in a LATER run while a later bulletin exists (one transient 404 never turns a business day into a
    /// holiday), and never on a day TCMB ever published. The resolver treats it like <see cref="Unverified"/> (fail-closed).
    /// </summary>
    public const string NotFound = "NotFound";

    /// <summary>Nothing recorded for the day.</summary>
    public const string NotRecorded = "NotRecorded";

    /// <summary>The answers a bulletin source may give (a 404 is <see cref="NoBulletin"/> at the source; the record decides).</summary>
    public static bool IsRecordable(string? state) => state is Published or NoBulletin or Unverified;

    /// <summary>A final official answer: never asked again by an import, reopened only by an audited re-verification.</summary>
    public static bool IsFinal(string? state) => state is Published or NoBulletin;
}

/// <summary>What the record knows about whether a day is an arife or half day (SAT-D170/D171).</summary>
public static class ExchangeRateHalfDayStatesV1
{
    public const string FullDay = "FullDay";
    public const string HalfDay = "HalfDay";

    /// <summary>The source was asked and gave no definite answer, or nothing is recorded: the rate is "belirlenemedi".</summary>
    public const string Undetermined = "Undetermined";

    public static bool IsKnown(string? state) => state is FullDay or HalfDay or Undetermined;

    /// <summary>A definite answer (official or, SAT-D198, a manual mark).</summary>
    public static bool IsDefinite(string? state) => state is FullDay or HalfDay;
}

public static class ExchangeRateProvenancesV1
{
    public const string Official = "Official";
    public const string Manual = "Manual";
}

public static class ExchangeRateSourcesV1
{
    /// <summary>DEC-FIN-010: TCMB indicative forex selling rates; the only source admitted.</summary>
    public const string Tcmb = "Tcmb";
}

public static class ExchangeRateResolutionStatesV1
{
    public const string Resolved = "Resolved";
    public const string Unavailable = "Unavailable";
}

/// <summary>Storage and response bounds (technical limits, not business policy).</summary>
public static class ExchangeRateInputLimitsV1
{
    /// <summary>The reason column width shared with <c>ExchangeRateManualEntry.MaximumReasonLength</c>.</summary>
    public const int ReasonMaximumLength = 1000;

    /// <summary>The stored rate's decimals (decimal(28,10)); a bulletin line per 100 units normalised to one unit fits.</summary>
    public const int RateMaximumScale = 10;

    /// <summary>The stored rate's integer digits (decimal(28,10)).</summary>
    public const int RateMaximumIntegerDigits = 18;

    /// <summary>The most days one list read answers.</summary>
    public const int MaximumListDays = 62;

    /// <summary>The most days one import run asks the sources for.</summary>
    public const int MaximumImportDays = 31;
}

/// <summary>
/// The currency identity of an ISO 4217 code, by the documented Settings derivation (<see cref="SettingsCurrencyIdentitiesV1"/>):
/// UUIDv5 in namespace <c>9df84417-8c25-59c8-a67a-959ac880a890</c>, name <c>currency:&lt;CODE&gt;</c>. For TRY it is exactly
/// <see cref="SettingsCurrencyIdentitiesV1.TurkishLira"/> (pinned by a test). An identity is not a money profile: what a company
/// may use and at what scale is still its approved profile.
/// </summary>
public static class ExchangeRateCurrencyIdentitiesV1
{
    private static readonly Guid Namespace = Guid.Parse("9df84417-8c25-59c8-a67a-959ac880a890");

    public static bool IsIsoCode(string? code) => code is { Length: 3 } && code.All(char.IsAsciiLetterUpper);

    public static Guid ForIsoCode(string code)
    {
        if (!IsIsoCode(code))
        {
            throw new ArgumentException("Para birimi üç büyük harfli ISO 4217 kodu olmalıdır.", nameof(code));
        }

        var name = Encoding.UTF8.GetBytes("currency:" + code);
        var namespaceBytes = Namespace.ToByteArray(bigEndian: true);
        var hash = SHA1.HashData([.. namespaceBytes, .. name]);
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>The code behind an identity: the derivation has no inverse, so the 26³ possible codes are derived and compared; null when none fits.</summary>
    public static string? FindIsoCode(Guid currencyId) => Codes.Value.GetValueOrDefault(currencyId);

    private static readonly Lazy<Dictionary<Guid, string>> Codes = new(() => Enumerable.Range(0, 26 * 26 * 26)
        .Select(n => new string([(char)('A' + n / 676), (char)('A' + n / 26 % 26), (char)('A' + n % 26)])).ToDictionary(ForIsoCode));
}

/// <summary>One currency's rate on a day, as the record serves it (one source-currency unit in TRY).</summary>
public sealed record ExchangeRateValueViewV1(
    string CurrencyCode,
    string SellingRate,
    string Provenance,
    Guid RecordId,
    string RecordVersion);

/// <summary>One append-only record of a day: an official bulletin answer, a manual correction or a half-day answer.</summary>
public sealed record ExchangeRateRecordViewV1(
    Guid RecordId,
    string RecordVersion,
    string Kind,
    string Provenance,
    string State,
    IReadOnlyList<ExchangeRateLineV1> Rates,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? Reason,
    string? SourceReference,
    string? ApprovalState = null,
    ExchangeRateApprovalViewV1? Approval = null);

/// <summary>Where a manual rate record stands in its independent second approval.</summary>
public static class ExchangeRateApprovalStatesV1
{
    /// <summary>The latest manual rate of its day and currency; nobody decided it yet. Never used.</summary>
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    /// <summary>A later manual rate replaced it before anybody decided it. Never used.</summary>
    public const string Superseded = "Superseded";

    public static bool IsDecision(string? value) => value is Approved or Rejected;
}

/// <summary>The immutable decision on a manual rate, with the rate it replaced (null: the day had no rate of the currency).</summary>
public sealed record ExchangeRateApprovalViewV1(
    string Decision,
    string Duty,
    string DutiesVersion,
    string DecidedBy,
    DateTimeOffset DecidedAtUtc,
    string? Reason,
    string? PreviousRate,
    string? PreviousProvenance);

/// <summary>
/// A manual rate that is not in use because its independent second approval is missing. <c>Situation</c> is one of
/// <see cref="ExchangeRateApprovalSituationsV1"/>; <c>CanDecide</c> says the caller is the person whose approval it needs.
/// </summary>
public sealed record ExchangeRatePendingApprovalViewV1(
    Guid RecordId,
    string CurrencyCode,
    string SellingRate,
    string? RateInForce,
    string? RateInForceProvenance,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? Reason,
    string Situation,
    string? RequiredDuty,
    bool CanDecide);

/// <summary>
/// FNS-D283: the day's latest manual full/half-day mark while its independent second approval is missing. Meanwhile the day is
/// "Undetermined" and so are the rates that need it. <c>PreviousState</c> is the mark approved before it ("Undetermined": none).
/// </summary>
public sealed record ExchangeRatePendingHalfDayViewV1(
    Guid RecordId,
    string PreviousState,
    string ProposedState,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? Reason,
    string Situation,
    string? RequiredDuty,
    bool CanDecide);

/// <summary>
/// One currency's rate of the rate day before and after the waiting mark (null: no rate) and their difference for one unit in TRY;
/// the amount of the counted open documents that take the day's rate and its TRY difference: amount × (proposed − previous), unrounded.
/// What cannot be calculated is null, never zero.
/// </summary>
public sealed record ExchangeRateHalfDayEffectLineV1(string CurrencyCode, string? PreviousRate, DateOnly? PreviousBulletinDate,
    string? ProposedRate, DateOnly? ProposedBulletinDate, string? UnitDifferenceTry, string? OpenAmount, string? DifferenceTry,
    IReadOnlyList<ExchangeRateHalfDayEffectAmountV1> Amounts);

/// <summary>One counted module's part of the line's amount and of its TRY difference; amounts are added, never netted.</summary>
public sealed record ExchangeRateHalfDayEffectAmountV1(string Module, string OpenAmount, string? DifferenceTry);

/// <summary>What the waiting mark would change; the amounts cover the counted modules only and the others are named, never left out.</summary>
public sealed record ExchangeRateHalfDayEffectViewV1(Guid CompanyId, DateOnly Date, string Version, Guid RecordId, string PreviousState,
    string ProposedState, IReadOnlyList<ExchangeRateHalfDayEffectLineV1> Lines, IReadOnlyList<string> CountedModules,
    IReadOnlyList<string> UncountedModules);

/// <summary>The modules whose documents may wait for a rate day's rate; one without an answer is named as not counted.</summary>
public static class ExchangeRateOpenAmountModulesV1
{
    public const string Sales = "Sales";
    public const string Purchasing = "Purchasing";
    public const string Finance = "Finance";
    public const string Inventory = "Inventory";
    public const string Manufacturing = "Manufacturing";
    public static IReadOnlyList<string> All { get; } = [Sales, Purchasing, Finance, Inventory, Manufacturing];
}

/// <summary>The amount per currency of a module's documents that will take the rate day's rate and have not stored one yet.</summary>
public sealed record ExchangeRateOpenAmountV1(Guid CurrencyId, decimal Amount);

/// <summary>An owner's open amounts for one rate day; null: the owner cannot answer now. Implemented by the documents' owner.</summary>
public interface IExchangeRateOpenAmountSourceV1
{
    string Module { get; }

    Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> ReadAsync(Guid companyId, DateOnly rateDay, CancellationToken cancellationToken);
}

public static class ExchangeRateRecordKindsV1
{
    public const string Bulletin = "Bulletin";
    public const string HalfDay = "HalfDay";
}

/// <summary>A day of the record: its current bulletin and half-day answers, the rates in force and every record behind them.</summary>
public sealed record ExchangeRateDayViewV1(
    DateOnly Date,
    string Version,
    string BulletinState,
    string HalfDayState,
    string? HalfDayProvenance,
    IReadOnlyList<ExchangeRateValueViewV1> Rates,
    IReadOnlyList<ExchangeRateRecordViewV1> Records,
    IReadOnlyList<ExchangeRatePendingApprovalViewV1> PendingApprovals,
    ExchangeRatePendingHalfDayViewV1? PendingHalfDay);

public sealed record ExchangeRateDayListV1(
    Guid CompanyId,
    DateOnly From,
    DateOnly To,
    bool BulletinSourceEnabled,
    bool HalfDaySourceEnabled,
    IReadOnlyList<ExchangeRateDayViewV1> Days);

/// <summary>A currency line: ISO 4217 code and the forex selling rate per ONE unit as exact decimal text.</summary>
public sealed record ExchangeRateLineV1(string CurrencyCode, string SellingRate);

/// <summary>SAT-D169: a reasoned manual rate for one currency on a day TCMB published (later documents only, SAT-D172).</summary>
public sealed record CorrectExchangeRateRequestV1(string? ExpectedVersion, string? CurrencyCode, string? SellingRate, string? Reason);

/// <summary>SAT-D198: a reasoned manual half-day mark (<c>FullDay</c> / <c>HalfDay</c>) for a day the automatic source left undetermined.</summary>
public sealed record MarkExchangeRateHalfDayRequestV1(string? ExpectedVersion, string? State, string? Reason);

/// <summary>Reopen a day's final official bulletin answer so the next import asks TCMB again (fail-closed until then).</summary>
public sealed record ReverifyExchangeRateDayRequestV1(string? ExpectedVersion, string? Reason);

/// <summary>
/// The independent second approval of one manual rate or manual full/half-day mark (FNS-D283): <c>Approved</c> or <c>Rejected</c>. A rejection needs a reason; the
/// expected version is the day's.
/// </summary>
public sealed record DecideExchangeRateRequestV1(string? ExpectedVersion, Guid? RecordId, string? Decision, string? Reason);

/// <summary>
/// Publish who holds the approval duties (all three are required; one person may hold several). With <c>TemporaryUntil</c> the assignment
/// is temporary: it holds up to and including that day (Europe/Istanbul), then the last permanent one is in force again by itself.
/// </summary>
public sealed record PublishExchangeRateApprovalDutiesRequestV1(string? ExpectedVersion, Guid? FinanceApproverUserId,
    Guid? GeneralApproverUserId, Guid? SecondManagerUserId, string? Reason, DateOnly? TemporaryUntil = null);

public sealed record ExchangeRateApprovalDutiesVersionViewV1(string Version, Guid FinanceApproverUserId, Guid GeneralApproverUserId,
    Guid SecondManagerUserId, string PublishedBy, DateTimeOffset PublishedAtUtc, string Reason, DateOnly? TemporaryUntil, string? ProposedBy);

/// <summary>
/// <c>Version</c> is the latest publication; <c>Current</c> is the one in force, an earlier one once a temporary assignment has ended.
/// <c>MayPublish</c>: the caller is the person who may change the duties. Version "0" and a null current: nothing is published, so no manual rate can be approved or used. A duty gives no permission:
/// <c>ApproversWithoutPermission</c> names the current approvers who do not hold the approve permission now, so a rate waiting for
/// them would wait for good; null when that cannot be measured.
/// </summary>
public sealed record ExchangeRateApprovalDutiesViewV1(Guid CompanyId, string Version, ExchangeRateApprovalDutiesVersionViewV1? Current,
    IReadOnlyList<ExchangeRateApprovalDutiesVersionViewV1> Versions, IReadOnlyList<Guid>? ApproversWithoutPermission, bool MayPublish);

public static class ExchangeRateDutiesSetupKindsV1
{
    /// <summary>Nothing was ever published: the one-time first setup.</summary>
    public const string Initial = "Initial";

    /// <summary>The permanent general duty's person has a closed account, so nobody can hand the duties over.</summary>
    public const string Recovery = "Recovery";
}

/// <summary>Start the first setup or the recovery of the approval duties (FNS-D298); always permanent, all three people and the reason required.</summary>
public sealed record StartExchangeRateDutiesSetupRequestV1(string? ExpectedVersion, Guid? FinanceApproverUserId, Guid? GeneralApproverUserId,
    Guid? SecondManagerUserId, string? Reason);

/// <summary><c>Approved</c> or <c>Rejected</c>; a rejection needs a reason. The expected version is the duties' latest one.</summary>
public sealed record DecideExchangeRateDutiesSetupRequestV1(string? ExpectedVersion, Guid? SetupId, string? Decision, string? Reason);

public sealed record ExchangeRateDutiesSetupPendingViewV1(Guid SetupId, string Kind, Guid FinanceApproverUserId, Guid GeneralApproverUserId,
    Guid SecondManagerUserId, string StartedBy, DateTimeOffset StartedAtUtc, string Reason);

/// <summary>
/// <c>OpenKind</c>: which one is open now (<see cref="ExchangeRateDutiesSetupKindsV1"/>), null when neither is. <c>MayStart</c> and
/// <c>MayApprove</c>/<c>MayReject</c> are the caller's own answers; the command measures them again. <c>PendingPeople</c> names whoever the
/// waiting setup appoints or was started by; a person without a readable name is missing.
/// </summary>
public sealed record ExchangeRateDutiesSetupViewV1(Guid CompanyId, string Version, string? OpenKind, ExchangeRateDutiesSetupPendingViewV1? Pending,
    bool MayStart, bool MayApprove, bool MayReject, IReadOnlyList<SalesDiscountLimitPersonV1> PendingPeople);

/// <summary>Import the official answers for an inclusive day range.</summary>
public sealed record ImportExchangeRatesRequestV1(DateOnly? From, DateOnly? To);

/// <summary>
/// What one import run did per day: <c>Recorded</c> (a new official answer appended), <c>Unchanged</c> (a final answer already
/// recorded and not asked again, or nothing new) or <c>SourceDisabled</c>.
/// </summary>
public sealed record ExchangeRateImportDayV1(DateOnly Date, string BulletinOutcome, string HalfDayOutcome);

public static class ExchangeRateImportOutcomesV1
{
    public const string Recorded = "Recorded";
    public const string Unchanged = "Unchanged";
    public const string SourceDisabled = "SourceDisabled";
}

public sealed record ExchangeRateImportSummaryV1(IReadOnlyList<ExchangeRateImportDayV1> Days);

/// <summary>A command's terminal answer (stored for replay): 204, 200 with an import summary, or a problem.</summary>
public sealed record ExchangeRateCommandAnswerV1(int StatusCode, string? Code, string Title, string Detail,
    ExchangeRateImportSummaryV1? Import = null);

public sealed record ExchangeRateCommandResultV1(ExchangeRateCommandAnswerV1 Answer, bool IsReplay, string OriginalCorrelationId);

/// <summary>
/// SAT-D172: what an invoice snapshots — the number and where it came from. Resolved: the bulletin date, the rate, its
/// provenance and the record (id + version) behind it. The rate is exact decimal text (one source-currency unit in the
/// target currency), never rounded. Unavailable: the code ("kur bulunamadı/belirlenemedi") and the day that
/// stopped the resolver. Never a fallback rate.
/// </summary>
public sealed record ExchangeRateResolutionV1(
    DateOnly RateDay,
    Guid SourceCurrencyId,
    Guid TargetCurrencyId,
    string? CurrencyCode,
    string State,
    string Source,
    bool HalfDayRuleApplied,
    DateOnly? PreviousFullBusinessDay,
    DateOnly? BulletinDate,
    string? SellingRate,
    string? Provenance,
    Guid? RecordId,
    string? RecordVersion,
    string? Code,
    DateOnly? StoppedAt);

/// <summary>
/// The rate record owner's administration (Settings; AV-02 "Birim / Para / Kur / Vergi"). Every member requires its name
/// company-wide in the server-resolved company; <see cref="UnauthorizedAccessException"/> means 403. Commands carry an
/// Idempotency-Key, correlation and (correction) an expected version and a reason; each real change is audited.
/// </summary>
public interface ISettingsExchangeRateAdministrationV1
{
    Task<ExchangeRateDayListV1> ListAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    Task<ExchangeRateResolutionV1> ResolveForCurrencyAsync(DateOnly rateDay, string currencyCode,
        CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> CorrectAsync(DateOnly date, CorrectExchangeRateRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> ImportAsync(ImportExchangeRatesRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> MarkHalfDayAsync(DateOnly date, MarkExchangeRateHalfDayRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> ReverifyAsync(DateOnly date, ReverifyExchangeRateDayRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> DecideAsync(DateOnly date, DecideExchangeRateRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    /// <summary>FNS-D283: the day's waiting mark with its rates and amounts before and after; no mark waits: <c>ApprovalNotPending</c>.</summary>
    Task<ExchangeRateHalfDayEffectViewV1> ReadHalfDayEffectAsync(DateOnly date, CancellationToken cancellationToken = default);

    Task<ExchangeRateApprovalDutiesViewV1> ReadApprovalDutiesAsync(CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> PublishApprovalDutiesAsync(PublishExchangeRateApprovalDutiesRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    /// <summary>The company's active people for the duties picker (id and display name only).</summary>
    /// <summary>The setup's own state, for who may start or decide it; the duties themselves stay behind their own name.</summary>
    Task<ExchangeRateDutiesSetupViewV1> ReadDutiesSetupAsync(CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> StartDutiesSetupAsync(StartExchangeRateDutiesSetupRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default);

    Task<ExchangeRateCommandResultV1> DecideDutiesSetupAsync(DecideExchangeRateDutiesSetupRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default);

    Task<SalesDiscountLimitPersonListV1> SearchDutiesSetupPeopleAsync(string? query, int? limit, CancellationToken cancellationToken = default);

    Task<SalesDiscountLimitPersonListV1> SearchApprovalPeopleAsync(string? query, int? limit,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The read port documents and checks use (SAT-D47, SAT-D90, SAT-D170, SAT-D172, ALS-D6): the rate of rate day D in the
/// server-resolved company, computed by the one calculator (<c>RateDayExchangeRate</c>). The caller authorizes its own use
/// case; this port needs an authenticated actor with access to the company (<c>settings_access_denied</c> otherwise). An
/// unreadable store is <c>settings_provider_unavailable</c>. The result is computed fresh on every call; nothing is frozen here.
/// </summary>
public interface ISettingsExchangeRateResolverV1
{
    Task<ExchangeRateResolutionV1> ResolveAsync(DateOnly rateDay, Guid sourceCurrencyId, Guid targetCurrencyId,
        CancellationToken cancellationToken = default);
}

/// <summary>One official bulletin answer for a day (KUR_GUNU): published with lines, a definite "no bulletin", or unverified.</summary>
public sealed record ExchangeRateBulletinFetchV1(
    DateOnly Date,
    string State,
    IReadOnlyList<ExchangeRateLineV1> Rates,
    string? SourceReference);

/// <summary>One official half-day answer for a day (SAT-D171).</summary>
public sealed record ExchangeRateHalfDayFetchV1(DateOnly Date, string State, string? SourceReference);

/// <summary>
/// The official TCMB bulletin source. Implementations must never fill a day from another day (KUR_GUNU): only a dated bulletin
/// is "published", only TCMB's definite answer is "no bulletin", anything else is "unverified".
/// </summary>
public interface IExchangeRateBulletinSourceV1
{
    bool IsEnabled { get; }

    Task<ExchangeRateBulletinFetchV1> FetchAsync(DateOnly date, CancellationToken cancellationToken = default);
}

/// <summary>The automatic official arife / half-day source (SAT-D171). Disabled until a human enables a reviewed adapter.</summary>
public interface IExchangeRateHalfDaySourceV1
{
    bool IsEnabled { get; }

    Task<ExchangeRateHalfDayFetchV1> FetchAsync(DateOnly date, CancellationToken cancellationToken = default);
}
