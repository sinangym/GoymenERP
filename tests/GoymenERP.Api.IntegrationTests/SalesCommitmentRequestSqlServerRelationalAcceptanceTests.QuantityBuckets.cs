using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-049 on the REAL host and a REAL SQL Server: a 100 kg bağlantı, 20 kg
/// bound to an order line of 30, 8 kg requested, an 8 kg loading instruction for that request, 5 kg loaded and definitely shipped →
/// the bağlantı answers 80 / 12 / 3 / 5 (excess 0) and the order line 0 / 22 / 3 / 5 (no bağlantı on a line: nothing undetermined).
/// The share raised 20 → 22 takes only 2 kg (78 / 14 / 3 / 5); the request's remainder withdrawn → nothing open (78 / 17 / 0 / 5).
/// The numbers come from the server; the screen recomputes nothing. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG_049_the_bagalanti_and_its_order_line_answer_80_12_3_5_and_a_raised_share_and_a_withdrawn_request_move_only_their_buckets_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (party, account) = await ChainCustomerAsync(run);
        await GrantAsync(run, TestUsers.CompanyA, Company,
            SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.OrdersDeliveryScheduleWrite,
            SalesPermissionManifestV1.DraftsRead,
            LogisticsPermissionManifestV1.InstructionsCreate, LogisticsPermissionManifestV1.InstructionsRead, ErpPermissions.CounterpartyPartiesRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);

        var draft = await run.ApprovedDraftAsync("ag049", party, account, "30");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await ActiveContractAsync(run, party, account, "ag049");
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";
        await ChainOkAsync(client, Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"100\"}}", "ag049-record"), HttpStatusCode.Created);
        var bound = await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line:D}\",\"quantity\":\"20\"}}", "ag049-bind"));
        var allocationId = Commitment(bound).GetProperty("allocations")[0].GetProperty("allocationId").GetGuid();

        var requested = await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/lines/{line:D}/shipment-requests",
            $"{{\"expectedVersion\":\"0\",\"quantity\":\"8\",\"requestedDate\":\"{Day:yyyy-MM-dd}\"}}", "ag049-request"));
        var requestLine = requested.RootElement.TryGetProperty("line", out var wrapped) ? wrapped : requested.RootElement;
        var requestId = requestLine.GetProperty("requests")[0].GetProperty("requestId").GetGuid();

        var instructionLine = Guid.NewGuid();
        var created = await ChainOkAsync(client, Post("/api/v1/logistics/loading-instructions",
            $"{{\"customerPartyId\":\"{party:D}\",\"companyAccountId\":\"{account:D}\",\"effectiveOn\":\"{Day:yyyy-MM-dd}\",\"lines\":[{{"
            + $"\"lineId\":\"{instructionLine:D}\",\"sourceOrderId\":\"{draft.Id:D}\",\"sourceOrderLineId\":\"{line:D}\",\"unitId\":\"{KgUnit:D}\","
            + $"\"quantity\":\"8\",\"salesShipmentRequestId\":\"{requestId:D}\"}}]}}", "ag049-instruction"), HttpStatusCode.Created);
        var detail = created.RootElement.TryGetProperty("detail", out var wrappedDetail) ? wrappedDetail : created.RootElement;
        await ChainLoadAndShipAsync(run, detail.GetProperty("instruction").GetProperty("id").GetGuid(), instructionLine, 5m);

        Assert.Equal(new SalesQuantityBucketsV1("80", "12", "3", "5", "0", "0", "5", "95", "0", "5", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal((line, new SalesQuantityBucketsV1("0", "22", "3", "5", "0", "0", "5", "25")), await OrderLineBucketsAsync(client, draft.Id));

        // The share raised 20 → 22: only 2 kg leave "ürünü belirlenmemiş".
        var version = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
        await ChainOkAsync(client, Post($"{commitmentPath}/allocations/{allocationId:D}/revisions",
            $"{{\"expectedVersion\":\"{version}\",\"quantity\":\"22\",\"reason\":\"SENTETIK ürün belirlendi\"}}", "ag049-raise"));
        Assert.Equal(new SalesQuantityBucketsV1("78", "14", "3", "5", "0", "0", "5", "95", "0", "5", "0"), await BagalantiBucketsAsync(client, commitmentPath));

        // The request's remainder withdrawn: nothing stays open; the 3 kg go back to "sevki istenmemiş".
        var ledgerVersion = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ShipmentRequestLedgers] WHERE [OrderLineId] = @l", ("@l", line));
        await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/lines/{line:D}/shipment-requests/{requestId:D}/remainder-withdrawal",
            $"{{\"expectedVersion\":\"{ledgerVersion}\",\"reason\":\"SENTETIK kalan istenmiyor\"}}", "ag049-withdraw"));
        Assert.Equal(new SalesQuantityBucketsV1("78", "17", "0", "5", "0", "0", "5", "95", "0", "5", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal((line, new SalesQuantityBucketsV1("0", "25", "0", "5", "0", "0", "5", "25")), await OrderLineBucketsAsync(client, draft.Id));
    }

    /// <summary>
    /// inceleme: 25 of a line of 30 is requested first, then the line is bound with a share of 20 (binding does not look at
    /// the open request). Nothing is shipped, so nothing is "fazla sevk"; the 5 the share does not cover are a request beyond it.
    /// </summary>
    [SqlServerFact]
    public async Task AG_049_a_request_of_25_before_a_share_of_20_is_5_requested_beyond_the_share_and_never_over_shipped_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (party, account) = await ChainCustomerAsync(run);
        await GrantAsync(run, TestUsers.CompanyA, Company,
            SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead,
            SalesPermissionManifestV1.OrdersDeliveryScheduleWrite, SalesPermissionManifestV1.DraftsRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);

        var draft = await run.ApprovedDraftAsync("ag049b", party, account, "30");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await ActiveContractAsync(run, party, account, "ag049b");
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";
        await ChainOkAsync(client, Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"100\"}}", "ag049b-record"), HttpStatusCode.Created);
        await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/lines/{line:D}/shipment-requests",
            $"{{\"expectedVersion\":\"0\",\"quantity\":\"25\",\"requestedDate\":\"{Day:yyyy-MM-dd}\"}}", "ag049b-request"));
        await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line:D}\",\"quantity\":\"20\"}}", "ag049b-bind"));

        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "25", "0", "0", "5", "0", "100", "0", "0", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal((line, new SalesQuantityBucketsV1("0", "5", "25", "0", "0", "0", "0", "30")), await OrderLineBucketsAsync(client, draft.Id));
    }

    /// <summary>
    /// SAT-D561 through the REAL shipment and cancellation paths with real stock rows: 100 bağlantı, share 20 on a line of 30,
    /// 25 shipped (20 + 5) → 20 counted, 5 over, 80 left. The 5 bound later (share 25) → 75 left with no new shipment, stock movement or
    /// invoice. The 5-shipment cancelled → the physical total goes to 20, the share stays 25: 20 counted, 80 left.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D561_25_shipped_on_a_share_of_20_counts_20_and_the_5_bound_later_need_no_second_shipment_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (party, account) = await ChainCustomerAsync(run);
        await GrantAsync(run, A11RaceShipper, Company,
            SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersDeliveryScheduleWrite, ErpPermissions.LogisticsShipmentsRecord, ErpPermissions.InventoryPhysicalAllocationWrite,
            LogisticsPermissionManifestV1.InstructionsRead, LogisticsPermissionManifestV1.ShipmentCancellationsRequest);
        await GrantAsync(run, TestUsers.CompanyAViewer, Company, LogisticsPermissionManifestV1.InstructionsRead,
            LogisticsPermissionManifestV1.ShipmentCancellationsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = A11RaceHost(run);
        using var client = A11RaceClient(host);

        var draft = await run.ApprovedDraftAsync("satd561", party, account, "30");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await ActiveContractAsync(run, party, account, "satd561");
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";
        await ChainOkAsync(client, Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"100\"}}", "satd561-record"), HttpStatusCode.Created);
        var bound = await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line:D}\",\"quantity\":\"20\"}}", "satd561-bind"));
        var allocationId = Commitment(bound).GetProperty("allocations")[0].GetProperty("allocationId").GetGuid();

        var stock = await A11RaceStockAsync(run, draft, line, "SATD561", 25m);
        await A11RaceOkAsync(await A11RaceShipAsync(run, client, stock, 20m, "satd561-ship-20"));
        await A11RaceOkAsync(await A11RaceShipAsync(run, client, stock, 5m, "satd561-ship-5"));
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "0", "20", "5", "0", "25", "80", "0", "25", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal((line, new SalesQuantityBucketsV1("0", "5", "0", "25", "0", "0", "25", "5")), await OrderLineBucketsAsync(client, draft.Id));

        async Task<(int Shipments, int Movements, decimal Stock, int Invoices)> PhysicalAsync() => (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [logistics].[LoadingShares] WHERE [Kind] = 2"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [inventory].[Movements]"),
            await run.ScalarAsync<decimal>("SELECT SUM([QuantityKg]) FROM [inventory].[Balances]"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[Invoices]"));
        var physical = await PhysicalAsync();
        Assert.Equal((2, 2, 0), (physical.Shipments, physical.Movements, physical.Invoices));

        // The 5 bound later: only the share moves.
        var version = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
        await ChainOkAsync(client, Post($"{commitmentPath}/allocations/{allocationId:D}/revisions",
            $"{{\"expectedVersion\":\"{version}\",\"quantity\":\"25\",\"reason\":\"SENTETIK fazla bağlandı\"}}", "satd561-raise"));
        Assert.Equal(new SalesQuantityBucketsV1("75", "0", "0", "25", "0", "0", "25", "75", "0", "25", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal(physical, await PhysicalAsync());

        // The 5-shipment cancelled by another person once the goods are back: the physical total moves, the share does not.
        var shipment = await run.ScalarAsync<Guid>("SELECT [ShareId] FROM [logistics].[LoadingShares] WHERE [Kind] = 2 AND [Quantity] = 5");
        var instructionVersion = await run.ScalarAsync<long>("SELECT [Version] FROM [logistics].[LoadingInstructions] WHERE [Id] = @i", ("@i", stock.InstructionId));
        var cancellation = Guid.NewGuid();
        await ChainOkAsync(client, Post($"{LogisticsShipmentCancellationEndpoints.Path}/{stock.InstructionId:D}",
            JsonSerializer.Serialize(new RequestShipmentCancellationV1(cancellation, shipment, $"{instructionVersion}", "SENTETIK iptal"), LogisticsJson.Options),
            "satd561-cancel"));
        using var decider = host.CreateClient();
        decider.DefaultRequestHeaders.Add("X-Development-User", TestUsers.CompanyAViewer);
        decider.DefaultRequestHeaders.Add("X-Company-Id", Company.ToString("D"));
        await ChainOkAsync(decider, Post($"{LogisticsShipmentCancellationEndpoints.Path}/{cancellation:D}/approve",
            JsonSerializer.Serialize(new ApproveShipmentCancellationV1("1", Guid.NewGuid(),
                new ShipmentReturnEvidenceV1(DateOnly.FromDateTime(DateTime.UtcNow), "SENTETIK-GIRIS-1")), LogisticsJson.Options), "satd561-cancel-ok"));
        Assert.Equal(new SalesQuantityBucketsV1("75", "5", "0", "20", "0", "0", "20", "80", "0", "20", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal(25m, await AllocatedAsync(run, contractId));
    }

    /// <summary>
    /// SAT-D561 returns through the REAL shipment, delivery, return and share paths: 25 shipped and bound
    /// (share 25), 5 come back. While the return only waits it counts nowhere; accepted, 25 shipped / 5 returned / 20 with the customer are
    /// shown, 75 stays left and "5 waits for a correction". The share cannot go below what the customer holds (19 refused); released to 20
    /// with a reason → 80 left, nothing waits. The share changes write no shipment, stock movement or invoice.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D561_an_accepted_return_waits_for_an_authorised_release_of_the_share_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (party, account) = await ChainCustomerAsync(run);
        await GrantAsync(run, A11RaceShipper, Company,
            SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead, ErpPermissions.LogisticsShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite, LogisticsPermissionManifestV1.DeliveriesRecord, LogisticsPermissionManifestV1.CustomerReturnsRequest);
        await GrantAsync(run, TestUsers.CompanyAViewer, Company, LogisticsPermissionManifestV1.CustomerReturnsDecision, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var host = A11RaceHost(run);
        using var client = A11RaceClient(host);
        using var decider = host.CreateClient();
        decider.DefaultRequestHeaders.Add("X-Development-User", TestUsers.CompanyAViewer);
        decider.DefaultRequestHeaders.Add("X-Company-Id", Company.ToString("D"));

        var draft = await run.ApprovedDraftAsync("satd561r", party, account, "30");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await ActiveContractAsync(run, party, account, "satd561r");
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";
        await ChainOkAsync(client, Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"100\"}}", "satd561r-record"), HttpStatusCode.Created);
        var bound = await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line:D}\",\"quantity\":\"25\"}}", "satd561r-bind"));
        var allocationId = Commitment(bound).GetProperty("allocations")[0].GetProperty("allocationId").GetGuid();
        var stock = await A11RaceStockAsync(run, draft, line, "SATD561R", 25m);
        await A11RaceOkAsync(await A11RaceShipAsync(run, client, stock, 25m, "satd561r-ship"));

        var instructionLine = $"{LogisticsEndpoints.InstructionsPath}/{stock.InstructionId:D}/lines/{stock.InstructionLineId:D}";
        async Task<string> InstructionVersionAsync() => (await run.ScalarAsync<long>("SELECT [Version] FROM [logistics].[LoadingInstructions] WHERE [Id] = @i",
            ("@i", stock.InstructionId))).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var shipment = await run.ScalarAsync<Guid>("SELECT [ShareId] FROM [logistics].[LoadingShares] WHERE [Kind] = 2");
        var delivery = Guid.NewGuid();
        await ChainOkAsync(client, Post($"{instructionLine}/deliveries", JsonSerializer.Serialize(new RecordDeliveryRequest(await InstructionVersionAsync(),
            delivery, shipment, "25", A11RaceT0.AddMinutes(11)), LogisticsJson.Options), "satd561r-deliver"));
        var returned = Guid.NewGuid();
        await ChainOkAsync(client, Post($"/api/v1/logistics/instructions/{stock.InstructionId:D}/lines/{stock.InstructionLineId:D}/customer-returns", JsonSerializer.Serialize(new RequestCustomerReturnV1(returned, delivery,
            await InstructionVersionAsync(), "5", "SENTETIK iade", A11RaceT0.AddMinutes(12)), LogisticsJson.Options), "satd561r-return"), HttpStatusCode.Created);

        // The return only waits: it counts nowhere, and the share does not go below the 25 shipped.
        var full = new SalesQuantityBucketsV1("75", "0", "0", "25", "0", "0", "25", "75", "0", "25", "0");
        Assert.Equal(full, await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await ReviseShareAsync("20", "satd561r-early"));

        await ChainOkAsync(decider, Post($"/api/v1/logistics/customer-returns/{returned:D}/approve",
            JsonSerializer.Serialize(new ApproveCustomerReturnV1("1", Guid.NewGuid()), LogisticsJson.Options), "satd561r-return-ok"));
        Assert.Equal(full with { Returned = "5", WithCustomer = "20", ShareCorrectionWaiting = "5" }, await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal(25m, await AllocatedAsync(run, contractId));

        async Task<(int, int, decimal, int)> PhysicalAsync() => (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [logistics].[LoadingShares] WHERE [Kind] = 2"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [inventory].[Movements]"),
            await run.ScalarAsync<decimal>("SELECT SUM([QuantityKg]) FROM [inventory].[Balances]"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[Invoices]"));
        var physical = await PhysicalAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await ReviseShareAsync("19", "satd561r-below"));
        // Without a reason nothing is released; an empty one is no reason either.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await ReviseShareAsync("20", "satd561r-silent", null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await ReviseShareAsync("20", "satd561r-blank", " "));
        Assert.Equal(25m, await AllocatedAsync(run, contractId));
        Assert.Equal(HttpStatusCode.OK, await ReviseShareAsync("20", "satd561r-release"));
        Assert.Equal(new SalesQuantityBucketsV1("80", "0", "0", "20", "5", "0", "25", "80", "5", "20", "0"), await BagalantiBucketsAsync(client, commitmentPath));
        Assert.Equal(physical, await PhysicalAsync());
        Assert.Equal("SENTETIK iade düzeltmesi", await run.ScalarAsync<string>(LastRevision("[Reason]"), ("@l", line)));

        async Task<HttpStatusCode> ReviseShareAsync(string quantity, string key, string? reason = "SENTETIK iade düzeltmesi")
        {
            var version = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
            using var request = Post($"{commitmentPath}/allocations/{allocationId:D}/revisions",
                $"{{\"expectedVersion\":\"{version}\",\"quantity\":\"{quantity}\",\"reason\":{JsonSerializer.Serialize(reason)}}}", key);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }
    }

    private static JsonElement Commitment(JsonDocument document) =>
        document.RootElement.TryGetProperty("commitment", out var inner) ? inner : document.RootElement;

    private static SalesQuantityBucketsV1 Buckets(JsonElement buckets) => buckets.Deserialize<SalesQuantityBucketsV1>(JsonSerializerOptions.Web)!;

    private static async Task<SalesQuantityBucketsV1> BagalantiBucketsAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return Buckets(JsonDocument.Parse(body).RootElement.GetProperty("quantityBuckets"));
    }

    private static async Task<(Guid, SalesQuantityBucketsV1)> OrderLineBucketsAsync(HttpClient client, Guid orderId)
    {
        using var response = await client.GetAsync($"/api/v1/sales/drafts/{orderId:D}/shipment-requests");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var item = Assert.Single(JsonDocument.Parse(body).RootElement.GetProperty("quantityBuckets").EnumerateArray());
        return (item.GetProperty("orderLineId").GetGuid(), Buckets(item.GetProperty("buckets")));
    }
}
