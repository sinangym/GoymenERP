using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>SAT-D344 (AG-058-19): registration only. No role, grant, seed or Critical classification is supplied.</summary>
public static class SettingsWeighingDifferencePolicyPermissionsV1
{
    public const string Manage = "settings.weighing-difference-policies.manage";
}

public static class WeighingDifferencePolicyCodesV1
{
    public const string RequestInvalid = "settings_weighing_difference_policy_request_invalid";
    public const string VersionConflict = "settings_weighing_difference_policy_version_conflict";
    public const string IdempotencyConflict = "settings_weighing_difference_policy_idempotency_conflict";
    public const string ProviderUnavailable = "settings_provider_unavailable";
    public const string AccessDenied = "settings_access_denied";
    public const string ProfileInvalid = "settings_profile_invalid";
}

/// <summary>
/// SAT-D344: the company's single published rate of the sales weighing difference (no product or operation profile). The kg above
/// the recorded stock, measured against the dispatch note total, completes by itself BELOW the rate and waits for an approver at or
/// above it (SAT-D341). The weighing record stores the rate it was judged with; a later publication never changes it. The
/// theoretical/scale bands (SAT-D324) are not here: their values are still open (OPEN-004). Nothing is calculated here.
/// </summary>
public sealed record SettingsWeighingDifferencePolicyV1(
    Guid CompanyId, Guid PolicyId, long Version, decimal ExcessApprovalRatePercent);

public interface ISettingsWeighingDifferencePolicyProviderV1
{
    /// <summary>The policy in force, or null when none is published: "not entered" is never a starting value, every excess then waits for an approver.</summary>
    Task<SettingsWeighingDifferencePolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishWeighingDifferencePolicyRequestV1(
    string? ExpectedVersion, string? ExcessApprovalRatePercent, string? Reason);

public sealed record WeighingDifferencePolicyVersionViewV1(
    Guid PolicyId, string Version, string ExcessApprovalRatePercent,
    string PublishedBy, DateTimeOffset PublishedAtUtc, string Reason);

/// <summary>Null Current and version "0" explicitly mean that no policy has been published.</summary>
public sealed record WeighingDifferencePolicyViewV1(
    Guid CompanyId, string Version, WeighingDifferencePolicyVersionViewV1? Current,
    IReadOnlyList<WeighingDifferencePolicyVersionViewV1> Versions);

public interface ISettingsWeighingDifferencePolicyAdministrationV1
{
    Task<WeighingDifferencePolicyViewV1> ReadAsync(CancellationToken cancellationToken = default);
    Task<CompanyPolicyCommandResultV1> PublishAsync(PublishWeighingDifferencePolicyRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}
