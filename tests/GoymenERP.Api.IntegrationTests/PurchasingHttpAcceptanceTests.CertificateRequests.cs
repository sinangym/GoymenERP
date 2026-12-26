using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D169 over HTTP. The browser's decoder test reads the file these host answers are compared with. SENTETIK.</summary>
public sealed partial class PurchasingHttpAcceptanceTests
{
    [Fact]
    public async Task The_certificate_a_line_asks_for_reaches_the_service_and_the_wire_and_another_code_is_refused_before_it()
    {
        var time = DateTimeOffset.Parse("2026-12-24T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var day = new DateOnly(2026, 12, 24);
        var order = new PurchaseOrderDetailView(
            new PurchaseOrderSummaryView(CertificateId(1), CompanyA, "Draft", "5", CertificateId(2), CertificateId(3), null, day, time, time, 4),
            [.. MaterialCertificateRequestsV1.All.Select((code, index) => new PurchaseOrderLineView(CertificateId(10 + index), index + 1, "General", null,
                code == MaterialCertificateRequestsV1.Type31 ? CertificateId(7) : null, CertificateId(4), "7", CertificateId(5), "6", "0", "6", "0", "6")
                { CertificateRequest = code, CertificateFromRequest = code == MaterialCertificateRequestsV1.Type31 })]);
        var request = new PurchaseRequestDetailView(
            new PurchaseRequestSummaryView(CertificateId(6), CompanyA, "Draft", "2", day, time, time, 1) { SourceKinds = ["Manual"] },
            [new PurchaseRequestLineView(CertificateId(7), 1, CertificateId(4), "7", CertificateId(5), "6") { CertificateRequest = MaterialCertificateRequestsV1.Type32 }]);
        var service = new StubService
        {
            CreateOrder = () => Task.FromResult(new PurchaseOrderResponse(order, false, "SENTETIK-order")),
            CreateRequest = () => Task.FromResult(new PurchaseRequestResponse(request, false, "SENTETIK-request")),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        foreach (var code in new[] { "\"3.1\"", "\"type31\"", "\"\"", "3" })
        {
            var field = $",\"certificateRequest\":{code}";
            using var badRequest = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, "SENTETIK-cert-bad", RequestBody(field)));
            using var badOrder = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-cert-bad", WithCertificate(OrderBody(), code)));
            Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (badRequest.StatusCode, badOrder.StatusCode));
        }

        Assert.Equal(0, service.Calls);
        using var createdRequest = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, "SENTETIK-cert", RequestBody(",\"certificateRequest\":\"Type32\"")));
        using var createdOrder = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-cert", WithCertificate(OrderBody(), "\"Type31\"")));
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (createdRequest.StatusCode, createdOrder.StatusCode));
        Assert.Equal(MaterialCertificateRequestsV1.Type32, service.LastCreateRequest!.Lines[0].CertificateRequest);
        Assert.Equal(MaterialCertificateRequestsV1.Type31, service.LastCreateOrder!.Lines[0].CertificateRequest);

        var answer = new
        {
            order = await createdOrder.Content.ReadFromJsonAsync<JsonElement>(),
            request = await createdRequest.Content.ReadFromJsonAsync<JsonElement>(),
        };
        Assert.Equal(File.ReadAllText(CertificateHostExample()).ReplaceLineEndings("\n").TrimEnd('\n'),
            JsonSerializer.Serialize(answer, new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }));
    }

    private static string WithCertificate(string orderBody, string code) => orderBody.Replace("\"quantity\":\"6\"", $"\"quantity\":\"6\",\"certificateRequest\":{code}", StringComparison.Ordinal);

    private static Guid CertificateId(int value) => Guid.Parse($"16900000-0000-4000-8000-{value:D12}");

    private static string CertificateHostExample([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "frontend",
        "goymen-erp-web", "src", "purchasing", "examples", "line-certificate-host.json");
}
