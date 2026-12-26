using GoymenERP.BuildingBlocks.Banking;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// FNS-D121 (SINAN_KARARLARI_2026-11-22_EK_SORULAR.md; completes FNS-D114): a cari card's IBAN list in the context company
/// (IBAN, bank, description). The Counterparty owner keeps it: versioned, audited, never deleted (a wrong IBAN is
/// deactivated). The bank statement matching looks a statement IBAN up ONLY in this list; nothing is learned from a statement.
/// IBANs are Confidential personal data (AI-D42): no AI tool releases them and they have their own read permission.
/// </summary>
public static class CounterpartyPartyIbanPermissionsV1
{
    public const string Read = "counterparty.party-ibans.read";
    public const string Manage = "counterparty.party-ibans.manage";

    /// <summary>
    /// KIM-D64 / CARI-DEC-004 (AG-034): decides another person's IBAN add or deactivation request. Registered only; no role
    /// receives it (grant and Critical are human decisions). The requester can never decide their own request.
    /// </summary>
    public const string Approve = "counterparty.party-ibans.approve";
}

/// <summary>Published codes of the IBAN list (422/409 bodies; 401/403/404/503 are code-less).</summary>
public static class CounterpartyPartyIbanCodesV1
{
    public const string RequestInvalid = "counterparty_party_iban_request_invalid";
    public const string IbanInvalid = "counterparty_party_iban_invalid";
    public const string IbanCountryUnknown = "counterparty_party_iban_country_unknown";
    public const string IbanLengthInvalid = "counterparty_party_iban_length_invalid";
    public const string IbanCheckDigitsInvalid = "counterparty_party_iban_check_digits_invalid";
    public const string BankNameRequired = "counterparty_party_iban_bank_name_required";
    public const string TextTooLong = "counterparty_party_iban_text_too_long";
    public const string ReasonRequired = "counterparty_party_iban_reason_required";
    public const string AlreadyListed = "counterparty_party_iban_already_listed";
    public const string PartyNotFound = "counterparty_party_iban_party_not_found";
    public const string IbanNotFound = "counterparty_party_iban_not_found";
    public const string Unavailable = "counterparty_party_iban_unavailable";
    /// <summary>KIM-D64: an add or deactivation of this IBAN already waits for a decision.</summary>
    public const string RequestPending = "counterparty_party_iban_request_pending";
    /// <summary>KIM-D64: the requester cannot decide their own request.</summary>
    public const string OwnRequest = "counterparty_party_iban_own_request";
    public const string RequestNotFound = "counterparty_party_iban_request_not_found";
    /// <summary>A rejection needs a note.</summary>
    public const string DecisionNoteRequired = "counterparty_party_iban_decision_note_required";
    /// <summary>The IBAN row changed after the deactivation was requested; the request must be rejected and asked again.</summary>
    public const string TargetChanged = "counterparty_party_iban_target_changed";
}

public static class CounterpartyPartyIbanLimitsV1
{
    public const int BankNameMaximumLength = 200;
    public const int DescriptionMaximumLength = 500;
    public const int ReasonMaximumLength = 1000;
    public const int MaximumActivePerParty = 50;
}

/// <summary>
/// FNS-D121 / FNS-D122: an IBAN of any registered country, validated by ISO 13616 (country length table + mod-97) through
/// <see cref="IbanRegistryV1"/>; a Turkish IBAN keeps its FNS-D121 rule (<c>TR</c> + 24 digits). The stored form has no
/// spaces and is upper case. An unknown country code, a wrong length or wrong check digits is refused with its own code.
/// </summary>
public static class CounterpartyIbanV1
{
    public const int MaximumLength = IbanRegistryV1.MaximumLength;

    public static string Normalize(string? text) => IbanRegistryV1.Normalize(text);

    public static bool IsValid(string? normalized) => IbanRegistryV1.IsValid(normalized);

