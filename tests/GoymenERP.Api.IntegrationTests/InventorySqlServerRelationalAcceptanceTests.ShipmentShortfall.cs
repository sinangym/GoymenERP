using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D531 on real SQL: 40 pieces are reserved with 500 kg and the scale reads 480, more than 3 % less. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_shipment_far_below_its_reserved_weight_leaves_only_after_a_second_person_approved_exactly_that_weight()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddShipmentShortfalls().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var label = await SeedPieceSourceAsync(run, "SYN-SHORTFALL", 500m, 40, 30m);
        var allocationId = await AllocateLastPiecesAsync(run, label);
        var shipper = AllocationMetadata(run);
        async Task<(int Status, string Code)> RefusedAsync(string kilograms, InventoryCommandMetadata? by = null, decimal? rate = 3m,
            string? enteredBy = "SENTETIK-tartan")
        {
            var current = await CurrentAsync(run, label);
            var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(() => ShipPiecesAsync(run, current, allocationId,
                Guid.NewGuid(), kilograms, 40, metadata: by ?? shipper, shortfallRate: rate, enteredBy: enteredBy));
            return (refused.Status, refused.Code);
        }

        var waits = (409, InventoryDefiniteShipmentCodesV1.ShortfallApprovalRequired);
        Assert.Equal(waits, await RefusedAsync("480"));
        Assert.Equal(waits, await RefusedAsync("50"));
        // Without a readable setting no short weight leaves, not even a small one.
        Assert.Equal((503, InventoryDefiniteShipmentCodesV1.Unavailable), await RefusedAsync("495", rate: null));

        var request = new RecordInventoryShipmentShortfallV1(Guid.NewGuid(), allocationId, "1", "480", "SENTETIK kantar 480 okudu");
        var asked = Fresh(shipper);
        Assert.False((await ShortfallAsync(run, store => store.RecordShipmentShortfallAsync(request, asked, NoFence))).IsReplay);
        var replay = await ShortfallAsync(run, store => store.RecordShipmentShortfallAsync(request, asked, NoFence));
        Assert.Equal((true, "20", InventoryShipmentShortfallStatusesV1.PendingApproval),
            (replay.IsReplay, replay.Shortfall.ShortfallKg, replay.Shortfall.Status));
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.AlreadyRecorded), await ShortfallRefusalAsync(run, store =>
            store.RecordShipmentShortfallAsync(request with { ShortfallId = Guid.NewGuid() }, Fresh(shipper), NoFence)));
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.NotApplicable), await ShortfallRefusalAsync(run, store =>
            store.RecordShipmentShortfallAsync(request with { ShortfallId = Guid.NewGuid(), WeighedKg = "500" }, Fresh(shipper), NoFence)));
        Assert.Equal(waits, await RefusedAsync("480"));

        var approve = new DecideInventoryShipmentShortfallV1(InventoryShipmentShortfallDecisionKindV1.Approve, "SENTETIK tartım doğru");
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.SelfApproval), await ShortfallRefusalAsync(run, store =>
            store.DecideShipmentShortfallAsync(request.ShortfallId, approve, Fresh(shipper), NoFence)));
        // SAT-D542: who entered another weight for the same goods may not decide either.
        var changer = AllocationMetadata(run) with { ActorId = "SENTETIK-kiloyu-degistiren" };
        var changed = request with { ShortfallId = Guid.NewGuid(), WeighedKg = "470" };
        await ShortfallAsync(run, store => store.RecordShipmentShortfallAsync(changed, Fresh(changer), NoFence));
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.SelfApproval), await ShortfallRefusalAsync(run, store =>
            store.DecideShipmentShortfallAsync(request.ShortfallId, approve, Fresh(changer), NoFence)));
        // The same person written in other letter case is the same person.
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.SelfApproval), await ShortfallRefusalAsync(run, store =>
            store.DecideShipmentShortfallAsync(request.ShortfallId, approve, Fresh(changer) with { ActorId = changer.ActorId.ToUpperInvariant() }, NoFence)));
        Assert.Equal(2, (await PendingShortfallsAsync(run, CompanyA)).Items.Count);
        Assert.Empty((await PendingShortfallsAsync(run, CompanyB)).Items);
        Assert.Equal((404, InventoryShipmentShortfallCodesV1.NotFound), await ShortfallRefusalAsync(run, store =>
            store.DecideShipmentShortfallAsync(request.ShortfallId, approve, Fresh(shipper), NoFence), CompanyB));
        var second = AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };
        var decided = await ShortfallAsync(run, store => store.DecideShipmentShortfallAsync(request.ShortfallId, approve, second, NoFence));
        Assert.Equal(InventoryShipmentShortfallStatusesV1.Approved, decided.Shortfall.Status);
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.AlreadyDecided), await ShortfallRefusalAsync(run, store =>
            store.DecideShipmentShortfallAsync(request.ShortfallId, approve, Fresh(second), NoFence)));

        // The approval covers neither another weight nor a shipment by the approver.
        Assert.Equal(waits, await RefusedAsync("479"));
        Assert.Equal(waits, await RefusedAsync("480", Fresh(second)));
        // SAT-D542: nor an approval by a person who entered the weight; with someone unknown the shipment stops.
        Assert.Equal(waits, await RefusedAsync("480", enteredBy: second.ActorId));
        Assert.Equal(waits, await RefusedAsync("480", enteredBy: second.ActorId.ToUpperInvariant()));
        Assert.Equal(waits, await RefusedAsync("480", Fresh(second) with { ActorId = second.ActorId.ToUpperInvariant() }));
        Assert.Equal((503, InventoryDefiniteShipmentCodesV1.Unavailable), await RefusedAsync("480", enteredBy: null));
        Assert.Equal((40, 500m), await PiecesAndKilogramsAsync(run, label.LabelId));
        await ShipPiecesAsync(run, await CurrentAsync(run, label), allocationId, Guid.NewGuid(), "480", 40, metadata: Fresh(shipper));

        Assert.Equal((0, 20m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents "
            + "WHERE JSON_VALUE(AfterJson, '$.shortWeighing.approvalId') = @approval", ("@approval", request.ShortfallId.ToString("D"))));
        Assert.Equal(52679, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task A_rejected_or_outdated_shortfall_lets_nothing_leave()
    {
        await using var run = await Run.StartAsync();
        var label = await SeedPieceSourceAsync(run, "SYN-SHORTFALL-NO", 500m, 40, 30m);
        var allocationId = await AllocateLastPiecesAsync(run, label);
        var shipper = AllocationMetadata(run);
        var second = AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };
        RecordInventoryShipmentShortfallV1 Ask() => new(Guid.NewGuid(), allocationId, "1", "480", "SENTETIK kantar 480 okudu");
        var approve = new DecideInventoryShipmentShortfallV1(InventoryShipmentShortfallDecisionKindV1.Approve, "SENTETIK tartım doğru");

        var rejected = Ask();
        await ShortfallAsync(run, store => store.RecordShipmentShortfallAsync(rejected, Fresh(shipper), NoFence));
        await ShortfallAsync(run, store => store.DecideShipmentShortfallAsync(rejected.ShortfallId,
            approve with { Decision = InventoryShipmentShortfallDecisionKindV1.Reject }, Fresh(second), NoFence));
        var refused = await Assert.ThrowsAsync<InventoryDefiniteShipmentException>(async () => await ShipPiecesAsync(run,
            await CurrentAsync(run, label), allocationId, Guid.NewGuid(), "480", 40, metadata: Fresh(shipper)));
        Assert.Equal(InventoryDefiniteShipmentCodesV1.ShortfallApprovalRequired, refused.Code);

        // Asked again, but the weight is corrected and the goods leave: the open request waits for no one and cannot be approved.
        var outdated = Ask();
        await ShortfallAsync(run, store => store.RecordShipmentShortfallAsync(outdated, Fresh(shipper), NoFence));
        await ShipPiecesAsync(run, await CurrentAsync(run, label), allocationId, Guid.NewGuid(), "498", 40, metadata: Fresh(shipper));
        Assert.Empty((await PendingShortfallsAsync(run, CompanyA)).Items);
        Assert.Equal((409, InventoryShipmentShortfallCodesV1.Stale), await ShortfallRefusalAsync(run, store =>
            store.DecideShipmentShortfallAsync(outdated.ShortfallId, approve, Fresh(second), NoFence)));
    }

    private static Task NoFence(CancellationToken token) => Task.CompletedTask;

    private static InventoryCommandMetadata Fresh(InventoryCommandMetadata by) => by with { IdempotencyKey = Guid.NewGuid().ToString("D") };

    private static async Task<InventoryShipmentShortfallResultV1> ShortfallAsync(Run run,
        Func<IInventoryShipmentShortfallStoreV1, Task<InventoryShipmentShortfallResultV1>> command, Guid? company = null)
    {
        await using var scope = run.Store(company ?? CompanyA);
        return await command(scope.Store);
    }

    private static async Task<(int Status, string Code)> ShortfallRefusalAsync(Run run,
        Func<IInventoryShipmentShortfallStoreV1, Task<InventoryShipmentShortfallResultV1>> command, Guid? company = null)
    {
        var refused = await Assert.ThrowsAsync<InventoryShipmentShortfallException>(() => ShortfallAsync(run, command, company));
        return (refused.Status, refused.Code);
    }

    private static async Task<InventoryPendingShipmentShortfallsV1> PendingShortfallsAsync(Run run, Guid company)
    {
        await using var scope = run.Store(company);
        return await scope.Store.ReadPendingShipmentShortfallsAsync();
    }
}
