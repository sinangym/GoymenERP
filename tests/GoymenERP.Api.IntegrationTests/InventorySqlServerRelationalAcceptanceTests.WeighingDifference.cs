using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D322 on real SQL: 40 pieces / 12,000 kg in the book leave at 12,040 kg on the scale. The missing 40 kg enter with the
/// shipment in one transaction, so stock ends at zero and never below. SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private const string GoodsBackReference = "SENTETIK-GIRIS";
    private static DateOnly GoodsBackOn => DateOnly.FromDateTime(At.UtcDateTime);

    [SqlServerFact]
    public async Task A_shipment_weighed_above_its_label_enters_the_difference_at_the_average_and_its_cancellation_takes_it_back()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddWeighingDifferenceMovementKinds().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-WEIGH-PRICED", 30m);
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var line = Guid.NewGuid();
        var metadata = AllocationMetadata(run);
        Task<InventoryDefiniteShipmentResultV1> ShipAsync() => ShipPiecesAsync(run, label, allocationId, shipmentId, "12040", 40,
            metadata: metadata, movementId: movementId, instructionId: line, recordWeighing: true);

        var shipped = await ShipAsync();
        var replay = await ShipAsync();

        Assert.Equal(("40", "12000", "40"), (shipped.WeighingEntryKg, shipped.PhysicalKgBefore, shipped.WeighingRaisedKg));
        Assert.Equal(shipped with { IsReplay = true }, replay);
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal([(StockMovementKind.WeighingDifferenceEntry, 1, 40m, 0), (StockMovementKind.Issue, 2, 12_040m, 40)],
            await ShipmentMovementsAsync(run, shipmentId));
        await using (var reads = run.Context(CompanyA))
        {
            var stamps = await reads.MovementCostStamps.AsNoTracking()
                .Where(row => row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).ToListAsync();
            Assert.Equal((30m, 1_200m), stamps.Where(row => row.MovementId == shipped.WeighingEntryMovementId)
                .Select(row => (row.UnitCostPerKg, row.Amount)).Single());
            Assert.Equal((30m, 361_200m), stamps.Where(row => row.MovementId == movementId)
                .Select(row => (row.UnitCostPerKg, row.Amount)).Single());
            var valued = JsonSerializer.Deserialize<InventoryWeighingDifferenceEntryValuedV1>((await reads.OutboxMessages.AsNoTracking()
                .SingleAsync(row => row.EventType == InventoryWeighingDifferenceOutboxV1.ValuedEventType)).PayloadJson, WeighingJson)!;
            Assert.Equal(((Guid?)shipped.WeighingEntryMovementId, shipmentId, label.LabelId, "40", (decimal?)30m, (decimal?)1_200m, (Guid?)null),
                ((Guid?)valued.EntryMovementId, valued.ShipmentId, valued.LabelId, valued.QuantityKg, valued.UnitCostTl, valued.AmountTl,
                    valued.CompletionId));
            Assert.Equal((InventoryShipmentCostReadOutcomeV1.Available, 361_200m), await ShipmentCostAsync(reads, shipmentId));
        }

        Assert.Equal((30m, 0m), await PricedPoolAsync(run));
        Assert.Equal(52662, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        Assert.Equal((40, 12_000m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((30m, 12_000m), await PricedPoolAsync(run));
        await RequireAllocationBackAsync(run, allocationId);
        await using (var reads = run.Context(CompanyA))
        {
            var reversed = JsonSerializer.Deserialize<InventoryWeighingDifferenceEntryReversedV1>((await reads.OutboxMessages
                .AsNoTracking().SingleAsync(row => row.EventType == InventoryWeighingDifferenceOutboxV1.ReversedEventType)).PayloadJson,
                WeighingJson)!;
            Assert.Equal(((Guid?)shipped.WeighingEntryMovementId, shipmentId, "40", (decimal?)1_200m),
                ((Guid?)reversed.EntryMovementId, reversed.ShipmentId, reversed.QuantityKg, reversed.AmountTl));
        }

        await AssertAccountingKeepsStockEventsAsync(run,
            (InventoryWeighingDifferenceOutboxV1.ValuedEventType, AccountingStockEventHoldV1.WeighingDifferencePending),
            (InventoryWeighingDifferenceOutboxV1.ReversedEventType, AccountingStockEventHoldV1.WeighingDifferencePending));

        // The goods can leave again with a new weighing.
        await ShipAgainAsync(run, label, allocationId);
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((30m, 0m), await PricedPoolAsync(run));
    }

    [SqlServerFact]
    public async Task A_difference_the_caller_does_not_allow_is_refused_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-WEIGH-REFUSED", 30m);
        foreach (var kilograms in new[] { "12040", "12000.001" })
        {
            var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() => ShipPiecesAsync(run, label, allocationId,
                Guid.NewGuid(), kilograms, 40));
            Assert.Equal((409, InventoryDefiniteShipmentCodesV1.AllocationInsufficient), (refused.Status, refused.Code));
            Assert.Equal((40, 12_000m), await PiecesAndKilogramsAsync(run, label.LabelId));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind IN (2, 19)"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OutboxMessages WHERE EventType IN (@valued, @shipped)",
            ("@valued", InventoryWeighingDifferenceOutboxV1.ValuedEventType), ("@shipped", InventoryDefiniteShipmentOutboxV1.EventType)));
    }

    // SAT-D530: 12,000 kg in the book; 12,060 is exactly half a percent, 12,120 is one percent.
    [CounterpartySqlServerTheory]
    [InlineData("12040", 40)]
    [InlineData("12060", 60)]
    [InlineData("12120", 120)]
    public async Task The_excess_enters_the_weighed_label_at_any_size_and_no_other_label_gives_it(string scaleKg, int entryKg)
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-WEIGH-OWN", 30m);
        var other = await SeedPieceSourceAsync(run, "SYN-WEIGH-OTHER", 2_000m, 10, 30m);
        var shipmentId = Guid.NewGuid();

        var shipped = await ShipPiecesAsync(run, label, allocationId, shipmentId, scaleKg, 40, recordWeighing: true);

        Assert.Equal((entryKg.ToString(CultureInfo.InvariantCulture), "12000"), (shipped.WeighingEntryKg, shipped.PhysicalKgBefore));
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((10, 2_000m), await PiecesAndKilogramsAsync(run, other.LabelId));
        Assert.Equal((30m, 2_000m), await PricedPoolAsync(run));

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        Assert.Equal((40, 12_000m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((30m, 14_000m), await PricedPoolAsync(run));
        await RequireAllocationBackAsync(run, allocationId);
    }

    [SqlServerFact]
    public async Task Weighed_kilograms_come_from_the_label_while_it_holds_them_and_enter_it_only_above_its_stock()
    {
        await using var run = await Run.StartAsync();
        var within = await SeedReservedAsync(run, 12_100m, "12000");
        var above = await SeedReservedAsync(run, 12_000m, "12000");

        var taken = await ShipReservedAsync(run, within.Request("12040", "40") with { RecordWeighingDifference = true }, Metadata(run));
        var entered = await ShipReservedAsync(run, above.Request("12040", "40") with { RecordWeighingDifference = true }, Metadata(run));

        Assert.Equal(("0", "40"), (taken.WeighingEntryKg, entered.WeighingEntryKg));
        Assert.Equal((12_040m, 0m, 60m), await ReservationAsync(run, within));
        Assert.Equal((12_040m, 0m, 0m), await ReservationAsync(run, above));
    }

    [SqlServerFact]
    public async Task The_excess_enters_a_label_that_another_order_also_reserves_and_leaves_that_reservation_whole()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedReservedAsync(run, 1_000m, "600");
        var second = await ReserveAsync(run, first.LabelId, first.LocationId, "400");
        first = first with { LabelVersion = second.LabelVersion };
        var shipment = first.Request("1005", "405") with { RecordWeighingDifference = true };

        var shipped = await ShipReservedAsync(run, shipment, Metadata(run));

        Assert.Equal(("5", "1000", "405"), (shipped.WeighingEntryKg, shipped.PhysicalKgBefore, shipped.WeighingRaisedKg));
        Assert.Equal((1_005m, 0m, 0m), await ReservationAsync(run, first));
        Assert.Equal((400m, 400m, 0m), await ReservationAsync(run, second));

        await ReverseShipmentAsync(run, new(CompanyA, shipment.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn,
            GoodsBackReference), Metadata(run));

        Assert.Equal((600m, 600m, 1_000m), await ReservationAsync(run, first));
        Assert.Equal((400m, 400m, 1_000m), await ReservationAsync(run, second));
    }

    [SqlServerFact]
    public async Task Some_pieces_weighed_above_the_whole_label_are_refused_with_their_own_code()
    {
        await using var run = await Run.StartAsync();
        var label = await SeedPieceSourceAsync(run, "SYN-WEIGH-SOME", 500m, 100, 30m);
        var create = AllocationRequest(label, "300") with { PieceCount = 60 };
        await using (var scope = run.Store(CompanyA)) await scope.Store.CreateAsync(create, AllocationMetadata(run));

        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(async () => await ShipPiecesAsync(run,
            await CurrentAsync(run, label), create.AllocationId, Guid.NewGuid(), "505", 60, recordWeighing: true));

        Assert.Equal((409, InventoryDefiniteShipmentCodesV1.WeighingPiecesRemain), (refused.Status, refused.Code));
        Assert.Equal((100, 500m), await PiecesAndKilogramsAsync(run, label.LabelId));
    }

    [SqlServerFact]
    public async Task Without_a_readable_average_only_the_kilograms_are_recorded_and_the_priced_pool_stays_whole_through_the_cancellation()
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-WEIGH-PARTIAL", 30m);
        // Ten kilograms of the same product still wait for their price: the product has no complete average.
        var waiting = await SeedPieceSourceAsync(run, "SYN-WEIGH-WAITING", 10m, 1);
        var pending = await PendingCostsAsync(run);
        var shipmentId = Guid.NewGuid();

        var shipped = await ShipPiecesAsync(run, label, allocationId, shipmentId, "12040", 40, recordWeighing: true);

        Assert.Equal("40", shipped.WeighingEntryKg);
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((30m, 0m), await PricedPoolAsync(run));
        Assert.Equal(pending, await PendingCostsAsync(run));
        await using (var reads = run.Context(CompanyA))
        {
            var stamp = await reads.MovementCostStamps.AsNoTracking().SingleAsync(row => row.MovementId == shipped.WeighingEntryMovementId
                && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
            Assert.Equal((InventoryStore.WeighingAverageUnreadable, null), (stamp.Reason, stamp.UnitCostPerKg));
            Assert.False(await reads.OutboxMessages.AnyAsync(row =>
                row.EventType == InventoryWeighingDifferenceOutboxV1.ValuedEventType));
        }

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        Assert.Equal((40, 12_000m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((30m, 12_000m), await PricedPoolAsync(run));
        Assert.Equal(pending, await PendingCostsAsync(run));
        await RequireAllocationBackAsync(run, allocationId);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OutboxMessages WHERE EventType = @type",
            ("@type", InventoryWeighingDifferenceOutboxV1.ReversedEventType)));
        Assert.Equal((1, 10m), await PiecesAndKilogramsAsync(run, waiting.LabelId));
    }

    [SqlServerFact]
    public async Task A_shipment_of_a_label_without_a_cost_and_its_cancellation_leave_one_waiting_cost()
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-WEIGH-UNPRICED", null);
        var pending = await PendingCostsAsync(run);
        var shipmentId = Guid.NewGuid();
        await ShipPiecesAsync(run, label, allocationId, shipmentId, "12040", 40, recordWeighing: true);

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        Assert.Equal((40, 12_000m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal(pending, await PendingCostsAsync(run));
        await ShipAgainAsync(run, label, allocationId);
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
    }

    private static readonly JsonSerializerOptions WeighingJson = new(JsonSerializerDefaults.Web);

    private static async Task<(PhysicalSource Label, Guid AllocationId)> SeedWeighedLabelAsync(Run run, string code, decimal? tlPerKg)
    {
        var label = await SeedPieceSourceAsync(run, code, 12_000m, 40, tlPerKg);
        var create = AllocationRequest(label, "12000") with { PieceCount = 40 };
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.CreateAsync(create, AllocationMetadata(run));
        }

        return (await CurrentAsync(run, label), create.AllocationId);
    }

    private static async Task ShipAgainAsync(Run run, PhysicalSource label, Guid allocationId)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var participant = await InventoryDefiniteShipmentParticipant.EnlistAsync(connection, transaction, CompanyA,
            Settings(run, CompanyA));
        await participant.StageAsync(new(CompanyA, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), allocationId, "3", label.LabelId,
            (await CurrentAsync(run, label)).LabelVersion.ToString(), Guid.NewGuid(), "12020", At.AddHours(4), 40, true),
            AllocationMetadata(run));
        await transaction.CommitAsync();
    }

    private static async Task RequireAllocationBackAsync(Run run, Guid allocationId) =>
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id AND Status = 1 "
            + "AND AllocatedKg = 12000 AND RemainingKg = 12000 AND AllocatedPieces = 40 AND RemainingPieces = 40", ("@id", allocationId)));

    private static Task<int> PendingCostsAsync(Run run) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PendingMovementCosts");

    private static async Task<List<(StockMovementKind Kind, int Direction, decimal Kilograms, int? Pieces)>> ShipmentMovementsAsync(
        Run run, Guid shipmentId)
    {
        await using var reads = run.Context(CompanyA);
        var rows = await (from movement in reads.Movements.AsNoTracking()
                          join line in reads.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                          where movement.SourceId == shipmentId
                          orderby movement.Kind descending
                          select new { movement.Kind, line.Direction, line.QuantityKg, line.PieceCount }).ToListAsync();
        return [.. rows.Select(row => ((StockMovementKind)row.Kind, row.Direction, row.QuantityKg, row.PieceCount))];
    }

    private static async Task<(InventoryShipmentCostReadOutcomeV1 Outcome, decimal? Amount)> ShipmentCostAsync(InventoryDbContext reads,
        Guid shipmentId)
    {
        var cost = await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, shipmentId);
        return (cost.Outcome, cost.Lines.Single().Tl.Amount);
    }

    /// <summary>The product's private priced pool in Turkish lira: its average and its priced kilograms.</summary>
    private static async Task<(decimal? Average, decimal? Kilograms)> PricedPoolAsync(Run run)
    {
        await using var reads = run.Context(CompanyA);
        var pool = await reads.ExactCostPools.AsNoTracking().SingleAsync(row => row.ProductId == Product
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        return (pool.AverageCostPerKg, pool.QuantityRatioJson is { } ratio
            ? InventoryExactCostRatioV1.ScalarOf(JsonSerializer.Deserialize<InventoryExactCostRatioV1>(ratio, WeighingJson)!.Value()) : null);
    }
}
