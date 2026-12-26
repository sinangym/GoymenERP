using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// AG-006: which of the given Sales documents the visibility covers. An order is its preparer's and its
/// sales owner's; a document made from an order (invoice, subcontract invoice, customer return) is its own preparer's and also
/// belongs to whoever sees an order it is made from, whoever issued it. Seeing is reading only: it confers no command.
/// The answer is a subset of the asked ids under the company filter; a missing, foreign or hidden id is simply absent.
/// </summary>
public interface ISalesDocumentVisibilityStoreV1
{
    Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);

    /// <summary>The newest orders the visibility covers, at most <paramref name="take"/>: the filter of an owner that cannot see whose they are.</summary>
    Task<IReadOnlyList<Guid>> ListVisibleOrderIdsAsync(RecordVisibilityV1 visibility, int take, CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> VisibleInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> VisibleSubcontractInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> VisibleCustomerReturnsAsync(IReadOnlyCollection<Guid> customerReturnIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default);
}
