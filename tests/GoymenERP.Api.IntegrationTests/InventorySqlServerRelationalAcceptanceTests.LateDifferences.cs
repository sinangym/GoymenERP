using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Place = GoymenERP.Modules.Inventory.Application.InventoryLateDifferencePlaceV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D176: a later purchase price follows every kilogram of its purchase line and is never spread over what is left. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [CounterpartySqlServerTheory]
    [InlineData(320000, 32, 2000, 18000)]
    [InlineData(280000, 28, -2000, -18000)]
    public async Task A_later_price_after_most_was_sold_goes_to_the_sale_and_the_rest_by_kilogram(int net, int average, int here, int sold)
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddLateDifferenceEntries().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        var sale = await SellAsync(run, goods.LocationId, goods.LabelId, 9000m);
        var late = InvoiceCostEvent(goods, 10000m, net);
        await ApplyInvoiceCost(run, late);
        await ApplyInvoiceCost(run, late);

        Assert.Equal([(1, 1000m, (decimal)average)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(Place.InStock, here), (Place.Sold, sold)], await PlacesAsync(run, late.EventId));
        Assert.Equal(sold, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Round(8));
        // The sale left at 270,000 and keeps that; its part of the later price stands beside it.
        Assert.Equal((270000m, sold), await SaleCostAsync(run, sale));
        var told = Assert.Single(await PlacedEventsAsync(run, late.EventId));
        Assert.Equal((1L, net - 300000m), (told.Revision, told.Entries.Aggregate(ExactCostRatio.Of(0m), (sum, entry) => sum.Add(entry.TlAmount.Value())).Round(8)));
        Assert.Equal(52809, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task A_later_price_over_goods_here_outside_and_sold_is_carried_by_a_return_once()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        var (stays, sent) = (Guid.NewGuid(), Guid.NewGuid());
        way.Add(goods.LabelId, goods.ProductId);
        await way.SplitAsync(goods.LabelId, (stays, 7000m), (sent, 3000m));
        way.Add(sent, goods.ProductId);
        way.OrderedKg = 13000m;
        await way.MoveAsync(sent, 3000m, back: false);
        var sale = await SellAsync(run, goods.LocationId, stays, 6000m);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(Place.InStock, 2000m), (Place.Sold, 12000m), (Place.Outside, 6000m)], await PlacesAsync(run, late.EventId));

        await way.MoveAsync(sent, 3000m, back: true);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(1, 4000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((180000m, 12000m), await SaleCostAsync(run, sale));

        // A third of the sale comes back with its cost and its part of the later price.
        await ReturnSaleAsync(run, goods.LocationId, stays, sale, 2000m);
        Assert.Equal([(1, 6000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(Place.InStock, 6000m), (Place.Sold, 8000m), (Place.Outside, 6000m)], await PlacesAsync(run, late.EventId));
        await ReturnSaleAsync(run, goods.LocationId, stays, sale, 4000m);
        Assert.Equal([(1, 10000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(Place.InStock, 14000m), (Place.Outside, 6000m)], await PlacesAsync(run, late.EventId));

        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Equal([(1, 10000m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
    }

    [SqlServerFact]
    public async Task Goods_that_were_all_sold_take_a_part_invoice_alone_and_its_cancellation_gives_it_back()
    {
        await using var run = await Run.StartAsync();
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        var sale = await SellAsync(run, goods.LocationId, goods.LabelId, 10000m);
        // 4,000 of the 10,000 kg are invoiced at 32: 8,000 more, all of it sold.
        var part = InvoiceCostEvent(goods, 4000m, 128000m);
        await ApplyInvoiceCost(run, part);
        Assert.Equal([(Place.Sold, 8000m)], await PlacesAsync(run, part.EventId));
        Assert.Equal((300000m, 8000m), await SaleCostAsync(run, sale));

        await CancelInvoiceCostAsync(run, CancellationOf(part));
        Assert.Empty(await PlacesAsync(run, part.EventId));
        Assert.Equal((300000m, 0m), await SaleCostAsync(run, sale));
        Assert.Equal([1L, 2L], (await PlacedEventsAsync(run, part.EventId)).Select(told => told.Revision));
    }

    [SqlServerFact]
    public async Task A_later_price_waits_in_an_open_order_goes_on_with_its_goods_and_returns_when_the_order_is_opened_again()
    {
        await using var run = await Run.StartAsync();
        var (goods, made, closing) = await OrderOfBoughtGoodsAsync(run);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);
        // 6,000 kg here, 4,000 in the order; no cost of sales.
        Assert.Equal([(Place.InStock, 12000m), (Place.InProduction, 8000m)], await PlacesAsync(run, late.EventId));
        var applied = await AppliedAsync(run, late);
        Assert.Equal((0m, 8000m), (applied.UnabsorbedTlDifference.Value().Round(8), Assert.Single(applied.ProductionShares!).TlDifference.Value().Round(8)));

        var closed = await StageCostGenerationAsync(run, closing, ManufacturingMetadata(run, "late-close"), commit: true);
        Assert.Equal([(Place.InStock, 20000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((4000m, 32m), await PoolOfAsync(run, made.ProductId));

        await ReverseClosingAsync(run, closing.ManufacturingOrderId, closed.GenerationId, closed.GenerationVersion);
        Assert.Equal([(Place.InStock, 12000m), (Place.InProduction, 8000m)], await PlacesAsync(run, late.EventId));
        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Empty(await PlacesAsync(run, late.EventId));
        Assert.Equal((6000m, 30m), await PoolOfAsync(run, goods.ProductId));
    }

    [SqlServerFact]
    public async Task A_later_price_after_the_order_closed_reaches_its_goods_in_stock_and_the_ones_sold_and_a_cancellation_takes_it_back()
    {
        await using var run = await Run.StartAsync();
        var (goods, made, closing) = await OrderOfBoughtGoodsAsync(run);
        await StageCostGenerationAsync(run, closing, ManufacturingMetadata(run, "late-close"), commit: true);
        var sale = await SellAsync(run, goods.LocationId, made.LabelId, 1000m);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);

        Assert.Equal([(Place.InStock, 18000m), (Place.Sold, 2000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((3000m, 32m), await PoolOfAsync(run, made.ProductId));
        Assert.Equal((6000m, 32m), await PoolOfAsync(run, goods.ProductId));
        Assert.Equal((30000m, 2000m), await SaleCostAsync(run, sale));

        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Empty(await PlacesAsync(run, late.EventId));
        Assert.Equal((3000m, 30m), await PoolOfAsync(run, made.ProductId));
        Assert.Equal((30000m, 0m), await SaleCostAsync(run, sale));
    }

    [SqlServerFact]
    public async Task A_later_price_follows_goods_through_two_orders()
    {
        await using var run = await Run.StartAsync();
        var (goods, made, closing) = await OrderOfBoughtGoodsAsync(run);
        await StageCostGenerationAsync(run, closing, ManufacturingMetadata(run, "late-first"), commit: true);
        var second = Guid.NewGuid();
        await CommitIssueAsync(run, IssueRequest(second, made.LabelId, await LabelVersionTextAsync(run, made.LabelId), "1500"), ManufacturingMetadata(run, "late-second"));
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(Place.InStock, 17000m), (Place.InProduction, 3000m)], await PlacesAsync(run, late.EventId));

        var last = OutputRequest(second, made.LabelId, await LabelVersionTextAsync(run, made.LabelId), goods.LocationId, "1500");
        await CommitOutputAsync(run, last, ManufacturingMetadata(run, "late-second-out"));
        await StageCostGenerationAsync(run, Closing(second, last, 1500m, 30m, 45000m, new(45000m, 0m, []), ManufacturingAt.AddHours(2)),
            ManufacturingMetadata(run, "late-second-close"), commit: true);
        Assert.Equal([(Place.InStock, 20000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((4000m, 32m), await PoolOfAsync(run, made.ProductId));
    }

    [SqlServerFact]
    public async Task A_later_price_whose_goods_cannot_be_told_waits_for_a_review_and_joins_no_average()
    {
        await using var run = await Run.StartAsync();
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", ProductionGoods);
        var order = Guid.NewGuid();
        var issued = await CommitIssueAsync(run, IssueRequest(order, goods.LabelId, await LabelVersionTextAsync(run, goods.LabelId), "4000"), ManufacturingMetadata(run, "late-issue"));
        var made = OutputRequestV2(order, goods.LabelId, issued.ParentLabelVersion, goods.LocationId, "4000", InventoryManufacturingOutputClassificationV2.Scrap);
        await CommitOutputV2Async(run, CompanyA, made, ManufacturingMetadata(run, "late-scrap"));
        // All the order made was unpriced scrap, charged apart: no goods to share its part.
        await StageCostGenerationAsync(run, new(CompanyA, order, Guid.NewGuid(), "0", "8", InventoryManufacturingCostGenerationStateV1.Recognized, "SENTETIK-scrap",
            "SENTETIK-calculator-v1", "{}", [new(made.OutputId, made.MovementId, made.LabelId, 4000m, null, null)], "SENTETIK closing", ManufacturingAt.AddHours(1),
            new(120000m, 0m, [new(made.LabelId, 120000m)])), ManufacturingMetadata(run, "late-close"), commit: true);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);

        Assert.Equal([(Place.InStock, 12000m), (Place.UnderReview, 8000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((6000m, 32m), await PoolOfAsync(run, goods.ProductId));
        Assert.Equal((InventoryCostStatusV1.DistributionReview, false), await CostStatusAsync(run, made.LabelId));
        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Empty(await PlacesAsync(run, late.EventId));
        Assert.NotEqual(InventoryCostStatusV1.DistributionReview, (await CostStatusAsync(run, made.LabelId)).Item1);
    }

    [SqlServerFact]
    public async Task A_shipment_shows_its_part_of_a_later_price_beside_its_cost_until_it_is_cancelled()
    {
        await using var run = await Run.StartAsync();
        var goods = await SeedInvoiceCostReceipt(run, 10m, documentsComplete: true);
        var sale = await ShipReceiptAsync(run, goods, 3m);
        var late = InvoiceCostEvent(goods, 4m, 48m);
        await ApplyInvoiceCost(run, late);
        await using (var reads = run.Context(CompanyA))
        {
            var line = Assert.Single((await new InventoryShipmentCostReadPort(reads, Company(CompanyA)).GetByShipmentAsync(CompanyA, sale.ShipmentId)).Lines);
            Assert.Equal((30m, 6m), (line.Tl.Amount, line.LateDifferenceTl!.Value().Round(8)));
        }

        await ReverseShipmentAsync(run, new(CompanyA, sale.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));
        Assert.Equal([(Place.InStock, 8m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((4m, 12m), await PoolOfAsync(run, goods.ProductId));
    }

    /// <summary>The part of a later price follows returned goods out again, back when that sending is cancelled, and out with the next sending.</summary>
    [SqlServerFact]
    public async Task A_cancelled_sending_back_gives_the_stock_its_part_of_a_later_price_again()
    {
        await using var run = await Run.StartAsync();
        var goods = await SeedInvoiceCostReceipt(run, 10m, documentsComplete: true);
        var sale = await ShipReceiptAsync(run, goods, 3m);
        var late = InvoiceCostEvent(goods, 4m, 48m);
        await ApplyInvoiceCost(run, late);
        var instruction = await run.ScalarAsync<Guid>("SELECT SourceLineId FROM inventory.Movements WHERE Kind = 2");
        var returned = new InventoryCustomerReturnRequestV1(CompanyA, Guid.NewGuid(), sale.ShipmentId, instruction, Guid.NewGuid(), "3", At.AddHours(3), null, null);
        await CommitReturnAsync(run, returned, Fresh(AllocationMetadata(run)));
        await DecideReturnAsync(run, returned.CustomerReturnId, new(Guid.NewGuid(), "1", "0", "3", "SENTETIK ret", null, null),
            Fresh(AllocationMetadata(run)) with { ActorId = "SENTETIK-ikinci-kisi" });
        Assert.Equal([(Place.InStock, 8m)], await PlacesAsync(run, late.EventId));

        // Two of the three kilograms go back, twice, and each sending is cancelled; the last one stands.
        for (var round = 1; round <= 3; round++)
        {
            var send = new InventoryCustomerReturnSendBackRequestV1(CompanyA, Guid.NewGuid(), returned.CustomerReturnId, Guid.NewGuid(), "2", At.AddHours(3 + round), null);
            await SendAsync(run, send, Fresh(AllocationMetadata(run)));
            Assert.Equal([(Place.InStock, 4m), (Place.Sold, 4m)], await PlacesAsync(run, late.EventId));
            Assert.Equal((2m, 12m), await PoolOfAsync(run, goods.ProductId));
            if (round == 3) break;
            await CancelSendAsync(run, new(CompanyA, send.SendBackId, Guid.NewGuid(), At.AddHours(3 + round).AddMinutes(1)), Fresh(AllocationMetadata(run)));
            Assert.Equal([(Place.InStock, 8m)], await PlacesAsync(run, late.EventId));
            Assert.Equal((4m, 12m), await PoolOfAsync(run, goods.ProductId));
        }
    }

    [SqlServerFact]
    public async Task Half_of_what_an_order_made_was_sold_and_takes_half_of_the_part_the_order_got()
    {
        await using var run = await Run.StartAsync();
        var (goods, made, closing) = await OrderOfBoughtGoodsAsync(run, 6000m);
        await StageCostGenerationAsync(run, closing, ManufacturingMetadata(run, "late-half"), commit: true);
        var sale = await SellAsync(run, goods.LocationId, made.LabelId, 3000m);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);

        // 8,000 for the 4,000 kg here; 12,000 went through the order: 6,000 to what is left of its goods and 6,000 to the sale.
        Assert.Equal([(Place.InStock, 14000m), (Place.Sold, 6000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((4000m, 32m), await PoolOfAsync(run, goods.ProductId));
        Assert.Equal((3000m, 32m), await PoolOfAsync(run, made.ProductId));
        Assert.Equal((90000m, 6000m), await SaleCostAsync(run, sale));
    }

    [CounterpartySqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_subcontractor_lost_or_still_owes_never_raises_the_cost_of_what_came_back(bool proven)
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        way.Add(goods.LabelId, goods.ProductId);
        way.OrderedKg = 13000m;
        await way.MoveAsync(goods.LabelId, 10000m, back: false);
        var (back, missing) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (back, 9500m), (missing, 500m));
        if (proven) await CountOutsideAsync(run, missing, "0");
        await way.MoveAsync(back, 9500m, back: true);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);

        // The 500 kg keep their own 1,000: a loss once an approved count proves it, otherwise it waits with them outside.
        Assert.Equal([(1, 9500m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(Place.InStock, 19000m), (proven ? Place.Lost : Place.Outside, 1000m)], (await PlacesAsync(run, late.EventId)).Order());
    }

    /// <summary>10,000 kg bought at 30, some of them in an order that made as many kilograms and is not closed yet.</summary>
    private static async Task<(InventoryGoodsReceiptRequestV1 Goods, InventoryManufacturingOutputRequestV1 Made, InventoryManufacturingCostGenerationCommandV1 Closing)>
        OrderOfBoughtGoodsAsync(Run run, decimal taken = 4000m)
    {
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", ProductionGoods);
        var order = Guid.NewGuid();
        var issued = await CommitIssueAsync(run, IssueRequest(order, goods.LabelId, await LabelVersionTextAsync(run, goods.LabelId), $"{taken:0}"), ManufacturingMetadata(run, "late-issue"));
        var made = OutputRequest(order, goods.LabelId, issued.ParentLabelVersion, goods.LocationId, $"{taken:0}");
        await CommitOutputAsync(run, made, ManufacturingMetadata(run, "late-output"));
        return (goods, made, Closing(order, made, taken, 30m, taken * 30m, new(taken * 30m, 0m, []), ManufacturingAt.AddHours(1)));
    }

    /// <summary>What of an invoice's difference is where today, without the places that hold nothing.</summary>
    private static async Task<IReadOnlyList<(Place, decimal)>> PlacesAsync(Run run, Guid source)
    {
        // Whatever moved, the averages still add up to what the records say they got.
        Assert.DoesNotContain((await DayValueAsync(run, InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow))).Values!, value => value.Status == InventoryDayValueStatusV1.Unreadable);
        await using var context = run.Context(CompanyA);
        return [.. (await context.LateDifferenceEntries.AsNoTracking().Where(row => row.SourceEventId == source).ToListAsync()).GroupBy(row => row.Place).OrderBy(group => group.Key)
            .Select(group => ((Place)group.Key, LateDifferencePlacer.Amount(group).Round(8))).Where(place => place.Item2 != 0m)];
    }

    private static Task<IReadOnlyList<InventoryLateDifferencePlacedV1>> PlacedEventsAsync(Run run, Guid source) =>
        ProductionEventsAsync<InventoryLateDifferencePlacedV1>(run, InventoryLateDifferenceOutboxV1.EventType, source);

    private static async Task<(decimal?, decimal)> SaleCostAsync(Run run, Guid movementId)
    {
        await using var context = run.Context(CompanyA);
        var entries = await context.LateDifferenceEntries.AsNoTracking().Where(row => row.MovementId == movementId && row.Place == (int)Place.Sold).ToListAsync();
        return ((await ClassExitAsync(run, movementId)).Item3, LateDifferencePlacer.Amount(entries).Round(8));
    }

    private static async Task<(decimal?, decimal?)> PoolOfAsync(Run run, Guid productId)
    {
        await using var context = run.Context(CompanyA);
        var pool = await context.AverageCostLedger.AsNoTracking().SingleAsync(row => row.ProductId == productId && row.QuantityKg > 0m);
        return (pool.QuantityKg, pool.AverageCostPerKg);
    }
}
