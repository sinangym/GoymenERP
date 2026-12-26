using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-006 (Q-14): which of the asked purchasing records an own-only actor sees. A document follows its order: whoever sees the order
/// sees it, whoever recorded it. Reads only; an id of another company or of no record is simply not in the answer.
/// </summary>
public interface IPurchasingDocumentVisibilityStoreV1
{
    Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);

    /// <summary>The preparer of the first or the current content; a service part of a mixed order also follows its purchase order.</summary>
    Task<IReadOnlySet<Guid>> VisibleServiceOrdersAsync(IReadOnlyCollection<Guid> serviceOrderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);

    /// <summary>Who recorded the invoice, and whoever sees an order it is matched to (goods, service or additional cost).</summary>
    Task<IReadOnlySet<Guid>> VisibleIncomingInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);
}
