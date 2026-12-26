namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// İP-15 / FNS-D145 (YOL-D72): the Settings owner's name for maintaining the company's cost centers. Registered, NOT granted:
/// no role, seed or user receives it here (a human grant gate; who holds it is NEEDS-SINAN). Company-wide only. Not Critical.
/// </summary>
public static class SettingsCostCenterPermissionManifestV1
{
    /// <summary>Read the company's cost centers and add, rename, deactivate or reactivate them.</summary>
    public const string Manage = "settings.cost-centers.manage";
}

/// <summary>
/// FNS-D145: the two levels of a cost center. A department ("bölüm") has no parent; a line/plant ("hat/tesis") belongs to
/// exactly one department of the same company, fixed when it is created.
/// </summary>
public enum SettingsCostCenterLevelV1
{
    Department = 1,
    Line = 2,
}

/// <summary>The stored and transported spelling of the two levels.</summary>
public static class SettingsCostCenterLevelsV1
{
    public const string DepartmentCode = "Department";
    public const string LineCode = "Line";

    public static string? CodeOf(SettingsCostCenterLevelV1 level) => level switch
    {
        SettingsCostCenterLevelV1.Department => DepartmentCode,
        SettingsCostCenterLevelV1.Line => LineCode,
        _ => null,
    };

    public static SettingsCostCenterLevelV1? FromCode(string? code) => code switch
    {
        DepartmentCode => SettingsCostCenterLevelV1.Department,
        LineCode => SettingsCostCenterLevelV1.Line,
        _ => null,
    };
}

/// <summary>
/// FNS-D145 names the seven departments ("bölüm"): Üretim, Depo, Satış, Satınalma, Finans/Muhasebe, Yönetim, Bakım. A department
/// carries exactly one of these kinds, fixed when it is created (FNS-D149 derives the 7/A main account from it); its code and
/// name are the company's. A line/plant carries no kind of its own: it is its department's.
/// </summary>
public enum SettingsCostCenterDepartmentKindV1
{
    Production = 1,
    Warehouse = 2,
    Sales = 3,
    Purchasing = 4,
    FinanceAccounting = 5,
    Management = 6,
    Maintenance = 7,
}

/// <summary>The stored and transported spelling of the seven department kinds.</summary>
public static class SettingsCostCenterDepartmentKindsV1
{
    public static IReadOnlyList<string> All { get; } =
        ["Production", "Warehouse", "Sales", "Purchasing", "FinanceAccounting", "Management", "Maintenance"];

    public static string CodeOf(SettingsCostCenterDepartmentKindV1 kind) => kind switch
    {
        SettingsCostCenterDepartmentKindV1.Production => "Production",
        SettingsCostCenterDepartmentKindV1.Warehouse => "Warehouse",
        SettingsCostCenterDepartmentKindV1.Sales => "Sales",
        SettingsCostCenterDepartmentKindV1.Purchasing => "Purchasing",
        SettingsCostCenterDepartmentKindV1.FinanceAccounting => "FinanceAccounting",
        SettingsCostCenterDepartmentKindV1.Management => "Management",
        SettingsCostCenterDepartmentKindV1.Maintenance => "Maintenance",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static SettingsCostCenterDepartmentKindV1? FromCode(string? code) => code switch
    {
        "Production" => SettingsCostCenterDepartmentKindV1.Production,
        "Warehouse" => SettingsCostCenterDepartmentKindV1.Warehouse,
        "Sales" => SettingsCostCenterDepartmentKindV1.Sales,
        "Purchasing" => SettingsCostCenterDepartmentKindV1.Purchasing,
        "FinanceAccounting" => SettingsCostCenterDepartmentKindV1.FinanceAccounting,
        "Management" => SettingsCostCenterDepartmentKindV1.Management,
        "Maintenance" => SettingsCostCenterDepartmentKindV1.Maintenance,
        _ => null,
    };
}

/// <summary>Published problem codes of the cost center routes.</summary>
public static class SettingsCostCenterProblemCodesV1
{
    public const string RequestInvalid = "settings_cost_center_request_invalid";
    public const string CommandMetadataInvalid = "settings_cost_center_command_metadata_invalid";
    public const string ReasonRequired = "settings_cost_center_reason_required";
    public const string ReasonTooLong = "settings_cost_center_reason_too_long";
    public const string CodeConflict = "settings_cost_center_code_conflict";
    public const string EntryNotFound = "settings_cost_center_not_found";
    public const string ParentInvalid = "settings_cost_center_parent_invalid";
    public const string HasActiveLines = "settings_cost_center_has_active_lines";
    public const string ParentInactive = "settings_cost_center_parent_inactive";
    public const string IdempotencyConflict = "settings_cost_center_idempotency_conflict";
    public const string VersionConflict = "settings_cost_center_version_conflict";
    public const string ProviderUnavailable = "settings_provider_unavailable";
    public const string ProfileInvalid = "settings_profile_invalid";
    public const string AccessDenied = "settings_access_denied";
}

/// <summary>
/// A new cost center. <c>Level</c>: "Department" or "Line". <c>ParentId</c>: null for a department; for a line the id of an
/// active department of the company (fixed once created). <c>Code</c>: 1…32 characters of A–Z, 0–9, '.', '_', '-' starting
/// with a letter or digit, exactly as written, unique within the company and immutable. <c>Name</c>: trimmed, 1…200
/// characters, no control characters. <c>Reason</c>: mandatory (≤ 4000). <c>DepartmentKind</c>: for a department one of the
/// seven FNS-D145 kinds (mandatory, immutable); for a line null. The cost center is created active at version 1.
/// </summary>
public sealed record CreateSettingsCostCenterRequestV1(
    string? Level,
    Guid? ParentId,
    string? Code,
    string? Name,
    string? Reason,
    string? DepartmentKind = null);

/// <summary>
/// A new version: rename, deactivate or reactivate (code, level and parent never change). <c>ExpectedVersion</c> is the latest
/// stored version as decimal text. A department with an active line cannot be deactivated, and a line cannot be reactivated
/// under an inactive department. An identical name and state is a no-op (204, no audit).
/// </summary>
public sealed record RecordSettingsCostCenterRequestV1(
    string? ExpectedVersion,
    string? Name,
    bool? Active,
    string? Reason);

/// <summary>
/// One cost center as the administration shows it (its latest version). <c>Version</c> is decimal text.
/// <c>DepartmentKind</c> is set for a department and null for a line.
/// </summary>
public sealed record SettingsCostCenterViewV1(
    Guid Id,
    string Level,
    string? DepartmentKind,
    Guid? ParentId,
    string Code,
    string Name,
    bool Active,
    string Version,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc);

/// <summary>Every cost center of the company (active and inactive): departments by code, each followed by its lines by code.</summary>
public sealed record SettingsCostCenterListViewV1(IReadOnlyList<SettingsCostCenterViewV1> CostCenters);

/// <summary>A command's terminal answer (stored for replay). <c>Code</c> is null for a success.</summary>
public sealed record SettingsCostCenterCommandAnswerV1(int StatusCode, string? Code, string Title, string Detail);

public sealed record SettingsCostCenterCommandResultV1(
    SettingsCostCenterCommandAnswerV1 Answer,
    bool IsReplay,
    string OriginalCorrelationId);

/// <summary>
/// The cost center administration (FNS-D145). Every read and command is authorized first on
/// <see cref="SettingsCostCenterPermissionManifestV1.Manage"/> company-wide in the server-resolved company and re-measured
/// before every save. <see cref="UnauthorizedAccessException"/> means 403. One person decides (SAT-D68 precedent): a mandatory
/// reason, Idempotency-Key, expected version for a new version and one audit event per real change (none for a no-op).
/// Nothing is seeded: the company enters its departments and lines.
/// </summary>
public interface ISettingsCostCenterAdministrationV1
{
    Task<SettingsCostCenterListViewV1> GetAsync(CancellationToken cancellationToken = default);

