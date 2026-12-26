using System.Globalization;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Contracts;

// P2-f1b — the company's OWN (given) cheques and promissory notes.
//
// Locked decisions (Issue #1189):
//  - FNS-D134: the company's own cheque is given to a supplier and paid from the bank at maturity; the single-movement
//    rule and audit apply.
//  - SINAN-CEVAP 7555933914 item 3: the supplier's debt CLOSES WHEN THE INSTRUMENT IS GIVEN; the bank payment at
//    maturity is only a bank outflow. Statuses: Issued (verildi), Paid (ödendi), Returned (iade alındı), Cancelled
//    (iptal).
//  - item 8 (technical, reversible): a payee account without the Supplier role is refused; a serial clashing with a
//    live instrument of the same bank account and kind is refused.
//  - YOL-D53: a given instrument carries its number, bank, due date, amount and party.
//
//   issue    → Issued: ONE fact — the supplier account's debit (debt closes) at the face value; no bank movement.
//   pay      Issued → Paid: ONE fact — the own bank account's outflow at the face value; no party effect.
//   Return   Issued → Returned: ONE fact — the reverse of the issue (the supplier's debt reopens); no bank movement.
//   Cancel   Issued → Cancelled: the same debt effect as Return; the serial is free again and nothing is deleted
//            (SINAN-CEVAP 7561807776, #1189).
// Paid, Returned and Cancelled are final. Each step is one append-only movement row; a version produces one step.
//
// Not here: distributing the given instrument to supplier payable open items (F-03 payment allocation hangs off a
// recorded manual bank payment today), document numbering, endorsement of customer cheques, and the journal.

/// <summary>A given instrument's kind (FNS-D134 "kendi çekimiz"; YOL-D53 "verilen çek/senet").</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GivenInstrumentKind>))]
public enum GivenInstrumentKind
{
    /// <summary>Kendi çekimiz: drawn on one of the company's Finance bank accounts.</summary>
    Cheque = 1,

    /// <summary>Kendi senedimiz (bono): paid at maturity from the named Finance bank account.</summary>
    PromissoryNote = 2,
}

/// <summary>SINAN-CEVAP 7555933914 item 3: the four decided statuses. Paid, Returned and Cancelled are final.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GivenInstrumentStatus>))]
public enum GivenInstrumentStatus
{
    Issued = 1,
    Paid = 2,
    Returned = 3,
    Cancelled = 4,

    /// <summary>
    /// P2-f2: an opening given instrument entered by mistake and reversed by the opening batch (untouched since the
    /// opening); final, no party or bank effect (its opening debt and its issue cancel out), its serial free again.
    /// </summary>
    OpeningReversed = 5,
}

/// <summary>The status changes other than payment (payment is its own command: the one bank outflow).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GivenInstrumentTransition>))]
public enum GivenInstrumentTransition
{
    Return = 1,
    Cancel = 2,
}

/// <summary>What the reading actor may do next with an instrument: its state allows it AND a fresh grant allows it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GivenInstrumentAction>))]
public enum GivenInstrumentAction
{
    Pay = 1,
    Return = 2,
    Cancel = 3,
}

