using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Data;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    /// <summary>ROL-D14 (WP6): the plan-excess proposer is never its approver; approvals run as this second actor.</summary>
    private const string PlanExcessApprover = "SENTETIK-plan-excess-approver";

    [SqlServerFact]
    public async Task Plan_excess_proposer_never_approves_it_and_the_refusal_writes_nothing()
    {
        await using var run = await Run.StartAsync(); var owners = Owners.For(CompanyA);
        var instruction = InstructionForOrderLine(owners, Guid.NewGuid(), 100m); var exceptionId = Guid.NewGuid();
        await using var frame = PlanExcessFrame(run, CompanyA); var store = frame.Store; var db = frame.Db;
        await store.StoreInstructionAsync(run.Envelope("px-self-create"), Hash("px-self-create"), Day, () => instruction);
        await store.MutateInstructionAsync(run.Envelope("px-self-issue"), Hash("px-self-issue"), LogisticsCommands.IssueV1, instruction.Id, (value, now) => value.Issue(2, now), Issued);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ProposePlanExcessAsync(run.Envelope("px-self-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord },
                Hash("px-self-propose"), instruction.Id, instruction.Lines[0].Id, new(exceptionId, "3", "20", "SENTETIK"), default);
            await tx.CommitAsync();
        }
        var before = await run.CountsAsync(instruction.Id);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var own = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => store.ApprovePlanExcessAsync(
                run.Envelope("px-self-approve") with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission },
                Hash("px-self-approve"), exceptionId, new("1", "3"), default));
            Assert.Equal((409, LogisticsPlanExcessV1.SelfApproval), (own.Status, own.Code));
            await tx.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        Assert.Equal(before, await run.CountsAsync(instruction.Id));
        Assert.Equal((1, 0m), ((await db.PlanExcessExceptions.SingleAsync()).Status, await db.Lines.Select(row => row.ApprovedPlanExcess).SingleAsync()));
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var approved = await store.ApprovePlanExcessAsync(run.Envelope("px-other-approve", actor: PlanExcessApprover) with
                { PermissionCode = LogisticsPlanExcessV1.ApprovePermission }, Hash("px-other-approve"), exceptionId, new("1", "3"), default);
            Assert.Equal((run.Actor, PlanExcessApprover, "Approved"), (approved.Exception.ProposedBy, approved.Exception.ApprovedBy, approved.Exception.Status));
            await tx.CommitAsync();
        }
    }

    [SqlServerFact]
    public async Task Approved_plan_excess_uses_are_separate_from_plan_and_immutable_original_approval_replay()
    {
        await using var run = await Run.StartAsync(); var owners = Owners.For(CompanyA);
        var original = InstructionForOrderLine(owners, Guid.NewGuid(), 100m); var line = Assert.Single(original.Lines);
        await using var frame = PlanExcessFrame(run, CompanyA); var store = frame.Store; var db = frame.Db;
        await store.StoreInstructionAsync(run.Envelope("px-create"), Hash("px-create"), Day, () => original);
        await store.MutateInstructionAsync(run.Envelope("px-issue"), Hash("px-issue"), LogisticsCommands.IssueV1, original.Id, (value, now) => value.Issue(2, now), Issued);
        var exceptionId = Guid.NewGuid(); var propose = run.Envelope("px-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord };
        var approve = run.Envelope("px-approve", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission };
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var pending = await store.ProposePlanExcessAsync(propose, Hash("px-propose"), original.Id, line.Id, new(exceptionId, "3", "20", "SENTETIK fazla yükleme"), default);
            Assert.Equal(("Pending", "100", "20", "1"), (pending.Exception.Status, pending.Exception.Instructed, pending.Exception.Quantity, pending.Exception.Version));
            await tx.CommitAsync();
        }
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var approved = await store.ApprovePlanExcessAsync(approve, Hash("px-approve"), exceptionId, new("1", "3"), default);
            Assert.Equal((run.Actor, PlanExcessApprover, "Approved", "3"), (approved.Exception.ProposedBy, approved.Exception.ApprovedBy, approved.Exception.Status, approved.Exception.InstructionVersion));
            await tx.CommitAsync();
        }
        await store.MutateWithPlanExcessAsync(run.Envelope("px-load"), Hash("px-load"), LogisticsCommands.RecordLoadV1, original.Id,
            (value, now) => value.RecordLoad(3, Guid.NewGuid(), line.Id, Kg(120), MeasurementKind.Measured, now), Loaded, null, null,
            new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [line.Id] = [new(exceptionId, "2", "20")] }, default);
        await store.MutateWithPlanExcessAsync(run.Envelope("px-ship"), Hash("px-ship"), LogisticsCommands.RecordShipmentV1, original.Id,
            (value, now) => value.MarkShipped(4, Guid.NewGuid(), line.Id, Kg(120), now), Shipped, null, null,
            new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [line.Id] = [new(exceptionId, "2", "20")] }, default);
        var restored = (await store.FindInstructionAsync(original.Id))!.Instruction;
        Assert.Equal((100m, 120m, 120m), (restored.Lines[0].InstructedQuantity.Value, restored.Lines[0].LoadedQuantity.Value, restored.Lines[0].ShippedQuantity.Value));
        Assert.Equal(2, await db.PlanExcessUsages.CountAsync()); Assert.Equal(1, await db.PlanExcessExceptions.CountAsync());
        var replay = await store.FindPlanExcessReplayAsync(approve with { CorrelationId = "SENTETIK-retry" }, Hash("px-approve"), LogisticsPlanExcessV1.ApproveCommand, default);
        Assert.True(replay!.IsReplay); Assert.Equal(("3", "0", "0"), (replay.Exception.InstructionVersion, replay.Exception.LoadedUsed, replay.Exception.ShippedUsed));
        var planned = await new LogisticsSalesOrderPlannedQuantityReadPort(db, frame.Company).ReadOpenInstructionQuantitiesAsync(CompanyA, [owners.Order]);
        Assert.Empty(planned.Lines); // 120 does not become a negative plan or consume another instruction's remainder.
        await using var other = PlanExcessFrame(run, CompanyB);
        Assert.Empty((await other.Store.ListPlanExcessAsync(null, null, default)).Items);
    }
    [SqlServerFact]
    public async Task A_cancelled_plan_excess_shipment_returns_once_and_ships_again_only_on_a_new_approval()
    {
        await using var run = await Run.StartAsync(); var owners = Owners.For(CompanyA);
        var original = InstructionForOrderLine(owners, Guid.NewGuid(), 100m); var line = Assert.Single(original.Lines);
        await using var frame = PlanExcessFrame(run, CompanyA); var store = frame.Store; var db = frame.Db;
        await store.StoreInstructionAsync(run.Envelope("pc-create"), Hash("pc-create"), Day, () => original);
        await store.MutateInstructionAsync(run.Envelope("pc-issue"), Hash("pc-issue"), LogisticsCommands.IssueV1, original.Id, (value, now) => value.Issue(2, now), Issued);
        var exceptionId = Guid.NewGuid(); var shipmentId = Guid.NewGuid();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ProposePlanExcessAsync(run.Envelope("pc-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord },
                Hash("pc-propose"), original.Id, line.Id, new(exceptionId, "3", "20", "SENTETIK fazla yükleme"), default);
            await tx.CommitAsync();
        }
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ApprovePlanExcessAsync(run.Envelope("pc-approve", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission },
                Hash("pc-approve"), exceptionId, new("1", "3"), default);
            await tx.CommitAsync();
        }
        var uses = new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [line.Id] = [new(exceptionId, "2", "20")] };
        await store.MutateWithPlanExcessAsync(run.Envelope("pc-load"), Hash("pc-load"), LogisticsCommands.RecordLoadV1, original.Id,
            (value, now) => value.RecordLoad(3, Guid.NewGuid(), line.Id, Kg(120), MeasurementKind.Measured, now), Loaded, null, null, uses, default);
        await store.MutateWithPlanExcessAsync(run.Envelope("pc-ship"), Hash("pc-ship"), LogisticsCommands.RecordShipmentV1, original.Id,
            (value, now) => value.MarkShipped(4, shipmentId, line.Id, Kg(120), now), Shipped, null, null, uses, default);
        db.ChangeTracker.Clear();

        // The store half of AG-081: request and a second person's decision (stock is the host's participant, tested there).
        var cancellationId = Guid.NewGuid();
        await store.RequestShipmentCancellationAsync(run.Envelope("pc-cancel"), Hash("pc-cancel"), ShipmentCancellation.Request(
            cancellationId, CompanyA, original.Id, shipmentId, "SENTETIK yanlış araç", run.Actor, DateTimeOffset.UtcNow), 5);
        db.ChangeTracker.Clear();
        await store.DecideShipmentCancellationAsync(run.Envelope("pc-decide", actor: PlanExcessApprover), Hash("pc-decide"),
            LogisticsShipmentCancellationV1.ApproveCommand, cancellationId, (cancellation, instruction, now) =>
            {
                cancellation.Approve(1, PlanExcessApprover, new ShipmentReturnEvidence(DateOnly.FromDateTime(now.UtcDateTime), "SENTETIK dönüş"),
                    null, false, Guid.NewGuid(), now, null, DateOnly.FromDateTime(now.UtcDateTime));
                instruction.CancelShipment(instruction.Version, shipmentId, now);
            });
        db.ChangeTracker.Clear();

        // Cancelling again has one effect: a second request is refused and nothing moves.
        var twice = await Assert.ThrowsAsync<GoymenERP.Modules.Logistics.Domain.LogisticsRuleException>(() =>
            store.RequestShipmentCancellationAsync(run.Envelope("pc-cancel-2"), Hash("pc-cancel-2"), ShipmentCancellation.Request(
                Guid.NewGuid(), CompanyA, original.Id, shipmentId, "SENTETIK ikinci", run.Actor, DateTimeOffset.UtcNow), 6));
        Assert.Equal(LogisticsShipmentCancellationV1.AlreadyRequested, twice.Code);
        db.ChangeTracker.Clear();

        // Loaded stays, shipped returns once; both original uses stay as evidence and the old approval offers nothing.
        var restored = (await store.FindInstructionAsync(original.Id))!.Instruction;
        Assert.Equal((120m, 0m, 2), (restored.Lines[0].LoadedQuantity.Value, restored.Lines[0].ShippedQuantity.Value,
            await db.PlanExcessUsages.CountAsync()));
        var spent = Assert.Single((await store.ListPlanExcessAsync(original.Id, null, default)).Items);
        Assert.Equal(("20", "20", "0", "0"), (spent.LoadedUsed, spent.ShippedUsed, spent.AvailableToLoad, spent.AvailableToShip));
        var again = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => store.MutateWithPlanExcessAsync(
            run.Envelope("pc-old"), Hash("pc-old"), LogisticsCommands.RecordShipmentV1, original.Id,
            (value, now) => value.MarkShipped(restored.Version, Guid.NewGuid(), line.Id, Kg(120), now), Shipped, null, null, uses, default));
        Assert.Equal((409, LogisticsPlanExcessV1.Conflict), (again.Status, again.Code));
        db.ChangeTracker.Clear();

        // A new approval after the cancellation ships the returned goods, once.
        var second = Guid.NewGuid(); var version = restored.Version.ToString(CultureInfo.InvariantCulture);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ProposePlanExcessAsync(run.Envelope("pc-propose-2") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord },
                Hash("pc-propose-2"), original.Id, line.Id, new(second, version, "20", "SENTETIK yeniden sevk"), default);
            await tx.CommitAsync();
        }
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var approved = await store.ApprovePlanExcessAsync(run.Envelope("pc-approve-2", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission },
                Hash("pc-approve-2"), second, new("1", version), default);
            Assert.Equal("20", approved.Exception.AvailableToShip);
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear();
        var current = (await store.FindInstructionAsync(original.Id))!.Instruction;
        await store.MutateWithPlanExcessAsync(run.Envelope("pc-reship"), Hash("pc-reship"), LogisticsCommands.RecordShipmentV1, original.Id,
            (value, now) => value.MarkShipped(current.Version, Guid.NewGuid(), line.Id, Kg(120), now), Shipped, null, null,
            new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [line.Id] = [new(second, "2", "20")] }, default);
        db.ChangeTracker.Clear();
        Assert.Equal(120m, (await store.FindInstructionAsync(original.Id))!.Instruction.Lines[0].ShippedQuantity.Value);
        Assert.All((await store.ListPlanExcessAsync(original.Id, null, default)).Items, item => Assert.Equal("0", item.AvailableToShip));
    }
    [SqlServerFact]
    public async Task Cancelling_a_plan_excess_shipment_over_the_real_host_returns_stock_and_order_once()
    {
        await using var run = await Run.StartAsync();
        // 10 000 ordered to load, 250 more approved: 10 250 kg leave.
        var fixture = await SeedHostedShipmentAsync(run, "SYN-EXCESS-CANCEL", instructed: 10000m, loaded: 10000m,
            balance: 12000m, allocated: 10250m);
        var exceptionId = Guid.NewGuid();
        var version = await ApproveHostedExcessAsync(run, fixture, exceptionId, "hx", loadIt: true);

        var requester = await run.GrantAsync("SYN-XC-REQUESTER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.ShipmentCancellationsRequest,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        var decider = await run.GrantAsync("SYN-XC-DECIDER", CompanyA, LogisticsPermissionManifestV1.InstructionsRead,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), requester)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapIdentity:Users:8:UserId", decider);
                builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic cancellation decider");
            });
        using var client = HostedClientFor(host, requester, CompanyA);
        using var decisionClient = HostedClientFor(host, decider, CompanyA);
        async Task<(decimal Stock, decimal Allocation)> StockAsync() => (
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId)),
            await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId)));
        async Task<decimal> ShippedOfOrderAsync()
        {
            using var scope = host.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var answer = await scope.ServiceProvider.GetRequiredService<ISalesOrderDeliveryReadPortV1>()
                .ReadOrderDeliveriesAsync(fixture.Owners.Order);
            return answer.Lines.Where(line => line.OrderLineId == fixture.OrderLineId).Sum(line => line.ShippedQuantity);
        }

        var before = await StockAsync();
        var shipment = CreateHostedShipmentRequest(fixture with { InstructionVersion = version }, "1", "excess-ship",
            quantity: "10250", planExcess: [new(exceptionId, "2", "250")]);
        using var shippedResponse = await client.SendAsync(shipment.Message);
        Assert.True(shippedResponse.StatusCode == HttpStatusCode.OK, await shippedResponse.Content.ReadAsStringAsync());
        var shipped = (await shippedResponse.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!;
        Assert.Equal((before.Stock - 10250m, before.Allocation - 10250m), await StockAsync());
        Assert.Equal(10250m, await ShippedOfOrderAsync());

        var path = LogisticsShipmentCancellationEndpoints.Path;
        var cancellationId = Guid.NewGuid();
        using (var requested = await SendCommandAsync(client, $"{path}/{fixture.InstructionId:D}", "SYN-XC-REQUEST",
            new RequestShipmentCancellationV1(cancellationId, shipment.ShipmentId, shipped.Detail.Instruction.Version.ToString(), "Sentetik yanlış araç.")))
        {
            Assert.True(requested.StatusCode == HttpStatusCode.OK, await requested.Content.ReadAsStringAsync());
        }

        var body = new ApproveShipmentCancellationV1("1", Guid.NewGuid(),
            new ShipmentReturnEvidenceV1(DateOnly.FromDateTime(DateTime.UtcNow), "SENTETIK-GIRIS-2"));
        foreach (var replay in new[] { false, true })
        {
            using var approved = await SendCommandAsync(decisionClient, $"{path}/{cancellationId:D}/approve", "SYN-XC-APPROVE", body);
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
            Assert.Equal(replay, (await approved.Content.ReadFromJsonAsync<ShipmentCancellationViewV1>(LogisticsJson.Options))!.IsReplay);
            // Stock, reservation and the order's shipped total come back exactly once.
            Assert.Equal(before, await StockAsync());
            Assert.Equal(0m, await ShippedOfOrderAsync());
        }

        async Task<HttpStatusCode> ShipAsync(string suffix, string quantity, IReadOnlyList<LogisticsPlanExcessUseV1>? uses)
        {
            var current = await run.ScalarAsync<long>("SELECT Version FROM logistics.LoadingInstructions WHERE Id = @id",
                ("@id", fixture.InstructionId));
            var allocation = await run.ScalarAsync<long>("SELECT Version FROM inventory.Allocations WHERE Id = @id",
                ("@id", fixture.AllocationId));
            var label = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", fixture.LabelId));
            var next = CreateHostedShipmentRequest(fixture with { InstructionVersion = current },
                allocation.ToString(CultureInfo.InvariantCulture), suffix, quantity: quantity, planExcess: uses,
                labelVersion: label.ToString(CultureInfo.InvariantCulture));
            using var answer = await client.SendAsync(next.Message);
            return answer.StatusCode;
        }

        // The planned 10 000 ships again with no approval at all; anything over it asks for a new one.
        Assert.Equal(HttpStatusCode.Conflict, await ShipAsync("all-unapproved", "10250", null));
        Assert.Equal(HttpStatusCode.OK, await ShipAsync("planned", "10000", null));
        Assert.Equal(HttpStatusCode.Conflict, await ShipAsync("over-unapproved", "250", null));
        Assert.Equal(HttpStatusCode.Conflict, await ShipAsync("over-old", "250", [new(exceptionId, "2", "250")]));
        var again = Guid.NewGuid();
        await ApproveHostedExcessAsync(run, fixture, again, "hx2", loadIt: false);
        Assert.Equal(HttpStatusCode.OK, await ShipAsync("over-new", "250", [new(again, "2", "250")]));
        Assert.Equal((before.Stock - 10250m, before.Allocation - 10250m), await StockAsync());
        Assert.Equal(10250m, await ShippedOfOrderAsync());
    }

    /// <summary>250 kg more than planned, proposed and approved by two people on the seeded instruction (and loaded).</summary>
    private static async Task<long> ApproveHostedExcessAsync(Run run, HostedShipmentFixture fixture, Guid exceptionId, string key,
        bool loadIt)
    {
        await using var frame = PlanExcessFrame(run, CompanyA);
        var store = frame.Store; var db = frame.Db;
        async Task<long> VersionAsync()
        {
            db.ChangeTracker.Clear();
            return (await store.FindInstructionAsync(fixture.InstructionId))!.Instruction.Version;
        }

        var version = await VersionAsync();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ProposePlanExcessAsync(run.Envelope(key + "-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord },
                Hash(key + "-propose"), fixture.InstructionId, fixture.LineId,
                new(exceptionId, version.ToString(CultureInfo.InvariantCulture), "250", "SENTETIK fazla"), default);
            await tx.CommitAsync();
        }
        version = await VersionAsync();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ApprovePlanExcessAsync(run.Envelope(key + "-approve", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission },
                Hash(key + "-approve"), exceptionId, new("1", version.ToString(CultureInfo.InvariantCulture)), default);
            await tx.CommitAsync();
        }
        version = await VersionAsync();
        if (!loadIt) return version;
        await store.MutateWithPlanExcessAsync(run.Envelope(key + "-load"), Hash(key + "-load"), LogisticsCommands.RecordLoadV1, fixture.InstructionId,
            (value, now) => value.RecordLoad(version, Guid.NewGuid(), fixture.LineId, Kg(250), MeasurementKind.Measured, now), Loaded, null, null,
            new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [fixture.LineId] = [new(exceptionId, "2", "250")] }, default);
        return await VersionAsync();
    }
    [SqlServerFact]
    public async Task Unapproved_or_wrong_exception_excess_load_writes_no_share_usage_attempt_or_audit()
    {
        await using var run = await Run.StartAsync(); var owners = Owners.For(CompanyA);
        var instruction = InstructionForOrderLine(owners, Guid.NewGuid(), 100m); var line = instruction.Lines[0];
        await using var frame = PlanExcessFrame(run, CompanyA);
        await frame.Store.StoreInstructionAsync(run.Envelope("px-deny-create"), Hash("px-deny-create"), Day, () => instruction);
        await frame.Store.MutateInstructionAsync(run.Envelope("px-deny-issue"), Hash("px-deny-issue"), LogisticsCommands.IssueV1, instruction.Id, (value, now) => value.Issue(2, now), Issued);
        var before = await run.CountsAsync(instruction.Id);
        await Assert.ThrowsAsync<GoymenERP.Modules.Logistics.Domain.LogisticsRuleException>(() => frame.Store.MutateWithPlanExcessAsync(
            run.Envelope("px-deny-load"), Hash("px-deny-load"), LogisticsCommands.RecordLoadV1, instruction.Id,
            (value, now) => value.RecordLoad(3, Guid.NewGuid(), line.Id, Kg(120), MeasurementKind.Measured, now), Loaded, null, null,
            new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [line.Id] = [new(Guid.NewGuid(), "2", "20")] }, default));
        Assert.Equal(before, await run.CountsAsync(instruction.Id)); Assert.Equal(0, await frame.Db.PlanExcessUsages.CountAsync());
    }
    [SqlServerFact]
    public async Task Plan_excess_approval_rollback_preserves_pending_fact_plan_cap_and_original_key_for_retry()
    {
        await using var run = await Run.StartAsync(); var owners = Owners.For(CompanyA); var original = InstructionForOrderLine(owners, Guid.NewGuid(), 100m);
        await using var frame = PlanExcessFrame(run, CompanyA); var store = frame.Store; var db = frame.Db;
        await store.StoreInstructionAsync(run.Envelope("px-rb-create"), Hash("px-rb-create"), Day, () => original);
        await store.MutateInstructionAsync(run.Envelope("px-rb-issue"), Hash("px-rb-issue"), LogisticsCommands.IssueV1, original.Id, (value, now) => value.Issue(2, now), Issued);
        var id = Guid.NewGuid(); var envelope = run.Envelope("px-rb-approve", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission };
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ProposePlanExcessAsync(run.Envelope("px-rb-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord }, Hash("px-rb-propose"), original.Id, original.Lines[0].Id, new(id, "3", "20", "SENTETIK"), default);
            await tx.CommitAsync();
        }
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ApprovePlanExcessAsync(envelope, Hash("px-rb-approve"), id, new("1", "3"), default);
            await tx.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        Assert.Equal(1, (await db.PlanExcessExceptions.SingleAsync()).Status);
        Assert.Equal(0m, await db.Lines.Select(row => row.ApprovedPlanExcess).SingleAsync());
        Assert.Null(await store.FindPlanExcessReplayAsync(envelope, Hash("px-rb-approve"), LogisticsPlanExcessV1.ApproveCommand, default));
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ApprovePlanExcessAsync(envelope, Hash("px-rb-approve"), id, new("1", "3"), default);
            await tx.CommitAsync();
        }
        Assert.Equal(20m, await db.Lines.Select(row => row.ApprovedPlanExcess).SingleAsync());
    }
    [SqlServerFact]
    public async Task Plan_excess_Down_is_safe_when_empty_and_original_pending_and_usage_evidence_cannot_be_mutated()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddLogisticsShipmentPlanExcess().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var owners = Owners.For(CompanyA); var instruction = InstructionForOrderLine(owners, Guid.NewGuid(), 100m); var exceptionId = Guid.NewGuid();
        await using var frame = PlanExcessFrame(run, CompanyA);
        await frame.Store.StoreInstructionAsync(run.Envelope("px-guard-create"), Hash("px-guard-create"), Day, () => instruction);
        await frame.Store.MutateInstructionAsync(run.Envelope("px-guard-issue"), Hash("px-guard-issue"), LogisticsCommands.IssueV1, instruction.Id, (value, now) => value.Issue(2, now), Issued);
        await using (var tx = await frame.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await frame.Store.ProposePlanExcessAsync(run.Envelope("px-guard-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord },
                Hash("px-guard-propose"), instruction.Id, instruction.Lines[0].Id, new(exceptionId, "3", "20", "SENTETIK original"), default);
            await tx.CommitAsync();
        }
        var down = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard)); Assert.Equal(51817, down.Number);
        var changed = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync("UPDATE logistics.PlanExcessExceptions SET Reason=N'SENTETIK tamper' WHERE ExceptionId=@id", ("@id", exceptionId)));
        Assert.Equal(51818, changed.Number);
        await using (var tx = await frame.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await frame.Store.ApprovePlanExcessAsync(run.Envelope("px-guard-approve", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission },
                Hash("px-guard-approve"), exceptionId, new("1", "3"), default); await tx.CommitAsync();
        }
        await frame.Store.MutateWithPlanExcessAsync(run.Envelope("px-guard-load"), Hash("px-guard-load"), LogisticsCommands.RecordLoadV1, instruction.Id,
            (value, now) => value.RecordLoad(3, Guid.NewGuid(), instruction.Lines[0].Id, Kg(120), MeasurementKind.Measured, now), Loaded, null, null,
            new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [instruction.Lines[0].Id] = [new(exceptionId, "2", "20")] }, default);
        var use = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync("DELETE FROM logistics.PlanExcessUsages WHERE ExceptionId=@id", ("@id", exceptionId)));
        Assert.Equal(51819, use.Number);
        Assert.Equal(20m, await frame.Db.PlanExcessUsages.Select(row => row.Quantity).SingleAsync());
        Assert.Equal("SENTETIK original", (await frame.Db.PlanExcessExceptions.AsNoTracking().SingleAsync()).Reason);
    }

    [SqlServerFact]
    public async Task Competing_plan_excess_loads_cannot_consume_one_approved_cap_twice()
    {
        await using var run = await Run.StartAsync(); var owners = Owners.For(CompanyA); var instruction = InstructionForOrderLine(owners, Guid.NewGuid(), 100m);
        var line = instruction.Lines[0]; var exceptionId = Guid.NewGuid();
        await using (var seed = PlanExcessFrame(run, CompanyA))
        {
            await seed.Store.StoreInstructionAsync(run.Envelope("px-race-create"), Hash("px-race-create"), Day, () => instruction);
            await seed.Store.MutateInstructionAsync(run.Envelope("px-race-issue"), Hash("px-race-issue"), LogisticsCommands.IssueV1,
                instruction.Id, (value, now) => value.Issue(2, now), Issued);
            await seed.Store.MutateInstructionAsync(run.Envelope("px-race-base"), Hash("px-race-base"), LogisticsCommands.RecordLoadV1,
                instruction.Id, (value, now) => value.RecordLoad(3, Guid.NewGuid(), line.Id, Kg(100), MeasurementKind.Measured, now), Loaded);
            await using var tx = await seed.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await seed.Store.ProposePlanExcessAsync(run.Envelope("px-race-propose") with { PermissionCode = LogisticsPermissionManifestV1.LoadsRecord },
                Hash("px-race-propose"), instruction.Id, line.Id, new(exceptionId, "4", "20", "SENTETIK"), default);
            await seed.Store.ApprovePlanExcessAsync(run.Envelope("px-race-approve", actor: PlanExcessApprover) with { PermissionCode = LogisticsPlanExcessV1.ApprovePermission },
                Hash("px-race-approve"), exceptionId, new("1", "4"), default); await tx.CommitAsync();
        }
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> TryLoad(string key)
        {
            await start.Task; await using var frame = PlanExcessFrame(run, CompanyA);
            try
            {
                await frame.Store.MutateWithPlanExcessAsync(run.Envelope(key), Hash(key), LogisticsCommands.RecordLoadV1, instruction.Id,
                    (value, now) => value.RecordLoad(4, Guid.NewGuid(), line.Id, Kg(20), MeasurementKind.Measured, now), Loaded, null, null,
                    new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [line.Id] = [new(exceptionId, "2", "20")] }, default);
                return true;
            }
            catch (GoymenERP.Modules.Logistics.Domain.LogisticsVersionConflictException) { return false; }
            catch (LogisticsStoreException error) when (error.Code == LogisticsStoreCodes.ConcurrentChange) { return false; }
            catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 1205) { return false; }
            catch (LogisticsInstructionServiceException error) when (error.Status == 409) { return false; }
        }
        var first = TryLoad("px-race-a"); var second = TryLoad("px-race-b"); start.SetResult();
        var results = await Task.WhenAll(first, second); Assert.Single(results, value => value);
        await using var check = PlanExcessFrame(run, CompanyA);
        Assert.Equal(120m, (await check.Store.FindInstructionAsync(instruction.Id))!.Instruction.Lines[0].LoadedQuantity.Value);
        Assert.Equal(20m, await check.Db.PlanExcessUsages.Where(use => use.ExceptionId == exceptionId).SumAsync(use => use.Quantity));
        Assert.Equal(2, await check.Db.Attempts.CountAsync(attempt => attempt.CommandName == LogisticsCommands.RecordLoadV1 && attempt.InstructionId == instruction.Id));
    }

    private sealed record PlanExcessStoreFrame(LogisticsDbContext Db, LogisticsStore Store, CompanyContext Company) : IAsyncDisposable
    { public ValueTask DisposeAsync() => Db.DisposeAsync(); }
    private static PlanExcessStoreFrame PlanExcessFrame(Run run, Guid companyId)
    {
        var company = new CompanyContext(); company.Set(companyId); var audit = new AuditEventCollector();
        var db = new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        return new(db, new LogisticsStore(db, company, audit, TimeProvider.System), company);
    }
}