    Task<SettingsCostCenterCommandResultV1> CreateAsync(CreateSettingsCostCenterRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<SettingsCostCenterCommandResultV1> RecordAsync(Guid costCenterId, RecordSettingsCostCenterRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

/// <summary>
/// One cost center as a consuming module sees it (its latest version). <c>DepartmentKind</c> is the department's kind; for a
/// line it is its department's (FNS-D149 derives the 7/A main account from it).
/// </summary>
public sealed record SettingsCostCenterV1(
    Guid Id,
    SettingsCostCenterLevelV1 Level,
    Guid? ParentId,
    string Code,
    string Name,
    bool Active,
    long Version,
    SettingsCostCenterDepartmentKindV1 DepartmentKind);

/// <summary>
/// The answer of a cost center lookup. <c>Found</c>: exists and active (for a line, its department is active too).
/// <c>Inactive</c>: exists but must not be chosen for new records. <c>NotFound</c>: unknown or of another company.
/// <c>Unavailable</c>: the owner could not answer; the consumer fails closed.
/// </summary>
public enum SettingsCostCenterLookupOutcomeV1
{
    Found = 1,
    NotFound = 2,
    Inactive = 3,
    Unavailable = 4,
}

/// <summary>A lookup answer; <c>CostCenter</c> is set for <c>Found</c> and <c>Inactive</c> only.</summary>
public sealed record SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1 Outcome, SettingsCostCenterV1? CostCenter);

/// <summary>
/// The read port expense, purchasing and finance modules ask for a cost center (FNS-D145: mandatory on an expense line). The
/// caller passes the company of its record; it must equal the server-resolved company, otherwise
/// <c>settings_access_denied</c>. It applies no Settings permission: the calling module authorizes its own read. Which level
/// an expense line may carry is the consumer's rule.
/// </summary>
public interface ISettingsCostCenterReaderV1
{
    Task<SettingsCostCenterLookupV1> GetAsync(Guid companyId, Guid costCenterId, CancellationToken cancellationToken = default);

    /// <summary>
    /// İP-15 / FNS-D145: the active line/plant cost centers whose department is active too (what an expense line may carry),
    /// by department code then line code; <c>null</c> when the owner cannot answer or its data is malformed (fail closed).
    /// The same company rule as <see cref="GetAsync"/>.
    /// </summary>
    Task<IReadOnlyList<SettingsCostCenterV1>?> ListActiveLinesAsync(Guid companyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The company's departments (top level only), active and inactive, by code — what an account mapping keeps by department
    /// (C's mapping screen shows an inactive one's name on an old mapping). <c>null</c> when the owner cannot answer or its data
    /// is malformed (fail closed). The same company rule as <see cref="GetAsync"/>.
    /// </summary>
    Task<IReadOnlyList<SettingsCostCenterV1>?> ListDepartmentsAsync(Guid companyId, CancellationToken cancellationToken = default);
}
