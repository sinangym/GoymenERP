using GoymenERP.Modules.Inventory.Application;
using Kinds = GoymenERP.Modules.Inventory.Application.InventoryStockCostClassChangeKindV1;
using Statuses = GoymenERP.Modules.Inventory.Application.InventoryCostStatusV1;
using Place = GoymenERP.Modules.Inventory.Application.InventoryLateDifferencePlaceV1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// One truck from the order price to the late invoice: 100 t at 30, 60 t to sell and 40 t to use, 10 t of those moved to another warehouse and used
    /// up there, the product sold in part. The invoice says 32: every lira of it is in stock, in the product, in the cost of sales or a recorded
    /// rounding of the average, once.
    /// </summary>
    [SqlServerFact]
    public async Task One_truck_keeps_every_lira_through_split_transfer_production_sale_and_the_late_invoice()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100000", TradeGoods);
        var (sell, use, moved) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sell, 60_000m), (use, 40_000m));
        await ChangeClassAsync(run, use, new(Kinds.PurposeChange, TradeGoods, ProductionGoods, "SENTETIK uretime ayrildi"), Metadata(run));
        var kept = Guid.NewGuid();
        await way.SplitAsync(use, (kept, 30_000m), (moved, 10_000m));
        await MoveInsideAsync(run, goods.LocationId, there, moved, 10_000m);
        Assert.Equal([(1, 60_000m, 30m), (2, 30_000m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(2, 10_000m, 30m)], await ClassPoolsAsync(run, there));

        var order = Guid.NewGuid();
        var issued = await CommitIssueAsync(run, IssueRequest(order, moved, await LabelVersionTextAsync(run, moved), "10000"), ManufacturingMetadata(run, "chain-issue"));
        var output = OutputRequest(order, moved, issued.ParentLabelVersion, there, "10000");
        await CommitOutputV2Async(run, CompanyA, WithAccountClass(output, new(InventoryAccountClassV1.FinishedProduced, FromProductCard: false)),
            ManufacturingMetadata(run, "chain-output"));
        await StageCostGenerationAsync(run, Closing(order, output, 10_000m, 30m, 300_000m, new(300_000m, 0m, []), ManufacturingAt.AddHours(4)),
            ManufacturingMetadata(run, "chain-cost"), commit: true);
        Assert.Equal([(2, 0m, 30m), (4, 10_000m, 30m)], await ClassPoolsAsync(run, there));
        foreach (var label in new[] { sell, kept, output.LabelId })
            Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, label));

        await SellAsync(run, goods.LocationId, sell, 20_000m);
        await SellAsync(run, there, output.LabelId, 4_000m);
        Assert.Equal(3_000_000m - 600_000m - 120_000m, (await DayAsync(run)).Sum(row => row.Item3));

        var late = InvoiceCostEvent(goods, 100_000m, 3_200_000m);
        await ApplyInvoiceCost(run, late);

        // ALS-D176: 2 for each of the 100,000 kg. 80,000 + 60,000 for the goods still here, 40,000 for the ones sold, 20,000 through the order:
        // 12,000 for what it made and 8,000 for the part of that already sold.
        Assert.Equal([(1, 40_000m, 32m), (2, 30_000m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(2, 0m, 30m), (4, 6_000m, 32m)], await ClassPoolsAsync(run, there));
        var applied = await AppliedAsync(run, late);
        Assert.Equal([(TradeGoods, 120_000m), (ProductionGoods, 60_000m)],
            applied.Receipts.Select(row => (row.CostClass, row.SourceDifference.Value().Round(2))));
        Assert.Equal((40_000m, 20_000m), (applied.UnabsorbedTlDifference.Value().Round(2), Assert.Single(applied.ProductionShares!).TlDifference.Value().Round(2)));
        Assert.Equal([(Place.InStock, 152_000m), (Place.Sold, 48_000m)], await PlacesAsync(run, late.EventId));
        var day = await DayAsync(run);
        Assert.Equal([(InventoryAccountClassV1.FinishedProduced, 6_000m, 192_000m), (ProductionGoods, 30_000m, 960_000m), (TradeGoods, 40_000m, 1_280_000m)],
            day.Where(row => row.Item2 != 0m));
        Assert.Equal(3_200_000m, day.Sum(row => row.Item3) + 600_000m + 120_000m + 48_000m);
        foreach (var label in new[] { sell, kept, output.LabelId })
            Assert.Equal((Statuses.Final, false), await CostStatusAsync(run, label));

        // Cancelled, the truck is back at the order price and provisional.
        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Equal(3_000_000m, (await DayAsync(run)).Sum(row => row.Item3) + 600_000m + 120_000m);
        Assert.Equal((Statuses.Provisional, false), await CostStatusAsync(run, output.LabelId));
    }
}
