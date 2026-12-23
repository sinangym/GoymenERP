using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D16 / SAT-D319: the weighing tolerance over a 12 000 kg instruction, Settings warn 1% and approval 2%.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_weighing_below_the_approval_band_loads_and_ships_and_takes_the_excess_from_free_stock()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-PASS", orderCap: "100000", balance: 12_100m);

        var (status, text) = await weighed.LoadAsync("7040", "pass");
        Assert.True(status == HttpStatusCode.OK, text);
        var (shipped, body) = await weighed.ShipAsync("12040", "pass-ship");

        Assert.True(shipped == HttpStatusCode.OK, body);
        Assert.Equal((12_040m, 12_040m, 40m), await weighed.LineAsync());
        Assert.Equal((60m, 12_040m, 0m), await weighed.StockAsync());
    }

    [SqlServerFact]
    public async Task A_weighing_warns_from_one_percent_and_needs_the_approval_from_two()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-BANDS", orderCap: "100000", balance: 12_300m);

        foreach (var above in new[] { "7240", "8000" })
        {
            var (refused, text) = await weighed.LoadAsync(above, "band-" + above);
            Assert.True(refused == HttpStatusCode.Conflict, text);
            Assert.Contains(LogisticsPlanExcessV1.ApprovalRequired, text);
        }

        Assert.Equal((5_000m, 0m, 0m), await weighed.LineAsync());
        var (status, body) = await weighed.LoadAsync("7150", "band-warn");
        Assert.True(status == HttpStatusCode.OK, body);
        Assert.Equal((12_150m, 0m, 150m), await weighed.LineAsync());
    }

    /// <summary>
    /// GEÇİCİ güvenli durma, kararın tamamı değil: SAT-D319 (4) eksik kg'ın "kantar farkı" girişiyle tamamlanıp satışın
    /// geçmesini ister (SAT-D322/D342 ayrılmış stok dahil). Tamamlama girişi H diliminde.
    /// </summary>
    [SqlServerFact]
    public async Task A_weighing_without_free_stock_stops_the_shipment_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-NOSTOCK", orderCap: "100000", balance: 12_000m);
        var (status, text) = await weighed.LoadAsync("7040", "nostock");
        Assert.True(status == HttpStatusCode.OK, text);

        var (refused, body) = await weighed.ShipAsync("12040", "nostock-ship");

        Assert.True(refused == HttpStatusCode.Conflict, body);
        Assert.Contains("inventory_definite_shipment_weighing_stock_short", body);
        Assert.Equal((12_040m, 0m, 40m), await weighed.LineAsync());
        Assert.Equal((12_000m, 12_000m, 12_000m), await weighed.StockAsync());
    }

    [SqlServerFact]
    public async Task A_weighing_two_to_three_percent_over_the_order_line_loads_and_ships_only_after_the_over_delivery_approval()
    {
        await using var run = await Run.StartAsync();
        var gate = new SwitchableOverDeliveryGate { Held = true };
        // 12 040 against an order line of 11 750 is 2.47% over it, while it is only 0.33% over the instruction.
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-ORDER", orderCap: "11750", balance: 12_100m, overDelivery: gate);
        var (status, text) = await weighed.LoadAsync("7040", "order");
        Assert.True(status == HttpStatusCode.OK, text);

        var (held, heldBody) = await weighed.ShipAsync("12040", "order-held");
        gate.Held = false;
        var (shipped, body) = await weighed.ShipAsync("12040", "order-approved");

        Assert.True(held == HttpStatusCode.Conflict, heldBody);
        Assert.True(heldBody.Contains(LogisticsOverDeliveryGateCodesV1.ApprovalPending, StringComparison.Ordinal), heldBody);
        Assert.True(shipped == HttpStatusCode.OK, body);
    }

    [SqlServerFact]
    public async Task A_weighing_below_two_percent_over_the_order_line_loads_and_ships_without_an_approval()
    {
        await using var run = await Run.StartAsync();
        // 12 040 against an order line of 11 900 is 1.18% over it.
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-BELOW", orderCap: "11900", balance: 12_100m);
        var (status, text) = await weighed.LoadAsync("7040", "below");
        Assert.True(status == HttpStatusCode.OK, text);

        var (shipped, body) = await weighed.ShipAsync("12040", "below-ship");

        Assert.True(shipped == HttpStatusCode.OK, body);
    }

    [SqlServerFact]
    public async Task A_weighing_from_three_percent_over_the_order_line_is_refused_at_loading()
    {
        await using var run = await Run.StartAsync();
        // 12 040 against an order line of 11 650 is 3.35% over it, while it is only 0.33% over the instruction.
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-BLOCK", orderCap: "11650", balance: 12_100m);

        var (refused, text) = await weighed.LoadAsync("7040", "block");

        Assert.True(refused == HttpStatusCode.Conflict, text);
        Assert.Equal((5_000m, 0m, 0m), await weighed.LineAsync());
    }

    [SqlServerFact]
    public async Task A_weighing_at_exactly_three_percent_over_the_order_line_is_refused_and_one_kilogram_less_loads()
    {
        await using var run = await Run.StartAsync();
        // 10 300 against an order line of 10 000 is exactly the 3% block percent; the limit is inclusive.
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-EDGE", orderCap: "10000", balance: 12_100m);

        var (refused, text) = await weighed.LoadAsync("5300", "edge");
        var (accepted, body) = await weighed.LoadAsync("5299", "edge-below");

        Assert.True(refused == HttpStatusCode.Conflict, text);
        Assert.True(accepted == HttpStatusCode.OK, body);
    }

    [SqlServerFact]
    public async Task Two_loads_of_the_same_line_at_once_leave_exactly_one_of_them()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-RACE", orderCap: "100000", balance: 12_100m);

        var answers = await Task.WhenAll(weighed.LoadAsync("7040", "race-a"), weighed.LoadAsync("7040", "race-b"));

        Assert.Single(answers, answer => answer.Item1 == HttpStatusCode.OK);
        Assert.Single(answers, answer => answer.Item1 == HttpStatusCode.Conflict);
        Assert.Equal((12_040m, 0m, 40m), await weighed.LineAsync());
    }

    private sealed class SwitchableOverDeliveryGate : ISalesOverDeliveryGatePortV1
    {
        public bool Held { get; set; }

        public Task<SalesOverDeliveryGateReadV1> EvaluateAsync(SalesOverDeliveryGateRequestV1 request,
            CancellationToken cancellationToken = default) => Task.FromResult(new SalesOverDeliveryGateReadV1(request.OrderId,
                request.LineId, Held ? SalesOverDeliveryGateResultV1.Held : SalesOverDeliveryGateResultV1.Pass, Held ? 1 : null,
                SalesOverDeliveryGateContractV1.Version));
    }

    [SqlServerFact]
    public async Task The_tolerated_excess_migrations_Down_passes_on_planned_lines_and_refuses_while_an_excess_exists()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-DOWN", orderCap: "100000", balance: 12_100m);
        var guard = Assert.IsType<SqlOperation>(new AddToleratedWeighingExcess().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (status, text) = await weighed.LoadAsync("7040", "down");
        Assert.True(status == HttpStatusCode.OK, text);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));

        Assert.Equal(52657, refused.Number);
        Assert.Equal((12_040m, 0m, 40m), await weighed.LineAsync());
    }

    private sealed class FixedWeighingTolerance : ILogisticsWeighingTolerancePortV1
    {
        public Task<LogisticsWeighingToleranceV1?> ReadToleranceAsync(Guid companyId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            Task.FromResult<LogisticsWeighingToleranceV1?>(new(1m, 2m, 3m));
    }

    /// <summary>A 12 000 kg instruction with 5 000 kg already loaded and 12 000 kg reserved for its order line.</summary>
    private sealed class WeighedLine : IAsyncDisposable
    {
        private Run run = null!;
        private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host = null!;
        private HttpClient client = null!;
        private HostedShipmentFixture fixture = null!;
        private string version = null!;

        public static async Task<WeighedLine> StartAsync(Run run, string code, string orderCap, decimal balance,
            ISalesOverDeliveryGatePortV1? overDelivery = null)
        {
            var fixture = await SeedHostedShipmentAsync(run, code, instructed: 12_000m, loaded: 5_000m, balance: balance, allocated: 12_000m);
            var actor = await run.GrantAsync(code + "-ACTOR", CompanyA, LogisticsPermissionManifestV1.LoadsRecord,
                LogisticsPermissionManifestV1.ShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite);
            var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor, configure: services =>
            {
                services.RemoveAll<ISalesOrderLineReferencePortV1>();
                services.AddSingleton<ISalesOrderLineReferencePortV1>(new HostedSalesLine(fixture, orderCap));
                services.RemoveAll<ILogisticsWeighingTolerancePortV1>();
                services.AddSingleton<ILogisticsWeighingTolerancePortV1>(new FixedWeighingTolerance());
                if (overDelivery is not null)
                {
                    services.RemoveAll<ISalesOverDeliveryGatePortV1>();
                    services.AddSingleton(overDelivery);
                }
            });
            return new()
            {
                run = run, fixture = fixture, host = host, client = HostedClientFor(host, actor, CompanyA),
                version = fixture.InstructionVersion.ToString(),
            };
        }

        public async Task<(HttpStatusCode Status, string Body)> LoadAsync(string kg, string key)
        {
            using var response = await SendCommandAsync(client,
                $"{GoymenERP.Api.Endpoints.LogisticsEndpoints.InstructionsPath}/{fixture.InstructionId:D}/lines/{fixture.LineId:D}/loads",
                "SYN-WEIGH-" + key, new RecordLoadRequest(version, Guid.NewGuid(), kg, "Measured"));
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode == HttpStatusCode.OK)
                version = (await response.Content.ReadFromJsonAsync<LoadingInstructionResponse>(LogisticsJson.Options))!
                    .Detail.Instruction.Version.ToString();
            return (response.StatusCode, body);
        }

        public async Task<(HttpStatusCode Status, string Body)> ShipAsync(string kg, string key)
        {
            var shipment = CreateHostedShipmentRequest(fixture with { InstructionVersion = long.Parse(version) }, "1", key, quantity: kg);
            using var response = await client.SendAsync(shipment.Message);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        public async Task<(decimal Loaded, decimal Shipped, decimal Tolerated)> LineAsync() => (
            await LineValueAsync("Loaded"), await LineValueAsync("Shipped"), await LineValueAsync("ToleratedWeighingExcess"));

        public async Task<(decimal Balance, decimal Allocated, decimal Remaining)> StockAsync() => (
            await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", fixture.LabelId)),
            await run.ScalarAsync<decimal>("SELECT AllocatedKg FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId)),
            await run.ScalarAsync<decimal>("SELECT RemainingKg FROM inventory.Allocations WHERE Id = @id", ("@id", fixture.AllocationId)));

        private Task<decimal> LineValueAsync(string column) => run.ScalarAsync<decimal>(
            $"SELECT [{column}] FROM logistics.LoadingInstructionLines WHERE LineId = @id", ("@id", fixture.LineId));

        public async ValueTask DisposeAsync()
        {
            client?.Dispose();
            if (host is not null) await host.DisposeAsync();
        }
    }
}
