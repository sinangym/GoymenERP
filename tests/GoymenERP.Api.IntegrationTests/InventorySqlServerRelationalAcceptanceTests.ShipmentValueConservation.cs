using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The value invariant of SAT-D303/D534 on real SQL: whatever is sold, priced late and returned in parts, stock plus cost of sales
/// is what came in, and a shipment that came back whole leaves nothing in the cost of sales. SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Stock_and_cost_of_sales_together_stay_what_came_in_through_late_costs_and_partial_returns()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var random = new Random(20261223);
        var (stock, sold) = (ExactCostRatio.Of(0m), ExactCostRatio.Of(0m));
        var completions = 0;

        for (var round = 1; round <= 5; round++)
        {
            // Few kilograms: the money rounding under test stands far above the four-decimal average.
            var kg = random.Next(200, 700) / 1000m;
            var price = 10m + random.Next(0, 1000) / 100m;
            GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel parent = null!;
            await StepAsync($"{round} receipt", price * kg, async () => parent = await CostedLabelAsync(run, location, kg, price, 2m));

            // Production takes the material out and brings the same kilograms back without a cost.
            var order = Guid.NewGuid();
            var averageBefore = (await StockAsync()).Average;
            InventoryManufacturingInputIssueResultV1 issue = null!;
            await StepAsync($"{round} issue", -averageBefore * kg, async () => issue = await CommitIssueAsync(run,
                IssueRequest(order, parent.Id, "2", Text(kg)), ManufacturingMetadata(run, $"conserve-issue-{round}")));
            var output = OutputRequest(order, parent.Id, issue.ParentLabelVersion, location, Text(kg));
            await StepAsync($"{round} output", 0m, async () => await CommitOutputAsync(run, output, ManufacturingMetadata(run, $"conserve-output-{round}")));

            GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel produced;
            await using (var owner = run.Store(CompanyA)) produced = (await owner.Labels.FindLabelAsync(output.LabelId))!;
            var (first, second) = (random.Next(50, (int)(500m * kg)) / 1000m, random.Next(50, (int)(500m * kg)) / 1000m);
            var shipments = new[] { Shipment(produced, first), Shipment(produced, second) };
            foreach (var shipment in shipments) await StepAsync($"{round} shipment", 0m, () => RecordAsync(shipment));

            // The late cost charges the shipped share once in whole kurus and leaves the remainder in the stock.
            var amount = decimal.Round(random.Next(1000, 9000) * kg / 100m, 2);
            await StepAsync($"{round} late cost", amount, async () => await StageCostGenerationAsync(run, new(CompanyA, order, Guid.NewGuid(),
                "0", "8", InventoryManufacturingCostGenerationStateV1.Recognized, $"SENTETIK-conserve-{round}", "SENTETIK-calculator-v1", "{}",
                [new(output.OutputId, output.MovementId, output.LabelId, kg, decimal.Round(amount / kg, 4), null, amount)],
                "SENTETIK recorded output amount", ManufacturingAt.AddHours(1)), ManufacturingMetadata(run, $"conserve-recognize-{round}"), true), averages: 3);
            await using (var reads = run.Context(CompanyA))
            {
                completions += await reads.ShipmentCostCompletions.CountAsync(row => row.MovementId == shipments[0].Id
                    || row.MovementId == shipments[1].Id);
            }

            // The first shipment comes back in two parts, the second in part only.
            var part = decimal.Round(first / 3m, 3);
            await StepAsync($"{round} partial return", 0m, () => RecordAsync(Return(produced, shipments[0].Id, part)));
            await StepAsync($"{round} last return", 0m, () => RecordAsync(Return(produced, shipments[0].Id, first - part)));
            Assert.Equal(0, (await LeftInCostOfSalesAsync(order, shipments[0].Id)).Sign);
            await StepAsync($"{round} other return", 0m, () => RecordAsync(Return(produced, shipments[1].Id, 0.001m)));
        }

        Assert.Equal(10, completions);

        async Task StepAsync(string step, decimal incoming, Func<Task> act, int averages = 1)
        {
            await act();
            var (value, kilograms, _) = await StockAsync();
            var cost = await CostOfSalesAsync();
            var drift = value.Add(cost).Subtract(stock).Subtract(sold).Subtract(ExactCostRatio.Of(incoming));
            (stock, sold) = (value, cost);
            // The average is kept with four decimals: each time a step writes it, half of the last one per kilogram may go or come.
            var allowed = averages * kilograms * 0.00005m;
            Assert.True(ExactCostRatio.Of(allowed).CompareTo(drift.Sign < 0 ? drift.Multiply(-1m) : drift) >= 0,
                $"{step}: {drift.Round(6)} TL, {allowed} TL allowed");
        }

        async Task<(ExactCostRatio Value, decimal Kilograms, decimal Average)> StockAsync()
        {
            await using var context = run.Context(CompanyA);
            var pool = await InventoryStore.ReadCostPoolAsync(context, ExactLineageCompany(CompanyA), location, Product,
                SettingsCurrencyIdentitiesV1.TurkishLira, 0, CancellationToken.None);
            Assert.True(pool.IsConsistent);
            return pool.ExactPosition is { } position ? (position.Value, pool.PhysicalKg, position.AverageCostPerKg) : (ExactCostRatio.Of(0m), 0m, 0m);
        }

        // The late cost's own rounded charge for this shipment, the completion's rest, less what its returns brought back.
        async Task<ExactCostRatio> LeftInCostOfSalesAsync(Guid order, Guid shipmentMovementId)
        {
            await using var context = run.Context(CompanyA);
            var generation = await context.ManufacturingCostGenerations.AsNoTracking().SingleAsync(row => row.ManufacturingOrderId == order);
            var charged = Assert.Single(JsonSerializer.Deserialize<InventoryManufacturingCostGenerationResultV1>(generation.LastResultJson,
                WeighingJson)!.Outputs);
            var lineage = charged.ConsumedCostLineage!;
            var left = ExactCostRatio.Of(charged.ConsumedTlDifference!.Value)
                .Multiply(lineage.Shipments.Single(row => row.MovementId == shipmentMovementId).NetRootQuantityKg.Value())
                .Divide(lineage.NetShippedRootQuantityKg.Value());
            var stored = JsonSerializer.Deserialize<StoredShipmentCostCompletion>((await context.ShipmentCostCompletions.AsNoTracking()
                .SingleAsync(row => row.MovementId == shipmentMovementId)).ResultJson, WeighingJson)!;
            Assert.Equal(0, stored.UnabsorbedDifference.Value().Sign);
            left = left.Add(stored.CostOfSalesAdjustment.Value());
            var returns = await (from movement in context.Movements.AsNoTracking()
                join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                join stamp in context.MovementCostStamps.AsNoTracking() on movement.Id equals stamp.MovementId
                where movement.SourceId == shipmentMovementId && movement.SourceKind == InventoryCustomerReturnContractV1.SourceKind
                    && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                select new { line.QuantityKg, stamp.UnitCostRatioJson }).ToListAsync();
            Assert.Equal(2, returns.Count);
            return returns.Aggregate(left, (sum, row) => sum.Subtract(JsonSerializer.Deserialize<InventoryExactCostRatioV1>(
                row.UnitCostRatioJson!, WeighingJson)!.Value().Multiply(row.QuantityKg)));
        }

        async Task<ExactCostRatio> CostOfSalesAsync()
        {
            await using var context = run.Context(CompanyA);
            var total = ExactCostRatio.Of(0m);
            foreach (var json in await context.ManufacturingCostGenerations.AsNoTracking().Select(row => row.LastResultJson).ToListAsync())
                foreach (var output in JsonSerializer.Deserialize<InventoryManufacturingCostGenerationResultV1>(json, WeighingJson)!.Outputs)
                    total = total.Add(ExactCostRatio.Of(output.ConsumedTlDifference ?? 0m));
            var completed = await context.ShipmentCostCompletions.AsNoTracking().ToListAsync();
            foreach (var row in completed)
                total = total.Add(JsonSerializer.Deserialize<StoredShipmentCostCompletion>(row.ResultJson, WeighingJson)!.CostOfSalesAdjustment.Value());
            // A waiting shipment took the priced part of its stock out before anyone could say its cost.
            var stamps = await (from movement in context.Movements.AsNoTracking()
                join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                join stamp in context.MovementCostStamps.AsNoTracking() on movement.Id equals stamp.MovementId
                where stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira && stamp.PoolEffectJson != null
                    && (movement.SourceKind == InventoryLabelDispositionReader.DefiniteShipmentSourceKind
                        || movement.SourceKind == InventoryCustomerReturnContractV1.SourceKind)
                select new { movement.Id, stamp.PoolEffectJson }).ToListAsync();
            foreach (var stamp in stamps.Where(stamp => completed.All(row => row.MovementId != stamp.Id)))
            {
                using var effect = JsonDocument.Parse(stamp.PoolEffectJson!);
                total = total.Subtract(effect.RootElement.GetProperty("recordedValue").Deserialize<InventoryExactCostRatioV1>(WeighingJson)!.Value());
            }

            return total;
        }

        StockMovement Shipment(GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel label, decimal kilograms) => Movement(CompanyA, StockMovementKind.Issue,
            new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
            Out(Position(CompanyA, location, label, BlockState.Free), kilograms));

        StockMovement Return(GoymenERP.Modules.Inventory.Domain.Labels.MaterialLabel label, Guid shipmentMovementId, decimal kilograms) => Movement(CompanyA, StockMovementKind.Return,
            new StockSourceReference(InventoryCustomerReturnContractV1.SourceKind, shipmentMovementId, Guid.NewGuid()),
            In(Position(CompanyA, location, label, BlockState.Free), kilograms));

        async Task RecordAsync(StockMovement movement)
        {
            await using var owner = run.Store(CompanyA);
            await owner.Store.RecordMovementAsync(movement, Metadata(run));
        }

        static string Text(decimal kilograms) => kilograms.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
