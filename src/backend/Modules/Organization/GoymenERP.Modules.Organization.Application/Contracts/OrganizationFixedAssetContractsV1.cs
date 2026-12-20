namespace GoymenERP.Modules.Organization.Application.Contracts;

/// <summary>
/// İP-15 / FNS-D146, FNS-D153 (YOL-D72; Sinan #1189 7871291061 "basit demirbaş kartı: kod, ad, yer, zimmet"): the Organization
/// owner's name for the company's fixed asset cards. Registered, NOT granted: no role, seed or user receives it here (a human
/// grant gate). Company-wide only. Not Critical. Depreciation and the official register stay in Mikro (YOL-D3): the card
/// carries no depreciation, book value or ledger field; its only amount is the optional acquisition amount (Sinan #1189
/// 7874116494).
/// </summary>
public static class OrganizationFixedAssetPermissionManifestV1
{
    /// <summary>Read the company's fixed asset cards, open a card and record a new version of it.</summary>
    public const string Manage = "organization.fixed-assets.manage";
}

/// <summary>FNS-D146: the decided states of a card. <c>Disposed</c> is the passive state; nothing is ever deleted.</summary>
public static class OrganizationFixedAssetStatusesV1
{
    public const string InUse = "InUse";
    public const string Faulty = "Faulty";
    public const string Disposed = "Disposed";

    public static IReadOnlyList<string> All { get; } = [InUse, Faulty, Disposed];

    public static bool IsStatus(string? value) => value is InUse or Faulty or Disposed;
}

/// <summary>
/// FNS-D153: the number is given by the system, sequential per company, never changed and printable on a label.
/// ASSUMPTION-IP15-FA-1 (reversible implementation detail, FNS-D153 leaves the format open): prefix "DMB-" and six digits.
/// </summary>
public static class OrganizationFixedAssetNumberingV1
{
    public const string Prefix = "DMB-";
    public const int Digits = 6;
    public const int MaximumSequence = 999_999;

