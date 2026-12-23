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

    /// <summary>SAT-D319 (4), SAT-D322: the 40 kg that no stock covers enter as a weighing difference, and the sale goes on.</summary>
    [SqlServerFact]
    public async Task A_weighing_without_free_stock_ships_with_a_weighing_entry_for_the_missing_kilograms()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-NOSTOCK", orderCap: "100000", balance: 12_000m);
        var (status, text) = await weighed.LoadAsync("7040", "nostock");
        Assert.True(status == HttpStatusCode.OK, text);

        var (shipped, body) = await weighed.ShipAsync("12040", "nostock-ship");

        Assert.True(shipped == HttpStatusCode.OK, body);
        Assert.Equal((12_040m, 12_040m, 40m), await weighed.LineAsync());
        Assert.Equal((0m, 12_040m, 0m), await weighed.StockAsync());
        Assert.Equal(40m, await run.ScalarAsync<decimal>("SELECT SUM(l.QuantityKg) FROM inventory.Movements m JOIN inventory.MovementLines l "
            + "ON l.CompanyId = m.CompanyId AND l.MovementId = m.Id WHERE m.Kind = 19"));
    }

    /// <summary>
    /// SAT-D529 / SAT-D530: a mistyped scale weight has no upper limit in Stock, so the instruction and order blocks must stop it.
    /// </summary>
    [SqlServerFact]
    public async Task A_tenfold_mistyped_weighing_is_refused_before_stock_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-TYPO", orderCap: "100000", balance: 12_100m);
        var (status, text) = await weighed.LoadAsync("7040", "typo");
        Assert.True(status == HttpStatusCode.OK, text);

        var (refused, body) = await weighed.ShipAsync("120400", "typo-ship");

        Assert.True(refused == HttpStatusCode.Conflict, body);
        Assert.Equal((12_040m, 0m, 40m), await weighed.LineAsync());
        Assert.Equal((12_100m, 12_000m, 12_000m), await weighed.StockAsync());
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

    /// <summary>
    /// SAT-D319 / SAT-D530: the truck leaves with the weighed kilograms; what had to enter stock is measured on the note's
    /// system kilograms (12 100 here) and from the rate the record, and so the invoice, waits for another person.
    /// </summary>
    [SqlServerFact]
    public async Task Weighed_kilograms_entered_into_stock_wait_for_approval_from_the_rate_and_pass_below_it()
    {
        // The label holds 12 000 system kg: 12 060 is exactly the 0.5 % the screen must then also show.
        foreach (var (shipped, entered, ratio, decision, status) in new[]
        {
            ("12120", 120m, 1m, "ApprovalRequired", "PendingApproval"),
            ("12060", 60m, 0.5m, "ApprovalRequired", "PendingApproval"),
            ("12059", 59m, 59m * 100m / 12_000m, "WithinRate", "Recorded"),
            ("12050", 50m, 50m * 100m / 12_000m, "WithinRate", "Recorded"),
        })
        {
            await using var run = await Run.StartAsync();
            await using var weighed = await WeighedLine.StartAsync(run, "SYN-WEIGH-INV" + shipped, orderCap: "100000",
                balance: 12_000m);
            var (loadStatus, loadBody) = await weighed.LoadAsync(decimal.Parse(shipped) - 5_000m + "", "inv-load");
            Assert.True(loadStatus == HttpStatusCode.OK, loadBody);
            var (shipStatus, shipBody) = await weighed.ShipAsync(shipped, "inv-ship");
            Assert.True(shipStatus == HttpStatusCode.OK, shipBody);
            var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
                new GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations.AddWeighingDifferenceEnteredKg()
                    .DownOperations[0]).Sql;
            await run.ExecuteAsync(guard);

            var (recordId, record) = await weighed.DraftNoteAndRecordAsync(shipped);

            Assert.Contains($"\"decision\":\"{decision}\"", record, StringComparison.Ordinal);
            Assert.Contains($"\"status\":\"{status}\"", record, StringComparison.Ordinal);
            using (var json = System.Text.Json.JsonDocument.Parse(record))
            {
                var shown = json.RootElement.GetProperty("record").GetProperty("excessRatioPercent");
                var value = decimal.Parse(shown.ToString(), System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(Math.Round(ratio, 3), Math.Round(value, 3));
            }

            Assert.Equal(entered, await run.ScalarAsync<decimal>(
                "SELECT EnteredKg FROM logistics.WeighingDifferenceProducts WHERE RecordId = @id", ("@id", recordId)));
            var refused = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard));
            Assert.Equal(52685, refused.Number);
            if (status == "PendingApproval")
            {
                var approved = await weighed.ApproveRecordAsync(recordId);
                Assert.Contains("\"status\":\"Approved\"", approved, StringComparison.Ordinal);
            }
        }
    }

    private sealed class FixedWeighingPolicy : ILogisticsWeighingDifferencePolicyReadPortV1
    {
        public Task<LogisticsWeighingDifferencePolicyReadV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LogisticsWeighingDifferencePolicyReadV1(0.5m, null, null, null));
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
        private string manager = null!;
        private string actor = null!;

        public static async Task<WeighedLine> StartAsync(Run run, string code, string orderCap, decimal balance,
            ISalesOverDeliveryGatePortV1? overDelivery = null)
        {
            var fixture = await SeedHostedShipmentAsync(run, code, instructed: 12_000m, loaded: 5_000m, balance: balance, allocated: 12_000m);
            var actor = await run.GrantAsync(code + "-ACTOR", CompanyA, LogisticsPermissionManifestV1.LoadsRecord,
                LogisticsPermissionManifestV1.ShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite,
                LogisticsPermissionManifestV1.DispatchNotesCreate, LogisticsPermissionManifestV1.WeighingDifferencesRecord);
            var manager = await run.GrantAsync(code + "-MANAGER", CompanyA, LogisticsPermissionManifestV1.WeighingDifferencesApprove);
            var baseHost = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor, configure: services =>
            {
                services.RemoveAll<ISalesOrderLineReferencePortV1>();
                services.AddSingleton<ISalesOrderLineReferencePortV1>(new HostedSalesLine(fixture, orderCap));
                services.RemoveAll<ILogisticsWeighingTolerancePortV1>();
                services.AddSingleton<ILogisticsWeighingTolerancePortV1>(new FixedWeighingTolerance());
                services.RemoveAll<ILogisticsWeighingDifferencePolicyReadPortV1>();
                services.AddSingleton<ILogisticsWeighingDifferencePolicyReadPortV1>(new FixedWeighingPolicy());
                if (overDelivery is not null)
                {
                    services.RemoveAll<ISalesOverDeliveryGatePortV1>();
                    services.AddSingleton(overDelivery);
                }
            });
            var host = baseHost.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapIdentity:Users:8:UserId", manager);
                builder.UseSetting("BootstrapIdentity:Users:8:DisplayName", "Synthetic sales manager");
            });
            return new()
            {
                run = run, fixture = fixture, host = host, client = HostedClientFor(host, actor, CompanyA),
                version = fixture.InstructionVersion.ToString(), manager = manager, actor = actor,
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

        public async Task<(Guid RecordId, string Body)> DraftNoteAndRecordAsync(string kg)
        {
            using var noteClient = HostedClientFor(host, actor, CompanyA);
            var shipmentId = await run.ScalarAsync<Guid>(
                "SELECT TOP (1) ShareId FROM logistics.LoadingShares WHERE InstructionId = @id AND Kind = 2", ("@id", fixture.InstructionId));
            var noteId = Guid.NewGuid();
            var instructionVersion = await run.ScalarAsync<long>(
                "SELECT Version FROM logistics.LoadingInstructions WHERE Id = @id", ("@id", fixture.InstructionId));
            using var drafted = await SendCommandAsync(noteClient,
                $"{GoymenERP.Api.Endpoints.LogisticsEndpoints.InstructionsPath}/{fixture.InstructionId:D}/dispatch-notes",
                "SYN-WEIGH-NOTE", new CreateDispatchNoteRequest(instructionVersion.ToString(), noteId, [shipmentId]));
            Assert.True(drafted.StatusCode == HttpStatusCode.OK, await drafted.Content.ReadAsStringAsync());
            var recordId = Guid.NewGuid();
            using var recorded = await SendCommandAsync(noteClient, "/api/v1/logistics/weighing-differences", "SYN-WEIGH-REC",
                new { recordId, dispatchNoteId = noteId, products = new[] { new { productId = fixture.ProductId, scaleKg = kg } } });
            var body = await recorded.Content.ReadAsStringAsync();
            Assert.True(recorded.StatusCode == HttpStatusCode.OK, body);
            return (recordId, body);
        }

        public async Task<string> ApproveRecordAsync(Guid recordId)
        {
            using var managerClient = HostedClientFor(host, manager, CompanyA);
            using var response = await SendCommandAsync(managerClient,
                $"/api/v1/logistics/weighing-differences/{recordId:D}/approve", "SYN-WEIGH-APPROVE", new { expectedVersion = 1 });
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, body);
            return body;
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
