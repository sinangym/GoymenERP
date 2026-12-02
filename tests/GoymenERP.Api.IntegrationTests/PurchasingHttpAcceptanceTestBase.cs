using System.Text;
using System.Text.Json;
using GoymenERP.Api.Errors;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The ids and wire helpers shared by the purchasing HTTP acceptance classes. The suite is split into several classes
/// because CI keeps a whole class in one bounded test process and xUnit runs one class's tests one after another; this
/// base holds no tests, so xUnit runs each derived class's tests exactly once.
/// </summary>
public abstract class PurchasingHttpAcceptanceTestBase
{
    private protected static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private protected static readonly Guid PurchaseOrderId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private protected static readonly Guid AcceptanceId = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private protected static readonly Guid PurchaseOrderLineId = Guid.Parse("30000000-0000-0000-0000-000000000003");
    private protected static readonly Guid ProductId = Guid.Parse("40000000-0000-0000-0000-000000000004");
    private protected static readonly Guid UnitId = Guid.Parse("50000000-0000-0000-0000-000000000005");

    private protected static string ReceiptPath(Guid orderId, Guid acceptanceId) =>
        $"{PurchasingApiV1.OrdersPath}/{orderId:D}/goods-receipts/{acceptanceId:D}";

    private protected static HttpRequestMessage Post(string path, string key, string json, string mediaType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, mediaType) };
        request.Headers.Add("Idempotency-Key", key);
        return request;
    }

    private protected static PurchaseOrderDetailView OrderDetail(Guid id, string status = "Draft", string version = "2") => new(
        new PurchaseOrderSummaryView(id, CompanyA, status, version, Guid.NewGuid(), Guid.NewGuid(), null, new DateOnly(2026, 9, 19), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1),
        [new PurchaseOrderLineView(Guid.NewGuid(), 1, "General", null, null, Guid.NewGuid(), "7", Guid.NewGuid(), "6", "0", "6", "0", "6")]);

    private protected static HttpClient CreateClient(WebApplicationFactory<Program> host)
        => CreateClient(host, TestUsers.CompanyA, CompanyA);

    private protected static HttpClient CreateClient(WebApplicationFactory<Program> host, string userId, Guid companyId)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", userId);
        client.DefaultRequestHeaders.Add("X-Company-Id", companyId.ToString("D"));
        client.DefaultRequestHeaders.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        return client;
    }

    private protected static void AssertPrivateNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private protected static void AssertSafePurchasingOwnerFailure(JsonElement body, int status)
    {
        Assert.DoesNotContain("SENTETIK-internal", body.GetRawText(), StringComparison.Ordinal);
        if (status == 403)
        {
            Assert.Equal(ErpProblemCodes.Forbidden, body.GetProperty("code").GetString());
            Assert.Equal("Bu işlem için gerekli yetkiye sahip değilsiniz.", body.GetProperty("detail").GetString());
        }
        else if (status == 503)
        {
            Assert.Equal(ErpProblemCodes.ServiceUnavailable, body.GetProperty("code").GetString());
            Assert.Equal("Lütfen daha sonra yeniden deneyin.", body.GetProperty("detail").GetString());
        }
        else Assert.False(body.TryGetProperty("detail", out _));
    }
}
