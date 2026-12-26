using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006 (Q-14): the customer returns of an own-only actor are the ones they prepared and the ones of an invoice made from an
/// order they see. A hidden return is 404 like a missing one, asked before the key's replay, the version and the state.
/// </summary>
public sealed partial class SalesCustomerReturnService
{
    /// <summary>AG-006: the "all sales records" name (see <see cref="SalesDraftServiceBindings.RecordsAllReadPermission"/>).</summary>
    internal string RecordsAllReadPermission { get; init; } = SalesDraftServiceBindings.ProposedRecordsAllRead;

    private async Task<RecordVisibilityV1> RecordVisibilityAsync(Scope scope, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, scope.CompanyId, scope.ActorId,
            cancellationToken);
        return Matches(scope.CompanyId, scope.ActorId) ? visibility : throw new SalesDraftServiceException(403, "forbidden");
    }

    private async Task RequireVisibleReturnAsync(Scope scope, string permission, Guid customerReturnId, CancellationToken cancellationToken)
    {
        if (!await SeesReturnAsync(scope, permission, customerReturnId, cancellationToken))
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
    }

    private Task<bool> SeesReturnAsync(Scope scope, string permission, Guid customerReturnId, CancellationToken cancellationToken) =>
        SeesAsync(scope, permission, customerReturnId,
            (store, ids, visibility) => store.VisibleCustomerReturnsAsync(ids, visibility, cancellationToken), cancellationToken);

    /// <summary>The original invoice of a new return: hidden, it is refused exactly like a missing one.</summary>
    private async Task RequireVisibleInvoiceAsync(Scope scope, Guid invoiceId, CancellationToken cancellationToken)
    {
        if (!await SeesAsync(scope, WritePermission, invoiceId,
                (store, ids, visibility) => store.VisibleInvoicesAsync(ids, visibility, cancellationToken), cancellationToken))
        {
            throw new SalesDraftServiceException(422, SalesCustomerReturnProblemCodesV1.InvoiceNotFound,
                [new("originalInvoiceId", SalesCustomerReturnProblemCodesV1.InvoiceNotFound)]);
        }
    }

    private async Task<bool> SeesAsync(Scope scope, string permission, Guid id,
        Func<ISalesDocumentVisibilityStoreV1, IReadOnlyCollection<Guid>, RecordVisibilityV1, Task<IReadOnlySet<Guid>>> read,
        CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        return visibility.Kind == RecordVisibilityKindV1.All
            || (await StoreAsync(scope, () => SalesDocumentVisibilityV1.AmongAsync(documentVisibility, visibility, [id],
                (store, ids) => read(store, ids, visibility)), cancellationToken, permission)).Contains(id);
    }
}
