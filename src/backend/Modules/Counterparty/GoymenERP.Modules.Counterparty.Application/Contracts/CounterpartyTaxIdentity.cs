using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// AT-009 permission names, the Counterparty owner's spelling. The central catalogue (ErpPermissions) registers them; a
/// name the catalogue does not know is never a grant. Both are company-wide only: the Cari card is read and written in
/// the server-resolved company, which has no narrower dimension.
/// </summary>
public static class CounterpartyTaxIdentityPermissionsV1
{
    /// <summary>Enter a party's first VKN/TCKN and propose a change of an existing one (the maker).</summary>
    public const string Update = "counterparty.parties.tax-identity.update";

    /// <summary>Approve or reject a proposed change (the checker; never the proposer).</summary>
    public const string Approve = "counterparty.parties.tax-identity.approve";
}

public interface ICounterpartyTaxIdentityService
{
    Task<CounterpartyTaxIdentityView?> GetTaxIdentityAsync(Guid partyId, CancellationToken cancellationToken);

    /// <summary>
    /// Pre-create warning using the same active-company-only lookup and read/update permissions. No party or
    /// company account is created, excluded, selected or linked. A duplicate remains a warning, never a refusal.
    /// </summary>
    Task<CounterpartyTaxIdentityDuplicateCheck> CheckCreateTaxIdentityDuplicatesAsync(
        string taxIdentityNumber, CancellationToken cancellationToken);

    /// <summary>
    /// The duplicate warning for a candidate number: the OTHER Cari cards of the active company already carrying it.
    /// Null when the party has no account in the active company. The number must already be valid.
    /// </summary>
    Task<CounterpartyTaxIdentityDuplicateCheck?> CheckDuplicatesAsync(
        Guid partyId, string taxIdentityNumber, CancellationToken cancellationToken);

