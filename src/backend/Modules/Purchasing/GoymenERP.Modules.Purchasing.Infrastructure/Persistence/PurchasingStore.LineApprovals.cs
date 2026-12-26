using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    /// <summary>AG-031: every recorded line-approval step of the orders, those on bound service orders' lines included.</summary>
    private async Task<IReadOnlyList<PurchaseOrderLineApprovalStepRow>> ReadLineApprovalStepsAsync(IReadOnlyCollection<Guid> orderIds,
        Func<CancellationToken, Task>? fence, CancellationToken cancellationToken) =>
    [
        .. await ReadMixedOwnerAsync(() => dbContext.LineApprovalEvents.AsNoTracking().Where(item => orderIds.Contains(item.OrderId))
            .ToListAsync(cancellationToken), fence, cancellationToken),
        .. await ReadMixedOwnerAsync(() => dbContext.ServiceLineApprovalEvents.AsNoTracking().Where(item => orderIds.Contains(item.OrderId))
            .ToListAsync(cancellationToken), fence, cancellationToken),
    ];

    public async Task<StoredPurchaseOrder?> FindOrderWithServiceLinesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (await FindOrderAsync(id, cancellationToken) is not { } stored) return null;
        if (stored.Order.ServiceMemberships.Count > 0) await BindServiceOrderLinesAsync(stored, cancellationToken);
        return stored;
    }

    private async Task BindServiceOrderLinesAsync(StoredPurchaseOrder stored, CancellationToken cancellationToken) =>
        stored.Order.BindServiceOrderLines(await ReadCurrentMixedChildrenAsync(stored, _ => Task.CompletedTask, cancellationToken, requireDraft: false),
            await ReadServiceOrderHistoryAsync(stored, cancellationToken));

    /// <summary>Every recorded version of the bound service orders: an earlier preparer and an earlier approval still count.</summary>
    private async Task<IReadOnlyList<PurchaseServiceOrderState>> ReadServiceOrderHistoryAsync(StoredPurchaseOrder stored, CancellationToken cancellationToken)
    {
        var ids = stored.Order.ServiceMemberships.Select(item => item.ServiceOrderId).ToArray();
        var snapshots = await dbContext.ServiceOrderRevisions.AsNoTracking().Where(row => ids.Contains(row.OrderId))
            .Select(row => row.SnapshotJson).ToListAsync(cancellationToken);
        return [.. snapshots.Select(json => JsonSerializer.Deserialize<PurchaseServiceOrderState>(json, PurchaseServiceOrderStoreV1.Json)
            ?? throw new PurchasingServiceException(503, "service_unavailable"))];
    }

    private static (PurchaseServiceOrderState Prepared, PurchaseServiceOrderState After)[] ApprovedChildren(PurchaseMixedOrderApprovalReceiptV1 receipt) =>
        [.. receipt.Original.Children.Select(child => (child.Prepared, child.After))];
}
