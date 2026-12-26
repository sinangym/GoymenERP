using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-006 (Q-14): the document half of the purchasing record separation; reads only, under the context's company filter. A service order's
/// preparer and an invoice's recorder live in the owner's immutable snapshot (no column): SQL narrows the snapshots to those naming the
/// actor and the snapshot's own field decides.
/// </summary>
internal sealed class PurchasingDocumentVisibilityStoreV1(PurchasingDbContext dbContext) : IPurchasingDocumentVisibilityStoreV1
{
    public async Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        var ids = Ids(orderIds);
        return ids.Length == 0 ? new HashSet<Guid>()
            : (await dbContext.Orders.AsNoTracking().VisibleTo(visibility).Where(row => ids.Contains(row.Id)).Select(row => row.Id)
                .ToListAsync(cancellationToken)).ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> VisibleServiceOrdersAsync(IReadOnlyCollection<Guid> serviceOrderIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        var ids = Ids(serviceOrderIds);
        return ids.Length == 0 ? new HashSet<Guid>() : await ServiceOrdersAsync(ids, visibility, cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> VisibleIncomingInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        var ids = Ids(invoiceIds);
        return ids.Length == 0 ? new HashSet<Guid>() : await InvoicesAsync(ids, visibility, cancellationToken);
    }

    /// <summary>Every service order the scope sees, or those among <paramref name="among"/>; a list takes it before its page.</summary>
    internal async Task<HashSet<Guid>> ServiceOrdersAsync(Guid[]? among, RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        var parents = dbContext.ServiceOrders.AsNoTracking().Where(row => among == null || among.Contains(row.OrderId));
        if (PurchasingRecordVisibilityQueries.SeesAll(visibility))
        {
            return (await parents.Select(row => row.OrderId).ToListAsync(cancellationToken)).ToHashSet();
        }

        if (visibility.ActorId is not { } actorId)
        {
            return [];
        }

        var named = Naming("preparedBy", actorId);
        var snapshots = await (from parent in parents
                               join revision in dbContext.ServiceOrderRevisions.AsNoTracking()
                                   on new { parent.CompanyId, parent.OrderId } equals new { revision.CompanyId, revision.OrderId }
                               where (revision.Version == 1 || revision.Version == parent.Version) && revision.SnapshotJson.Contains(named)
                               select new { revision.OrderId, revision.SnapshotJson }).ToListAsync(cancellationToken);
        var visible = snapshots.Where(row => Names(row.SnapshotJson, "preparedBy", actorId)).Select(row => row.OrderId).ToHashSet();
        var orders = dbContext.Orders.AsNoTracking().VisibleTo(visibility);
        visible.UnionWith(await dbContext.OrderServiceMemberships.AsNoTracking()
            .Where(row => (among == null || among.Contains(row.ServiceOrderId))
                && orders.Any(order => order.CompanyId == row.CompanyId && order.Id == row.OrderId))
            .Select(row => row.ServiceOrderId).ToListAsync(cancellationToken));
        return visible;
    }

    /// <summary>The invoice twin of <see cref="ServiceOrdersAsync"/>. An invoice matched to no order is its recorder's alone.</summary>
    internal async Task<HashSet<Guid>> InvoicesAsync(Guid[]? among, RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        if (PurchasingRecordVisibilityQueries.SeesAll(visibility))
        {
            return (await dbContext.IncomingInvoices.AsNoTracking().Where(row => among == null || among.Contains(row.InvoiceId))
                .Select(row => row.InvoiceId).ToListAsync(cancellationToken)).ToHashSet();
        }

        if (visibility.ActorId is not { } actorId)
        {
            return [];
        }

        var named = Naming("recordedBy", actorId);
        var recorded = await dbContext.IncomingInvoiceRevisions.AsNoTracking()
            .Where(row => row.Version == 1 && (among == null || among.Contains(row.InvoiceId)) && row.SnapshotJson.Contains(named))
            .Select(row => new { row.InvoiceId, row.SnapshotJson }).ToListAsync(cancellationToken);
        var visible = recorded.Where(row => Names(row.SnapshotJson, "recordedBy", actorId)).Select(row => row.InvoiceId).ToHashSet();

        var orders = dbContext.Orders.AsNoTracking().VisibleTo(visibility).Select(row => row.Id);
        var services = (await ServiceOrdersAsync(null, visibility, cancellationToken)).ToArray();
        var costs = dbContext.AdditionalCosts.AsNoTracking().Where(row => (row.NormalOrderId != null && orders.Contains(row.NormalOrderId.Value))
            || (row.ServiceOrderId != null && services.Contains(row.ServiceOrderId.Value))).Select(row => row.CostId);
        IQueryable<Guid>[] matched =
        [
            dbContext.InvoiceReceiptBindings.AsNoTracking().Where(row => orders.Contains(row.OrderId)).Select(row => row.InvoiceId),
            dbContext.InvoiceOrderBindings.AsNoTracking().Where(row => orders.Contains(row.OrderId)).Select(row => row.InvoiceId),
            dbContext.InvoiceServiceLineBindings.AsNoTracking().Where(row => orders.Contains(row.OrderId)).Select(row => row.InvoiceId),
            dbContext.ServiceInvoiceBindings.AsNoTracking().Where(row => services.Contains(row.OrderId)).Select(row => row.InvoiceId),
            dbContext.AdditionalCostInvoiceBindings.AsNoTracking().Where(row => costs.Contains(row.CostId)).Select(row => row.InvoiceId),
            // An invoice closed without a match names its orders only in its closure (as PurchasingRecordVisibilityQueries reads it).
            dbContext.IncomingInvoiceRevisions.AsNoTracking().Where(row => (row.Status == (int)PurchaseIncomingInvoiceStatus.Closed
                    || row.Status == (int)PurchaseIncomingInvoiceStatus.AwaitingCorrection)
                && orders.Any(id => row.SnapshotJson.Contains("\"orderId\":\"" + id.ToString() + "\""))).Select(row => row.InvoiceId),
        ];
        foreach (var source in matched)
        {
            visible.UnionWith(await source.Where(id => among == null || among.Contains(id)).Distinct().ToListAsync(cancellationToken));
        }

        return visible;
    }

    private static Guid[] Ids(IReadOnlyCollection<Guid> asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return asked.Where(id => id != Guid.Empty).Distinct().ToArray();
    }

    /// <summary>The field as the snapshots are written (web JSON): a SQL narrowing only, <see cref="Names"/> decides.</summary>
    private static string Naming(string field, string actorId) => "\"" + field + "\":" + JsonSerializer.Serialize(actorId, PurchaseServiceOrderStoreV1.Json);

    private static bool Names(string snapshot, string field, string actorId)
    {
        using var document = JsonDocument.Parse(snapshot);
        return document.RootElement.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            && string.Equals(value.GetString(), actorId, StringComparison.Ordinal);
    }
}