    Task<CounterpartyCommandExecution> EnterTaxIdentityAsync(
        Guid partyId, EnterCounterpartyTaxIdentity command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    Task<CounterpartyCommandExecution> RequestTaxIdentityChangeAsync(
        Guid partyId, RequestCounterpartyTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    Task<CounterpartyCommandExecution> DecideTaxIdentityChangeAsync(
        Guid partyId, DecideCounterpartyTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    /// <summary>
    /// KIM-D62: set, change or clear the party's tax office directly with the tax identity update permission (not a
    /// CARI-DEC-004 critical field, so no maker-checker), audited. A tax office is written only while the party has a
    /// VKN/TCKN (409 <c>tax_office_requires_tax_identity</c>); clearing is always allowed.
    /// </summary>
    Task<CounterpartyCommandExecution> UpdateTaxOfficeAsync(
        Guid partyId, UpdateCounterpartyTaxOffice command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    /// <summary>
    /// KIM-D73: the duplicate warning for a candidate foreign tax identity (country + number): the Cari cards of the active
    /// company already carrying it. Used before the card's first entry and before a create; a duplicate is a warning,
    /// never a refusal. The candidate must already be valid (two Latin letters other than TR and a number that is not a
    /// placeholder); a country without a number warns about nothing and is not probed (KIM-D77).
    /// </summary>
    Task<CounterpartyForeignTaxIdentityDuplicateCheck> CheckForeignTaxIdentityDuplicatesAsync(
        string countryCode, string taxNumber, CancellationToken cancellationToken);

    /// <summary>
    /// KIM-D73 first entry with KIM-D77: a foreign Cari's country (required) and, when known, its tax number, directly with
    /// the tax identity update permission while the party carries no foreign number and no other country (as the first
    /// VKN/TCKN entry); the number may later be added to the stored country the same way. Replacing a stored country or
    /// number answers 409 <c>foreign_tax_identity_change_requires_approval</c>: that change needs a second person's
    /// approval. The stored country again without a number is a no-op (200, the version unchanged). KIM-D79: a party with
    /// a VKN/TCKN answers 409 <c>tax_identity_kind_conflict</c> (one kind of tax identity per Cari).
    /// </summary>
    Task<CounterpartyCommandExecution> EnterForeignTaxIdentityAsync(
        Guid partyId, EnterCounterpartyForeignTaxIdentity command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    /// <summary>
    /// KIM-D80: propose a change (a new country with an optional number) or the removal of the party's stored foreign tax
    /// identity, with a required reason and the tax identity update permission. Held pending until a different person
    /// with the approve permission (KIM-D76) decides it. A party without a foreign identity answers 409
    /// <c>tax_identity_not_set</c> (its first entry is direct), a party with a VKN/TCKN 409 <c>tax_identity_kind_conflict</c>.
    /// KIM-D84: a number added to the stored lone country (same country, no stored number) answers 409
    /// <c>foreign_tax_number_entry_is_direct</c>; it is the direct first entry (KIM-D78).
    /// </summary>
    Task<CounterpartyCommandExecution> RequestForeignTaxIdentityChangeAsync(
        Guid partyId, RequestCounterpartyForeignTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);

    /// <summary>
    /// KIM-D80: approve or reject a pending foreign tax identity change or removal (never the requester's own). Approval
    /// re-checks that the party still carries the identity the request was made against (otherwise stale).
    /// </summary>
    Task<CounterpartyCommandExecution> DecideForeignTaxIdentityChangeAsync(
        Guid partyId, DecideCounterpartyTaxIdentityChange command,
        CounterpartyCommandMetadata metadata, CancellationToken cancellationToken);
}

/// <summary>First entry. <c>expectedVersion</c> is the PARTY version (decimal text) from the read the form opened on.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EnterCounterpartyTaxIdentity(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string TaxIdentityNumber);

/// <summary>A duplicate-warning probe whose sensitive number travels in the JSON body, never the URL.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CheckCounterpartyTaxIdentityDuplicates(
    [property: JsonRequired] string TaxIdentityNumber);

/// <summary>A change of an existing number, held pending until another person decides it.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RequestCounterpartyTaxIdentityChange(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string ProposedTaxIdentityNumber,
    [property: JsonRequired] string Reason);

/// <summary><c>decision</c> is <c>approve</c> or <c>reject</c>; the request is named by id and fenced on the party version.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideCounterpartyTaxIdentityChange(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] Guid ChangeRequestId,
    [property: JsonRequired] string Decision,
    string? Note = null);

/// <summary>
/// KIM-D62. <c>expectedVersion</c> is the PARTY version (decimal text) from the read the form opened on. <c>taxOffice</c> is
/// required as a member; null or blank clears it. A save of the stored value is a no-op (204, no new version, no audit).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCounterpartyTaxOffice(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string? TaxOffice);

/// <summary>
/// KIM-D73 first entry. <c>expectedVersion</c> is the PARTY version (decimal text) from the read the form opened on;
/// <c>countryCode</c> is ISO 3166-1 alpha-2 other than TR (upper-cased as stored), <c>taxNumber</c> that country's tax or
/// company number (trimmed, at most 50 characters). KIM-D77: <c>taxNumber</c> is sent as null (or blank) when unknown; a
/// placeholder such as 1111111111 is refused.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EnterCounterpartyForeignTaxIdentity(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string CountryCode,
    [property: JsonRequired] string? TaxNumber);

/// <summary>KIM-D73/D74: a foreign tax identity duplicate-warning probe; the number travels in the JSON body only.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CheckCounterpartyForeignTaxIdentityDuplicates(
    [property: JsonRequired] string CountryCode,
    [property: JsonRequired] string TaxNumber);

/// <summary>
/// KIM-D80: a change or removal of the stored foreign tax identity, held pending until another person decides it.
/// <c>operation</c> is <c>change</c> (a <c>countryCode</c> other than TR is required, <c>taxNumber</c> optional as in
/// KIM-D77) or <c>remove</c> (both sent as null). <c>reason</c> is required for both.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RequestCounterpartyForeignTaxIdentityChange(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string Operation,
    [property: JsonRequired] string? CountryCode,
    [property: JsonRequired] string? TaxNumber,
    [property: JsonRequired] string Reason);

public static class CounterpartyForeignTaxIdentityChangeOperationsV1
{
    public const string Change = "change";
    public const string Remove = "remove";
}

public static class CounterpartyTaxIdentityDecisionsV1
{
    public const string Approve = "approve";
    public const string Reject = "reject";
}

public static class CounterpartyTaxIdentityKindsV1
{
    public const string Vkn = "vkn";
    public const string Tckn = "tckn";
}

public static class CounterpartyTaxIdentityChangeStatusesV1
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

/// <summary>Another Cari card of the ACTIVE company carrying the same number (a warning, never a refusal).</summary>
public sealed record CounterpartyTaxIdentityDuplicate(
    Guid PartyId, string Code, string LegalName, bool AccountIsActive);

