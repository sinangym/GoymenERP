using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.SalesRuntime;

/// <summary>SAT-D543: asks Identity whether the plan-excess approver also holds the Sales over-delivery approval.</summary>
internal sealed class LogisticsSalesOverDeliveryApproverHost(IUserPermissionHolderReadPortV1 holders)
    : ILogisticsSalesOverDeliveryApproverPortV1
{
    public async Task<bool> MayApproveOverDeliveryAsync(Guid companyId, string actorId, string approverId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(approverId, out var userId) || userId == Guid.Empty) return false;
        try
        {
            var answer = await holders.HoldsAsync(new(companyId, actorId, userId, SalesPermissionManifestV1.OrdersOverDeliveryApprove),
                cancellationToken);
            return answer is { Outcome: UserDirectoryOutcomeV1.Found, Holds: true };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }
}
