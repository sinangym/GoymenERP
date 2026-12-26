using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>ASSUMPTION-ALSD165-1 host adapter: who holds the order approval permission is Identity's fact.</summary>
public sealed class IdentityPurchaseOrderApproverListPort(IPermissionHolderListPortV1 identity) : IPurchaseOrderApproverListPortV1
{
    public async Task<IReadOnlyCollection<string>?> ListAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        var answer = await identity.ListAsync(new(companyId, PurchasingPermissionManifestV1.OrdersApprove), cancellationToken);
        return answer.Outcome == UserDirectoryOutcomeV1.Found ? [.. answer.Holders.Select(holder => holder.UserId.ToString("D"))] : null;
    }
}