/// <summary>
/// Give an own cheque or note to a supplier. The company and actor come from the server context; the Settings money
/// profile is resolved by the server for the currency and <see cref="IssuedOn"/>. The supplier account is debited once
/// (its debt closes); no bank movement.
/// </summary>
public sealed record GivenInstrumentIssueRequest(
    GivenInstrumentKind Kind,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid BankAccountId,
    string SerialNumber,
    DateOnly DueOn,
    DateOnly IssuedOn,
    MoneyText Money,
    string? Description,
    // FNS-D166: what the instrument pays (required on a new one; null in the wire only from a client that predates it).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    FinanceOutgoingPurposeV1? Purpose = null);

/// <summary>Pay the instrument at maturity from its own bank account: one bank outflow at the face value.</summary>
public sealed record GivenInstrumentPayRequest(
    Guid InstrumentId,
    string ExpectedVersion,
    DateOnly PaidOn,
    DateOnly? ValueOn);

/// <summary>Return (the supplier gave it back) or cancel: the issue's debt effect is reversed once.</summary>
public sealed record GivenInstrumentStatusChangeRequest(
    Guid InstrumentId,
    string ExpectedVersion,
    GivenInstrumentTransition Transition,
    DateOnly OccurredOn,
    string? Note);

public sealed record GivenInstrumentView(
    Guid Id,
    Guid CompanyId,
    string Version,
    GivenInstrumentKind Kind,
    GivenInstrumentStatus Status,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid BankAccountId,
    string SerialNumber,
    DateOnly DueOn,
    DateOnly IssuedOn,
    Guid CurrencyId,
    AmountView Amount,
    string? Description,
    DateOnly StatusChangedOn,
    string IssuedBy,
    DateTimeOffset IssuedAtUtc);

/// <summary>One append-only step of an instrument's history; the first one is the issue (no previous status).</summary>
public sealed record GivenInstrumentMovementView(
    string Version,
    GivenInstrumentStatus? FromStatus,
    GivenInstrumentStatus ToStatus,
    DateOnly OccurredOn,
    string? Note,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc);

public sealed record GivenInstrumentDetail(
    GivenInstrumentView Instrument,
    IReadOnlyList<GivenInstrumentMovementView> Movements,
    IReadOnlyList<GivenInstrumentAction> AvailableActions);

public sealed record GivenInstrumentPage(Guid CompanyId, IReadOnlyList<GivenInstrumentView> Items, string? NextCursor);

public sealed record GivenInstrumentCommandResult(
    CommandOutcome Outcome,
    GivenInstrumentView? Resource,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

/// <summary>
/// The given (own) cheque / note register (P2-f1b). Every read and command measures its own Finance permission afresh,
/// replay included; a command answers the #258-style outcomes (ADR-011 idempotency, stale version).
/// </summary>
public interface IGivenInstrumentService
{
    Task<GivenInstrumentCommandResult> IssueAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentIssueRequest request, CancellationToken cancellationToken);

    Task<GivenInstrumentCommandResult> PayAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentPayRequest request, CancellationToken cancellationToken);

    Task<GivenInstrumentCommandResult> ChangeStatusAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentStatusChangeRequest request, CancellationToken cancellationToken);

    Task<ReadResult<GivenInstrumentPage>> ListAuthorizedAsync(FinanceContext context, string? cursor,
        CancellationToken cancellationToken);

    Task<ReadResult<GivenInstrumentDetail>> DetailAuthorizedAsync(FinanceContext context, Guid instrumentId,
        CancellationToken cancellationToken);
}

/// <summary>The decided state machine and the issue checks. Pure; no owner, clock or database.</summary>
public static class GivenInstrumentRules
{
    public const int SerialNumberMaximumLength = 64;
    public const int DescriptionMaximumLength = 1000;
    public const int NoteMaximumLength = 500;

    public const string KindInvalid = "given_instrument_kind_invalid";
    public const string SerialNumberRequired = "given_instrument_serial_number_required";
    public const string SerialClash = "given_instrument_serial_clash";
    public const string PayeeNotSupplier = "given_instrument_payee_not_supplier";
    public const string TransitionInvalid = "given_instrument_transition_invalid";
    public const string TransitionNotAllowed = "given_instrument_transition_not_allowed";
    public const string DateBeforePrevious = "given_instrument_date_before_previous_movement";
    public const string NotFound = "given_instrument_not_found";
    public const string ValueDoesNotFit = "finance_value_does_not_fit";

    /// <summary>The status a non-payment change leads to, or null when the decided machine does not allow it.</summary>
    public static GivenInstrumentStatus? Target(GivenInstrumentStatus from, GivenInstrumentTransition transition) =>
        (transition, from) switch
        {
            (GivenInstrumentTransition.Return, GivenInstrumentStatus.Issued) => GivenInstrumentStatus.Returned,
            (GivenInstrumentTransition.Cancel, GivenInstrumentStatus.Issued) => GivenInstrumentStatus.Cancelled,
            _ => null,
        };

    /// <summary>Only an issued instrument is paid; a paid, returned or cancelled one never again.</summary>
    public static bool CanPay(GivenInstrumentStatus from) => from == GivenInstrumentStatus.Issued;

    /// <summary>Every stored status change (the database write guard's rule): a payment or a transition target.</summary>
    public static bool IsAllowedStatusChange(GivenInstrumentStatus from, GivenInstrumentStatus to) =>
        (to == GivenInstrumentStatus.Paid && CanPay(from))
        || Enum.GetValues<GivenInstrumentTransition>().Any(transition => Target(from, transition) == to);

    /// <summary>A live instrument holds its (bank account, kind, serial): issued or paid. Returned / cancelled free it.</summary>
    public static bool HoldsSerial(GivenInstrumentStatus status) =>
        status is GivenInstrumentStatus.Issued or GivenInstrumentStatus.Paid;

