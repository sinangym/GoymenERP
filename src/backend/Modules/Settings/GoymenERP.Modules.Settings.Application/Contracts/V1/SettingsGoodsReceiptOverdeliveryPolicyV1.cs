using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>ALS-D114 (AG-177): registration only. No role, grant, seed or Critical classification is supplied.</summary>
public static class SettingsGoodsReceiptOverdeliveryPolicyPermissionsV1
{
    public const string Manage = "settings.goods-receipt-overdelivery-policies.manage";
}

public static class GoodsReceiptOverdeliveryPolicyCodesV1
{
    public const string RequestInvalid = "settings_goods_receipt_overdelivery_policy_request_invalid";
    public const string VersionConflict = "settings_goods_receipt_overdelivery_policy_version_conflict";
    public const string IdempotencyConflict = "settings_goods_receipt_overdelivery_policy_idempotency_conflict";
    public const string ProviderUnavailable = "settings_provider_unavailable";
    public const string AccessDenied = "settings_access_denied";
    public const string ProfileInvalid = "settings_profile_invalid";
}

/// <summary>
/// ALS-D114: the company's published overdelivery thresholds. An excess up to <paramref name="WarningPercent"/> is silent, up to
/// <paramref name="ApprovalPercent"/> a warning, above it an approval. The receipt stores the version it was judged with; a later
/// publication never changes it. No excess is calculated here.
/// </summary>
public sealed record SettingsGoodsReceiptOverdeliveryPolicyV1(
    Guid CompanyId, Guid PolicyId, long Version, decimal WarningPercent, decimal ApprovalPercent);

public interface ISettingsGoodsReceiptOverdeliveryPolicyProviderV1
{
    /// <summary>The policy in force, or null when none is published: "not entered" is never a zero.</summary>
    Task<SettingsGoodsReceiptOverdeliveryPolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishGoodsReceiptOverdeliveryPolicyRequestV1(
    string? ExpectedVersion, string? WarningPercent, string? ApprovalPercent, string? Reason);

public sealed record GoodsReceiptOverdeliveryPolicyVersionViewV1(
    Guid PolicyId, string Version, string WarningPercent, string ApprovalPercent,
    string PublishedBy, DateTimeOffset PublishedAtUtc, string Reason);

/// <summary>Null Current and version "0" explicitly mean that no policy has been published.</summary>
public sealed record GoodsReceiptOverdeliveryPolicyViewV1(
    Guid CompanyId, string Version, GoodsReceiptOverdeliveryPolicyVersionViewV1? Current,
    IReadOnlyList<GoodsReceiptOverdeliveryPolicyVersionViewV1> Versions);

public interface ISettingsGoodsReceiptOverdeliveryPolicyAdministrationV1
{
    Task<GoodsReceiptOverdeliveryPolicyViewV1> ReadAsync(CancellationToken cancellationToken = default);
    Task<CompanyPolicyCommandResultV1> PublishAsync(PublishGoodsReceiptOverdeliveryPolicyRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}