    public static string Format(int sequence) =>
        sequence is < 1 or > MaximumSequence
            ? throw new ArgumentOutOfRangeException(nameof(sequence))
            : Prefix + sequence.ToString("D" + Digits, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Technical bounds of the inputs (storage and transport shape, not policy).</summary>
public static class OrganizationFixedAssetInputLimitsV1
{
    public const int NameMaximumLength = 200;
    public const int CustodianMaximumLength = 200;
    public const int SerialNumberMaximumLength = 100;
    public const int MikroCodeMaximumLength = 64;
    public const int ReasonMaximumLength = 4000;
}

/// <summary>Published problem codes of the fixed asset routes.</summary>
public static class OrganizationFixedAssetProblemCodesV1
{
    public const string RequestInvalid = "organization_fixed_asset_request_invalid";
    public const string CommandMetadataInvalid = "organization_fixed_asset_command_metadata_invalid";
    public const string ReasonRequired = "organization_fixed_asset_reason_required";
    public const string NotFound = "organization_fixed_asset_not_found";
    public const string LocationInvalid = "organization_fixed_asset_location_invalid";
    public const string ClassInvalid = "organization_fixed_asset_class_invalid";
    public const string ClassUnavailable = "organization_fixed_asset_class_unavailable";
    public const string MoneyProfileUnavailable = "organization_fixed_asset_money_profile_unavailable";
    public const string NumberExhausted = "organization_fixed_asset_number_exhausted";
    public const string IdempotencyConflict = "organization_fixed_asset_idempotency_conflict";
    public const string VersionConflict = "organization_fixed_asset_version_conflict";
    public const string Unavailable = "organization_fixed_asset_unavailable";
}

/// <summary>
/// İP-15 (Sinan #1189 7874116494): the optional acquisition date and amount of a card. The amount is a Money: a positive
/// decimal text in the currency <c>AcquisitionCurrencyId</c> (Settings currency identity), exact at the scale of the Settings
/// money profile of <see cref="OperationV1"/> on the acquisition date (never rounded). ASSUMPTION-IP15-FA-3 (reversible): an
/// amount needs its date. There is no invoice link yet (after go-live).
/// </summary>
public static class OrganizationFixedAssetAcquisitionV1
{
    public const string OperationV1 = "organization.fixed-asset-acquisition.v1";
    public const int AmountMaximumLength = 64;
}

/// <summary>
/// A new card. <c>Name</c>: trimmed, 1…200, no control characters. <c>LocationId</c>: an active location of the company
/// (FNS-D146 "tesis/lokasyon"). <c>ClassId</c>: optional; an active entry of the Settings fixed asset class list (FNS-D152).
/// <c>Custodian</c> (zimmetli kişi, free text), <c>SerialNumber</c> and <c>MikroCode</c> (FNS-D153 separate Mikro mapping
/// field) are optional. <c>Reason</c>: mandatory (≤ 4000). The card opens InUse at version 1 with the next number.
/// </summary>
public sealed record CreateOrganizationFixedAssetRequestV1(
    string? Name,
    Guid? LocationId,
    Guid? ClassId,
    string? Custodian,
    string? SerialNumber,
    string? MikroCode,
    string? Reason,
    DateOnly? AcquiredOn = null,
    string? AcquisitionAmount = null,
    Guid? AcquisitionCurrencyId = null);

/// <summary>
/// A new version of a card: every editable field as it should now stand, the status and the expected version (decimal text).
/// The number never changes. An identical card is a no-op (204, no audit).
/// </summary>
public sealed record RecordOrganizationFixedAssetRequestV1(
    string? ExpectedVersion,
    string? Name,
    Guid? LocationId,
    Guid? ClassId,
    string? Custodian,
    string? SerialNumber,
    string? MikroCode,
    string? Status,
    string? Reason,
    DateOnly? AcquiredOn = null,
    string? AcquisitionAmount = null,
    Guid? AcquisitionCurrencyId = null);

/// <summary>One card as the screen shows it (its latest version). <c>Version</c> is decimal text.</summary>
public sealed record OrganizationFixedAssetViewV1(
    Guid Id,
    string Number,
    string Name,
    Guid LocationId,
    string LocationCode,
    string LocationName,
    Guid? ClassId,
    string? Custodian,
    string? SerialNumber,
    string? MikroCode,
    string Status,
    DateOnly? AcquiredOn,
    string? AcquisitionAmount,
    Guid? AcquisitionCurrencyId,
    string? AcquisitionCurrencyCode,
    string Version,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc);

/// <summary>Every card of the company, by number.</summary>
public sealed record OrganizationFixedAssetListViewV1(IReadOnlyList<OrganizationFixedAssetViewV1> FixedAssets);

/// <summary>One selectable location or class (active, of the company).</summary>
public sealed record OrganizationFixedAssetChoiceV1(Guid Id, string Code, string Name);

/// <summary>
/// What a card may point at now: the company's active locations by code, and the active fixed asset classes when the Settings
/// list could be read (<c>ClassesAvailable</c> false otherwise; the card can still be saved without a class).
/// </summary>
public sealed record OrganizationFixedAssetChoicesViewV1(
    IReadOnlyList<OrganizationFixedAssetChoiceV1> Locations,
    bool ClassesAvailable,
    IReadOnlyList<OrganizationFixedAssetChoiceV1> Classes,
    IReadOnlyList<OrganizationFixedAssetChoiceV1> Currencies);

/// <summary>A command's terminal answer (stored for replay). <c>Code</c> is null for a success.</summary>
public sealed record OrganizationFixedAssetCommandAnswerV1(int StatusCode, string? Code, string Title, string Detail);

public sealed record OrganizationFixedAssetCommandResultV1(
    OrganizationFixedAssetCommandAnswerV1 Answer,
    bool IsReplay,
    string OriginalCorrelationId);

/// <summary>The command context the host passes (server-resolved company and actor, correlation, key).</summary>
public sealed record OrganizationFixedAssetCommandMetadataV1(
    Guid CompanyId,
    string ActorId,
    string CorrelationId,
    string? CausationId,
    string SourceChannel,
    string? ClientIpAddress,
    string? UserAgent,
    string IdempotencyKey);

/// <summary>
/// The fixed asset card service. Every read and command is authorized on
/// <see cref="OrganizationFixedAssetPermissionManifestV1.Manage"/> company-wide in the server-resolved company and re-measured
/// before every save; <see cref="UnauthorizedAccessException"/> means 403. One person decides (SAT-D68 precedent): reason,
/// Idempotency-Key, expected version for a new version, one audit event per real change. Nothing is deleted.
/// </summary>
public interface IOrganizationFixedAssetServiceV1
{
    Task<OrganizationFixedAssetListViewV1> ListAsync(CancellationToken cancellationToken = default);

    Task<OrganizationFixedAssetChoicesViewV1> GetChoicesAsync(CancellationToken cancellationToken = default);

    Task<OrganizationFixedAssetCommandResultV1> CreateAsync(CreateOrganizationFixedAssetRequestV1 request,
        OrganizationFixedAssetCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<OrganizationFixedAssetCommandResultV1> RecordAsync(Guid fixedAssetId, RecordOrganizationFixedAssetRequestV1 request,
        OrganizationFixedAssetCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

/// <summary>The answer of a fixed asset class lookup (the Settings owner's list, adapted by the host).</summary>
public enum OrganizationFixedAssetClassOutcomeV1
{
    Found = 1,
    NotFound = 2,
    Inactive = 3,
    Unavailable = 4,
}

/// <summary>
/// The consumer port Organization asks whether a fixed asset class may be chosen for the company. The host adapts the
/// Settings reference list reader; the module default answers <c>Unavailable</c> (fail closed: a card with a class is
/// refused, a card without one is unaffected). It carries no authority.
/// </summary>
public interface IOrganizationFixedAssetClassSourceV1
{
    Task<OrganizationFixedAssetClassOutcomeV1> GetAsync(Guid companyId, Guid classId, CancellationToken cancellationToken);

    /// <summary>The active classes by code, or null when the list cannot be read (fail closed).</summary>
    Task<IReadOnlyList<OrganizationFixedAssetChoiceV1>?> ListActiveAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>The Settings money profile a card's acquisition amount is exact at.</summary>
public sealed record OrganizationFixedAssetMoneyProfileV1(Guid CurrencyId, string CurrencyCode, int Scale, Guid ProfileId, long Version);

/// <summary>
/// <c>Found</c>: an active profile of the company, currency and operation in force on the date. <c>NotFound</c>: none is
/// authored or in force. <c>Unavailable</c>: Settings could not be read or answered malformed data. Settings answers "not
/// authored yet" and "cannot be read" with the same code, so the service answers both NotFound and Unavailable with the
/// same 409 <c>money_profile_unavailable</c>, never stored under the command key; 503 is only an unexpected failure.
/// </summary>
public enum OrganizationFixedAssetMoneyOutcomeV1
{
    Found = 1,
    NotFound = 2,
    Unavailable = 3,
}

/// <summary>The lookup answer; <c>Profile</c> is set only when <c>Outcome</c> is <c>Found</c>.</summary>
public sealed record OrganizationFixedAssetMoneyLookupV1(OrganizationFixedAssetMoneyOutcomeV1 Outcome,
    OrganizationFixedAssetMoneyProfileV1? Profile);

/// <summary>
/// The consumer port Organization asks for the money profile of <see cref="OrganizationFixedAssetAcquisitionV1.OperationV1"/>
/// in one currency on one date. The host adapts the Settings prerequisite provider; the module default is
/// <c>Unavailable</c> (fail closed). A Settings access denial is <see cref="UnauthorizedAccessException"/>. It carries no
/// authority.
/// </summary>
public interface IOrganizationFixedAssetMoneySourceV1
{
    Task<OrganizationFixedAssetMoneyLookupV1> GetAsync(Guid companyId, Guid currencyId, DateOnly effectiveOn,
        CancellationToken cancellationToken);

    /// <summary>The Settings currency identities an amount may be entered in (Id, ISO code, name); empty when unwired.</summary>
    IReadOnlyList<OrganizationFixedAssetChoiceV1> Currencies { get; }
}

/// <summary>The store could not be read or written (503); never a business answer and never consumes the command key.</summary>
public sealed class OrganizationFixedAssetUnavailableException() : Exception("Demirbaş kayıtları şu anda okunamıyor veya yazılamıyor.");