    /// <summary>The actions the state allows, in a stable order; the caller intersects them with fresh grants.</summary>
    public static IReadOnlyList<GivenInstrumentAction> StateActions(GivenInstrumentStatus status)
    {
        var actions = new List<GivenInstrumentAction>();
        if (CanPay(status))
        {
            actions.Add(GivenInstrumentAction.Pay);
        }

        if (Target(status, GivenInstrumentTransition.Return) is not null)
        {
            actions.Add(GivenInstrumentAction.Return);
        }

        if (Target(status, GivenInstrumentTransition.Cancel) is not null)
        {
            actions.Add(GivenInstrumentAction.Cancel);
        }

        return actions;
    }

    /// <summary>The issue request's own shape: kind, identities, required texts and storage limits (never cut).</summary>
    public static IReadOnlyList<ValidationIssue> ValidateShape(GivenInstrumentIssueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var issues = new List<ValidationIssue>();
        if (!Enum.IsDefined(request.Kind))
        {
            issues.Add(new ValidationIssue("kind", KindInvalid));
        }

        if (request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty || request.BankAccountId == Guid.Empty
            || request.Money is null || request.Money.CurrencyId == Guid.Empty)
        {
            issues.Add(new ValidationIssue("identity", "identity_required"));
        }

        if (string.IsNullOrWhiteSpace(request.SerialNumber))
        {
            issues.Add(new ValidationIssue("serialNumber", SerialNumberRequired));
        }
        else if (!IsCanonical(request.SerialNumber) || request.SerialNumber.Length > SerialNumberMaximumLength)
        {
            issues.Add(new ValidationIssue("serialNumber", ValueDoesNotFit));
        }

        if (request.Description is { } description
            && (!IsCanonical(description) || description.Length > DescriptionMaximumLength))
        {
            issues.Add(new ValidationIssue("description", ValueDoesNotFit));
        }

        // FNS-D166: the purpose is chosen on every new instrument.
        if (request.Purpose is not { } purpose)
        {
            issues.Add(new ValidationIssue("purpose", FinanceOutgoingPurposeCodesV1.Required));
        }
        else if (!Enum.IsDefined(purpose))
        {
            issues.Add(new ValidationIssue("purpose", FinanceOutgoingPurposeCodesV1.Invalid));
        }

        if (request.DueOn == default || request.IssuedOn == default)
        {
            issues.Add(new ValidationIssue("dueOn", "finance_date_invalid"));
        }

        return issues;
    }

    /// <summary>
    /// The face value against the Settings money profile the server resolved for the currency and the issue date: the
    /// same company, currency and operation, active and in effect, and the amount exact within its scale (never
    /// rounded). The profile is the manual bank payment's, because the instrument is paid from a bank account.
    /// </summary>
    public static IReadOnlyList<ValidationIssue> ValidateMoney(GivenInstrumentIssueRequest request, Guid companyId,
        MoneyProfileV1? profile, string operation)
    {
        ArgumentNullException.ThrowIfNull(request);
        var issues = new List<ValidationIssue>();
        if (profile is null)
        {
            issues.Add(new ValidationIssue("profile", "settings_provider_unavailable"));
            return issues;
        }

        if (profile.Profile is null || profile.Profile.ProfileId == Guid.Empty || profile.Profile.Version <= 0)
        {
            issues.Add(new ValidationIssue("profile", "settings_profile_invalid"));
            return issues;
        }

        if (profile.CompanyId != companyId || profile.CurrencyId != request.Money.CurrencyId
            || profile.Operation != operation || !profile.IsActive || request.IssuedOn < profile.EffectiveFrom
            || (profile.EffectiveThrough is { } through && request.IssuedOn > through))
        {
            issues.Add(new ValidationIssue("profile", "profile_mismatch"));
        }

        try
        {
            _ = ExactPositiveDecimalV1.Parse(request.Money.Amount, profile.Scale);
        }
        catch (SettingsPrerequisiteException exception)
        {
            issues.Add(new ValidationIssue("money.amount", exception.Code));
        }

        return issues;
    }

    /// <summary>The profile reference a validated profile stands for.</summary>
    public static ProfileReference Reference(MoneyProfileV1 profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new ProfileReference(profile.Profile.ProfileId.ToString("D"),
            profile.Profile.Version.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>A note is stored exactly as given: no surrounding whitespace, within its limit.</summary>
    public static bool IsValidNote(string? note) =>
        note is null || (IsCanonical(note) && note.Length <= NoteMaximumLength);

    private static bool IsCanonical(string value) =>
        value.Length > 0 && string.Equals(value, value.Trim(), StringComparison.Ordinal);
}
