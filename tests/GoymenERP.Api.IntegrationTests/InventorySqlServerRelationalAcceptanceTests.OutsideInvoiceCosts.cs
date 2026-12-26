using GoymenERP.Modules.Inventory.Application;
using Statuses = GoymenERP.Modules.Inventory.Application.InventoryCostStatusV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>The cost of goods of ours at a subcontractor: what they come back with, and an invoice that arrives meanwhile. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_come_back_from_a_subcontractor_with_the_cost_they_left_with_split_or_merged()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        way.Add(goods.LabelId, goods.ProductId);
        await way.MoveAsync(goods.LabelId, 100m, back: false);
        Assert.Equal([(1, 0m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        await way.MoveAsync(goods.LabelId, 100m, back: true);
        Assert.Equal([(1, 100m, 30m)], await ClassPoolsAsync(run, goods.LocationId));

        // 60 leave at 30; of the invoice's 200 they take 120 and the 40 that are here 80, which leave at 32 (ALS-D176).
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sixty, 60m), (forty, 40m));
        await way.MoveAsync(sixty, 60m, back: false);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal((0, 0, 0), await ArrivingAsync(run));
        Assert.Equal([(1, 40m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        await way.MoveAsync(forty, 40m, back: false);

        var (merged, first, second) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await way.MergeAsync(merged, 100m, sixty, forty);
        await way.SplitAsync(merged, (first, 25m), (second, 75m));
        await way.MoveAsync(first, 25m, back: true);
        Assert.Equal([(1, 25m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        await way.MoveAsync(second, 75m, back: true);
        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
    }

    /// <summary>URT-D129: the invoice does not wait for goods that are there; their part of it does.</summary>
    [SqlServerFact]
    public async Task An_invoice_leaves_its_part_with_goods_at_a_subcontractor_and_each_return_brings_its_own()
    {
        await using var run = await Run.StartAsync();
        var (way, goods, late) = await PricedOutsideAsync(run);
        Assert.Equal((Statuses.Final, false), await CostStatusAsync(run, goods.LabelId));
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sixty, 60m), (forty, 40m));

        await way.MoveAsync(sixty, 60m, back: true);
        Assert.Equal([(1, 60m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((200m, 120m), await OutsideSharesAsync(run));
        await way.MoveAsync(forty, 40m, back: true);
        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((200m, 200m), await OutsideSharesAsync(run));
        Assert.Equal(0, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Sign);
    }

    [SqlServerFact]
    public async Task What_a_subcontractor_lost_takes_its_part_of_the_invoice_along_whenever_it_was_lost()
    {
        await using (var run = await Run.StartAsync())
        {
            var (way, goods, _) = await PricedOutsideAsync(run);
            await CountOutsideAsync(run, goods.LabelId, "80");
            // The 20 lost ones cost what they left with and their own 40 of the invoice; nothing of it is put on the ones that come back.
            Assert.Equal("32/640", await LostOutsideAsync(run));
            await way.MoveAsync(goods.LabelId, 80m, back: true);
            Assert.Equal([(1, 80m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
            Assert.Equal((200m, 200m), await OutsideSharesAsync(run));
        }

        await using (var run = await Run.StartAsync())
        {
            var (way, goods) = await OutsideAsync(run, 30m);
            await CountOutsideAsync(run, goods.LabelId, "80");
            Assert.Equal("30/600", await LostOutsideAsync(run));
            var late = InvoiceCostEvent(goods, 100m, 3200m);
            await ApplyInvoiceCost(run, late);
            Assert.Equal((160m, 0m), await OutsideSharesAsync(run));
            Assert.Equal(40m, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Round(4));
            await way.MoveAsync(goods.LabelId, 80m, back: true);
            Assert.Equal([(1, 80m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        }

        await using (var run = await Run.StartAsync())
        {
            var (_, goods) = await OutsideAsync(run, 30m);
            await CountOutsideAsync(run, goods.LabelId, "0");
            var late = InvoiceCostEvent(goods, 100m, 3200m);
            await ApplyInvoiceCost(run, late);
            Assert.Equal(200m, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Round(4));
        }
    }

    [SqlServerFact]
    public async Task The_first_price_of_goods_at_a_subcontractor_waits_for_them_too()
    {
        await using var run = await Run.StartAsync();
        var (way, goods, late) = await WaitingOutsideAsync(run);
        await way.MoveAsync(goods.LabelId, 100m, back: true);
        await DeliverDueAsync(run);
        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Single((await AppliedAsync(run, late)).InitialRecognitions!);
    }

    [SqlServerFact]
    public async Task The_period_end_counts_waiting_invoices_and_receipts_without_a_class_until_they_are_settled()
    {
        await using var run = await Run.StartAsync();
        var (way, goods, late) = await WaitingOutsideAsync(run);
        var unclassed = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100");
        var invoiced = GoymenERP.Modules.Inventory.Application.InventoryPurchaseInvoiceCostSourceReaderV1.Read(late, Company(CompanyA)).InvoiceDate;
        var accepted = DateOnly.FromDateTime(unclassed.OccurredAtUtc.ToOffset(TimeSpan.FromHours(3)).DateTime);
        Assert.Equal((1, 0), await WaitsAsync(run, invoiced, invoiced, invoice: true));
        Assert.Equal((0, 0), await WaitsAsync(run, invoiced.AddDays(1), invoiced.AddDays(1), invoice: true));
        Assert.Equal((0, 1), await WaitsAsync(run, accepted, accepted, invoice: false));
        Assert.Equal((0, 0), await WaitsAsync(run, accepted.AddDays(1), accepted.AddDays(1), invoice: false));

        // Another company, days the wrong way round or a waiting invoice that cannot be read is no answer, never a zero.
        await using (var context = run.Context(CompanyA))
        {
            var port = new GoymenERP.Modules.Inventory.Infrastructure.Persistence.InventoryPeriodWaitReadPort(context, Company(CompanyA));
            Assert.Null(await port.ReadAsync(CompanyB, invoiced, invoiced));
            Assert.Null(await port.ReadAsync(CompanyA, invoiced, invoiced.AddDays(-1)));
            const string waiting = "WHERE EventType = 'inventory.purchase-invoice-cost.waiting.v1'";
            var payload = await run.ScalarAsync<string>($"SELECT PayloadJson FROM inventory.OutboxMessages {waiting}");
            async Task WriteAsync(string json)
            {
                await run.ExecuteAsync("DISABLE TRIGGER ALL ON inventory.OutboxMessages");
                await run.ExecuteAsync($"UPDATE inventory.OutboxMessages SET PayloadJson = @json {waiting}", ("@json", json));
                await run.ExecuteAsync("ENABLE TRIGGER ALL ON inventory.OutboxMessages");
            }

            await WriteAsync("{}");
            Assert.Null(await port.ReadAsync(CompanyA, invoiced, invoiced));
            await WriteAsync(payload);
        }

        await way.MoveAsync(goods.LabelId, 100m, back: true);
        await DeliverDueAsync(run);
        Assert.Equal((0, 0), await WaitsAsync(run, invoiced, invoiced, invoice: true));
    }

    private static async Task<(int, int)> WaitsAsync(Run run, DateOnly from, DateOnly to, bool invoice)
    {
        await using var context = run.Context(CompanyA);
        var answer = (await new GoymenERP.Modules.Inventory.Infrastructure.Persistence.InventoryPeriodWaitReadPort(context, Company(CompanyA)).ReadAsync(CompanyA, from, to))!;
        Assert.Equal((CompanyA, from, to), (answer.CompanyId, answer.From, answer.To));
        return invoice ? (answer.InvoicesAwaitingDifference, 0) : (0, answer.ReceiptsWithoutClass);
    }

    private static async Task<(SubcontractWay Way, InventoryGoodsReceiptRequestV1 Goods)> OutsideAsync(Run run, decimal? price)
    {
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, price, documentsComplete: true, quantity: "100", TradeGoods);
        way.Add(goods.LabelId, goods.ProductId);
        await way.MoveAsync(goods.LabelId, 100m, back: false);
        return (way, goods);
    }

    private static async Task<(SubcontractWay Way, InventoryGoodsReceiptRequestV1 Goods, GoymenERP.BuildingBlocks.Messaging.WorkInboxEventV1 Late)> PricedOutsideAsync(Run run)
    {
        var (way, goods) = await OutsideAsync(run, 30m);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal((0, 0, 0), await ArrivingAsync(run));
        return (way, goods, late);
    }

    /// <summary>Goods without a price of their own have nothing a difference could join: their first invoice waits for them.</summary>
    private static async Task<(SubcontractWay Way, InventoryGoodsReceiptRequestV1 Goods, GoymenERP.BuildingBlocks.Messaging.WorkInboxEventV1 Late)> WaitingOutsideAsync(Run run)
    {
        var (way, goods) = await OutsideAsync(run, null);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCostCore(run, late, new FirstCostPrerequisites());
        Assert.Equal((1, 0, 0), await ArrivingAsync(run));
        await AssertNothingAppliedAsync(run);
        return (way, goods, late);
    }

    private static async Task<string> LostOutsideAsync(Run run) => await run.ScalarAsync<string>($"""
        SELECT CONCAT(CONVERT(decimal(18,0), CONVERT(decimal(38,18), stamp.UnitCostPerKg)), '/', CONVERT(decimal(18,0), CONVERT(decimal(38,18), stamp.Amount)))
        FROM inventory.MovementCostStamps stamp JOIN inventory.Movements movement ON movement.Id = stamp.MovementId
        WHERE movement.Kind = {(int)GoymenERP.Modules.Inventory.Domain.Movements.StockMovementKind.CountAdjustment} AND stamp.Status = 1
        """);

    private static async Task CountOutsideAsync(Run run, Guid labelId, string kilograms)
    {
        var version = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", labelId));
        var countId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
            await scope.Store.RecordStockCountAsync(new(countId, labelId, version.ToString(System.Globalization.CultureInfo.InvariantCulture), kilograms,
                At.AddHours(5), "SENTETIK fason firesi"), Metadata(run), static _ => Task.CompletedTask);
        await DecideRaceCountAsync(run, countId, RaceDecider(run));
    }
}
