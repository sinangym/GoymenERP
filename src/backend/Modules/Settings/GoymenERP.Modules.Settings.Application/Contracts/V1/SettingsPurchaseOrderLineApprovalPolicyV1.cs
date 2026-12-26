using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>AG-031 (ALS-D136, ALS-D140): registration only. No role, grant, seed or Critical classification is supplied.</summary>
public static class SettingsPurchaseOrderLineApprovalPolicyPermissionsV1
{
    public const string Manage = "settings.purchase-order-line-approval-policies.manage";
}

public static class PurchaseOrderLineApprovalPolicyCodesV1
{
    public const string RequestInvalid = "settings_purchase_order_line_approval_policy_request_invalid";

    /// <summary>The setting cannot be on: a limit, the second manager, the departments or one department's responsible person is missing.</summary>
    public const string Incomplete = "settings_purchase_order_line_approval_policy_incomplete";

    /// <summary>The second manager is the general manager, so an investment line could never get its second, different person.</summary>
    public const string SecondManagerIsGeneralManager = "settings_purchase_order_line_approval_policy_second_manager_is_general_manager";
    public const string VersionConflict = "settings_purchase_order_line_approval_policy_version_conflict";
    public const string IdempotencyConflict = "settings_purchase_order_line_approval_policy_idempotency_conflict";
    public const string ProviderUnavailable = "settings_provider_unavailable";
    public const string AccessDenied = "settings_access_denied";
    public const string ProfileInvalid = "settings_profile_invalid";
}

/// <summary>One department whose expense lines one person decides. No other module keeps a department list, so the setting names it.</summary>
public sealed record SettingsPurchaseApprovalDepartmentV1(Guid DepartmentId, string Name, Guid? ResponsibleUserId);

/// <summary>
/// The company's published rule of deciding a purchase order line by line. Amounts are net of VAT in Turkish lira. A policy that is
/// <paramref name="Enabled"/> is complete; one that is off may be half filled. What an amount limit is compared with is Purchasing's rule.
/// </summary>
public sealed record SettingsPurchaseOrderLineApprovalPolicyV1(Guid CompanyId, Guid PolicyId, long Version, bool Enabled,
    decimal? DepartmentLimit, decimal? InvestmentUpperLimit, Guid? SecondManagerUserId, IReadOnlyList<SettingsPurchaseApprovalDepartmentV1> Departments);

public interface ISettingsPurchaseOrderLineApprovalPolicyProviderV1
{
    /// <summary>The policy in force, or null when none is published: the company does not decide its orders line by line.</summary>
    Task<SettingsPurchaseOrderLineApprovalPolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>The host's read of who the general manager is. A failed read is an exception, never "no".</summary>
public interface ISettingsGeneralManagerReadPortV1
{
    Task<bool> IsGeneralManagerAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishPurchaseOrderLineApprovalPolicyRequestV1(string? ExpectedVersion, bool Enabled, string? DepartmentLimit,
    string? InvestmentUpperLimit, Guid? SecondManagerUserId, IReadOnlyList<SettingsPurchaseApprovalDepartmentV1>? Departments, string? Reason);

public sealed record PurchaseOrderLineApprovalPolicyVersionViewV1(Guid PolicyId, string Version, bool Enabled, string? DepartmentLimit,
    string? InvestmentUpperLimit, Guid? SecondManagerUserId, IReadOnlyList<SettingsPurchaseApprovalDepartmentV1> Departments,
    string PublishedBy, DateTimeOffset PublishedAtUtc, string Reason);

/// <summary>Null Current and version "0" explicitly mean that no policy has been published.</summary>
public sealed record PurchaseOrderLineApprovalPolicyViewV1(Guid CompanyId, string Version, PurchaseOrderLineApprovalPolicyVersionViewV1? Current,
    IReadOnlyList<PurchaseOrderLineApprovalPolicyVersionViewV1> Versions);

public interface ISettingsPurchaseOrderLineApprovalPolicyAdministrationV1
{
    Task<PurchaseOrderLineApprovalPolicyViewV1> ReadAsync(CancellationToken cancellationToken = default);
    Task<CompanyPolicyCommandResultV1> PublishAsync(PublishPurchaseOrderLineApprovalPolicyRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}
