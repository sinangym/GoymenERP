namespace GoymenERP.Modules.Logistics.Application.Contracts;

/// <summary>
/// SAT-D543: whether the person who approved a plan excess ALSO holds the Sales over-delivery approval in the company now.
/// Only then does that one approval pass the Sales gate. A missing, failing or unreadable answer is false (Sales asks).
/// </summary>
public interface ILogisticsSalesOverDeliveryApproverPortV1
{
    Task<bool> MayApproveOverDeliveryAsync(Guid companyId, string actorId, string approverId, CancellationToken cancellationToken);
}
