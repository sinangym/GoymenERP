namespace GoymenERP.Modules.Organization.Application.Contracts;

/// <summary>
/// İP-15 / FNS-D142 (Sinan #1189 7874130749, "Finans onun adına girer; sade bir çalışan listesi"): the Organization owner's
/// name for the company's employee list. Module placement is an implementation detail (reversible). Registered, NOT
/// granted (human grant gate). Company-wide only. Not Critical.
/// </summary>
public static class OrganizationEmployeePermissionManifestV1
{
    /// <summary>Read the company's employee list and add, rename, deactivate, reactivate or link an employee.</summary>
    public const string Manage = "organization.employees.manage";
}

/// <summary>Technical bounds (storage shape, not policy). Personal data is minimal: a code, a display name, an optional user link.</summary>
public static class OrganizationEmployeeInputLimitsV1
{
    public const int CodeMaximumLength = 32;
    public const int NameMaximumLength = 200;
    public const int ReasonMaximumLength = 4000;

    /// <summary>Technical bounds of the user picker (the Identity directory's own page and query bounds), not a policy.</summary>
    public const int UserQueryMaximumLength = 100;
    public const int UserChoicePageSize = 50;
}

public static class OrganizationEmployeeProblemCodesV1
{
    public const string RequestInvalid = "organization_employee_request_invalid";
    public const string CommandMetadataInvalid = "organization_employee_command_metadata_invalid";
    public const string ReasonRequired = "organization_employee_reason_required";
    public const string CodeConflict = "organization_employee_code_conflict";
    public const string NotFound = "organization_employee_not_found";
    public const string UserInvalid = "organization_employee_user_invalid";
    public const string UserAlreadyLinked = "organization_employee_user_already_linked";
    public const string IdempotencyConflict = "organization_employee_idempotency_conflict";
    public const string VersionConflict = "organization_employee_version_conflict";
    public const string Unavailable = "organization_employee_unavailable";
}

/// <summary>
/// A new employee. <c>Code</c>: 1…32 of A–Z, 0–9, '.', '_', '-' starting with a letter or digit, unique in the company and
/// immutable. <c>Name</c>: trimmed, 1…200, no control characters. <c>UserId</c>: optional ERP user (an active member of the
/// company) the employee is, linked to at most one active employee. <c>Reason</c>: mandatory.
/// </summary>
public sealed record CreateOrganizationEmployeeRequestV1(string? Code, string? Name, Guid? UserId, string? Reason);

/// <summary>A new version: rename, link/unlink the user, deactivate or reactivate (the code never changes). Nothing is deleted.</summary>
public sealed record RecordOrganizationEmployeeRequestV1(string? ExpectedVersion, string? Name, Guid? UserId, bool? Active,
    string? Reason);

/// <summary>
/// <c>UserDisplayName</c>: the linked user's directory name, or <c>null</c> when there is no link or the directory could not
/// answer (the list still loads; the link itself is never hidden).
/// </summary>
public sealed record OrganizationEmployeeViewV1(Guid Id, string Code, string Name, Guid? UserId, string? UserDisplayName,
    bool Active, string Version, string RecordedBy, DateTimeOffset RecordedAtUtc);

/// <summary>One active company member the employee can be linked to (directory display name only).</summary>
public sealed record OrganizationEmployeeUserChoiceV1(Guid Id, string DisplayName);

/// <summary>The active members matching the query, by display name; <c>HasMore</c>: narrow the query.</summary>
public sealed record OrganizationEmployeeUserChoicesViewV1(IReadOnlyList<OrganizationEmployeeUserChoiceV1> Users, bool HasMore);

public sealed record OrganizationEmployeeListViewV1(IReadOnlyList<OrganizationEmployeeViewV1> Employees);

public sealed record OrganizationEmployeeCommandAnswerV1(int StatusCode, string? Code, string Title, string Detail);

public sealed record OrganizationEmployeeCommandResultV1(OrganizationEmployeeCommandAnswerV1 Answer, bool IsReplay,
    string OriginalCorrelationId);

/// <summary>The command context the host passes (server-resolved company and actor, correlation, key).</summary>
public sealed record OrganizationEmployeeCommandMetadataV1(
    Guid CompanyId,
    string ActorId,
    string CorrelationId,
    string? CausationId,
    string SourceChannel,
    string? ClientIpAddress,
    string? UserAgent,
    string IdempotencyKey);

public interface IOrganizationEmployeeServiceV1
{
    Task<OrganizationEmployeeListViewV1> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>The user picker: active company members whose display name contains <paramref name="query"/> (blank: all).</summary>
    Task<OrganizationEmployeeUserChoicesViewV1> SearchUsersAsync(string? query, CancellationToken cancellationToken = default);

    Task<OrganizationEmployeeCommandResultV1> CreateAsync(CreateOrganizationEmployeeRequestV1 request,
        OrganizationEmployeeCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<OrganizationEmployeeCommandResultV1> RecordAsync(Guid employeeId, RecordOrganizationEmployeeRequestV1 request,
        OrganizationEmployeeCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

/// <summary>One employee as a consuming module (Finance expense claims and advances) sees it.</summary>
public sealed record OrganizationEmployeeV1(Guid Id, string Code, string Name, Guid? UserId, bool Active, long Version);

public enum OrganizationEmployeeLookupOutcomeV1
{
    Found = 1,
    NotFound = 2,
    Inactive = 3,
    Unavailable = 4,
}

public sealed record OrganizationEmployeeLookupV1(OrganizationEmployeeLookupOutcomeV1 Outcome, OrganizationEmployeeV1? Employee);

/// <summary>
/// The read port Finance asks for an employee of the server-resolved company: by id, or the active employee linked to an ERP
/// user. It applies no Organization permission; the consumer authorizes its own read. Failures are <c>Unavailable</c>.
/// </summary>
public interface IOrganizationEmployeeReaderV1
{
    Task<OrganizationEmployeeLookupV1> GetAsync(Guid companyId, Guid employeeId, CancellationToken cancellationToken = default);

    Task<OrganizationEmployeeLookupV1> FindByUserAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Every active employee ordered by code; <c>null</c> when the store cannot answer (fail closed).</summary>
    Task<IReadOnlyList<OrganizationEmployeeV1>?> ListActiveAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The consumer port Organization asks whether an ERP user is an active member of the company (host adapts Identity).
/// <c>null</c> means the answer is unavailable (fail closed). It carries no authority.
/// </summary>
public interface IOrganizationEmployeeUserSourceV1
{
    Task<bool?> IsActiveMemberAsync(Guid companyId, string actorId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Active members by display-name fragment, one page; <c>null</c> when unavailable or denied.</summary>
    Task<OrganizationEmployeeUserChoicesViewV1?> SearchAsync(Guid companyId, string actorId, string? query,
        CancellationToken cancellationToken);

    /// <summary>Display names of the given (already linked) users; <c>null</c> when unavailable or denied.</summary>
    Task<IReadOnlyDictionary<Guid, string>?> ResolveAsync(Guid companyId, string actorId, IReadOnlyList<Guid> userIds,
        CancellationToken cancellationToken);
}

/// <summary>The store could not be read or written (503).</summary>
public sealed class OrganizationEmployeeUnavailableException() : Exception("Çalışan listesi şu anda okunamıyor veya yazılamıyor.");
