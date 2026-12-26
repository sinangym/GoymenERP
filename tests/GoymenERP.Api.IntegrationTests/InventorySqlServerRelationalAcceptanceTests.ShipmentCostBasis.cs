using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>A shipment that leaves without a cost keeps the stock it left and stands on the waiting list until it is cancelled. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_shipment_without_a_cost_keeps_the_stock_it_left_and_waits_on_the_list_until_it_is_cancelled()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddShipmentCostBases().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-BASIS-PRICED", 30m);
        var waiting = await SeedPieceSourceAsync(run, "SYN-BASIS-WAITING", 10m, 1);
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        var shipped = await ShipPiecesAsync(run, label, allocationId, shipmentId, "12040", 40, movementId: movementId,
            recordWeighing: true);

        await using (var reads = run.Context(CompanyA))
        {
            var row = await reads.ShipmentCostBases.AsNoTracking().SingleAsync();
            Assert.Equal((movementId, shipped.WeighingEntryMovementId, 40m, (string?)null),
                (row.MovementId, row.WeighingEntryMovementId, row.WeighingEntryKg, row.ManualReason));
            var basis = JsonSerializer.Deserialize<StoredShipmentCostBasis>(row.BasisJson!, WeighingJson)!.ToBasis();
            var part = Assert.Single(basis.Unpriced);
            Assert.Equal((12_010m, 12_000m, 360_000m, 10m), (basis.PhysicalKg, Exact(basis.PricedKg), Exact(basis.PricedValue),
                Exact(part.UnpricedKg)));

            // What is stored is enough for the later completion: the 10 kg at 90 TL give the shipment 30.05 TL.
            var completed = ShipmentCostCompletionCalculator.Calculate(basis,
                new Dictionary<(Guid, int), ExactCostRatio> { [(part.SourceMovementId, part.SourceLineNumber)] = ExactCostRatio.Of(90m) },
                12_040m, row.WeighingEntryKg, ExactCostRatio.Of(360_000m), ExactCostRatio.Of(0m), new(ExactCostRatio.Of(10m), 90m), shipmentCancelled: false);
            Assert.Equal((30.05m, -600m), (completed.UnitCost, Exact(completed.PoolDifference!)));

            var item = Assert.Single((await WaitingCostsAsync(reads, CompanyA))!.Items);
            Assert.Equal((shipmentId, movementId, label.LabelId, "SYN-BASIS-PRICED", "12040", "40"),
                (item.ShipmentId, item.MovementId, item.LabelId, item.LabelCode, item.ShippedKg, item.WeighingEntryKg));
            Assert.Equal((InventoryWaitingShipmentCostStatesV1.Waiting, null), (item.State, item.Reason));
            Assert.Equal((part.SourceMovementId, waiting.LabelId, "SYN-BASIS-WAITING", "10"), item.Entries
                .Select(entry => (entry.MovementId, entry.LabelId, entry.LabelCode, entry.UnpricedKg)).Single());
            Assert.Empty((await WaitingCostsAsync(reads, CompanyA, movementId))!.Items);
            Assert.Null(await WaitingCostsAsync(reads, CompanyA, Guid.NewGuid()));
        }

        await using (var other = run.Context(CompanyB))
        {
            Assert.Empty(await other.ShipmentCostBases.AsNoTracking().ToListAsync());
            Assert.Empty((await WaitingCostsAsync(other, CompanyB))!.Items);
            Assert.Null(await WaitingCostsAsync(other, CompanyB, movementId));
        }

        Assert.Equal(52664, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        await using (var reads = run.Context(CompanyA))
        {
            Assert.Empty((await WaitingCostsAsync(reads, CompanyA))!.Items);
            Assert.Equal(1, await reads.ShipmentCostBases.CountAsync());
        }
    }

    [SqlServerFact]
    public async Task A_shipment_no_later_cost_can_complete_is_listed_for_manual_valuation_with_its_reason()
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-BASIS-NO-RECORD", null);
        // An older stock: kilograms without any cost record and without a waiting cost.
        await run.ExecuteAsync("DELETE FROM inventory.PendingMovementCosts");
        await ShipPiecesAsync(run, label, allocationId, Guid.NewGuid(), "12000", 40);

        await using var reads = run.Context(CompanyA);
        var item = Assert.Single((await WaitingCostsAsync(reads, CompanyA))!.Items);
        Assert.Equal((InventoryWaitingShipmentCostStatesV1.ManualValuation, InventoryWaitingShipmentCostReasonsV1.StockWithoutCostRecord,
            "0"), (item.State, item.Reason, item.WeighingEntryKg));
        Assert.Empty(item.Entries);

        // A shipment from before the bases were recorded.
        await run.ExecuteAsync("DELETE FROM inventory.ShipmentCostBases");
        item = Assert.Single((await WaitingCostsAsync(reads, CompanyA))!.Items);
        Assert.Equal((InventoryWaitingShipmentCostStatesV1.ManualValuation, InventoryWaitingShipmentCostReasonsV1.StockNotRecorded),
            (item.State, item.Reason));
    }

    [SqlServerFact]
    public async Task A_shipment_with_a_known_cost_records_no_basis_and_is_not_listed()
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-BASIS-KNOWN", 30m);
        await ShipPiecesAsync(run, label, allocationId, Guid.NewGuid(), "12040", 40, recordWeighing: true);

        await using var reads = run.Context(CompanyA);
        Assert.Equal(0, await reads.ShipmentCostBases.CountAsync());
        Assert.Empty((await WaitingCostsAsync(reads, CompanyA))!.Items);
    }

    private static Task<InventoryWaitingShipmentCostPageV1?> WaitingCostsAsync(InventoryDbContext reads, Guid companyId, Guid? after = null) =>
        new InventoryWaitingShipmentCostReader(reads).ReadAsync(companyId, after, InventoryWaitingShipmentCostApiV1.PageSize,
            CancellationToken.None);

    private static decimal Exact(ExactCostRatio ratio) =>
        ratio.TryToDecimal(out var value) ? value : throw new InvalidOperationException("Not a decimal.");
}
