using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using PermissionCodes = GoymenERP.Modules.Inventory.Application.InventorySubcontractOwnerPermissionCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Q06 on real SQL: a customer permits 5.000 kg of its goods for one subcontract order. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_of_a_customer_leave_on_a_subcontract_order_only_within_the_kilograms_it_permitted()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddSubcontractOwnerPermissions().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (customer, stranger) = (Guid.NewGuid(), Guid.NewGuid());
        var way = await SubcontractWay.StartAsync(run);
        var ours = await way.SeedAsync("SYN-Q06-OURS", 1000m);
        var first = await way.SeedAsync("SYN-Q06-FIRST", 3000m, customer);
        var second = await way.SeedAsync("SYN-Q06-SECOND", 2000m, customer);
        var third = await way.SeedAsync("SYN-Q06-THIRD", 1m, customer);

        // Our own goods need no permission; the customer's do not leave without one.
        await way.MoveAsync(ours, 1000m, back: false);
        var plan = await way.PlanAsync(first, 3000m, back: false);
        Assert.Equal((customer, "0", "0", "0", "3000", "3000"), Owner(await way.ShownAsync(plan)));
        await RefusedAsync(way, plan);

        Guid[] labels = [ours, first, second, third];
        var request = new RecordInventorySubcontractOwnerPermissionV1(Guid.NewGuid(), way.OrderId, customer, "5000", "SENTETIK-IZIN-1", "SENTETIK yazılı izin");
        Assert.Equal((409, PermissionCodes.OwnerNotOnOrder), await RefusalAsync(() => RecordAsync(run, request with { OwnerPartyId = stranger }, labels)));
        Assert.Equal((400, InventoryTransferCodesV1.ValidationFailed), await RefusalAsync(() => RecordAsync(run, request with { Reason = " " }, labels)));
        Assert.Equal((400, InventoryTransferCodesV1.ValidationFailed), await RefusalAsync(() => RecordAsync(run, request with { QuantityKg = "0" }, labels)));
        var metadata = Metadata(run);
        var recorded = await RecordAsync(run, request, labels, metadata);
        Assert.Equal(("PendingApproval", true, false), (recorded.Permission.Status, recorded.Permission.IsOwnRecord, recorded.IsReplay));
        Assert.True((await RecordAsync(run, request, labels, metadata)).IsReplay);
        Assert.Equal((409, InventoryTransferCodesV1.IdempotencyConflict),
            await RefusalAsync(() => RecordAsync(run, request with { QuantityKg = "6000" }, labels, metadata)));

        // It only waits: nothing leaves, and whoever wrote it down does not decide.
        Assert.Equal((customer, "0", "5000", "0", "3000", "3000"), Owner(await way.ShownAsync(plan)));
        await RefusedAsync(way, plan);
        Assert.Equal((409, PermissionCodes.SelfApproval), await RefusalAsync(() => DecideAsync(run, request.PermissionId, true, Metadata(run))));
        await using (var scope = run.Store(CompanyA))
        {
            var waiting = Assert.Single((await scope.Store.ReadSubcontractOwnerPermissionsAsync(null, "SENTETIK-approver")).Items);
            Assert.Equal((request.PermissionId, "5000", "SENTETIK-IZIN-1", "SENTETIK yazılı izin", false),
                (waiting.PermissionId, waiting.QuantityKg, waiting.Document, waiting.Reason, waiting.IsOwnRecord));
        }

        await using (var foreign = run.Store(CompanyB))
            Assert.Empty((await foreign.Store.ReadSubcontractOwnerPermissionsAsync(way.OrderId, "SENTETIK-approver")).Items);

        Assert.Equal("Approved", (await DecideAsync(run, request.PermissionId, true)).Permission.Status);
        Assert.Equal((409, PermissionCodes.AlreadyDecided), await RefusalAsync(() => DecideAsync(run, request.PermissionId, false)));
        await way.DispatchAsync(plan, back: false);
        var sent = await way.AcceptAsync(plan);

        // The goods are at the subcontractor and still the customer's.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances WHERE LabelId = @l AND OwnerKind = 2 AND OwnerId = @o AND QuantityKg = 3000",
            ("@l", first), ("@o", customer)));
        await way.MoveAsync(second, 2000m, back: false);
        var over = await way.PlanAsync(third, 1m, back: false);
        Assert.Equal((customer, "5000", "0", "5000", "1", "1"), Owner(await way.ShownAsync(over)));
        await RefusedAsync(way, over);

        // What came back unprocessed and was confirmed may be sent again under the same permission.
        var back = await way.MoveAsync(first, 3000m, back: true);
        await RefusedAsync(way, over);
        await way.ReviewAsync(back, "3000");
        Assert.Equal((customer, "5000", "0", "2000", "1", "0"), Owner(await way.ShownAsync(over)));
        await way.DispatchAsync(over, back: false);

        // A permission is for one job: another order of the same subcontractor has none.
        way.OrderId = Guid.NewGuid();
        await RefusedAsync(way, await way.PlanAsync(first, 3000m, back: false));

        Assert.Equal(52801, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.SubcontractOwnerPermissions SET DecidedBy = RecordedBy"))).Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE 'inventory.subcontract-owner-permission.%'"));
        Assert.NotEqual(Guid.Empty, sent.LineId);
    }

    [SqlServerFact]
    public async Task A_refused_permission_covers_nothing_and_two_permissions_of_one_job_add_up()
    {
        await using var run = await Run.StartAsync();
        var (customer, other) = (Guid.NewGuid(), Guid.NewGuid());
        var way = await SubcontractWay.StartAsync(run);
        var theirs = await way.SeedAsync("SYN-Q06-ADD", 3000m, customer);
        var others = await way.SeedAsync("SYN-Q06-OTHER", 100m, other);
        Guid[] labels = [theirs, others];
        var plan = await way.PlanAsync(theirs, 3000m, back: false);
        async Task PermitAsync(Guid owner, string kilograms, bool approve)
        {
            var id = Guid.NewGuid();
            await RecordAsync(run, new(id, way.OrderId, owner, kilograms, null, "SENTETIK telefonla izin"), labels);
            await DecideAsync(run, id, approve);
        }

        await PermitAsync(customer, "3000", approve: false);
        await RefusedAsync(way, plan);
        await PermitAsync(other, "9000", approve: true);
        await PermitAsync(customer, "2000", approve: true);
        Assert.Equal((customer, "2000", "0", "0", "3000", "1000"), Owner(await way.ShownAsync(plan)));
        await RefusedAsync(way, plan);
        await PermitAsync(customer, "1000", approve: true);
        await way.DispatchAsync(plan, back: false);
        await way.AcceptAsync(plan);
    }

    private static (Guid, string, string, string, string, string) Owner(InventorySubcontractShipmentV1 shipment)
    {
        var owner = Assert.Single(shipment.Owners);
        return (owner.OwnerPartyId, owner.PermittedKg, owner.WaitingKg, owner.PreviouslySentKg, owner.SendingKg, owner.MissingKg);
    }

    private static async Task RefusedAsync(SubcontractWay way, PlanInventoryTransferV1 plan) =>
        Assert.Equal((409, PermissionCodes.Required), await RefusalAsync(() => way.DispatchAsync(plan, back: false)));

    private static async Task<(int, string)> RefusalAsync(Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<InventoryTransferException>(act);
        return (refused.Status, refused.Code);
    }

    private static async Task<InventorySubcontractOwnerPermissionResultV1> RecordAsync(Run run, RecordInventorySubcontractOwnerPermissionV1 request,
        Guid[] labels, InventoryCommandMetadata? metadata = null)
    {
        await using var scope = run.Store(CompanyA);
        return await scope.Store.RecordSubcontractOwnerPermissionAsync(request, labels, metadata ?? Metadata(run), Authorized);
    }

    private static async Task<InventorySubcontractOwnerPermissionResultV1> DecideAsync(Run run, Guid id, bool approve, InventoryCommandMetadata? metadata = null)
    {
        await using var scope = run.Store(CompanyA);
        return await scope.Store.DecideSubcontractOwnerPermissionAsync(id, new(approve, "SENTETIK karar"),
            metadata ?? Metadata(run) with { ActorId = "SENTETIK-approver" }, Authorized);
    }
}