public sealed record CounterpartyTaxIdentityDuplicateCheck(
    string TaxIdentityNumber, string Kind, IReadOnlyList<CounterpartyTaxIdentityDuplicate> Duplicates);

/// <summary>KIM-D73/D74: the candidate as it would be stored and the active company's cards already carrying it.</summary>
public sealed record CounterpartyForeignTaxIdentityDuplicateCheck(
    string CountryCode, string TaxNumber, IReadOnlyList<CounterpartyTaxIdentityDuplicate> Duplicates);

public sealed record CounterpartyTaxIdentityChangeView(
    Guid Id,
    string Status,
    string CurrentTaxIdentityNumber,
    string ProposedTaxIdentityNumber,
    string ProposedKind,
    string Reason,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionNote,
    IReadOnlyList<CounterpartyTaxIdentityDuplicate> ProposedDuplicates);

/// <summary>
/// KIM-D80: a foreign tax identity change (<c>operation</c> <c>change</c>) or removal (<c>remove</c>; no proposed
/// country or number). <paramref name="ProposedDuplicates"/> is the KIM-D77 warning for a pending change that proposes a
/// number: the other Cari cards of the active company with the same country + number.
/// </summary>
public sealed record CounterpartyForeignTaxIdentityChangeView(
    Guid Id,
    string Status,
    string Operation,
    string CurrentCountryCode,
    string? CurrentTaxNumber,
    string? ProposedCountryCode,
    string? ProposedTaxNumber,
    string Reason,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionNote,
    IReadOnlyList<CounterpartyTaxIdentityDuplicate> ProposedDuplicates);

/// <summary>
/// What the reader may do here, measured by the server for this actor and company at read time.
/// <paramref name="IsRequesterOfPendingForeignChange"/> is the same for the pending foreign identity change (KIM-D80).
/// </summary>
public sealed record CounterpartyTaxIdentityViewer(
    bool CanUpdate, bool CanApprove, bool IsRequesterOfPending, bool IsRequesterOfPendingForeignChange);

/// <summary>
/// The card's tax identity. KIM-D62: <paramref name="TaxOffice"/> is the party's tax office (changed with the update
/// permission, <see cref="ICounterpartyTaxIdentityService.UpdateTaxOfficeAsync"/>). KIM-D65/KIM-D77: a foreign Cari carries
/// <paramref name="ForeignTaxCountryCode"/> and, when known, <paramref name="ForeignTaxNumber"/> (never a number without a
/// country; both null for a domestic Cari); they are shown here, written when the card is created from an opening batch,
/// and entered on the card while no number is stored (KIM-D73,
/// <see cref="ICounterpartyTaxIdentityService.EnterForeignTaxIdentityAsync"/>). <paramref name="ForeignDuplicates"/> is
/// the KIM-D73 warning: the other Cari cards of the active company with the same country + number (empty without a
/// number). KIM-D80: <paramref name="PendingForeignChange"/> and <paramref name="LastDecidedForeignChange"/> are the
/// approved change/removal path of a stored foreign identity
/// (<see cref="ICounterpartyTaxIdentityService.RequestForeignTaxIdentityChangeAsync"/>).
/// </summary>
public sealed record CounterpartyTaxIdentityView(
    Guid PartyId,
    Guid CompanyId,
    string Version,
    string? TaxIdentityNumber,
    string? Kind,
    IReadOnlyList<CounterpartyTaxIdentityDuplicate> Duplicates,
    CounterpartyTaxIdentityChangeView? PendingChange,
    CounterpartyTaxIdentityChangeView? LastDecidedChange,
    CounterpartyTaxIdentityViewer Viewer,
    string? TaxOffice,
    string? ForeignTaxCountryCode,
    string? ForeignTaxNumber,
    IReadOnlyList<CounterpartyTaxIdentityDuplicate> ForeignDuplicates,
    CounterpartyForeignTaxIdentityChangeView? PendingForeignChange,
    CounterpartyForeignTaxIdentityChangeView? LastDecidedForeignChange);

/// <summary>AT-009: the submitted number fails the VKN/TCKN rules. Answered 400 <c>tax_identity_invalid</c>; never stored.</summary>
public sealed class CounterpartyTaxIdentityInvalidException(string message) : ArgumentException(message);
