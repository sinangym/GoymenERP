using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Opening;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_lira_of_a_coil_follows_it_through_slitting_and_a_profile_order_into_a_partial_sale()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var coil = await CostedLabelAsync(run, location, 100m, 10m, 1m);

        // Slitting: 100 kg in, 20 kg back, 60 kg strip, 20 kg process loss. 80 kg x 10 TL = 800 TL go into the strip.
        var slitting = Guid.NewGuid();
        var issue = IssueRequest(slitting, coil.Id, "2", "100");
        var issueKey = ManufacturingMetadata(run, "chain-issue");
        var issued = await CommitIssueAsync(run, issue, issueKey);
        Assert.True((await CommitIssueAsync(run, issue, issueKey)).IsReplay);
        var back = ReturnRequest(slitting, coil.Id, issued.ParentLabelVersion, "20");
        var returned = await CommitReturnAsync(run, back, ManufacturingMetadata(run, "chain-return"));
        var strip = OutputRequest(slitting, coil.Id, returned.ParentLabelVersion, location, "60");
        await CommitOutputAsync(run, strip, ManufacturingMetadata(run, "chain-strip"));

        Assert.Equal((1L, ProductionMaterialDirectionV1.Issue, ProductionMaterialTlStatusV1.Known, new InventoryExactCostRatioV1("1000", "1"), "1000.0000"),
            Material(Assert.Single(await MaterialEventsAsync(run, issue.MovementId))));
        var taken = Assert.Single(await MaterialEventsAsync(run, back.MovementId));
        Assert.Equal((1L, ProductionMaterialDirectionV1.Return, ProductionMaterialTlStatusV1.Known, new InventoryExactCostRatioV1("200", "1"), "200.0000"), Material(taken));
        Assert.Equal((issue.MovementId, StockOriginV1.Period, "Unknown", "20"), (taken.SourceMovementId, taken.Origin, taken.AccountClass, taken.QuantityKg));

        // Closed the next month: until then nothing leaves 152.
        var slitCost = Closing(slitting, strip, 60m, 13.3333m, 800m, new(800m, 20m, []), ManufacturingAt.AddDays(20));
        Assert.Empty(await OutputCostEventsAsync(run, slitCost.GenerationId));
        var closingKey = ManufacturingMetadata(run, "chain-slit-cost");
        await StageCostGenerationAsync(run, slitCost, closingKey, commit: false);
        Assert.Empty(await OutputCostEventsAsync(run, slitCost.GenerationId));
        await StageCostGenerationAsync(run, slitCost, closingKey, commit: true);
        Assert.True((await StageCostGenerationAsync(run, slitCost, closingKey, commit: true)).IsReplay);

        var slit = Assert.Single(await OutputCostEventsAsync(run, slitCost.GenerationId));
        Assert.Equal((1L, ProductionOutputCostStateV1.Recognized, "MaterialOnly", "800.00", "0.00", ManufacturingAt.AddDays(20)),
            (slit.Revision, slit.State, slit.CostScope, slit.InputTotalTl, slit.ConsumedTlDifference, slit.OccurredAtUtc));
        Assert.Equal([(issue.MovementId, ProductionMaterialDirectionV1.Issue, "100"), (back.MovementId, ProductionMaterialDirectionV1.Return, "20")],
            slit.Inputs.Select(input => (input.MovementId, input.Direction, input.QuantityKg)));
        Assert.Equal((strip.LabelId, "60", "800.00"), slit.Outputs.Select(output => (output.LabelId, output.QuantityKg, output.TlAmount)).Single());
        Assert.Equal(new InventoryProductionCostScrapV1(ProductionScrapCostKindV1.LossOnly, null, null, null, "20", null), Assert.Single(slit.Scrap));

        // Profile: half of the strip. The place holds 20 kg at 10 TL and 60 kg for 800 TL, so 12.50 TL a kilogram: 30 kg take 375 TL.
        var profiling = Guid.NewGuid();
        var second = IssueRequest(profiling, strip.LabelId, await LabelVersionTextAsync(run, strip.LabelId), "30");
        var secondIssued = await CommitIssueAsync(run, second, ManufacturingMetadata(run, "chain-second-issue"));
        Assert.Equal("375.0000", Assert.Single(await MaterialEventsAsync(run, second.MovementId)).TlAmountRounded);
        var profile = OutputRequest(profiling, strip.LabelId, secondIssued.ParentLabelVersion, location, "30");
        await CommitOutputAsync(run, profile, ManufacturingMetadata(run, "chain-profile"));

        // 10 kg of the profile are sold before its cost is known; the closing says how much of the lira had already gone.
        await using (var owner = run.Store(CompanyA))
        {
            var made = (await owner.Labels.FindLabelAsync(profile.LabelId))!;
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
                Out(Position(CompanyA, location, made, BlockState.Free), 10m)), Metadata(run));
        }

        var profileCost = Closing(profiling, profile, 30m, 12.5m, 375m, new(375m, 0m, []), ManufacturingAt.AddDays(40));
        await StageCostGenerationAsync(run, profileCost, ManufacturingMetadata(run, "chain-profile-cost"), commit: true);
        var profiled = Assert.Single(await OutputCostEventsAsync(run, profileCost.GenerationId));
        Assert.Equal(("375.00", "125.00"), (profiled.InputTotalTl, profiled.ConsumedTlDifference));
        Assert.Equal((profile.LabelId, "30", "375.00"), profiled.Outputs.Select(output => (output.LabelId, output.QuantityKg, output.TlAmount)).Single());
        Assert.Empty(profiled.Scrap);

        // What is left in the place is worth what never left it: 1000 - 375 + 250.
        await using var final = run.Context(CompanyA);
        var pool = await final.AverageCostLedger.SingleAsync();
        Assert.Equal((70m, 12.5m), (pool.QuantityKg, pool.AverageCostPerKg));
    }

    [SqlServerFact]
    public async Task A_reopened_closing_sends_its_figures_again_as_reversed_and_totals_that_do_not_balance_are_refused()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var coil = await CostedLabelAsync(run, location, 100m, 10m, 1m);
        var order = Guid.NewGuid();
        var issued = await CommitIssueAsync(run, IssueRequest(order, coil.Id, "2", "100"), ManufacturingMetadata(run, "reversed-issue"));
        var output = OutputRequest(order, coil.Id, issued.ParentLabelVersion, location, "100");
        await CommitOutputAsync(run, output, ManufacturingMetadata(run, "reversed-output"));

        var wrong = Closing(order, output, 100m, 10m, 1000m, new(1000.01m, 0m, []), ManufacturingAt.AddHours(1));
        var refused = await Assert.ThrowsAsync<InventoryManufacturingCostGenerationException>(() =>
            StageCostGenerationAsync(run, wrong, ManufacturingMetadata(run, "reversed-wrong"), commit: true));
        Assert.Equal((400, "inventory_manufacturing_cost_invalid_request"), (refused.Status, refused.Code));

        var cost = wrong with { Totals = new(1000m, 0m, []) };
        var recognized = await StageCostGenerationAsync(run, cost, ManufacturingMetadata(run, "reversed-cost"), commit: true);
        await ReverseClosingAsync(run, order, cost.GenerationId, recognized.GenerationVersion);

        var events = await OutputCostEventsAsync(run, cost.GenerationId);
        Assert.Equal([(1L, ProductionOutputCostStateV1.Recognized), (2L, ProductionOutputCostStateV1.Reversed)], events.Select(item => (item.Revision, item.State)));
        Assert.Equal(("1000.00", "1000.00"), (events[1].InputTotalTl, Assert.Single(events[1].Outputs).TlAmount));
    }

    [SqlServerFact]
    public async Task Production_material_says_when_it_has_no_cost_when_it_is_not_ours_and_whether_it_was_here_at_the_opening()
    {
        await using var run = await Run.StartAsync();
        var bought = await SeedManufacturingParentAsync(run, "SYN-152-WAITING", 50m);
        var waiting = IssueRequest(Guid.NewGuid(), bought.Label.Id, "2", "10");
        await CommitIssueAsync(run, waiting, ManufacturingMetadata(run, "waiting-issue"));
        var first = Assert.Single(await MaterialEventsAsync(run, waiting.MovementId));
        Assert.Equal((ProductionMaterialTlStatusV1.Waiting, null, null, StockOriginV1.Period), (first.TlStatus, first.TlAmount, first.TlAmountRounded, first.Origin));

        var customer = Guid.NewGuid();
        var tolling = await SeedManufacturingParentAsync(run, "SYN-152-CUSTOMER", 50m, StockPartyKind.Counterparty, customer);
        var theirs = IssueRequest(Guid.NewGuid(), tolling.Label.Id, "2", "10");
        await CommitIssueAsync(run, theirs, ManufacturingMetadata(run, "customer-issue"));
        var second = Assert.Single(await MaterialEventsAsync(run, theirs.MovementId));
        Assert.Equal((ProductionMaterialTlStatusV1.NotOurs, null, "Counterparty", customer), (second.TlStatus, second.TlAmount, second.OwnerKind, second.OwnerId));

        // An opening coil keeps its origin through a split; joined with goods of the period from the same lot nobody can say.
        var lot = new MaterialLot(Guid.NewGuid(), CompanyA, Product, coilNumber: "SYN-152-COIL");
        var counted = new MaterialLabel(Guid.NewGuid(), CompanyA, "SYN-152-OPENING", Product, lot.Id, "product-v1");
        await using (var owner = run.Store(CompanyA))
            await owner.Opening.RecordAsync(new OpeningCount(Guid.NewGuid(), CompanyA, bought.LocationId, new DateOnly(2026, 9, 19), "SYN-152-SHEET",
                [new(Guid.NewGuid(), lot, counted, Kilograms.Positive(40m))]), Metadata(run));
        var later = new MaterialLabel(Guid.NewGuid(), CompanyA, "SYN-152-LATER", Product, lot.Id, "product-v1");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(later, Metadata(run));
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt,
                In(Position(CompanyA, bought.LocationId, later, BlockState.Free), 40m)), Metadata(run));
        }

        var (part, rest, joined) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await TransformAsync(InventoryLabelTransformationKindV1.Split, [counted.Id], (part, 15m), (rest, 25m));
        var opening = IssueRequest(Guid.NewGuid(), part, await LabelVersionTextAsync(run, part), "15");
        await CommitIssueAsync(run, opening, ManufacturingMetadata(run, "opening-issue"));
        Assert.Equal(StockOriginV1.Opening, Assert.Single(await MaterialEventsAsync(run, opening.MovementId)).Origin);

        await using var context = run.Context(CompanyA);
        Assert.Equal(StockOriginV1.Opening, await InventoryProductionCostEvents.OriginAsync(context, rest, CancellationToken.None));
        await TransformAsync(InventoryLabelTransformationKindV1.Merge, [rest, later.Id], (joined, 65m));
        Assert.Equal(StockOriginV1.Unknown, await InventoryProductionCostEvents.OriginAsync(context, joined, CancellationToken.None));

        async Task TransformAsync(InventoryLabelTransformationKindV1 kind, Guid[] sources, params (Guid Id, decimal Kilograms)[] outputs)
        {
            var inputs = new List<InventoryLabelTransformationSourceV1>();
            foreach (var id in sources) inputs.Add(new(id, await LabelVersionTextAsync(run, id)));
            await using var owner = run.Store(CompanyA);
            await owner.Store.TransformAsync(new(Guid.NewGuid(), kind, inputs,
                [.. outputs.Select(output => new InventoryLabelTransformationOutputV1(output.Id, $"SYN-{output.Id:N}"[..20], Kilograms.Of(output.Kilograms).ToString()))],
                At, "SENTETIK"), Metadata(run));
        }
    }

    private static async Task ReverseClosingAsync(Run run, Guid order, Guid generation, string version)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (System.Data.Common.DbTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateAsyncScope(run.Factory.Services);
        Service<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(scope.ServiceProvider).Set(CompanyA);
        await using var owner = await InventoryManufacturingCostGenerationParticipant.EnlistAsync(connection, transaction, CompanyA,
            Service<GoymenERP.Modules.Audit.Application.Contracts.IAuditEventCollector>(scope.ServiceProvider),
            Service<GoymenERP.Modules.Audit.Application.Contracts.IAuditTransactionWriterV1>(scope.ServiceProvider));
        await owner.ReverseAsync(new(CompanyA, order, generation, version, "8", "SENTETIK reopening",
            ManufacturingAt.AddHours(5)), ManufacturingMetadata(run, "reversed-reopen"));
        await transaction.CommitAsync();

        static T Service<T>(IServiceProvider provider) where T : notnull => (T)provider.GetService(typeof(T))!;
    }

    private static InventoryManufacturingCostGenerationCommandV1 Closing(Guid order, InventoryManufacturingOutputRequestV1 output, decimal kilograms,
        decimal unit, decimal amount, InventoryManufacturingCostTotalsV1 totals, DateTimeOffset at) =>
        new(CompanyA, order, Guid.NewGuid(), "0", "8", InventoryManufacturingCostGenerationStateV1.Recognized, $"SENTETIK-{order:N}",
            "SENTETIK-calculator-v1", "{}", [new(output.OutputId, output.MovementId, output.LabelId, kilograms, unit, null, amount)],
            "SENTETIK closing", at, totals);

    private static (long, ProductionMaterialDirectionV1, ProductionMaterialTlStatusV1, InventoryExactCostRatioV1?, string?) Material(
        InventoryProductionMaterialRecordedV1 item) => (item.Revision, item.Direction, item.TlStatus, item.TlAmount, item.TlAmountRounded);

    private static async Task<string> LabelVersionTextAsync(Run run, Guid labelId) =>
        (await LabelVersionAsync(run, labelId)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Task<IReadOnlyList<InventoryProductionMaterialRecordedV1>> MaterialEventsAsync(Run run, Guid movementId) =>
        ProductionEventsAsync<InventoryProductionMaterialRecordedV1>(run, InventoryProductionCostOutboxV1.MaterialRecordedEventType, movementId);

    private static Task<IReadOnlyList<InventoryProductionOutputCostRecordedV1>> OutputCostEventsAsync(Run run, Guid generationId) =>
        ProductionEventsAsync<InventoryProductionOutputCostRecordedV1>(run, InventoryProductionCostOutboxV1.OutputCostRecordedEventType, generationId);

    private static async Task<IReadOnlyList<T>> ProductionEventsAsync<T>(Run run, string eventType, Guid aggregateId)
    {
        await using var context = run.Context(CompanyA);
        var rows = await context.OutboxMessages.AsNoTracking().Where(row => row.EventType == eventType && row.AggregateId == aggregateId)
            .OrderBy(row => row.AggregateVersion).Select(row => row.PayloadJson).ToListAsync();
        return [.. rows.Select(json => JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!)];
    }
}
