using System.Data;
using System.Data.Common;
using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D319/D322/D342: a real weighing passes on the physical kilograms of the same label, and nothing else.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_weighing_excess_takes_kilograms_of_the_label_once_and_stops_without_them()
    {
        await using var run = await Run.StartAsync();
        var enough = await SeedReservedAsync(run, 12_100m, "12000");
        var request = enough.Request("12040", "40");
        var metadata = Metadata(run);

        var shipped = await ShipReservedAsync(run, request, metadata);
        var replay = await ShipReservedAsync(run, request, metadata);

        Assert.Equal("0", shipped.RemainingAllocatedKg);
        Assert.True(replay.IsReplay);
        Assert.Equal((12_040m, 0m, 60m), await ReservationAsync(run, enough));

        var full = await SeedReservedAsync(run, 12_000m, "12000");
        var short_ = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() =>
            ShipReservedAsync(run, full.Request("12040", "40"), Metadata(run)));
        Assert.Equal(InventoryDefiniteShipmentCodesV1.WeighingStockShort, short_.Code);
        var beyond = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() =>
            ShipReservedAsync(run, enough.Request("12040", "10"), Metadata(run)));
        Assert.NotEqual(InventoryDefiniteShipmentCodesV1.WeighingStockShort, beyond.Code);
        Assert.Equal((12_000m, 12_000m, 12_000m), await ReservationAsync(run, full));
    }

    [SqlServerFact]
    public async Task A_weighing_excess_may_use_kilograms_reserved_for_another_order_but_never_more_than_the_label_holds()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedReservedAsync(run, 1_000m, "600");
        var second = await ReserveAsync(run, first.LabelId, first.LocationId, "400");

        // Each reservation and shipment moves the label version on.
        async Task<ReservedStock> CurrentAsync(ReservedStock seed) => seed with
        {
            LabelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", seed.LabelId)),
        };
        await ShipReservedAsync(run, (await CurrentAsync(first)).Request("603", "3"), Metadata(run));
        var current = await CurrentAsync(second);
        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() =>
            ShipReservedAsync(run, current.Request("400", null), Metadata(run)));

        // The other reservation stays whole (free is -3 for now); the label never goes below zero.
        Assert.Equal(InventoryDefiniteShipmentCodesV1.PhysicalStockInsufficient, refused.Code);
        Assert.Equal((400m, 400m, 397m), await ReservationAsync(run, second));
        Assert.Equal((603m, 0m, 397m), await ReservationAsync(run, first));
    }

    [SqlServerFact]
    public async Task A_cancelled_weighing_excess_shipment_leaves_the_reservation_at_its_own_kilograms()
    {
        await using var run = await Run.StartAsync();
        var seed = await SeedReservedAsync(run, 1_000m, "600");
        var ship = seed.Request("606", "6");
        await ShipReservedAsync(run, ship, Metadata(run));

        await ReverseShipmentAsync(run, new(CompanyA, ship.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3),
            DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS"), Metadata(run));

        Assert.Equal((600m, 600m, 1_000m), await ReservationAsync(run, seed));
    }

    [SqlServerFact]
    public async Task A_weighing_excess_without_the_allowance_is_refused_as_before()
    {
        await using var run = await Run.StartAsync();
        var seed = await SeedReservedAsync(run, 100m, "80");

        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() =>
            ShipReservedAsync(run, seed.Request("80.040", null), Metadata(run)));
        var above = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() =>
            ShipReservedAsync(run, seed.Request("80.040", "0.030"), Metadata(run)));

        Assert.Equal(InventoryDefiniteShipmentCodesV1.AllocationInsufficient, refused.Code);
        Assert.Equal(InventoryDefiniteShipmentCodesV1.AllocationInsufficient, above.Code);
        Assert.Equal((80m, 80m, 100m), await ReservationAsync(run, seed));
    }

    [SqlServerFact]
    public async Task Two_shipments_asking_for_the_same_free_kilograms_at_once_leave_one_of_them()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedReservedAsync(run, 100m, "40");
        var second = await ReserveAsync(run, first.LabelId, first.LocationId, "40");
        // The second reservation moved the label on: both must start from the same current version to race at all.
        first = first with { LabelVersion = second.LabelVersion };

        async Task<string?> TryAsync(ReservedStock seed)
        {
            try
            {
                await ShipReservedAsync(run, seed.Request("55", "15"), Metadata(run), IsolationLevel.Serializable);
                return null;
            }
            catch (InventoryDefiniteShipmentException refused) { return refused.Code; }
            // Under Serializable the loser may be the deadlock victim instead: its transaction is rolled back whole.
            catch (Exception exception) when (exception.GetBaseException() is SqlException { Number: 1205 }) { return "deadlock"; }
        }

        // The label version is the same for both at the start, so the loser may also be told the label moved.
        var answers = await Task.WhenAll(TryAsync(first), TryAsync(second));

        Assert.Single(answers, answer => answer is null);
        Assert.Equal(45m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id",
            ("@id", first.LabelId)));
        Assert.True(await run.ScalarAsync<decimal>(
            "SELECT SUM(RemainingKg) FROM inventory.Allocations WHERE LabelId = @id AND Status = 1", ("@id", first.LabelId)) <= 45m);
    }

    private sealed record ReservedStock(Guid AllocationId, Guid LabelId, Guid LocationId, long LabelVersion)
    {
        public InventoryDefiniteShipmentRequestV1 Request(string kg, string? excess) => new(CompanyA, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), AllocationId, "1", LabelId, LabelVersion.ToString(CultureInfo.InvariantCulture), Guid.NewGuid(), kg,
            At.AddHours(2), WeighingExcessKg: excess);
    }

    private static async Task<ReservedStock> SeedReservedAsync(Run run, decimal labelKg, string reservedKg)
    {
        var location = await run.LocationOfAsync(CompanyA);
        var label = await CostedLabelAsync(run, location, labelKg, 15m, 2m);
        return await ReserveAsync(run, label.Id, location, reservedKg);
    }

    private static async Task<ReservedStock> ReserveAsync(Run run, Guid labelId, Guid location, string reservedKg)
    {
        var allocationId = Guid.NewGuid();
        await using (var owner = run.Store(CompanyA))
        {
            var version = await owner.DbContext.Labels.Where(row => row.Id == labelId).Select(row => row.Version).SingleAsync();
            await owner.Store.CreateAsync(new(allocationId, Guid.NewGuid(), Guid.NewGuid(), Product, "product-v1", labelId,
                version.ToString(CultureInfo.InvariantCulture), reservedKg, "Sentetik onaylı satış talebi referansı.", null), Metadata(run));
        }

        await using var context = run.Context(CompanyA);
        return new(allocationId, labelId, location,
            await context.Labels.AsNoTracking().Where(row => row.Id == labelId).Select(row => row.Version).SingleAsync());
    }

    private static async Task<InventoryDefiniteShipmentResultV1> ShipReservedAsync(Run run, InventoryDefiniteShipmentRequestV1 request,
        InventoryCommandMetadata metadata, IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(isolation);
        await using var participant = await InventoryDefiniteShipmentParticipant.EnlistAsync(connection, transaction,
            CompanyA, Settings(run, CompanyA));
        var result = await participant.StageAsync(request, metadata);
        await transaction.CommitAsync();
        return result;
    }

    /// <summary>(allocated, remaining) of the reservation and the label's physical kilograms.</summary>
    private static async Task<(decimal Allocated, decimal Remaining, decimal Physical)> ReservationAsync(Run run, ReservedStock seed) => (
        await run.ScalarAsync<decimal>("SELECT AllocatedKg FROM inventory.Allocations WHERE Id = @id", ("@id", seed.AllocationId)),
        await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id", ("@id", seed.AllocationId)),
        await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", seed.LabelId)));
}
