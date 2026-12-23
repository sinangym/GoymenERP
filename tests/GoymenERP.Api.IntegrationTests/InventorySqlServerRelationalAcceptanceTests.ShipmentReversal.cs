using System.Data;
using System.Data.Common;
using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-081 step 1: the reversing stock entry of a cancelled definite shipment, on real SQL.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cancelled_shipment_puts_the_stock_the_allocation_and_the_cost_back_exactly_once()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var request = new InventoryDefiniteShipmentReversalRequestV1(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(3), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS");
        var metadata = Metadata(run);
        var labelId = shipment.Request.LabelId;
        Assert.Equal(90m, await ReversalLabelKgAsync(run, labelId));

        var result = await ReverseShipmentAsync(run, request, metadata);
        var replay = await ReverseShipmentAsync(run, request with { OccurredAtUtc = At.AddHours(4) }, metadata);
        var again = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request with { CancellationId = Guid.NewGuid(), MovementId = Guid.NewGuid() }, Metadata(run)));

        Assert.False(result.IsReplay);
        Assert.Equal(result with { IsReplay = true }, replay);
        Assert.Equal((409, InventoryDefiniteShipmentReversalCodesV1.AlreadyReversed), (again.Status, again.Code));
        Assert.Equal(100m, await ReversalLabelKgAsync(run, labelId));
        await using var reads = run.Context(CompanyA);
        var allocation = await reads.Allocations.AsNoTracking().SingleAsync(row => row.Id == shipment.Request.AllocationId);
        Assert.Equal((10m, 10m, 1), (allocation.AllocatedKg, allocation.RemainingKg, allocation.Status));
        var stamp = await reads.MovementCostStamps.AsNoTracking().SingleAsync(row => row.MovementId == request.MovementId
            && row.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira);
        Assert.Equal((shipment.Request.MovementId, 15m), (stamp.SourceIssueMovementId, stamp.UnitCostPerKg));
        Assert.Equal(1, await reads.OutboxMessages.CountAsync(row => row.EventType == InventoryDefiniteShipmentReversalOutboxV1.EventType));
        var cost = await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, shipment.Request.ShipmentId);
        Assert.NotEqual(InventoryShipmentCostReadOutcomeV1.Available, cost.Outcome);
    }

    [SqlServerFact]
    public async Task A_shipment_cancellation_chosen_as_the_deadlock_victim_answers_a_conflict_and_applies_once_on_retry()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var labelId = shipment.Request.LabelId;
        var request = new InventoryDefiniteShipmentReversalRequestV1(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference);
        var metadata = Metadata(run);
        Task<int> MovementsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id",
            ("@id", request.MovementId));

        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() => SqlLockRace.AsVictimAsync(
            run.Factory.DatabaseConnectionString, CompanyA, labelId, () => ReverseShipmentAsync(run, request, metadata)));
        Assert.Equal((409, InventoryDefiniteShipmentReversalCodesV1.ConcurrentChange), (refused.Status, refused.Code));
        Assert.True(SqlLockRace.CarriesVictim(refused));
        Assert.Equal(90m, await ReversalLabelKgAsync(run, labelId));
        Assert.Equal(0, await MovementsAsync());

        Assert.False((await ReverseShipmentAsync(run, request, metadata)).IsReplay);
        Assert.True((await ReverseShipmentAsync(run, request, metadata)).IsReplay);
        Assert.Equal(100m, await ReversalLabelKgAsync(run, labelId));
        Assert.Equal(1, await MovementsAsync());
    }

    [SqlServerFact]
    public async Task A_shipment_whose_label_moved_afterwards_or_of_another_company_is_not_reversed()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var request = new InventoryDefiniteShipmentReversalRequestV1(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(5), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS");

        var unknown = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request with { ShipmentId = Guid.NewGuid() }, Metadata(run)));
        Assert.Equal((404, InventoryDefiniteShipmentReversalCodesV1.InvalidReference), (unknown.Status, unknown.Code));

        await using (var owner = run.Store(CompanyA))
        {
            var label = (await owner.Store.FindLabelAsync(shipment.Request.LabelId))!;
            var position = new StockPosition(CompanyA, new StockOwner(StockPartyKind.Company, CompanyA),
                new StockCustodian(StockPartyKind.Company, CompanyA), shipment.LocationId, label, BlockState.Free);
            await owner.Store.RecordMovementAsync(new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.CountAdjustment,
                At.AddHours(4), new StockSourceReference("synthetic.count", Guid.NewGuid()),
                [new StockMovementLine(position, StockDirection.Out, Kilograms.Positive(1m))], CostResult.NotCalculated), Metadata(run));
        }

        var moved = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request, Metadata(run)));
        Assert.Equal((409, InventoryDefiniteShipmentReversalCodesV1.StockMoved), (moved.Status, moved.Code));
        Assert.Equal(89m, await ReversalLabelKgAsync(run, shipment.Request.LabelId));
    }

    [SqlServerFact]
    public async Task A_reversal_is_refused_while_the_rest_of_the_label_is_blocked_and_returns_all_of_it_free_after_release()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run, 10_000m, "6000");
        var labelId = shipment.Request.LabelId;
        var request = new InventoryDefiniteShipmentReversalRequestV1(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(6), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS");
        async Task MoveBlockAsync(StockMovementKind kind, BlockState from, BlockState to, DateTimeOffset at)
        {
            await using var owner = run.Store(CompanyA);
            var label = (await owner.Store.FindLabelAsync(labelId))!;
            StockPosition At_(BlockState state) => new(CompanyA, new StockOwner(StockPartyKind.Company, CompanyA),
                new StockCustodian(StockPartyKind.Company, CompanyA), shipment.LocationId, label, state);
            await owner.Store.RecordMovementAsync(new StockMovement(Guid.NewGuid(), CompanyA, kind, at,
                new StockSourceReference("synthetic.quality", Guid.NewGuid()),
                [
                    new StockMovementLine(At_(from), StockDirection.Out, Kilograms.Positive(4_000m)),
                    new StockMovementLine(At_(to), StockDirection.In, Kilograms.Positive(4_000m)),
                ], CostResult.NotCalculated), Metadata(run));
        }

        await MoveBlockAsync(StockMovementKind.Block, BlockState.Free, BlockState.Blocked, At.AddHours(4));
        async Task<int> RowsAsync() => await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM inventory.Movements) + (SELECT COUNT(*) FROM inventory.Commands) + (SELECT COUNT(*) FROM inventory.OutboxMessages)");
        var before = await RowsAsync();

        var blocked = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request, Metadata(run)));

        Assert.Equal((409, InventoryDefiniteShipmentReversalCodesV1.LabelBlocked), (blocked.Status, blocked.Code));
        Assert.Equal(before, await RowsAsync());
        Assert.Equal(4_000m, await ReversalLabelKgAsync(run, labelId));

        await MoveBlockAsync(StockMovementKind.Release, BlockState.Blocked, BlockState.Free, At.AddHours(5));
        await ReverseShipmentAsync(run, request, Metadata(run));

        await using var reads = run.Context(CompanyA);
        var balance = Assert.Single(await reads.Balances.AsNoTracking()
            .Where(row => row.LabelId == labelId && row.QuantityKg != 0m).ToListAsync());
        Assert.Equal((10_000m, (int)BlockState.Free), (balance.QuantityKg, balance.Block));
    }

    [SqlServerFact]
    public async Task A_cancelled_piece_shipment_puts_the_kilograms_and_the_pieces_back()
    {
        await using var run = await Run.StartAsync();
        var counted = await SeedPieceSourceAsync(run, "SYN-AG081-PIECES", 100m, 10);
        var create = AllocationRequest(counted, "80") with { PieceCount = 8 };
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.CreateAsync(create, AllocationMetadata(run));
        }

        var labelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", counted.LabelId));
        var ship = new InventoryDefiniteShipmentRequestV1(CompanyA, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), create.AllocationId,
            "1", counted.LabelId, labelVersion.ToString(CultureInfo.InvariantCulture), Guid.NewGuid(), "30", At, 3);
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using var participant = await InventoryDefiniteShipmentParticipant.EnlistAsync(connection, transaction,
                CompanyA, Settings(run, CompanyA));
            await participant.StageAsync(ship, AllocationMetadata(run));
            await transaction.CommitAsync();
        }

        await ReverseShipmentAsync(run, new(CompanyA, ship.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS"), Metadata(run));

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Balances WHERE LabelId = @id AND QuantityKg = 100 AND PieceCount = 10", ("@id", counted.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id AND RemainingKg = 80 AND RemainingPieces = 8 AND Status = 1",
            ("@id", create.AllocationId)));
    }

    [SqlServerFact]
    public async Task Two_concurrent_cancellations_write_one_reversing_entry_and_the_same_key_replays()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedShipmentCostReadAsync(run);
        InventoryDefiniteShipmentReversalRequestV1 Request() => new(CompanyA, first.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(3), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS");
        async Task<(InventoryDefiniteShipmentReversalResultV1? Result, string? Code)> TryAsync(
            InventoryDefiniteShipmentReversalRequestV1 request, InventoryCommandMetadata metadata)
        {
            try { return (await ReverseShipmentAsync(run, request, metadata, IsolationLevel.Serializable), null); }
            catch (InventoryDefiniteShipmentReversalException refused) { return (null, refused.Code); }
        }

        var shared = Request();
        var key = Metadata(run);
        var same = await Task.WhenAll(TryAsync(shared, key), TryAsync(shared, key));
        var others = await Task.WhenAll(TryAsync(Request(), Metadata(run)), TryAsync(Request(), Metadata(run)));

        Assert.All(same, answer => Assert.NotNull(answer.Result));
        Assert.Equal([false, true], same.Select(answer => answer.Result!.IsReplay).Order().ToArray());
        Assert.All(others, answer => Assert.Equal(InventoryDefiniteShipmentReversalCodesV1.AlreadyReversed, answer.Code));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = @kind",
            ("@kind", (int)StockMovementKind.DefiniteShipmentReversal)));
    }

    [SqlServerFact]
    public async Task Two_different_first_cancellations_of_one_shipment_at_once_leave_one_entry()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        async Task<string> TryAsync()
        {
            try
            {
                await ReverseShipmentAsync(run, new(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS"),
                    Metadata(run), IsolationLevel.Serializable);
                return "recorded";
            }
            catch (InventoryDefiniteShipmentReversalException refused) { return refused.Code; }
        }

        var answers = await Task.WhenAll(TryAsync(), TryAsync());

        Assert.Single(answers, "recorded");
        Assert.Contains(answers, answer => answer is InventoryDefiniteShipmentReversalCodesV1.AlreadyReversed
            or InventoryDefiniteShipmentReversalCodesV1.ConcurrentChange);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = @kind",
            ("@kind", (int)StockMovementKind.DefiniteShipmentReversal)));
        Assert.Equal(100m, await ReversalLabelKgAsync(run, shipment.Request.LabelId));
    }

    [SqlServerFact]
    public async Task The_shipment_reversal_migrations_Down_refuses_while_a_reversal_exists()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var guard = Assert.IsType<SqlOperation>(new AddDefiniteShipmentReversalMovementKind().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        await ReverseShipmentAsync(run, new(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS"),
            Metadata(run));

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52631, refused.Number);
    }

    private static async Task<decimal> ReversalLabelKgAsync(Run run, Guid labelId)
    {
        await using var reads = run.Context(CompanyA);
        return await reads.Balances.AsNoTracking().Where(row => row.LabelId == labelId).SumAsync(row => row.QuantityKg);
    }

    private static async Task<InventoryDefiniteShipmentReversalResultV1> ReverseShipmentAsync(Run run,
        InventoryDefiniteShipmentReversalRequestV1 request, InventoryCommandMetadata metadata,
        IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(isolation);
        await using var participant = await InventoryDefiniteShipmentReversalParticipant.EnlistAsync(connection, transaction,
            CompanyA, Settings(run, CompanyA));
        var result = await participant.StageAsync(request, metadata);
        await transaction.CommitAsync();
        return result;
    }
}
