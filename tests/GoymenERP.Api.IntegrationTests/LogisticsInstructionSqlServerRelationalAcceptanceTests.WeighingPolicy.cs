using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D344 and SAT-D531 in the composed application over HTTP: the percents come from the Settings registry, no test passes a
/// percent to Logistics or Inventory. 500 kg are reserved for one order line. SENTETIK.
/// </summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_shipment_weighed_above_all_stock_leaves_in_the_composed_application_with_its_weighing_entry()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-POLICY-505", instructed: 500m, loaded: 1m, balance: 500m, allocated: 500m);
        var actor = await run.GrantAsync("SYN-POLICY-505-ACTOR", CompanyA, LogisticsPermissionManifestV1.LoadsRecord,
            LogisticsPermissionManifestV1.ShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor, configure: services =>
        {
            services.RemoveAll<ISalesOrderLineReferencePortV1>();
            services.AddSingleton<ISalesOrderLineReferencePortV1>(new HostedSalesLine(fixture, "100000"));
            services.RemoveAll<ILogisticsWeighingTolerancePortV1>();
            services.AddSingleton<ILogisticsWeighingTolerancePortV1>(new FixedWeighingTolerance());
        });
        using var client = HostedClientFor(host, actor, CompanyA);
        using var loaded = await SendCommandAsync(client,
            $"{GoymenERP.Api.Endpoints.LogisticsEndpoints.InstructionsPath}/{fixture.InstructionId:D}/lines/{fixture.LineId:D}/loads",
            "SYN-POLICY-505-LOAD", new RecordLoadRequest(fixture.InstructionVersion.ToString(), Guid.NewGuid(), "504", "Measured"));
        Assert.True(loaded.StatusCode == HttpStatusCode.OK, await loaded.Content.ReadAsStringAsync());
        var version = (await loaded.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!.Detail.Instruction.Version;

        var shipment = CreateHostedShipmentRequest(fixture with { InstructionVersion = long.Parse(version) }, "1", "policy-505", quantity: "505");
        using var shipped = await client.SendAsync(shipment.Message);

        Assert.True(shipped.StatusCode == HttpStatusCode.OK, await shipped.Content.ReadAsStringAsync());
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId)));
        Assert.Equal(5m, await run.ScalarAsync<decimal>("SELECT SUM(l.QuantityKg) FROM inventory.Movements m JOIN inventory.MovementLines l "
            + "ON l.CompanyId = m.CompanyId AND l.MovementId = m.Id WHERE m.Kind = 19 AND l.LabelId = @id",
            ("@id", fixture.LabelId)));
    }

    [SqlServerFact]
    public async Task A_shipment_weighed_exactly_three_percent_below_its_reservation_leaves_without_approval_in_the_composed_application()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-POLICY-485", pieces: 40, instructed: 501m, loaded: 500m, balance: 1000m, allocated: 500m);
        var shipper = await run.GrantAsync("SYN-POLICY-485-SHIPPER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), shipper);
        using var client = HostedClientFor(host, shipper, CompanyA);

        var (shipped, body) = await ShipAllPiecesAsync(client, fixture, "485", "policy-485");

        Assert.True(shipped == HttpStatusCode.OK, body);
        Assert.Equal(0m, await RemainingAsync(run, fixture));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ShipmentShortfalls"));
    }

    [SqlServerFact]
    public async Task A_shipment_weighed_far_below_its_reservation_waits_for_a_second_person_in_the_composed_application()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-POLICY-480", pieces: 40, instructed: 501m, loaded: 500m, balance: 1000m, allocated: 500m);
        var shipper = await run.GrantAsync("SYN-POLICY-480-SHIPPER", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            LogisticsPermissionManifestV1.WeighingDifferencesApprove, ErpPermissions.InventoryPhysicalAllocationWrite);
        var approver = await run.GrantAsync("SYN-POLICY-480-APPROVER", CompanyA, LogisticsPermissionManifestV1.WeighingDifferencesApprove);
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), shipper).WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BootstrapIdentity:Users:8:UserId", approver);
            builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic shortfall approver");
        });
        using var client = HostedClientFor(host, shipper, CompanyA);
        using var second = HostedClientFor(host, approver, CompanyA);

        var (held, heldBody) = await ShipAllPiecesAsync(client, fixture, "480", "policy-480-held");
        Assert.True(held == HttpStatusCode.Conflict, heldBody);
        Assert.Contains(InventoryDefiniteShipmentCodesV1.ShortfallApprovalRequired, heldBody, StringComparison.Ordinal);
        Assert.Equal(500m, await RemainingAsync(run, fixture));

        var ask = new RecordInventoryShipmentShortfallV1(Guid.NewGuid(), fixture.AllocationId, "1", "480", "SENTETIK kantar 480 okudu");
        var decisionPath = $"{InventoryShipmentShortfallApiV1.Path}/{ask.ShortfallId:D}/decision";
        var approve = new DecideInventoryShipmentShortfallV1(InventoryShipmentShortfallDecisionKindV1.Approve, "SENTETIK tartım doğru");
        using (var denied = await SendCommandAsync(second, InventoryShipmentShortfallApiV1.Path, "SYN-POLICY-ASK-DENIED", ask))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var asked = await SendCommandAsync(client, InventoryShipmentShortfallApiV1.Path, "SYN-POLICY-ASK", ask))
            Assert.True(asked.StatusCode == HttpStatusCode.Created, await asked.Content.ReadAsStringAsync());
        using (var again = await SendCommandAsync(client, InventoryShipmentShortfallApiV1.Path, "SYN-POLICY-ASK", ask))
            Assert.Equal((HttpStatusCode.OK, "true"), (again.StatusCode, Assert.Single(again.Headers.GetValues("Idempotency-Replayed"))));
        using (var self = await SendCommandAsync(client, decisionPath, "SYN-POLICY-SELF", approve))
        {
            Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
            Assert.Contains(InventoryShipmentShortfallCodesV1.SelfApproval, await self.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var pending = await second.GetStringAsync(InventoryShipmentShortfallApiV1.PendingPath);
        Assert.Contains(ask.ShortfallId.ToString("D"), pending, StringComparison.Ordinal);
        using (var decided = await SendCommandAsync(second, decisionPath, "SYN-POLICY-DECIDE", approve))
            Assert.True(decided.StatusCode == HttpStatusCode.Created, await decided.Content.ReadAsStringAsync());

        // The refused key keeps its answer; the approved weight goes with a new one.
        var (shipped, body) = await ShipAllPiecesAsync(client, fixture, "480", "policy-480-approved");
        Assert.True(shipped == HttpStatusCode.OK, body);
        Assert.Equal(0m, await RemainingAsync(run, fixture));
        Assert.Equal(520m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId)));
    }

    [SqlServerFact]
    public async Task The_recorded_shortfall_percent_decides_and_an_unreadable_setting_stops_the_short_shipment()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-POLICY-RATE", pieces: 40, instructed: 501m, loaded: 500m, balance: 1000m, allocated: 500m);
        var actor = await run.GrantAsync("SYN-POLICY-RATE-ACTOR", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite, ErpPermissions.SettingsSalesDeliveryTolerancesManage);
        await using (var broken = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor, configure: services =>
        {
            services.RemoveAll<ISettingsWeighingToleranceProviderV1>();
            services.AddSingleton<ISettingsWeighingToleranceProviderV1>(new UnreadableWeighingTolerances());
        }))
        {
            using var stopped = HostedClientFor(broken, actor, CompanyA);
            var (status, _) = await ShipAllPiecesAsync(stopped, fixture, "495", "policy-unreadable");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal(500m, await RemainingAsync(run, fixture));
        }

        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor);
        using var client = HostedClientFor(host, actor, CompanyA);
        using (var recorded = await SendCommandAsync(client, "/api/v1/settings/company-policies/weighing-tolerances/shortfall-approval/versions",
                   "SYN-POLICY-RATE-SET", new RecordWeighingToleranceRequestV1("0", "4", "SENTETIK oran 4")))
            Assert.True(recorded.StatusCode == HttpStatusCode.NoContent, await recorded.Content.ReadAsStringAsync());

        // 20 of 500 kg is exactly 4 %, which passes; at the decided start value of 3 % it would wait.
        var (shipped, body) = await ShipAllPiecesAsync(client, fixture, "480", "policy-rate");

        Assert.True(shipped == HttpStatusCode.OK, body);
        Assert.Equal(0m, await RemainingAsync(run, fixture));
    }

    private static async Task<(HttpStatusCode Status, string Body)> ShipAllPiecesAsync(HttpClient client, HostedShipmentFixture fixture,
        string kilograms, string key)
    {
        using var response = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", key, quantity: kilograms, pieceCount: 40).Message);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task<decimal> RemainingAsync(Run run, HostedShipmentFixture fixture) =>
        run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId));

    private sealed class UnreadableWeighingTolerances : ISettingsWeighingToleranceProviderV1
    {
        public Task<SettingsWeighingTolerancesV1> GetWeighingTolerancesAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
    }
}
