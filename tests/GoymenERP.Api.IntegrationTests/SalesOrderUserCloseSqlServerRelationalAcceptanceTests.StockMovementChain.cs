using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// proje kuralı: the stock movement COUNT, measured in Inventory's own table through one order's life. 10 000 kg
    /// ordered and approved: no movement. 6 000 kg shipped through the real Logistics route with the enlisted Inventory transaction:
    /// one movement, 4 000 kg left on hand. The same shipment request again: none. The rest closed: 4 000 kg given up on the order,
    /// no movement; the same close again: none. (The return step, 157 kg × 25 = 3 925, is not here: it needs the KT-16 adapter.)
    /// Initial stock, allocation, product/unit/money/tax snapshots and the credit limit are SENTETIK fixture inputs.
    /// </summary>
    [SqlServerFact]
    public async Task Chain_a_10000_kg_order_moves_no_stock_6000_shipped_is_one_movement_and_neither_a_replay_nor_closing_the_4000_adds_one_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        Task<int> Movements() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId=@company", ("@company", CompanyA));
        Task<decimal> OnHand() => run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE CompanyId=@company AND ProductId=@product", ("@company", CompanyA), ("@product", Product));

        var start = await Movements();
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        var draft = await CreatePhysicalClosureOrder(run, party, account, 10_000m);
        Assert.Equal("Approved", draft.ApprovalState.ToString());
        Assert.Equal(start, await Movements());

        await SetPhysicalClosureLimit(run, draft, "200000.00");
        var physical = await SeedPhysicalClosureStockAndInstruction(run, draft, 6_000m, onHand: 10_000m);
        Assert.Equal((start, 10_000m), (await Movements(), await OnHand()));

        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
            ErpPermissions.LogisticsShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite,
            SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersForceClose);
        using var client = run.Client(subject, CompanyA);
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        HttpRequestMessage Shipment()
        {
            var request = new HttpRequestMessage(HttpMethod.Post,
                $"{LogisticsEndpoints.InstructionsPath}/{physical.InstructionId:D}/lines/{physical.LineId:D}/shipments")
            {
                Content = JsonContent.Create(new RecordShipmentRequest(physical.Version.ToString(CultureInfo.InvariantCulture),
                    shipmentId, physical.AllocationId, "1", "1", movementId, "6000", T0.AddMinutes(10))),
            };
            request.Headers.Add("Idempotency-Key", "chain-10000-shipment");
            request.Headers.Add("X-Correlation-Id", "SENTETIK-chain-10000-shipment");
            return request;
        }

        using (var shipped = await client.SendAsync(Shipment()))
        {
            Assert.True(shipped.StatusCode == HttpStatusCode.OK, await shipped.Content.ReadAsStringAsync());
        }

        Assert.Equal((start + 1, 4_000m), (await Movements(), await OnHand()));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId=@company AND Id=@id AND SourceId=@shipment",
            ("@company", CompanyA), ("@id", movementId), ("@shipment", shipmentId)));

        using (var again = await client.SendAsync(Shipment()))
        {
            Assert.True(again.StatusCode == HttpStatusCode.OK, await again.Content.ReadAsStringAsync());
            Assert.Equal("true", Assert.Single(again.Headers.GetValues("Idempotency-Replayed")));
        }

        Assert.Equal((start + 1, 4_000m), (await Movements(), await OnHand()));

        var path = $"{SalesEndpoints.DraftsPath}/{draft.Id:D}";
        var impact = await run.JsonAsync(client, $"{path}/force-close-impact");
        Assert.True(impact.GetProperty("closable").GetBoolean(), impact.ToString());
        var body = JsonSerializer.Serialize(new
        {
            expectedVersion = draft.Version.ToString(CultureInfo.InvariantCulture),
            reason = "SENTETIK kalan istenmiyor",
            impactToken = impact.GetProperty("impactToken").GetString(),
        });
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{path}/force-close")
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("Idempotency-Key", "chain-10000-close");
            request.Headers.Add("X-Correlation-Id", "SENTETIK-chain-10000-close");
            using var closed = await client.SendAsync(request);
            Assert.True(closed.StatusCode == HttpStatusCode.OK, await closed.Content.ReadAsStringAsync());
            Assert.Equal((start + 1, 4_000m), (await Movements(), await OnHand()));
        }

        var recorded = await run.JsonAsync(client, $"{path}/force-close");
        var line = Assert.Single(recorded.GetProperty("forceClosure").GetProperty("lines").EnumerateArray());
        Assert.Equal(("10000", "6000", "4000"), (line.GetProperty("ordered").GetString(), line.GetProperty("shipped").GetString(),
            line.GetProperty("closedRemainder").GetString()));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftForceClosures WHERE CompanyId=@company AND DraftId=@id",
            ("@company", CompanyA), ("@id", draft.Id)));
    }
}
