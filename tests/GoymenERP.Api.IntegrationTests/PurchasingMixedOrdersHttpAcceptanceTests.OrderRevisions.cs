using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D9: the public boundary of the order revision. The rules themselves are measured on real SQL.</summary>
public sealed partial class PurchasingMixedOrdersHttpAcceptanceTests
{
    [Fact]
    public async Task Order_revision_routes_bind_the_request_and_the_answer_is_the_text_the_screen_test_reads()
    {
        var owner = new OrderRevisionHttpOwner(); using var host = OrderRevisionHost(owner); using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{JointId(1):D}/revisions";
        using var response = await client.SendAsync(Post(path, "SENTETIK-key",
            $$$"""{"expectedVersion":"5","prices":[{"lineId":"{{{JointId(11):D}}}","price":{"unitPrice":"30","discountPercent":"2.5"}}],"reason":"SENTETIK","currencyId":"{{{JointId(60):D}}}","certificates":[{"lineId":"{{{JointId(11):D}}}","certificateRequest":"Type32"}],"exchangeRate":{"rate":"40.25","rateDate":"2026-12-05"}}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        var price = Assert.Single(owner.Asked!.Prices);
        Assert.Equal((JointId(1), "5", JointId(11), "30", "2.5", JointId(60), "SENTETIK-key"), (owner.Order, owner.Asked.ExpectedVersion, price.LineId,
            price.Price.UnitPrice, price.Price.DiscountPercent, owner.Asked.CurrencyId!.Value, owner.Metadata!.IdempotencyKey));
        Assert.Equal(("Type32", new("40.25", new(2026, 12, 5))), (owner.Asked.Certificates!.Single().CertificateRequest, owner.Asked.ExchangeRate));
        Assert.Equal(File.ReadAllText(HostExample().Replace("joint-closure", "order-revision", StringComparison.Ordinal)).ReplaceLineEndings("\n").TrimEnd('\n'),
            JsonSerializer.Serialize(await response.Content.ReadFromJsonAsync<JsonElement>(), new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }));

        using var decided = await client.SendAsync(Post($"{path}/{JointId(41):D}/decision", "SENTETIK-key-2", """{"approved":true,"reason":null}"""));
        Assert.Equal((HttpStatusCode.OK, JointId(41), true), (decided.StatusCode, owner.Revision, owner.Decided!.Approved));
        using var read = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode); AssertPrivateNoStore(read);
        using var query = await client.GetAsync(path + "?companyId=" + CompanyA);
        Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);
    }

    [Theory]
    [InlineData(409, PurchaseOrder.RevisionLineInvoiced)]
    [InlineData(409, PurchaseOrder.RevisionSamePerson)]
    [InlineData(422, PurchaseOrder.RevisionRateRequired)]
    [InlineData(422, PurchaseOrder.RevisionNeedsLineApproval)]
    public async Task Order_revision_refusals_keep_their_public_code_and_a_bad_body_never_reaches_the_owner(int status, string code)
    {
        var owner = new OrderRevisionHttpOwner { Failure = new(status, code) }; using var host = OrderRevisionHost(owner); using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{JointId(1):D}/revisions/{JointId(41):D}/decision";
        foreach (var body in new[] { """{"approved":false,"reason":null}""", """{"approved":true,"reason":null,"companyId":"1"}""", "{}" })
        {
            using var invalid = await client.SendAsync(Post(path, "SENTETIK-key", body));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        Assert.Null(owner.Decided);
        using var response = await client.SendAsync(Post(path, "SENTETIK-key", """{"approved":true,"reason":null}"""));
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private WebApplicationFactory<Program> OrderRevisionHost(OrderRevisionHttpOwner owner) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services => { services.RemoveAll<IPurchaseOrderRevisionServiceV1>(); services.AddScoped<IPurchaseOrderRevisionServiceV1>(_ => owner); }));

    private sealed class OrderRevisionHttpOwner : IPurchaseOrderRevisionServiceV1
    {
        public PurchasingServiceException? Failure { get; init; }
        public Guid Order { get; private set; }
        public Guid Revision { get; private set; }
        public RequestPurchaseOrderRevisionV1? Asked { get; private set; }
        public DecidePurchaseOrderRevisionV1? Decided { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }

        public Task<PurchaseOrderRevisionsViewV1> GetOrderRevisionsAsync(Guid orderId, CancellationToken cancellationToken = default) => Task.FromResult(View());

        public Task<PurchaseOrderRevisionResponseV1> RequestOrderRevisionAsync(Guid orderId, RequestPurchaseOrderRevisionV1 request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        { Order = orderId; Asked = request; Metadata = metadata; return Answer(); }

        public Task<PurchaseOrderRevisionResponseV1> DecideOrderRevisionAsync(Guid orderId, Guid revisionId, DecidePurchaseOrderRevisionV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        { Order = orderId; Revision = revisionId; Decided = request; Metadata = metadata; return Answer(); }

        private Task<PurchaseOrderRevisionResponseV1> Answer() => Failure is { } failure ? throw failure
            : Task.FromResult(new PurchaseOrderRevisionResponseV1(JointId(41), View(), false, "SENTETIK-original"));

        private static PurchaseOrderRevisionsViewV1 View()
        {
            var at = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero); var unit = JointId(30); var product = JointId(31);
            PurchaseOrderLinePriceView old = new("28", unit, null, null, "28", "560000"), next = new("30", unit, "2.5", null, "29.25", "585000") { DeferralPercent = "1" };
            return new(JointId(1), "5", 1, PurchasingPriceDisclosureV1.Visible, new(JointId(60), "USD", 2), new("40.25", new(2026, 12, 1)), PurchaseOrderRevisionRateStatesV1.Invoiced, false,
                [new(JointId(11), 1, product, unit, "20000", "20000", true, null, PurchaseOrderRevisionLineStatesV1.Open, "Type32"),
                    new(JointId(12), 2, product, unit, "20000", "0", false, old, PurchaseOrderRevisionLineStatesV1.Invoiced, null)],
                [new(JointId(40), null, "Refused", "USD", [new(JointId(12), 2, false, old, next)], [], new(null, new("41", new(2026, 12, 5))), "SENTETIK", at, "SENTETIK pahalı", at.AddHours(1), false, false, false),
                    new(JointId(41), 2, "Requested", "USD", [new(JointId(11), 1, true, null, next)], [new(JointId(11), 1, "Type32", "NotRequired")], null, "SENTETIK", at.AddHours(2), null, null, false, true, true)]);
        }
    }
}
