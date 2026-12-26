using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryPurchaseInvoiceCancellationCodesV1;
using Events = GoymenERP.Modules.Inventory.Application.InventoryArrivingInvoiceCostOutboxV1;
using Statuses = GoymenERP.Modules.Inventory.Application.InventoryCostStatusV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>A purchase invoice whose goods are on the way, and how far a purchase cost is settled (ASSUMPTION-URTD125-1). SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_invoice_waits_for_all_of_its_goods_on_the_way_and_is_applied_once_when_the_last_arrive()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sixty, 60m), (forty, 40m));
        var first = await SendInsideAsync(run, goods.LocationId, there, sixty, 60m);
        var second = await SendInsideAsync(run, goods.LocationId, there, forty, 40m);
        Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, sixty));
        var late = InvoiceCostEvent(goods, 100m, 3200m);

        await ApplyInvoiceCost(run, late);
        await ApplyInvoiceCost(run, late);

        Assert.Equal((1, 0, 0), await ArrivingAsync(run));
        Assert.Equal((Statuses.Arriving, true), await CostStatusAsync(run, sixty));
        await AssertNothingAppliedAsync(run);

        await ArriveInsideAsync(run, first);
        await DeliverDueAsync(run);
        Assert.Equal((1, 1, 0), await ArrivingAsync(run));
        await AssertNothingAppliedAsync(run);
        Assert.Equal([(1, 60m, 30m)], await ClassPoolsAsync(run, there));

        await ArriveInsideAsync(run, second);
        await DeliverDueAsync(run);
        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, there));
        Assert.Equal((Statuses.Final, false), await CostStatusAsync(run, sixty));
        Assert.Equal(0, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Sign);

        // Every event once more, and one more journey: nothing is due any more.
        await DeliverDueAsync(run);
        await ApplyInvoiceCost(run, late);
        await MoveInsideAsync(run, there, goods.LocationId, sixty, 60m);
        Assert.Equal((1, 2, 0), await ArrivingAsync(run));
        Assert.Equal([(1, 40m, 32m)], await ClassPoolsAsync(run, there));
        Assert.Equal([(1, 60m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
    }

    [SqlServerFact]
    public async Task A_waiting_invoice_is_applied_when_the_goods_come_back_or_are_given_up_as_lost()
    {
        await using (var run = await Run.StartAsync())
        {
            var (goods, _, sent, late) = await WaitingAsync(run, 30m);
            await using (var scope = run.Store(CompanyA))
                await scope.Store.CancelDispatchAsync(sent.TransferId, new("2", At.AddHours(4), "SENTETIK sevk iptali"), null, null, Metadata(run), Authorized);
            await DeliverDueAsync(run);
            Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
            Assert.Equal(0, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Sign);
        }

        await using (var run = await Run.StartAsync())
        {
            var (goods, _, sent, late) = await WaitingAsync(run, 30m);
            var line = sent.Lines[0].LineId;
            await LossRequestAsync(run, sent.TransferId, line, new("2", At.AddHours(2), "SENTETIK yolda kayboldu"), Metadata(run));
            await DeliverDueAsync(run);
            await AssertNothingAppliedAsync(run);
            await using (var scope = run.Store(CompanyA))
                await scope.Store.DecideLossAsync(sent.TransferId, line, LossSafetyBody(true), LossChecker(run), Authorized);
            await DeliverDueAsync(run);
            // Nothing is left to carry it: a cost of its own, like goods that were sold.
            Assert.Equal(200m, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Round(4));
            Assert.Equal((Statuses.Final, false), await CostStatusAsync(run, goods.LabelId));
        }
    }

    [SqlServerFact]
    public async Task A_cancelled_waiting_invoice_is_closed_once_and_the_arrival_does_not_apply_it()
    {
        await using var run = await Run.StartAsync();
        var (goods, there, sent, late) = await WaitingAsync(run, 30m);
        var request = CancellationOf(late);
        Assert.Equal(400, (await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() =>
            CancelInvoiceCostAsync(run, request with { AdmissionId = Guid.NewGuid() }))).Status);
        Assert.Equal(Codes.CostNotApplied, (await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() =>
            CancelInvoiceCostAsync(run, request with { CompanyId = CompanyB }, CompanyB))).Code);

        var closed = await CancelInvoiceCostAsync(run, request);
        var again = await CancelInvoiceCostAsync(run, request);

        Assert.Equal((false, true, 0), (closed.IsReplay, again.IsReplay, closed.Positions.Count));
        Assert.Equal(Codes.AlreadyCancelled, (await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() =>
            CancelInvoiceCostAsync(run, request with { CancellationId = Guid.NewGuid() }))).Code);
        Assert.Equal((1, 0, 1), await ArrivingAsync(run));
        Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, goods.LabelId));

        await ArriveInsideAsync(run, sent);
        await DeliverDueAsync(run);
        await ApplyInvoiceCost(run, late);
        Assert.Equal((1, 0, 1), await ArrivingAsync(run));
        await AssertNothingAppliedAsync(run);
        Assert.Equal([(1, 100m, 30m)], await ClassPoolsAsync(run, there));

        // The corrected invoice of the same goods.
        await ApplyInvoiceCost(run, InvoiceCostEvent(goods, 100m, 3100m));
        Assert.Equal([(1, 100m, 31m)], await ClassPoolsAsync(run, there));
    }

    [SqlServerFact]
    public async Task An_arrival_beside_the_invoice_never_leaves_it_waiting_unnoticed()
    {
        await using var run = await Run.StartAsync();
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var sent = await SendInsideAsync(run, goods.LocationId, there, goods.LabelId, 100m);
        var late = InvoiceCostEvent(goods, 100m, 3200m);

        await Task.WhenAll(AgainAsync(() => ApplyInvoiceCost(run, late)), AgainAsync(() => ArriveInsideAsync(run, sent)));
        await DeliverDueAsync(run);

        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, there));

        // Either side may lose to the other; both are sent again, as the dispatcher and the person do.
        static async Task AgainAsync(Func<Task> attempt)
        {
            for (var tries = 1; ; tries++)
            {
                try { await attempt(); return; }
                catch (Exception) when (tries < 5) { await Task.Delay(50 * tries); }
            }
        }
    }

    [SqlServerFact]
    public async Task A_purchase_cost_is_pending_without_a_price_provisional_at_the_order_price_and_final_with_the_whole_invoice()
    {
        await using (var run = await Run.StartAsync())
        {
            var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
            Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, goods.LabelId));
            await ApplyInvoiceCost(run, InvoiceCostEvent(goods, 60m, 1920m));
            Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, goods.LabelId));
            var rest = InvoiceCostEvent(goods, 40m, 1280m);
            await ApplyInvoiceCost(run, rest);
            Assert.Equal((Statuses.Final, false), await CostStatusAsync(run, goods.LabelId));
            await CancelInvoiceCostAsync(run, CancellationOf(rest));
            Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, goods.LabelId));
        }

        await using (var run = await Run.StartAsync())
        {
            var (goods, there, sent, late) = await WaitingAsync(run, null);
            Assert.Equal((Statuses.Arriving, true), await CostStatusAsync(run, goods.LabelId));
            await ArriveInsideAsync(run, sent);
            Assert.Equal((1, 1, 0), await ArrivingAsync(run));
            await DeliverDueAsync(run);
            Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, there));
            Assert.Equal((Statuses.Final, false), await CostStatusAsync(run, goods.LabelId));
            Assert.Single((await AppliedAsync(run, late)).InitialRecognitions!);
        }
    }

    private static async Task<(InventoryGoodsReceiptRequestV1 Goods, Guid There, PlanInventoryTransferV1 Sent, WorkInboxEventV1 Late)> WaitingAsync(
        Run run, decimal? price)
    {
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        var goods = await SeedInvoiceCostReceipt(run, price, documentsComplete: true, quantity: "100", TradeGoods);
        Assert.Equal((price is null ? Statuses.Pending : Statuses.Provisional, false), await CostStatusAsync(run, goods.LabelId));
        var sent = await SendInsideAsync(run, goods.LocationId, there, goods.LabelId, 100m);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCostCore(run, late, new FirstCostPrerequisites());
        Assert.Equal((1, 0, 0), await ArrivingAsync(run));
        return (goods, there, sent, late);
    }

    /// <summary>Hands every due event to the consumer, as the dispatcher does; the ones already done come again too.</summary>
    private static async Task DeliverDueAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        foreach (var row in await context.OutboxMessages.AsNoTracking().Where(row => row.EventType == Events.DueEventType).OrderBy(row => row.Sequence).ToListAsync())
            await ApplyInvoiceCostCore(run, new(InventoryOutboxContractV1.SourceName, row.Id, row.CompanyId, row.EventType, row.SchemaVersion, row.PayloadJson,
                row.OccurredAtUtc, row.CorrelationId, row.CausationId), new FirstCostPrerequisites());
    }

    private static async Task<(int Waiting, int Due, int Closed)> ArrivingAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        var types = await context.OutboxMessages.AsNoTracking().Select(row => row.EventType).ToListAsync();
        return (types.Count(type => type == Events.WaitingEventType), types.Count(type => type == Events.DueEventType), types.Count(type => type == Events.ClosedEventType));
    }

    private static async Task AssertNothingAppliedAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        Assert.False(await context.PurchaseInvoiceCostApplications.AnyAsync());
        Assert.False(await context.PurchaseInvoiceReceiptCostEffects.AnyAsync());
    }

    private static async Task<(string? Status, bool Waits)> CostStatusAsync(Run run, Guid labelId)
    {
        await using var scope = run.Store(CompanyA);
        var view = (await scope.Store.ReadStockCostClassAsync(labelId))!;
        return (view.CostStatus, view.CostWaitingSinceUtc is not null);
    }
}
