using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D320 (3) on real SQL: the last 40 pieces of a label (500 kg in the book) leave at 495 kg on the scale; 5 kg stay without a
/// piece, serve no order, and only a count that someone else approves takes them to zero. SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_last_pieces_ship_below_the_book_weight_and_the_rest_is_only_counted_away_by_a_second_person()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AllowShipmentWeightResidue().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var label = await ShipLastPiecesAsync(run, "SYN-RESIDUE-COUNT");
        Assert.Equal((0, 5m), await PiecesAndKilogramsAsync(run, label.LabelId));

        // Neither a piece nor kilograms alone can be reserved from the rest.
        await using (var scope = run.Store(CompanyA))
        {
            var piece = await Assert.ThrowsAsync<InventoryAllocationException>(() =>
                scope.Store.CreateAsync(AllocationRequest(label, "5") with { PieceCount = 1 }, AllocationMetadata(run)));
            Assert.Equal((409, InventoryAllocationCodesV1.InsufficientFreePieces), (piece.Status, piece.Code));
        }

        await using (var scope = run.Store(CompanyA))
        {
            var kilograms = await Assert.ThrowsAsync<InventoryAllocationException>(() =>
                scope.Store.CreateAsync(AllocationRequest(label, "5"), AllocationMetadata(run)));
            Assert.Equal((422, InventoryAllocationCodesV1.PieceCountRequired), (kilograms.Status, kilograms.Code));
        }

        // A count that would leave part of it is refused; zero and zero waits for someone else's approval.
        var counter = Metadata(run);
        await using (var scope = run.Store(CompanyA))
        {
            var partial = await Assert.ThrowsAsync<InventoryStockCountException>(() => scope.Store.RecordStockCountAsync(
                new(Guid.NewGuid(), label.LabelId, label.LabelVersion.ToString(), "3", At.AddHours(2), "SENTETIK eksik sayım", 0),
                Metadata(run), static _ => Task.CompletedTask));
            Assert.Equal((400, InventoryStockCountCodesV1.ValidationFailed), (partial.Status, partial.Code));
        }

        var countId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordStockCountAsync(new(countId, label.LabelId, label.LabelVersion.ToString(), "0", At.AddHours(2),
                "SENTETIK artık kg yok", 0), counter, static _ => Task.CompletedTask);
        }

        var approval = new DecideInventoryStockCountV1(InventoryStockCountDecisionKindV1.Approve, "SENTETIK doğrulandı");
        await using (var scope = run.Store(CompanyA))
        {
            var self = await Assert.ThrowsAsync<InventoryStockCountException>(() => scope.Store.DecideStockCountAsync(countId, approval,
                Metadata(run) with { ActorId = counter.ActorId }, static _ => Task.CompletedTask));
            Assert.Equal((409, InventoryStockCountCodesV1.SelfApproval), (self.Status, self.Code));
        }

        Assert.Equal((0, 5m), await PiecesAndKilogramsAsync(run, label.LabelId));
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.DecideStockCountAsync(countId, approval,
                Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") }, static _ => Task.CompletedTask);
        }

        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        // The count of the rest is history the old rule could not store: Down still refuses.
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52663, refused.Number);
    }

    [SqlServerFact]
    public async Task Cancelling_the_shipment_of_the_last_pieces_joins_them_with_the_rest_and_Down_refuses_while_the_rest_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AllowShipmentWeightResidue().DownOperations[0]).Sql;
        var shipmentId = Guid.NewGuid();
        var label = await ShipLastPiecesAsync(run, "SYN-RESIDUE-CANCEL", shipmentId);
        Assert.Equal(52663, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        Assert.Equal((40, 500m), await PiecesAndKilogramsAsync(run, label.LabelId));
        await run.ExecuteAsync(guard);
    }

    [SqlServerFact]
    public async Task Every_allocated_piece_ships_at_a_slightly_lower_scale_weight_and_the_difference_is_audited_and_free_again()
    {
        await using var run = await Run.StartAsync();
        foreach (var (code, weighed, left) in new[] { ("SYN-SHORT-495", "495", 755m), ("SYN-SHORT-485", "485", 765m) })
        {
            var label = await SeedPieceSourceAsync(run, code, 1250m, 100);
            var create = AllocationRequest(label, "500") with { PieceCount = 40 };
            await using (var scope = run.Store(CompanyA))
            {
                await scope.Store.CreateAsync(create, AllocationMetadata(run));
            }

            var shipmentId = Guid.NewGuid();
            await ShipPiecesAsync(run, await CurrentAsync(run, label), create.AllocationId, shipmentId, weighed, 40);

            Assert.Equal((60, left), await PiecesAndKilogramsAsync(run, label.LabelId));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id AND Status = 2 "
                + "AND AllocatedKg = @kg AND RemainingKg = 0 AND AllocatedPieces = 40 AND RemainingPieces = 0",
                ("@id", create.AllocationId), ("@kg", decimal.Parse(weighed))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id "
                + "AND CAST(JSON_VALUE(AfterJson, '$.shortWeighing.reservedKg') AS decimal(18, 3)) = 500 "
                + "AND CAST(JSON_VALUE(AfterJson, '$.shortWeighing.differenceKg') AS decimal(18, 3)) = @difference",
                ("@id", create.AllocationId.ToString()), ("@difference", 500m - decimal.Parse(weighed))));

            await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));
            Assert.Equal((100, 1250m), await PiecesAndKilogramsAsync(run, label.LabelId));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id AND Status = 1 "
                + "AND AllocatedKg = @kg AND RemainingKg = @kg AND RemainingPieces = 40",
                ("@id", create.AllocationId), ("@kg", decimal.Parse(weighed))));
        }
    }

    [SqlServerFact]
    public async Task Two_shipments_of_the_same_last_pieces_at_once_leave_one_exit()
    {
        await using var run = await Run.StartAsync();
        var label = await SeedPieceSourceAsync(run, "SYN-SHORT-RACE", 500m, 40);
        var allocationId = await AllocateLastPiecesAsync(run, label);
        label = await CurrentAsync(run, label);
        async Task<bool> TryAsync()
        {
            try { await ShipPiecesAsync(run, label, allocationId, Guid.NewGuid(), "495", 40); return true; }
            catch (InventoryDefiniteShipmentException refused) when (refused.Status == 409) { return false; }
        }

        Assert.Single(await Task.WhenAll(TryAsync(), TryAsync()), true);
        Assert.Equal((0, 5m), await PiecesAndKilogramsAsync(run, label.LabelId));
    }

    [SqlServerFact]
    public async Task Cancelling_after_the_rest_was_counted_away_brings_back_only_what_left()
    {
        await using var run = await Run.StartAsync();
        var shipmentId = Guid.NewGuid();
        var label = await ShipLastPiecesAsync(run, "SYN-RESIDUE-LATE", shipmentId);
        var countId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordStockCountAsync(new(countId, label.LabelId, label.LabelVersion.ToString(), "0", At.AddHours(2),
                "SENTETIK artık kg yok", 0), Metadata(run), static _ => Task.CompletedTask);
        }

        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.DecideStockCountAsync(countId, new(InventoryStockCountDecisionKindV1.Approve, "SENTETIK onay"),
                Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") }, static _ => Task.CompletedTask);
        }

        await ReverseShipmentAsync(run, new(CompanyA, shipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn, GoodsBackReference), Metadata(run));

        Assert.Equal((40, 495m), await PiecesAndKilogramsAsync(run, label.LabelId));
    }

    [SqlServerFact]
    public async Task A_count_approval_waiting_behind_the_shipment_of_the_last_pieces_is_refused_as_stale()
    {
        await using var run = await Run.StartAsync();
        var race = await SeedCountRaceAsync(run, "SYN-RACE-SHIP-FIRST");
        Task<InventoryStockCountResultV1>? count = null;
        await ShipPiecesAsync(run, race.Label, race.AllocationId, Guid.NewGuid(), "495", 40, beforeCommit: async () =>
        {
            count = DecideRaceCountAsync(run, race.CountId, RaceDecider(run));
            await SqlLockRace.UntilBlockedAsync(run.Factory.DatabaseConnectionString, count);
        });

        var refused = await Assert.ThrowsAsync<InventoryStockCountException>(() => count!);
        Assert.Equal((409, InventoryStockCountCodesV1.Stale), (refused.Status, refused.Code));
        Assert.Equal((0, 5m), await PiecesAndKilogramsAsync(run, race.Label.LabelId));
        Assert.Equal(0, await CountMovementsAsync(run, race.CountId));
    }

    [SqlServerFact]
    public async Task A_shipment_of_the_last_pieces_waiting_behind_a_count_approval_is_refused()
    {
        await using var run = await Run.StartAsync();
        var race = await SeedCountRaceAsync(run, "SYN-RACE-COUNT-FIRST");
        Task<InventoryDefiniteShipmentResultV1>? shipment = null;
        await DecideRaceCountAsync(run, race.CountId, RaceDecider(run), async _ =>
        {
            // The approval has written its movement and still holds its locks: only now does the shipment start.
            if (shipment is not null || await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM inventory.Movements WITH (NOLOCK) WHERE SourceId = @id", ("@id", race.CountId)) == 0) return;
            shipment = ShipPiecesAsync(run, race.Label, race.AllocationId, Guid.NewGuid(), "495", 40);
            await SqlLockRace.UntilBlockedAsync(run.Factory.DatabaseConnectionString, shipment);
        });

        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() => shipment!);
        Assert.Equal(409, refused.Status);
        Assert.Equal((40, 503m), await PiecesAndKilogramsAsync(run, race.Label.LabelId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id AND Status = 1 "
            + "AND AllocatedKg = 500 AND RemainingKg = 500 AND RemainingPieces = 40", ("@id", race.AllocationId)));
    }

    [SqlServerFact]
    public async Task A_shipment_chosen_as_the_deadlock_victim_answers_a_conflict_writes_nothing_and_applies_once_on_retry()
    {
        await using var run = await Run.StartAsync();
        var race = await SeedCountRaceAsync(run, "SYN-VICTIM-SHIP");
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var metadata = AllocationMetadata(run);
        Task<InventoryDefiniteShipmentResultV1> ShipAsync() =>
            ShipPiecesAsync(run, race.Label, race.AllocationId, shipmentId, "495", 40, metadata: metadata, movementId: movementId,
                instructionId: race.CountId);

        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() =>
            SqlLockRace.AsVictimAsync(run.Factory.DatabaseConnectionString, CompanyA, race.Label.LabelId, ShipAsync));
        Assert.Equal((409, InventoryDefiniteShipmentCodesV1.ConcurrentChange), (refused.Status, refused.Code));
        Assert.True(SqlLockRace.CarriesVictim(refused));
        Assert.Equal((40, 500m), await PiecesAndKilogramsAsync(run, race.Label.LabelId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", movementId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", shipmentId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id = @id AND Version = 1 "
            + "AND AllocatedKg = 500 AND RemainingKg = 500", ("@id", race.AllocationId)));

        Assert.False((await ShipAsync()).IsReplay);
        Assert.True((await ShipAsync()).IsReplay);
        Assert.Equal((0, 5m), await PiecesAndKilogramsAsync(run, race.Label.LabelId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", movementId)));
    }

    [SqlServerFact]
    public async Task A_count_approval_chosen_as_the_deadlock_victim_answers_a_conflict_writes_nothing_and_applies_once_on_retry()
    {
        await using var run = await Run.StartAsync();
        var race = await SeedCountRaceAsync(run, "SYN-VICTIM-COUNT");
        var decider = RaceDecider(run);

        var refused = await Assert.ThrowsAsync<InventoryStockCountException>(() => SqlLockRace.AsVictimAsync(
            run.Factory.DatabaseConnectionString, CompanyA, race.Label.LabelId, () => DecideRaceCountAsync(run, race.CountId, decider)));
        Assert.Equal((409, InventoryStockCountCodesV1.ConcurrentChange), (refused.Status, refused.Code));
        Assert.Equal((40, 500m), await PiecesAndKilogramsAsync(run, race.Label.LabelId));
        Assert.Equal(0, await CountMovementsAsync(run, race.CountId));

        Assert.False((await DecideRaceCountAsync(run, race.CountId, decider)).IsReplay);
        Assert.True((await DecideRaceCountAsync(run, race.CountId, decider)).IsReplay);
        Assert.Equal((40, 503m), await PiecesAndKilogramsAsync(run, race.Label.LabelId));
        Assert.Equal(1, await CountMovementsAsync(run, race.CountId));
    }

    [SqlServerFact]
    public async Task A_deadlock_on_the_company_stock_lock_is_a_concurrent_change_and_the_next_transaction_takes_it()
    {
        await using var run = await Run.StartAsync();
        var label = await SeedPieceSourceAsync(run, "SYN-VICTIM-GUARD", 500m, 40);
        async Task<bool> LockAfterTheLabelAsync()
        {
            await using var context = run.Context(CompanyA);
            await using var transaction = await context.Database.BeginTransactionAsync();
            await context.Database.ExecuteSqlAsync($"UPDATE inventory.Labels SET UpdatedAtUtc = UpdatedAtUtc WHERE Id = {label.LabelId}");
            await InventoryNegativeStockValidationGuard.AcquireAsync(context, CompanyA, CancellationToken.None);
            await transaction.CommitAsync();
            return true;
        }

        var refused = await Assert.ThrowsAsync<InventoryStoreException>(() => SqlLockRace.AsVictimAsync(
            run.Factory.DatabaseConnectionString,
            "UPDATE inventory.NegativeStockValidationGuards SET Version = Version WHERE CompanyId = @id", CompanyA,
            "UPDATE inventory.Labels SET UpdatedAtUtc = UpdatedAtUtc WHERE Id = @id", label.LabelId, LockAfterTheLabelAsync));
        Assert.Equal(InventoryStoreCodes.ConcurrentChange, refused.Code);
        Assert.True(SqlLockRace.CarriesVictim(refused));
        Assert.True(await LockAfterTheLabelAsync());
    }

    private sealed record CountRace(PhysicalSource Label, Guid AllocationId, Guid CountId);

    /// <summary>40 pieces / 500 kg, all allocated, with a pending count of 503 kg: alone, each side can apply.</summary>
    private static async Task<CountRace> SeedCountRaceAsync(Run run, string code)
    {
        var label = await SeedPieceSourceAsync(run, code, 500m, 40);
        var allocationId = await AllocateLastPiecesAsync(run, label);
        label = await CurrentAsync(run, label);
        var countId = Guid.NewGuid();
        await using var scope = run.Store(CompanyA);
        await scope.Store.RecordStockCountAsync(new(countId, label.LabelId, label.LabelVersion.ToString(), "503", At.AddHours(1),
            "SENTETIK yarış sayımı", 40), Metadata(run), static _ => Task.CompletedTask);
        return new(label, allocationId, countId);
    }

    private static InventoryCommandMetadata RaceDecider(Run run) => Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") };

    private static async Task<InventoryStockCountResultV1> DecideRaceCountAsync(Run run, Guid countId, InventoryCommandMetadata decider,
        Func<CancellationToken, Task>? fence = null)
    {
        await using var scope = run.Store(CompanyA);
        return await scope.Store.DecideStockCountAsync(countId, new(InventoryStockCountDecisionKindV1.Approve, "SENTETIK onay"),
            decider, fence ?? (static _ => Task.CompletedTask));
    }

    private static Task<int> CountMovementsAsync(Run run, Guid countId) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId = @id", ("@id", countId));

    /// <summary>A 40-piece / 500 kg label whose 40 pieces have left at the scale's 495 kg.</summary>
    private static async Task<PhysicalSource> ShipLastPiecesAsync(Run run, string code, Guid? shipmentId = null)
    {
        // Counting the rest away needs a readable average (existing count rule), so this receipt carries a price.
        var label = await SeedPieceSourceAsync(run, code, 500m, 40, 30m);
        var allocationId = await AllocateLastPiecesAsync(run, label);
        await ShipPiecesAsync(run, await CurrentAsync(run, label), allocationId, shipmentId ?? Guid.NewGuid(), "495", 40);
        return await CurrentAsync(run, label);
    }

    private static async Task<Guid> AllocateLastPiecesAsync(Run run, PhysicalSource label)
    {
        var create = AllocationRequest(label, "500") with { PieceCount = 40 };
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.CreateAsync(create, AllocationMetadata(run));
        }
        return create.AllocationId;
    }

    private static async Task<InventoryDefiniteShipmentResultV1> ShipPiecesAsync(Run run, PhysicalSource label, Guid allocationId,
        Guid shipmentId, string kilograms, int pieces, Func<Task>? beforeCommit = null, InventoryCommandMetadata? metadata = null,
        Guid? movementId = null, Guid? instructionId = null, bool recordWeighing = false, decimal? shortfallRate = 3m,
        string? enteredBy = "SENTETIK-tartan")
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var participant = await InventoryDefiniteShipmentParticipant.EnlistAsync(connection, transaction, CompanyA,
            Settings(run, CompanyA));
        var result = await participant.StageAsync(new InventoryDefiniteShipmentRequestV1(CompanyA, shipmentId,
            instructionId ?? Guid.NewGuid(), instructionId ?? Guid.NewGuid(), allocationId, "1", label.LabelId,
            label.LabelVersion.ToString(), movementId ?? Guid.NewGuid(), kilograms, At, pieces, recordWeighing, ShortfallApprovalRatePercent: shortfallRate,
            WeightEnteredBy: enteredBy is null ? null : [enteredBy]),
            metadata ?? AllocationMetadata(run));
        if (beforeCommit is not null) await beforeCommit();
        await transaction.CommitAsync();
        return result;
    }

    private static async Task<(int Pieces, decimal Kilograms)> PiecesAndKilogramsAsync(Run run, Guid labelId) => (
        await run.ScalarAsync<int>("SELECT SUM(PieceCount) FROM inventory.Balances WHERE LabelId = @id", ("@id", labelId)),
        await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", labelId)));
}
