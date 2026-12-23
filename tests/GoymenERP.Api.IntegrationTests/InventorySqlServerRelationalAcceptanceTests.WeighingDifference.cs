using System.Text.Json;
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
    private const string HalfPercent = "0.005";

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
            metadata: metadata, movementId: movementId, instructionId: line, weighingLimit: HalfPercent);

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

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3)), Metadata(run));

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

        // The goods can leave again with a new weighing.
        await ShipAgainAsync(run, label, allocationId);
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((30m, 0m), await PricedPoolAsync(run));
    }

    [SqlServerFact]
    public async Task A_difference_at_the_limit_without_a_limit_or_covered_by_other_stock_is_refused_as_before_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var (label, allocationId) = await SeedWeighedLabelAsync(run, "SYN-WEIGH-REFUSED", 30m);
        async Task RefusedAsync(string kilograms, string? limit)
        {
            var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() => ShipPiecesAsync(run, label, allocationId,
                Guid.NewGuid(), kilograms, 40, weighingLimit: limit));
            Assert.Equal((409, InventoryDefiniteShipmentCodesV1.AllocationInsufficient), (refused.Status, refused.Code));
            Assert.Equal((40, 12_000m), await PiecesAndKilogramsAsync(run, label.LabelId));
        }

        await RefusedAsync("12040", null);
        await RefusedAsync("12060", HalfPercent);
        await RefusedAsync("12000.001", "0");
        // Half a percent sent as Settings stores it, not as a fraction.
        await RefusedAsync("12040", "0.5");
        await SeedPieceSourceAsync(run, "SYN-WEIGH-OTHER", 40m, 1, 30m);
        await RefusedAsync("12040", HalfPercent);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind IN (2, 19)"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OutboxMessages WHERE EventType IN (@valued, @shipped)",
            ("@valued", InventoryWeighingDifferenceOutboxV1.ValuedEventType), ("@shipped", InventoryDefiniteShipmentOutboxV1.EventType)));

        // Other stock that could not have covered the difference changes nothing.
        var shipped = await ShipPiecesAsync(run, label, allocationId, Guid.NewGuid(), "12041", 40, weighingLimit: HalfPercent);
        Assert.Equal("41", shipped.WeighingEntryKg);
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

        var shipped = await ShipPiecesAsync(run, label, allocationId, shipmentId, "12040", 40, weighingLimit: HalfPercent);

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

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3)), Metadata(run));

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
        await ShipPiecesAsync(run, label, allocationId, shipmentId, "12040", 40, weighingLimit: HalfPercent);

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3)), Metadata(run));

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
            (await CurrentAsync(run, label)).LabelVersion.ToString(), Guid.NewGuid(), "12020", At.AddHours(4), 40, HalfPercent),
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
