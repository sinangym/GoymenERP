using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D129: a later price difference goes to every kilogram of the purchase alike, wherever it is; the part outside waits with the goods. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_later_price_is_shared_by_the_goods_here_and_at_the_subcontractor_and_comes_back_once()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOutsideInvoiceShares().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (way, goods, sent) = await SharedPurchaseAsync(run);
        var (three, five) = (Guid.NewGuid(), Guid.NewGuid());

        // 20,000 for 10,000 kg: 4,000 to the 2,000 kg here, 16,000 wait with the 8,000 kg there.
        await ApplyInvoiceCost(run, InvoiceCostEvent(goods, 10000m, 320000m));
        Assert.Equal((0, 0, 0), await ArrivingAsync(run));
        Assert.Equal([(1, 2000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((16000m, 0m), await OutsideSharesAsync(run));
        Assert.Equal(52754, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        await way.SplitAsync(sent, (three, 3000m), (five, 5000m));
        await way.MoveAsync(three, 3000m, back: true);
        Assert.Equal([(1, 5000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((16000m, 6000m), await OutsideSharesAsync(run));

        // Sent and back once more: they left at 32 and take nothing a second time.
        await way.MoveAsync(three, 3000m, back: false);
        await way.MoveAsync(three, 3000m, back: true);
        Assert.Equal([(1, 5000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((16000m, 6000m), await OutsideSharesAsync(run));

        await way.MoveAsync(five, 5000m, back: true);
        Assert.Equal([(1, 10000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal((16000m, 16000m), await OutsideSharesAsync(run));
        await using var verify = run.Context(CompanyA);
        Assert.False(await verify.OutboxMessages.AnyAsync(row => row.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType));
    }

    [SqlServerFact]
    public async Task What_was_sold_before_the_later_price_takes_its_part_along_and_a_lower_price_is_shared_alike()
    {
        await using (var run = await Run.StartAsync())
        {
            var (_, goods, _) = await SharedPurchaseAsync(run, soldKg: 1000m);
            var late = InvoiceCostEvent(goods, 10000m, 320000m);
            await ApplyInvoiceCost(run, late);
            // 2,000 to the 1,000 kg here, 16,000 outside and the 2,000 of the sold 1,000 kg to the cost of sales.
            Assert.Equal([(1, 1000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
            Assert.Equal((16000m, 0m), await OutsideSharesAsync(run));
            Assert.Equal(2000m, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Round(2));
        }

        await using (var run = await Run.StartAsync())
        {
            var (way, goods, sent) = await SharedPurchaseAsync(run);
            await ApplyInvoiceCost(run, InvoiceCostEvent(goods, 10000m, 280000m));
            Assert.Equal([(1, 2000m, 28m)], await ClassPoolsAsync(run, goods.LocationId));
            Assert.Equal((-16000m, 0m), await OutsideSharesAsync(run));
            await way.MoveAsync(sent, 8000m, back: true);
            Assert.Equal([(1, 10000m, 28m)], await ClassPoolsAsync(run, goods.LocationId));
            Assert.Equal((-16000m, -16000m), await OutsideSharesAsync(run));
        }
    }

    [SqlServerFact]
    public async Task A_cancelled_invoice_takes_its_part_back_from_the_goods_here_there_and_back_again()
    {
        await using var run = await Run.StartAsync();
        var (way, goods, sent) = await SharedPurchaseAsync(run);
        var (three, five) = (Guid.NewGuid(), Guid.NewGuid());
        var wrong = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, wrong);
        await way.SplitAsync(sent, (three, 3000m), (five, 5000m));
        await way.MoveAsync(three, 3000m, back: true);

        var cancelled = Assert.Single((await CancelInvoiceCostAsync(run, CancellationOf(wrong))).Positions);
        Assert.Equal(-10000m, cancelled.PoolValueEffect.Value().Round(2));
        Assert.Equal([(1, 5000m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        await way.MoveAsync(five, 5000m, back: true);
        Assert.Equal([(1, 10000m, 30m)], await ClassPoolsAsync(run, goods.LocationId));

        await ApplyInvoiceCost(run, InvoiceCostEvent(goods, 10000m, 310000m));
        Assert.Equal([(1, 10000m, 31m)], await ClassPoolsAsync(run, goods.LocationId));
    }

    [SqlServerFact]
    public async Task A_processing_there_uses_the_later_price_once_and_gives_it_back_when_it_is_reversed()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        await ApplyInvoiceCost(run, InvoiceCostEvent(way.Receipt, 10000m, 320000m));
        Assert.Equal((20000m, 0m), await OutsideSharesAsync(run));
        var mistaken = await way.RequestAsync("IRS-1", 4000m, [("GoodProduct", 4000m)]);
        await way.RecordAsync(mistaken);
        Assert.Equal((20000m, 8000m), await OutsideSharesAsync(run));
        await way.ReverseAsync(mistaken.ProcessingId);
        Assert.Equal((20000m, 0m), await OutsideSharesAsync(run));

        var request = await way.RequestAsync("IRS-1", 10000m, [("GoodProduct", 10000m)]);
        await way.RecordAsync(request);
        Assert.Equal((20000m, 20000m), await OutsideSharesAsync(run));
        var service = way.ServiceInvoice(50000m);
        await ApplyInvoiceCost(run, service.Event);
        await way.LinkAsync([service.LineId], [request.ProcessingId]);
        // Material 32, service 5: shown apart, 37 together.
        Assert.Equal(new InventorySubcontractProcessingCostV1("Recorded", "320000.00", "32.00", "32.00",
            new("50000.00", "5.00", new("50000.00", "0.00", "0.00", "0.00")), "37.00"), await way.CostAsync(request));
        Assert.Equal((10000m, 32m), await way.AverageAsync());
    }

    /// <summary>10,000 kg at 30: 2,000 stay here, 8,000 are at the subcontractor.</summary>
    private static async Task<(SubcontractWay Way, InventoryGoodsReceiptRequestV1 Goods, Guid Sent)> SharedPurchaseAsync(Run run, decimal soldKg = 0m)
    {
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        var (stays, sent) = (Guid.NewGuid(), Guid.NewGuid());
        way.Add(goods.LabelId, goods.ProductId);
        await way.SplitAsync(goods.LabelId, (stays, 2000m), (sent, 8000m));
        way.Add(sent, goods.ProductId);
        way.OrderedKg = 13000m;
        await way.MoveAsync(sent, 8000m, back: false);
        if (soldKg > 0m) await SellAsync(run, goods.LocationId, stays, soldKg);
        return (way, goods, sent);
    }

    /// <summary>What waits, or waited, with goods outside, and how much of it movements took.</summary>
    private static async Task<(decimal Given, decimal Taken)> OutsideSharesAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        return (Total(await context.OutsideInvoiceShares.AsNoTracking().Select(row => row.AmountRatioJson).ToListAsync()),
            Total(await context.OutsideInvoiceShareTakes.AsNoTracking().Select(row => row.AmountRatioJson).ToListAsync()));

        static decimal Total(IEnumerable<string> amounts) =>
            amounts.Aggregate(ExactCostRatio.Of(0m), (sum, amount) => sum.Add(OutsideInvoiceShareReader.Read(amount))).Round(8);
    }
}
