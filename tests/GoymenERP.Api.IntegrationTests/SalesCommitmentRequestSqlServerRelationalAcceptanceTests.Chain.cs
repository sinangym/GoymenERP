using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The request → order → shipment → close chain on the REAL host and a REAL SQL Server: a Cari customer
/// created through its route; an approved 1 000 kg order (Sales store); a 1 000 kg bağlantı recorded and bound through the Sales
/// routes; a 1 000 kg shipment request through the Sales route; the Logistics approved-lines read offering that request; a 600 kg loading
/// instruction created through the Logistics route for that request (the real Sales line and request ports); 600 kg loaded and
/// definitely shipped (Logistics store, the risk gate is not part of this chain); the Sales request view answers 600 shipped / 400
/// open; the order is force-closed through its route and the share keeps the shipped 600 kg — 400 kg go back in the same commit; the
/// same 400 kg are bound to another order at once. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Chain_1000_kg_request_600_shipped_close_releases_400_and_the_400_bind_to_another_order_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (party, account) = await ChainCustomerAsync(run);
        await GrantAsync(run, TestUsers.CompanyA, Company,
            SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.OrdersDeliveryScheduleWrite,
            SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersForceClose,
            LogisticsPermissionManifestV1.InstructionsCreate, LogisticsPermissionManifestV1.InstructionsRead, ErpPermissions.CounterpartyPartiesRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);

        var draft = await run.ApprovedDraftAsync("chain", party, account, "1000");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await ActiveContractAsync(run, party, account, "chain");
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";
        await ChainOkAsync(client, Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"2000\"}}", "chain-record"), HttpStatusCode.Created);
        await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line:D}\",\"quantity\":\"1000\"}}", "chain-bind"));

        // 1 000 kg shipment request through the Sales route.
        var requested = await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/lines/{line:D}/shipment-requests",
            $"{{\"expectedVersion\":\"0\",\"quantity\":\"1000\",\"requestedDate\":\"{Day:yyyy-MM-dd}\"}}", "chain-request"));
        var requestLine = requested.RootElement.TryGetProperty("line", out var wrapped) ? wrapped : requested.RootElement;
        var requestId = requestLine.GetProperty("requests")[0].GetProperty("requestId").GetGuid();

        // Logistics offers the request on the approved line, then opens a line for it (the real Sales ports answer).
        using (var lines = await client.GetAsync("/api/v1/logistics/loading-instructions/approved-order-lines"))
        {
            var body = await lines.Content.ReadAsStringAsync();
            Assert.True(lines.StatusCode == HttpStatusCode.OK, body);
            var item = JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray()
                .Single(candidate => candidate.GetProperty("lineId").GetGuid() == line);
            var open = Assert.Single(item.GetProperty("openShipmentRequests").EnumerateArray());
            Assert.Equal((requestId, "1000"), (open.GetProperty("requestId").GetGuid(), open.GetProperty("openQuantity").GetString()));
        }

        var instructionLine = Guid.NewGuid();
        var created = await ChainOkAsync(client, Post("/api/v1/logistics/loading-instructions",
            $"{{\"customerPartyId\":\"{party:D}\",\"companyAccountId\":\"{account:D}\",\"effectiveOn\":\"{Day:yyyy-MM-dd}\",\"lines\":[{{"
            + $"\"lineId\":\"{instructionLine:D}\",\"sourceOrderId\":\"{draft.Id:D}\",\"sourceOrderLineId\":\"{line:D}\",\"unitId\":\"{KgUnit:D}\","
            + $"\"quantity\":\"600\",\"salesShipmentRequestId\":\"{requestId:D}\"}}]}}", "chain-instruction"), HttpStatusCode.Created);
        var detail = created.RootElement.TryGetProperty("detail", out var wrappedDetail) ? wrappedDetail : created.RootElement;
        var instructionId = detail.GetProperty("instruction").GetProperty("id").GetGuid();
        Assert.Equal(requestId, detail.GetProperty("lines")[0].GetProperty("salesShipmentRequestId").GetGuid());

        // 600 kg loaded and definitely shipped (Logistics store).
        await ChainLoadAndShipAsync(run, instructionId, instructionLine, 600m);

        using (var view = await client.GetAsync($"/api/v1/sales/drafts/{draft.Id:D}/shipment-requests"))
        {
            var body = await view.Content.ReadAsStringAsync();
            Assert.True(view.StatusCode == HttpStatusCode.OK, body);
            var ledger = Assert.Single(JsonDocument.Parse(body).RootElement.GetProperty("lines").EnumerateArray());
            var request = Assert.Single(ledger.GetProperty("requests").EnumerateArray());
            Assert.Equal(("600", "400", false), (request.GetProperty("shippedQuantity").GetString(), request.GetProperty("openQuantity").GetString(),
                ledger.GetProperty("hasUnlinkedLegacyShipment").GetBoolean()));
        }

        // Force-close through the route: the share keeps the shipped 600 kg, 400 kg go back in the same commit.
        string token;
        using (var impact = await client.GetAsync($"/api/v1/sales/drafts/{draft.Id:D}/force-close-impact"))
        {
            var body = await impact.Content.ReadAsStringAsync();
            Assert.True(impact.StatusCode == HttpStatusCode.OK, body);
            var preview = JsonDocument.Parse(body).RootElement;
            Assert.True(preview.GetProperty("closable").GetBoolean(), body);
            token = preview.GetProperty("impactToken").GetString()!;
        }

        var current = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[Drafts] WHERE [Id] = @d", ("@d", draft.Id));
        await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/force-close",
            $"{{\"expectedVersion\":\"{current}\",\"reason\":\"SENTETIK kalan istenmiyor\",\"impactToken\":\"{token}\"}}", "chain-close"));
        Assert.Equal(600m, await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)));
        Assert.Equal(600m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));

        // The same 400 kg (plus the rest of the bağlantı) bind to another order of the customer at once.
        var other = await run.ApprovedDraftAsync("chain-other", party, account, "1400");
        var otherLine = Assert.Single(other.Lines).Id;
        var version = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
        await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"{version}\",\"orderId\":\"{other.Id:D}\",\"orderLineId\":\"{otherLine:D}\",\"quantity\":\"1400\"}}",
            "chain-rebind"));
        Assert.Equal(2000m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));
    }

    private static async Task<JsonDocument> ChainOkAsync(HttpClient client, HttpRequestMessage request, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using (request)
        {
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"{request.RequestUri}: {(int)response.StatusCode} {body}");
            return JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        }
    }

    /// <summary>A Cari customer of company A created through its route (the creator's company account comes with it).</summary>
    private static async Task<(Guid Party, Guid Account)> ChainCustomerAsync(Run run)
    {
        using var client = run.Factory.CreateClientFor(TestUsers.GroupAdmin, Company);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        client.DefaultRequestHeaders.Add("Idempotency-Key", $"chain-cari-{Guid.NewGuid():N}");
        client.DefaultRequestHeaders.Remove("X-Correlation-Id");
        client.DefaultRequestHeaders.Add("X-Correlation-Id", $"chain-cari-{Guid.NewGuid():N}");
        using var response = await client.PostAsJsonAsync("/api/v1/counterparties",
            new GoymenERP.Modules.Counterparty.Application.Contracts.CreateCounterparty(
                GoymenERP.Modules.Counterparty.Domain.Parties.PartyKind.LegalEntity, "SENTETIK Zincir Müşteri A.Ş.", null,
                GoymenERP.Modules.Counterparty.Domain.Accounts.PartyRole.Customer));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        var root = JsonDocument.Parse(body).RootElement;
        var account = root.GetProperty("companyAccounts").EnumerateArray().Single(item => item.GetProperty("companyId").GetGuid() == Company);
        return (root.GetProperty("id").GetGuid(), account.GetProperty("id").GetGuid());
    }

    private static async Task ChainLoadAndShipAsync(Run run, Guid instructionId, Guid lineId, decimal quantity)
    {
        using var scope = run.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(Company);
        var store = scope.ServiceProvider.GetRequiredService<ILogisticsInstructionStore>();
        var stored = (await store.FindInstructionAsync(instructionId))!.Instruction;
        var issued = (await store.MutateInstructionAsync(LogisticsEnvelope("chain-issue"), Hash("chain-issue"), LogisticsCommands.IssueV1,
            instructionId, (instruction, now) => instruction.Issue(stored.Version, now), A11RaceIssued))!.Instruction.Instruction;
        var loaded = (await store.MutateInstructionAsync(LogisticsEnvelope("chain-load"), Hash("chain-load"), LogisticsCommands.RecordLoadV1,
            instructionId, (instruction, now) => instruction.RecordLoad(issued.Version, Guid.NewGuid(), lineId, Kg(quantity),
                GoymenERP.Modules.Logistics.Domain.Loading.MeasurementKind.Measured, now), A11RaceLoaded))!.Instruction.Instruction;
        await store.MutateInstructionAsync(LogisticsEnvelope("chain-ship"), Hash("chain-ship"), LogisticsCommands.RecordShipmentV1, instructionId,
            (instruction, now) => instruction.MarkShipped(loaded.Version, Guid.NewGuid(), lineId, Kg(quantity), now), A11RaceShipped);
    }
}
