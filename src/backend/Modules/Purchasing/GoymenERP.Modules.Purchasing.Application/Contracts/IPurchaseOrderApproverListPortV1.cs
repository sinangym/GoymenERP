namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// ASSUMPTION-ALSD165-1: the people who may give an order's one approval now. Purchasing reads it only to say why an order waits; it
/// grants nothing and decides nobody's approval.
/// </summary>
public interface IPurchaseOrderApproverListPortV1
{
    /// <returns>The user ids, or null when they cannot be read: the order then waits without this reason.</returns>
    Task<IReadOnlyCollection<string>?> ListAsync(Guid companyId, CancellationToken cancellationToken = default);
}
