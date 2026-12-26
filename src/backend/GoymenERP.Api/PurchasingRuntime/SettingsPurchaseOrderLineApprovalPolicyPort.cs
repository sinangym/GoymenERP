using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>AG-031 host adapter: the Settings owner's published rule as Purchasing reads it. Nothing published is "off"; a failed read is
/// the owner's exception and never "off". Who the general managers are is Identity's fact, read only while the rule is on.</summary>
public sealed class SettingsPurchaseOrderLineApprovalPolicyPort(ISettingsPurchaseOrderLineApprovalPolicyProviderV1 settings, IPermissionHolderListPortV1 identity)
    : IPurchaseOrderLineApprovalPolicyPortV1
{
    public async Task<PurchaseOrderLineApprovalPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (await settings.GetAsync(companyId, cancellationToken) is not { } policy) return PurchaseOrderLineApprovalPolicyV1.Disabled(companyId);
        var approvers = policy.Enabled ? await IdentityPurchaseGeneralManagerReadPort.ListAsync(identity, companyId, cancellationToken) : null;
        return new(policy.CompanyId, policy.Version, policy.Enabled,
            policy is { DepartmentLimit: { } department, InvestmentUpperLimit: { } investment } ? new PurchaseOrderLineApprovalLimits(department, investment) : null,
            policy.SecondManagerUserId?.ToString("D"),
            policy.Departments.Where(item => item.ResponsibleUserId is not null).ToDictionary(item => item.DepartmentId, item => item.ResponsibleUserId!.Value.ToString("D")),
            policy.Departments.ToDictionary(item => item.DepartmentId, item => item.Name),
            approvers?.Where(holder => holder.IsGeneralManager).Select(holder => holder.UserId.ToString("D")).ToArray(),
            approvers?.Select(holder => holder.UserId.ToString("D")).ToArray());
    }
}

/// <summary>
/// AG-031 host adapter: whether a person is the general manager among those who may take the investment steps now (Identity's own fact).
/// A general manager without that permission takes no step, so no pair of the same person can arise from them.
/// </summary>
public sealed class IdentityPurchaseGeneralManagerReadPort(IPermissionHolderListPortV1 identity) : ISettingsGeneralManagerReadPortV1
{
    public async Task<bool> IsGeneralManagerAsync(Guid companyId, Guid userId, CancellationToken cancellationToken = default) =>
        (await ListAsync(identity, companyId, cancellationToken)).Any(holder => holder.UserId == userId && holder.IsGeneralManager);

    internal static async Task<IReadOnlyList<PermissionHolderV1>> ListAsync(IPermissionHolderListPortV1 identity, Guid companyId, CancellationToken cancellationToken)
    {
        var answer = await identity.ListAsync(new(companyId, PurchaseOrderLineApprovalPermissionNamesV1.ApproveInvestment), cancellationToken);
        return answer.Outcome == UserDirectoryOutcomeV1.Found
            ? answer.Holders
            : throw new InvalidOperationException("The holders of the investment approval could not be read.");
    }
}