    /// <summary>The refusal code for a normalized value, or null when it is valid.</summary>
    public static string? RefusalCode(string? normalized) => IbanRegistryV1.Check(normalized) switch
    {
        IbanCheckV1.Valid => null,
        IbanCheckV1.UnknownCountry => CounterpartyPartyIbanCodesV1.IbanCountryUnknown,
        IbanCheckV1.WrongLength => CounterpartyPartyIbanCodesV1.IbanLengthInvalid,
        IbanCheckV1.CheckDigits => CounterpartyPartyIbanCodesV1.IbanCheckDigitsInvalid,
        _ => CounterpartyPartyIbanCodesV1.IbanInvalid,
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AddCounterpartyPartyIbanV1(
    [property: JsonRequired] Guid IbanId,
    [property: JsonRequired] string Iban,
    [property: JsonRequired] string BankName,
    string? Description);

/// <summary>KIM-D64: the kind of an IBAN change request.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CounterpartyPartyIbanChangeActionV1>))]
public enum CounterpartyPartyIbanChangeActionV1 { Add = 1, Deactivate = 2 }

[JsonConverter(typeof(JsonStringEnumConverter<CounterpartyPartyIbanChangeStatusV1>))]
public enum CounterpartyPartyIbanChangeStatusV1 { Pending = 1, Approved = 2, Rejected = 3 }

/// <summary>
/// KIM-D64 / CARI-DEC-004: one request to add or deactivate an IBAN. Until another person with the approve permission
/// approves it, an add is not on the list (no payment and no statement match uses it) and a deactivation leaves the IBAN
/// active. Version 1 while pending, 2 once decided.
/// </summary>
public sealed record CounterpartyPartyIbanChangeRequestViewV1(
    Guid Id,
    Guid CompanyId,
    Guid PartyId,
    CounterpartyPartyIbanChangeActionV1 Action,
    Guid IbanId,
    string Iban,
    string BankName,
    string? Description,
    string? Reason,
    CounterpartyPartyIbanChangeStatusV1 Status,
    string Version,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionNote);

/// <summary>KIM-D64: approve or reject a pending request (a rejection needs a note).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideCounterpartyPartyIbanChangeV1(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] bool Approve,
    string? Note);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DeactivateCounterpartyPartyIbanV1(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string Reason);

public sealed record CounterpartyPartyIbanViewV1(
    Guid Id,
    Guid CompanyId,
    Guid PartyId,
    string Iban,
    string BankName,
    string? Description,
    bool IsActive,
    string Version,
    string AddedBy,
    DateTimeOffset AddedAtUtc,
    string? DeactivatedBy,
    DateTimeOffset? DeactivatedAtUtc,
    string? DeactivationReason);

/// <summary>
/// The party's list in the context company, active first then by IBAN (ordinal), and its change requests (pending first,
/// then newest first).
/// </summary>
public sealed record CounterpartyPartyIbanListV1(Guid CompanyId, Guid PartyId, IReadOnlyList<CounterpartyPartyIbanViewV1> Ibans,
    IReadOnlyList<CounterpartyPartyIbanChangeRequestViewV1> Requests);

public enum CounterpartyPartyIbanOutcomeV1 { Unavailable, Denied, NotFound, ValidationFailed, VersionConflict, IdempotencyConflict, Succeeded }

public sealed record CounterpartyPartyIbanCommandResultV1(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CounterpartyPartyIbanOutcomeV1>))] CounterpartyPartyIbanOutcomeV1 Outcome,
    CounterpartyPartyIbanViewV1? Resource,
    string? Code,
    bool Replayed = false,
    CounterpartyPartyIbanChangeRequestViewV1? Request = null);

public sealed record CounterpartyPartyIbanListResultV1(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CounterpartyPartyIbanOutcomeV1>))] CounterpartyPartyIbanOutcomeV1 Outcome,
    CounterpartyPartyIbanListV1? List);

/// <summary>
/// FNS-D121 commands and read; KIM-D64 / CARI-DEC-004 (AG-034): add and deactivation are requests that another person with
/// <see cref="CounterpartyPartyIbanPermissionsV1.Approve"/> decides. Every call is fenced on the server-resolved company and
/// actor before and after each await; commands carry an Idempotency-Key (same actor + payload replays), deactivation and
/// decision an expected version, deactivation a mandatory reason; one save writes the rows, the command record and one
/// audit event.
/// </summary>
public interface ICounterpartyPartyIbanService
{
    Task<CounterpartyPartyIbanListResultV1> ListAsync(Guid partyId, CancellationToken cancellationToken);

    Task<CounterpartyPartyIbanCommandResultV1> AddAsync(Guid partyId, AddCounterpartyPartyIbanV1 request,
        string idempotencyKey, string correlationId, string? causationId, string sourceChannel, string? clientIpAddress,
        string? userAgent, CancellationToken cancellationToken);

    Task<CounterpartyPartyIbanCommandResultV1> DeactivateAsync(Guid partyId, Guid ibanId, DeactivateCounterpartyPartyIbanV1 request,
        string idempotencyKey, string correlationId, string? causationId, string sourceChannel, string? clientIpAddress,
        string? userAgent, CancellationToken cancellationToken);

    Task<CounterpartyPartyIbanCommandResultV1> DecideAsync(Guid partyId, Guid requestId, DecideCounterpartyPartyIbanChangeV1 request,
        string idempotencyKey, string correlationId, string? causationId, string sourceChannel, string? clientIpAddress,
        string? userAgent, CancellationToken cancellationToken);
}

/// <summary>
/// FNS-D121 owner read for other modules (the Finance statement matching): for each asked IBAN, the parties whose ACTIVE list
/// in the server-resolved company holds it. KIM-D64: only approved IBANs are on the active list; a pending add is not. It carries no authority (the consumer fences its own permission before and
/// after) and creates nothing. Null means the source cannot answer (fail-closed: matching by IBAN stays off).
/// </summary>
public interface ICounterpartyPartyIbanSourceV1
{
    Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>?> FindPartiesAsync(IReadOnlyCollection<string> ibans,
        CancellationToken cancellationToken);
}
