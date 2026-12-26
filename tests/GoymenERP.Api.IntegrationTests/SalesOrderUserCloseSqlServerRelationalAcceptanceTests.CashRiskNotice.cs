using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Decision 1A on real SQL through the real host: a cash customer's order is told "ödeme sevkte kontrol edilir" by the risk check
/// (an information-only reason; the result is the calculator's) and a new risk exception request for it is an unrecorded 409; a
/// credit customer's order reads and requests exactly as before. The terms are Finance's real working-terms record.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_gate_a_cash_customer_order_reads_the_payment_at_shipment_notice_and_a_new_risk_exception_is_refused_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var cash = await CashOrder(run, party, account, "12000", "25", "cash-notice");
        var (creditParty, creditAccount) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, creditParty, creditAccount, cash: false);
        var credit = await CashOrder(run, creditParty, creditAccount, "12000", "25", "credit-notice");
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
            SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersRiskExceptionRequest);
        using var client = run.Client(subject, CompanyA);

        var cashCheck = await run.JsonAsync(client, $"{SalesEndpoints.DraftsPath}/{cash.Id:D}/risk-check");
        Assert.Contains(Reasons(cashCheck), reason => reason == ("Check", SalesDraftRiskNoticeCodesV1.CashPaymentCheckedAtShipment));
        var creditCheck = await run.JsonAsync(client, $"{SalesEndpoints.DraftsPath}/{credit.Id:D}/risk-check");
        Assert.DoesNotContain(Reasons(creditCheck), reason => reason.Code == SalesDraftRiskNoticeCodesV1.CashPaymentCheckedAtShipment);

        var exceptionsBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentRiskExceptions");
        using (var refused = await client.SendAsync(RiskExceptionRequest(cash.Id, "cash-notice-exception")))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(SalesRiskExceptionProblemCodesV1.CashCustomer, problem.GetProperty("code").GetString());
        }

        Assert.Equal(exceptionsBefore, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentRiskExceptions"));
        using (var accepted = await client.SendAsync(RiskExceptionRequest(credit.Id, "credit-notice-exception")))
        {
            Assert.NotEqual(SalesRiskExceptionProblemCodesV1.CashCustomer,
                accepted.IsSuccessStatusCode ? null : JsonDocument.Parse(await accepted.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        }
    }

    private static List<(string Component, string Code)> Reasons(JsonElement check) =>
        [.. check.GetProperty("reasons").EnumerateArray()
            .Select(reason => (reason.GetProperty("component").GetString()!, reason.GetProperty("code").GetString()!))];

    private static HttpRequestMessage RiskExceptionRequest(Guid orderId, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{SalesEndpoints.DraftsPath}/{orderId:D}/risk-exceptions")
        {
            Content = new StringContent(JsonSerializer.Serialize(new RequestSalesRiskExceptionRequest(Guid.NewGuid(), "SENTETIK peşin"),
                SalesDraftJson.Options), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"SENTETIK-{Guid.NewGuid():N}");
        return request;
    }
}
