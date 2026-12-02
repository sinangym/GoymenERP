using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingIncomingInvoicesHttpAcceptanceTests
{
    [Fact]
    public async Task Unordered_service_routes_use_native_Match_and_lossless_durable_control_selection()
    {
        var owner = new IncomingInvoiceHttpOwner { Replay = true }; using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        var path = PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}";
        using var options = await client.GetAsync(path + "/unordered-service-match-options?expectedVersion=9007199254740993&pageIndex=0");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode); AssertPrivateNoStore(options); Assert.Null(owner.Metadata);
        var page = JsonDocument.Parse(await options.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("9007199254740993", page.GetProperty("invoiceVersion").GetString());
        Assert.Equal("9007199254740993.123456", page.GetProperty("items")[0].GetProperty("availableQuantity").GetString());
        var control = page.GetProperty("items")[0].GetProperty("controlId").GetGuid(); var line = Guid.NewGuid();
        using var response = await client.SendAsync(Post(path + "/unordered-service-matching", "service-native-replay",
            JsonSerializer.Serialize(new { expectedVersion = "9007199254740993", selections = new[] { new { invoiceLineId = line, controlId = control, quantity = "1.25" } } })));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal("1.25", Assert.Single(owner.ServiceSelection!.Selections).Quantity);
        Assert.Equal("service-native-replay", owner.Metadata!.IdempotencyKey);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
        foreach (var suffix in new[] { "/{id:guid}/unordered-service-match-options", "/{id:guid}/unordered-service-matching" })
        {
            var endpoint = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(x => x.Endpoints).OfType<RouteEndpoint>(),
                x => x.RoutePattern.RawText == PurchaseIncomingInvoiceWireV1.Path + suffix);
            Assert.Equal([PurchaseIncomingInvoicePermissionNamesV1.Match], endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Where(x => !string.IsNullOrEmpty(x.Policy)).Select(x => x.Policy!).ToArray());
        }
    }

    [Theory]
    [InlineData("unknown")] [InlineData("duplicate")] [InlineData("quantity")] [InlineData("missing")]
    [InlineData("metadata")] [InlineData("media")] [InlineData("query")]
    public async Task Unordered_service_match_rejects_untrusted_transport_before_native_owner(string fault)
    {
        var owner = new IncomingInvoiceHttpOwner(); using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        var body = JsonSerializer.Serialize(new { expectedVersion = "1", selections = new[] { new { invoiceLineId = Guid.NewGuid(), controlId = Guid.NewGuid(), quantity = "1" } } });
        if (fault == "unknown") body = body[..^1] + ",\"approved\":true}";
        if (fault == "duplicate") body = body[..^1] + ",\"expectedVersion\":\"2\"}";
        if (fault == "quantity") body = body.Replace("\"quantity\":\"1\"", "\"quantity\":\"01\"", StringComparison.Ordinal);
        if (fault == "missing") body = "{}";
        using var request = Post(PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}/unordered-service-matching" + (fault == "query" ? "?companyId=foreign" : ""),
            "service-shape", body, fault == "media" ? "text/plain" : "application/json");
        if (fault == "metadata") request.Headers.Remove("Idempotency-Key");
        using var response = await client.SendAsync(request);
        Assert.Equal(fault == "media" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(owner.ServiceSelection); Assert.Null(owner.Metadata);
    }

    private sealed partial class IncomingInvoiceHttpOwner
    {
        public PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1? ServiceSelection { get; private set; }
        public Task<PurchaseUnorderedServiceInvoiceMatchOptionsV1> ReadUnorderedServiceMatchOptionsAsync(Guid id, string expectedVersion,
            int pageIndex = 0, CancellationToken token = default) => Task.FromResult(new PurchaseUnorderedServiceInvoiceMatchOptionsV1(id, expectedVersion, pageIndex, false,
                [new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "1", Guid.NewGuid(), "7", Guid.NewGuid(), Guid.NewGuid(), "9007199254740993", 6,
                    "9007199254740993.123456", "9007199254740993.123456", [Guid.NewGuid()])]));
        public Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedServicesAsync(Guid id, PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken token = default)
        { Assert.Equal(Id, id); ServiceSelection = request; return Answer(request.ExpectedVersion, metadata); }
    }
}
