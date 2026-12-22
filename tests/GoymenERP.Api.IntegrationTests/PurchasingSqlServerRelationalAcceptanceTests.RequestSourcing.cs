using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Requests;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-010 on real SQL Server: the read's remaining share is exactly what the order approval still accepts.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Request_sourcing_reads_the_remaining_share_that_the_order_approval_enforces()
    {
        await using Run run = await Run.StartAsync();
        Owners owners = Owners.For(CompanyA);
        Guid requestId, lineId, first, over, exact;
        await using (StoreScope a = run.Store(CompanyA))
        {
            PurchaseRequest built = Request(owners, 1000m);
            PurchaseRequest request = (await a.Store.StoreRequestAsync(run.Envelope("k-req"), Hash("req"), Day, () => built, VersionsOf(built))).Request.Request;
            (requestId, lineId) = (request.Id, request.Lines[0].Id);
            await a.Store.MutateRequestAsync(run.Envelope("k-submit"), Hash("submit"), PurchasingCommands.RequestSubmitV1, requestId, (r, _, now) => r.Submit(2, run.Actor, now), Submitted);
            await ApproveRequestAsync(run, a, requestId, 3);
            Assert.Empty(await a.Store.ListRequestSourcingAsync(requestId, RecordVisibilityV1.All));
            first = await StoreAsync(a, "first", 600m);
            over = await StoreAsync(a, "over", 401m);
            exact = await StoreAsync(a, "exact", 400m);
            // The same create again answers the first order; it binds no second one to the request line.
            Assert.Equal(first, await StoreAsync(a, "first", 600m));
        }

        // Three drafts reserve nothing.
        await ExpectAsync(ordered: 0m, draft: 1401m, (first, PurchaseOrderStatus.Draft, 600m), (over, PurchaseOrderStatus.Draft, 401m), (exact, PurchaseOrderStatus.Draft, 400m));

        await ApproveAsync("first", first);
        await ExpectAsync(600m, 801m, (first, PurchaseOrderStatus.Approved, 600m), (over, PurchaseOrderStatus.Draft, 401m), (exact, PurchaseOrderStatus.Draft, 400m));

        // 600 + 401 is refused and changes nothing; 600 + 400 passes and nothing is left.
        var refused = await Assert.ThrowsAsync<PurchasingStoreException>(() => ApproveAsync("over", over));
        Assert.Equal(PurchasingStoreCodes.RequestLineOverSourced, refused.Code);
        await ExpectAsync(600m, 801m, (first, PurchaseOrderStatus.Approved, 600m), (over, PurchaseOrderStatus.Draft, 401m), (exact, PurchaseOrderStatus.Draft, 400m));
        await ApproveAsync("exact", exact);
        await ExpectAsync(1000m, 401m, (first, PurchaseOrderStatus.Approved, 600m), (over, PurchaseOrderStatus.Draft, 401m), (exact, PurchaseOrderStatus.Approved, 400m));

        // ALS-D68: a cancelled order keeps its share, so the need does not come back.
        await using (StoreScope a = run.Store(CompanyA))
        {
            await a.Store.MutateOrderAsync(run.Envelope("k-cancel"), Hash("cancel"), PurchasingCommands.OrderCancelV1, exact,
                (order, now) => order.Cancel(3, run.Actor, "SENTETIK", now), OrderRemainderCancelled);
        }

        await ExpectAsync(1000m, 401m, (first, PurchaseOrderStatus.Approved, 600m), (over, PurchaseOrderStatus.Draft, 401m), (exact, PurchaseOrderStatus.Cancelled, 400m));

        await using (StoreScope b = run.Store(CompanyB))
        {
            Assert.Empty(await b.Store.ListRequestSourcingAsync(requestId, RecordVisibilityV1.All));
        }

        async Task<Guid> StoreAsync(StoreScope scope, string key, decimal quantity)
        {
            PurchaseOrder built = Order(owners, requestId, lineId, quantity);
            return (await scope.Store.StoreOrderAsync(run.Envelope($"k-{key}"), Hash(key), owners.Account, Day, () => built, VersionsOf(built))).Order.Order.Id;
        }

        async Task ApproveAsync(string key, Guid orderId)
        {
            await using StoreScope a = run.Store(CompanyA);
            await a.Store.MutateOrderAsync(run.Envelope($"k-{key}-approve"), Hash($"{key}-approve"), PurchasingCommands.OrderApproveV1, orderId,
                (order, now) => order.Approve(2, OrderApprover, now), Approved);
        }

        async Task ExpectAsync(decimal ordered, decimal draft, params (Guid Id, PurchaseOrderStatus Status, decimal Quantity)[] orders)
        {
            await using StoreScope a = run.Store(CompanyA);
            StoredRequestLineSourcing line = Assert.Single(await a.Store.ListRequestSourcingAsync(requestId, RecordVisibilityV1.All));
            Assert.Equal((lineId, ordered, draft), (line.RequestLineId, line.Ordered, line.Draft));
            Assert.Equal(orders.OrderBy(order => order.Id), line.Orders.Select(order => (order.OrderId, order.Status, order.Quantity)).OrderBy(order => order.OrderId));
        }
    }
}
