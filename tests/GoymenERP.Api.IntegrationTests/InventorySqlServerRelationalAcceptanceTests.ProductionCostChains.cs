using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ASSUMPTION-URTD125-2: a strip that goes into a profile order the same day, before the slitting that made it is closed. The slitting has
/// 60 kg at 10 TL; the profile order takes 10 kg. All data is SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private sealed record StripIntoProfile(Guid Location, Guid Slitting, InventoryManufacturingOutputRequestV1 Strip, Guid Profiling,
        InventoryManufacturingInputIssueRequestV1 Taken, InventoryManufacturingOutputRequestV1? Profile)
    {
        public InventoryManufacturingCostGenerationCommandV1 SlittingClosing { get; } =
            Closing(Slitting, Strip, 60m, 10m, 600m, new(600m, 0m, []), ManufacturingAt.AddHours(1));
    }

    [SqlServerFact]
    public async Task A_strip_taken_by_a_profile_order_before_the_slitting_closes_gets_its_cost_with_that_closing()
    {
        await using var run = await Run.StartAsync();
        var chain = await StripIntoProfileAsync(run);
        Assert.Equal((1L, ProductionMaterialDirectionV1.Issue, ProductionMaterialTlStatusV1.Waiting, null, null),
            Material(Assert.Single(await MaterialEventsAsync(run, chain.Taken.MovementId))));
        Assert.NotEqual(InventoryMovementCostStampStatusV1.Known, (await ProfileInputCostAsync(run, chain)).Tl.Status);

        var key = ManufacturingMetadata(run, "same-day-slit");
        var closed = await StageCostGenerationAsync(run, chain.SlittingClosing, key, commit: true);
        Assert.True((await StageCostGenerationAsync(run, chain.SlittingClosing, key, commit: true)).IsReplay);

        // 60 kg: 50 in stock for 500 TL, 10 in the profile order for 100 TL, nothing sold and nothing for the cost of sales.
        var output = Assert.Single(closed.Outputs);
        Assert.Equal((60m, 0m, 600m, 0m), (output.RemainingQuantityKg, output.ConsumedQuantityKg, output.RemainingTlValue, output.ConsumedTlDifference));
        Assert.Null(closed.CostDifferenceEventId);
        Assert.Equal((100m, chain.Taken.MovementId, 10m), (output.ProductionConsumption!.TlAmount,
            Assert.Single(output.ProductionConsumption.Issues).MovementId, output.ProductionConsumption.Issues[0].NetQuantityKg));
        Assert.Equal((50m, 10m), await StripPoolAsync(run));

        var material = await MaterialEventsAsync(run, chain.Taken.MovementId);
        Assert.Equal([(1L, ProductionMaterialTlStatusV1.Waiting, null), (2L, ProductionMaterialTlStatusV1.Known, "100.0000")],
            material.Select(item => (item.Revision, item.TlStatus, item.TlAmountRounded)));
        Assert.All(material, item => Assert.Equal(run.Actor.ToString("D"), item.RecordedBy));
        var cost = await ProfileInputCostAsync(run, chain);
        Assert.Equal((InventoryMovementCostStampStatusV1.Known, 10m, InventoryIssueCostCurrencyStatusV1.FunctionalCurrency),
            (cost.Tl.Status, cost.Tl.UnitCostPerKg, cost.Currency.Status));

        // The stamp of the issue stays as it was, and nobody is told about a shipment.
        await using var reads = run.Context(CompanyA);
        Assert.Equal((int)InventoryMovementCostStampStatusV1.Unavailable, (await reads.MovementCostStamps.AsNoTracking().SingleAsync(row =>
            row.MovementId == chain.Taken.MovementId && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira)).Status);
        Assert.Equal(0, await reads.OutboxMessages.CountAsync(row => row.EventType == InventoryShipmentCostCompletedOutboxV1.EventType));
        Assert.Equal(1, await reads.ShipmentCostCompletions.CountAsync());
    }

    [SqlServerFact]
    public async Task A_profile_order_that_closes_before_the_slitting_waits_and_a_sold_profile_is_corrected_afterwards()
    {
        await using var run = await Run.StartAsync();
        var chain = await StripIntoProfileAsync(run, withProfile: true);
        Guid sold;
        await using (var owner = run.Store(CompanyA))
        {
            var made = (await owner.Labels.FindLabelAsync(chain.Profile!.LabelId))!;
            var sale = Movement(CompanyA, StockMovementKind.Issue,
                new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
                Out(Position(CompanyA, chain.Location, made, BlockState.Free), 4m));
            sold = sale.Id;
            await owner.Store.RecordMovementAsync(sale, Metadata(run));
        }

        // The profile closes first: the closing is kept without a figure, exactly as today.
        var waiting = Closing(chain.Profiling, chain.Profile!, 10m, 10m, 100m, new(100m, 0m, []), ManufacturingAt.AddHours(1));
        var pending = await StageCostGenerationAsync(run, waiting with
        {
            State = InventoryManufacturingCostGenerationStateV1.Pending, InputFingerprint = "SENTETIK-waiting", Totals = null,
            Outputs = [waiting.Outputs[0] with { TlUnitCostPerKg = null, TlAmount = null }],
        }, ManufacturingMetadata(run, "profile-first"), commit: true);
        Assert.Equal(InventoryManufacturingCostGenerationStateV1.Pending, pending.State);

        await StageCostGenerationAsync(run, chain.SlittingClosing, ManufacturingMetadata(run, "slit-after"), commit: true);
        Assert.Equal(100m, (await ProfileInputCostAsync(run, chain)).Tl.Amount);

        // "Maliyeti tamamla" on the profile: 6 kg in stock for 60 TL, 4 kg sold for 40 TL; the kilograms are counted once.
        var recognized = await StageCostGenerationAsync(run, waiting with { ExpectedGenerationVersion = pending.GenerationVersion },
            ManufacturingMetadata(run, "profile-recognized"), commit: true);
        var output = Assert.Single(recognized.Outputs);
        Assert.Equal((6m, 4m, 60m, 40m), (output.RemainingQuantityKg, output.ConsumedQuantityKg, output.RemainingTlValue, output.ConsumedTlDifference));
        Assert.Null(output.ProductionConsumption);
        Assert.Equal((56m, 10m), await StripPoolAsync(run));
        await using var reads = run.Context(CompanyA);
        Assert.Equal(56m, await reads.Balances.SumAsync(row => row.QuantityKg));
        Assert.Contains(sold, await reads.ShipmentCostBases.Select(row => row.MovementId).ToListAsync());
    }

    [SqlServerFact]
    public async Task A_slitting_whose_strip_is_in_a_profile_order_reopens_only_after_the_strip_came_back()
    {
        await using var run = await Run.StartAsync();
        var chain = await StripIntoProfileAsync(run);
        var closed = await StageCostGenerationAsync(run, chain.SlittingClosing, ManufacturingMetadata(run, "cancel-slit"), commit: true);

        var refused = await Assert.ThrowsAsync<InventoryManufacturingCostGenerationException>(() =>
            ReverseClosingAsync(run, chain.Slitting, closed.GenerationId, closed.GenerationVersion));
        Assert.Equal((409, "inventory_manufacturing_cost_production_consumption_reversal_required"), (refused.Status, refused.Code));
        Assert.Equal((50m, 10m), await StripPoolAsync(run));

        // The 10 kg come back with the 100 TL they had got.
        var back = ReturnRequest(chain.Profiling, chain.Strip.LabelId, await LabelVersionTextAsync(run, chain.Strip.LabelId), "10");
        await CommitReturnAsync(run, back, ManufacturingMetadata(run, "cancel-return"));
        Assert.Equal((1L, ProductionMaterialDirectionV1.Return, ProductionMaterialTlStatusV1.Known, new InventoryExactCostRatioV1("100", "1"), "100.0000"),
            Material(Assert.Single(await MaterialEventsAsync(run, back.MovementId))));
        Assert.Equal((60m, 10m), await StripPoolAsync(run));

        await ReverseClosingAsync(run, chain.Slitting, closed.GenerationId, closed.GenerationVersion);
        await using var reads = run.Context(CompanyA);
        var pool = await reads.ExactCostPools.AsNoTracking().SingleAsync(row => row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        Assert.Equal((0m, 60m), (Exact(System.Text.Json.JsonSerializer.Deserialize<InventoryExactCostRatioV1>(pool.QuantityRatioJson!, WeighingJson)!.Value()),
            await reads.Balances.SumAsync(row => row.QuantityKg)));
    }

    [SqlServerFact]
    public async Task A_strip_that_is_partly_sold_partly_returned_and_partly_in_production_is_split_once()
    {
        await using var run = await Run.StartAsync();
        var chain = await StripIntoProfileAsync(run, taken: 15m);
        await using (var owner = run.Store(CompanyA))
        {
            var strip = (await owner.Labels.FindLabelAsync(chain.Strip.LabelId))!;
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
                Out(Position(CompanyA, chain.Location, strip, BlockState.Free), 20m)), Metadata(run));
        }

        // Of the 15 kg, 5 came back before the closing, still without a cost.
        var back = ReturnRequest(chain.Profiling, chain.Strip.LabelId, await LabelVersionTextAsync(run, chain.Strip.LabelId), "5");
        await CommitReturnAsync(run, back, ManufacturingMetadata(run, "split-return"));

        var closed = await StageCostGenerationAsync(run, chain.SlittingClosing, ManufacturingMetadata(run, "split-slit"), commit: true);

        // 60 kg: 30 in stock (300), 10 in production (100), 20 sold (200).
        var output = Assert.Single(closed.Outputs);
        Assert.Equal((40m, 20m, 400m, 200m, 100m), (output.RemainingQuantityKg, output.ConsumedQuantityKg, output.RemainingTlValue,
            output.ConsumedTlDifference, output.ProductionConsumption!.TlAmount));
        Assert.Equal((30m, 10m), await StripPoolAsync(run));
        Assert.Equal((2L, "150.0000"), Last(await MaterialEventsAsync(run, chain.Taken.MovementId)));
        Assert.Equal((2L, "50.0000"), Last(await MaterialEventsAsync(run, back.MovementId)));

        static (long, string?) Last(IReadOnlyList<InventoryProductionMaterialRecordedV1> events) => (events[^1].Revision, events[^1].TlAmountRounded);
    }

    private static async Task<StripIntoProfile> StripIntoProfileAsync(Run run, bool withProfile = false, decimal taken = 10m)
    {
        var location = await run.LocationOfAsync(CompanyA);
        var coil = await CostedLabelAsync(run, location, 60m, 10m, 1m);
        var (slitting, profiling) = (Guid.NewGuid(), Guid.NewGuid());
        var issued = await CommitIssueAsync(run, IssueRequest(slitting, coil.Id, "2", "60"), ManufacturingMetadata(run, "strip-coil"));
        var strip = OutputRequest(slitting, coil.Id, issued.ParentLabelVersion, location, "60");
        await CommitOutputAsync(run, strip, ManufacturingMetadata(run, "strip-output"));
        var take = IssueRequest(profiling, strip.LabelId, await LabelVersionTextAsync(run, strip.LabelId), $"{taken:0}");
        var profileIssued = await CommitIssueAsync(run, take, ManufacturingMetadata(run, "strip-taken"));
        InventoryManufacturingOutputRequestV1? profile = null;
        if (withProfile)
        {
            profile = OutputRequest(profiling, strip.LabelId, profileIssued.ParentLabelVersion, location, $"{taken:0}");
            await CommitOutputAsync(run, profile, ManufacturingMetadata(run, "strip-profile"));
        }

        return new(location, slitting, strip, profiling, take, profile);
    }

    private static async Task<InventoryManufacturingCostIssueV1> ProfileInputCostAsync(Run run, StripIntoProfile chain)
    {
        await using var context = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var read = await new InventoryManufacturingCostReadPort(context, company).GetAsync(CompanyA, chain.Profiling);
        return Assert.Single(read.Issues);
    }

    private static async Task<(decimal?, decimal?)> StripPoolAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        var pool = await context.AverageCostLedger.AsNoTracking().SingleAsync();
        return (pool.QuantityKg, pool.AverageCostPerKg);
    }
}
