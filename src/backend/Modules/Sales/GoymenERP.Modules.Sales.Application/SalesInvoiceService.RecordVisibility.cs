using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006 (Q-14): the invoices of an own-only actor are the ones they prepared and the ones made from an order they see. A hidden
/// invoice is 404 like a missing one, asked before the key's replay, the version and the state.
/// </summary>
public sealed partial class SalesInvoiceService
{
    /// <summary>AG-006: the "all sales records" name (see <see cref="SalesDraftServiceBindings.RecordsAllReadPermission"/>).</summary>
    internal string RecordsAllReadPermission { get; init; } = SalesDraftServiceBindings.ProposedRecordsAllRead;

    private async Task<RecordVisibilityV1> RecordVisibilityAsync(Scope scope, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, scope.CompanyId, scope.ActorId,
            cancellationToken);
        return Matches(scope.CompanyId, scope.ActorId) ? visibility : throw new SalesDraftServiceException(403, "forbidden");
    }

    /// <summary>A list is answered under the scope it was narrowed to; a scope that changed meanwhile refuses the answer.</summary>
    private async Task RequireSameVisibilityAsync(Scope scope, RecordVisibilityV1 expected, CancellationToken cancellationToken)
    {
        if (await RecordVisibilityAsync(scope, cancellationToken) != expected)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }

    private Task RequireVisibleInvoiceAsync(Scope scope, string permission, Guid invoiceId, CancellationToken cancellationToken) =>
        RequireVisibleAsync(scope, permission, invoiceId,
            (store, ids, visibility) => store.VisibleInvoicesAsync(ids, visibility, cancellationToken), cancellationToken);

    private Task RequireVisibleSubcontractInvoiceAsync(Scope scope, string permission, Guid invoiceId, CancellationToken cancellationToken) =>
        RequireVisibleAsync(scope, permission, invoiceId,
            (store, ids, visibility) => store.VisibleSubcontractInvoicesAsync(ids, visibility, cancellationToken), cancellationToken);

    private async Task RequireVisibleAsync(Scope scope, string permission, Guid id,
        Func<ISalesDocumentVisibilityStoreV1, IReadOnlyCollection<Guid>, RecordVisibilityV1, Task<IReadOnlySet<Guid>>> read,
        CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return;
        }

        var seen = await StoreAsync(scope, () => SalesDocumentVisibilityV1.AmongAsync(documentVisibility, visibility, [id],
            (store, ids) => read(store, ids, visibility)), cancellationToken, permission);
        if (!seen.Contains(id))
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
    }

    /// <summary>The order when the actor sees it; a hidden one is answered like a missing one.</summary>
    private async Task<SalesOrderDraft?> VisibleOrderAsync(Scope scope, SalesOrderDraft? order, CancellationToken cancellationToken) =>
        order is not null && SalesRecordOwnersV1.SeesOrder(await RecordVisibilityAsync(scope, cancellationToken), order.CreatedBy,
            order.Header.SalesOwnerUserId) ? order : null;

    /// <summary>The shipment shares of the orders the actor sees; a share of a hidden order is not there to be invoiced.</summary>
    private async Task<IReadOnlyDictionary<Guid, SalesInvoiceableShipmentV1>> VisibleSharesAsync(Scope scope,
        IReadOnlyDictionary<Guid, SalesInvoiceableShipmentV1> shares, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All || shares.Count == 0)
        {
            return shares;
        }

        var seen = await StoreAsync(scope, () => SalesDocumentVisibilityV1.AmongAsync(documentVisibility, visibility,
            [.. shares.Values.Select(share => share.SalesOrderId).Distinct()],
            (store, ids) => store.VisibleOrdersAsync(ids, visibility, cancellationToken)), cancellationToken);
        return shares.Where(share => seen.Contains(share.Value.SalesOrderId)).ToDictionary(share => share.Key, share => share.Value);
    }
}
