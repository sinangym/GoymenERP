using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Today's way out on the REAL host and a REAL SQL Server: a 1 000 kg request, a 1 000 kg
/// loading instruction for it, 600 kg loaded and shipped; the customer does not want the remaining 400 kg. Through the existing
/// routes: the request's not-yet-shipped remainder is withdrawn (1 000 → 600), the order line's remainder is cancelled by one person
/// and approved by another — the line goes to 600 and the bound share goes 1 000 → 600 in the same commit; the released 400 kg bind
/// to another order. The order stays open: the 1 000 kg instruction with 600 shipped is still an open loading, so the force-close
/// preview is not closable ("talimat kalanı kapatılamıyor" — the Q-25 gap). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Chain_400_not_wanted_withdraw_and_cancel_the_remainder_release_400_but_the_order_stays_open_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (party, account) = await ChainCustomerAsync(run);
        await GrantAsync(run, TestUsers.CompanyA, Company,
            SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.OrdersDeliveryScheduleWrite,
            SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersForceClose, SalesPermissionManifestV1.OrdersQuantityWrite,
            LogisticsPermissionManifestV1.InstructionsCreate, LogisticsPermissionManifestV1.InstructionsRead, ErpPermissions.CounterpartyPartiesRead);
        await GrantAsync(run, TestUsers.CompanyAViewer, Company, SalesPermissionManifestV1.OrdersApprove, SalesPermissionManifestV1.DraftsRead);
        using var client = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
        using var approver = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, Company);

        var draft = await run.ApprovedDraftAsync("chain-r", party, account, "1000");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await ActiveContractAsync(run, party, account, "chain-r");
        var commitmentPath = $"/api/v1/sales/contracts/{contractId:D}/commitment";
        await ChainOkAsync(client, Post(commitmentPath, $"{{\"unitId\":\"{KgUnit:D}\",\"quantity\":\"2000\"}}", "chain-r-record"), HttpStatusCode.Created);
        await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{draft.Id:D}\",\"orderLineId\":\"{line:D}\",\"quantity\":\"1000\"}}", "chain-r-bind"));
        var requested = await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/lines/{line:D}/shipment-requests",
            $"{{\"expectedVersion\":\"0\",\"quantity\":\"1000\",\"requestedDate\":\"{Day:yyyy-MM-dd}\"}}", "chain-r-request"));
        var requestRoot = requested.RootElement.TryGetProperty("line", out var wrapped) ? wrapped : requested.RootElement;
        var requestId = requestRoot.GetProperty("requests")[0].GetProperty("requestId").GetGuid();

        var instructionLine = Guid.NewGuid();
        var created = await ChainOkAsync(client, Post("/api/v1/logistics/loading-instructions",
            $"{{\"customerPartyId\":\"{party:D}\",\"companyAccountId\":\"{account:D}\",\"effectiveOn\":\"{Day:yyyy-MM-dd}\",\"lines\":[{{"
            + $"\"lineId\":\"{instructionLine:D}\",\"sourceOrderId\":\"{draft.Id:D}\",\"sourceOrderLineId\":\"{line:D}\",\"unitId\":\"{KgUnit:D}\","
            + $"\"quantity\":\"1000\",\"salesShipmentRequestId\":\"{requestId:D}\"}}]}}", "chain-r-instruction"), HttpStatusCode.Created);
        var detail = created.RootElement.TryGetProperty("detail", out var wrappedDetail) ? wrappedDetail : created.RootElement;
        await ChainLoadAndShipAsync(run, detail.GetProperty("instruction").GetProperty("id").GetGuid(), instructionLine, 600m);

        // 1) The request's not-yet-shipped 400 kg are withdrawn.
        await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/lines/{line:D}/shipment-requests/{requestId:D}/remainder-withdrawal",
            "{\"expectedVersion\":\"1\",\"reason\":\"SENTETIK müşteri kalanı istemiyor\"}", "chain-r-withdraw"));

        // 2) The line's remainder is cancelled by one person and approved by another; the share goes 1 000 → 600 in the same commit.
        var version = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[Drafts] WHERE [Id] = @d", ("@d", draft.Id));
        await ChainOkAsync(client, Post($"/api/v1/sales/drafts/{draft.Id:D}/remainder-changes",
            $"{{\"expectedVersion\":\"{version}\",\"lineId\":\"{line:D}\",\"kind\":\"Cancel\",\"quantity\":null,\"reason\":\"SENTETIK kalan istenmiyor\"}}",
            "chain-r-remainder"));
        await ChainOkAsync(approver, Post($"/api/v1/sales/drafts/{draft.Id:D}/remainder-changes/1/approval",
            $"{{\"expectedVersion\":\"{version + 1}\"}}", "chain-r-remainder-approve"));
        Assert.Equal(600m, await run.ScalarAsync<decimal>("SELECT [Quantity] FROM [sales].[DraftLines] WHERE [LineId] = @l", ("@l", line)));
        Assert.Equal(600m, await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)));
        Assert.Equal(600m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));

        // 3) The released 400 kg (with the rest of the bağlantı) bind to another order at once.
        var other = await run.ApprovedDraftAsync("chain-r-other", party, account, "1400");
        var otherLine = Assert.Single(other.Lines).Id;
        var commitmentVersion = await run.ScalarAsync<long>(
            "SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
        await ChainOkAsync(client, Post(commitmentPath + "/allocations",
            $"{{\"expectedVersion\":\"{commitmentVersion}\",\"orderId\":\"{other.Id:D}\",\"orderLineId\":\"{otherLine:D}\",\"quantity\":\"1400\"}}",
            "chain-r-rebind"));
        Assert.Equal(2000m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));

        // 4) The order stays open: the instruction's 400 kg remainder cannot be closed today (Q-25), so the force-close preview blocks.
        using var impact = await client.GetAsync($"/api/v1/sales/drafts/{draft.Id:D}/force-close-impact");
        var body = await impact.Content.ReadAsStringAsync();
        Assert.True(impact.StatusCode == HttpStatusCode.OK, body);
        var preview = JsonDocument.Parse(body).RootElement;
        Assert.False(preview.GetProperty("closable").GetBoolean());
        Assert.Contains(preview.GetProperty("sources").EnumerateArray(), source =>
            source.GetProperty("source").GetString() == "logistics.loading-without-dispatch-note" && source.GetProperty("blocks").GetBoolean());
    }
}
