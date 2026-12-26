using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.SalesRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    // Same real owners and the same SENTETIK inputs as the single-shipment journey; here the order goes out in two parts and every
    // shipment request is sent twice.
    [SqlServerFact]
    public async Task An_order_of_10000_kg_closes_after_shipments_of_6000_and_4000_and_a_repeated_request_moves_stock_once_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true, configure: services =>
        {
            services.RemoveAll<ISalesOrderOwnerAxesSourceV1>();
            services.AddScoped<ISalesOrderOwnerAxesSourceV1, SalesOrderOwnerAxesHostV1>();
        });
        const string price = "0.05";
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        var draft = await CreatePhysicalClosureOrder(run, party, account, 10_000m, price);
        await SetPhysicalClosureLimit(run, draft);
        await PrepareClosurePurchasing(run, draft, createRequest: false);
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
            ErpPermissions.LogisticsShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite,
            SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersClose);
        using var client = run.Client(subject, CompanyA);

        async Task ShipAsync(decimal quantity, string tag)
        {
            var physical = await SeedPhysicalClosureStockAndInstruction(run, draft, quantity, tag);
            var (shipmentId, movementId) = (Guid.NewGuid(), Guid.NewGuid());
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{LogisticsEndpoints.InstructionsPath}/{physical.InstructionId:D}/lines/{physical.LineId:D}/shipments");
                request.Content = JsonContent.Create(new RecordShipmentRequest(physical.Version.ToString(CultureInfo.InvariantCulture),
                    shipmentId, physical.AllocationId, "1", "1", movementId, quantity.ToString(CultureInfo.InvariantCulture), T0.AddMinutes(10)));
                request.Headers.Add("Idempotency-Key", "two-shipments" + tag);
                request.Headers.Add("X-Correlation-Id", "SENTETIK-two-shipments" + tag);
                using var response = await client.SendAsync(request);
                Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
                Assert.Equal(attempt == 1, response.Headers.Contains("Idempotency-Replayed"));
            }

            Assert.Equal((1, 4m), (
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId=@company AND SourceId=@id",
                    ("@company", CompanyA), ("@id", shipmentId)),
                await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE CompanyId=@company AND LabelId=@id",
                    ("@company", CompanyA), ("@id", physical.LabelId))));
            await DeliverAndApprovePhysicalClosureDispatch(run, physical, shipmentId, quantity, tag);
        }

        async Task<string?> RealizationAsync() =>
            (await run.JsonAsync(client, $"{SalesEndpoints.DraftsPath}/{draft.Id:D}/status")).GetProperty("realization").GetProperty("state").GetString();

        await ShipAsync(6_000m, "-6000");
        Assert.NotEqual(SalesDraftStatusAxisStatesV1.Completed, await RealizationAsync());
        await ShipAsync(4_000m, "-4000");
        Assert.Equal(SalesDraftStatusAxisStatesV1.Completed, await RealizationAsync());

        SalesInvoiceableShipmentV1[] sources;
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var answer = await scope.ServiceProvider.GetRequiredService<ISalesInvoiceableShipmentReadPortV1>()
                .ReadInvoiceableShipmentsAsync(new(account, 100, [draft.Id]));
            Assert.Equal(SalesDispatchReadOutcomeV1.Found, answer.Outcome);
            sources = [.. answer.Shares.OrderByDescending(share => share.Quantity)];
        }

        Assert.Equal([6_000m, 4_000m], sources.Select(share => share.Quantity));
        var invoice = await FinalizePhysicalClosureInvoice(run, draft, sources, price);
        await AdmitAndAllocateClosureInvoice(run, invoice, leaveSecondOpen: false);
        using var closed = await client.SendAsync(Close($"{SalesEndpoints.DraftsPath}/{draft.Id:D}/close", "two-shipments-close",
            draft.Version.ToString(CultureInfo.InvariantCulture)));
        Assert.True(closed.StatusCode == HttpStatusCode.OK, await closed.Content.ReadAsStringAsync());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftUserClosures WHERE CompanyId=@company AND DraftId=@id",
            ("@company", CompanyA), ("@id", draft.Id)));
    }
}
