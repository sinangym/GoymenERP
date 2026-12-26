using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// URT-D124: two coils of one product card, one sold as it came and the other trimmed at the edge first. 10,000 kg at 9.70 become 9,700 kg at
    /// 10; 3,000 of them are sold, 5,000 go on to the profile line and 1,700 stay. Production is never made out of a sale.
    /// </summary>
    [SqlServerFact]
    public async Task A_coil_is_sold_as_it_came_and_its_trimmed_twin_goes_to_a_sale_and_to_the_next_line()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 9.7m, documentsComplete: true, quantity: "20000");
        var (asItCame, coil) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (asItCame, 10_000m), (coil, 10_000m));

        await SellAsync(run, goods.LocationId, asItCame, 10_000m);
        await using (var context = run.Context(CompanyA))
            Assert.Empty(context.LabelTransformations.Where(row => row.Kind == (int)InventoryLabelTransformationKind.Manufacturing));

        var (trimming, profiling) = (Guid.NewGuid(), Guid.NewGuid());
        var issued = await CommitIssueAsync(run, IssueRequest(trimming, coil, await LabelVersionTextAsync(run, coil), "10000"), ManufacturingMetadata(run, "trim-issue"));
        var roll = OutputRequest(trimming, coil, issued.ParentLabelVersion, goods.LocationId, "9700");
        await CommitOutputAsync(run, roll, ManufacturingMetadata(run, "trim-output"));
        var closed = await StageCostGenerationAsync(run, Closing(trimming, roll, 9_700m, 10m, 97_000m, new(97_000m, 300m, []), ManufacturingAt.AddHours(1)),
            ManufacturingMetadata(run, "trim-cost"), commit: true);
        Assert.Equal((9_700m, 97_000m), (Assert.Single(closed.Outputs).RemainingQuantityKg, closed.Outputs[0].RemainingTlValue));

        await SellAsync(run, goods.LocationId, roll.LabelId, 3_000m);
        var taken = IssueRequest(profiling, roll.LabelId, await LabelVersionTextAsync(run, roll.LabelId), "5000");
        await CommitIssueAsync(run, taken, ManufacturingMetadata(run, "trim-next-line"));

        Assert.Equal((ProductionMaterialTlStatusV1.Known, "50000.0000"), Taken(Assert.Single(await MaterialEventsAsync(run, taken.MovementId))));
        await using var reads = run.Context(CompanyA);
        Assert.Equal(1_700m, reads.Balances.Where(row => row.LabelId == roll.LabelId).Sum(row => row.QuantityKg));
        Assert.Equal(1_700m, reads.Balances.Sum(row => row.QuantityKg));
        Assert.Equal([(1_700m, 10m)], (await ClassPoolsAsync(run, goods.LocationId)).Where(pool => pool.Item2 != 0m).Select(pool => (pool.Item2!.Value, pool.Item3!.Value)));

        static (ProductionMaterialTlStatusV1, string?) Taken(InventoryProductionMaterialRecordedV1 item) => (item.TlStatus, item.TlAmountRounded);
    }
}
