using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D170: the public boundary of a return's two parts. The rules themselves are measured on real SQL.</summary>
public sealed partial class PurchasingMixedOrdersHttpAcceptanceTests
{
    [Fact]
    public async Task Return_share_routes_bind_the_request_and_the_answer_is_the_text_the_screen_test_reads()
    {
        var owner = new ReturnShareHttpOwner(); using var host = ReturnShareHost(owner); using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{JointId(1):D}/return-shares";
        using var response = await client.SendAsync(Post(path, "SENTETIK-key",
            $$"""{"expectedVersion":"5","supplierReturnId":"{{JointId(11):D}}","goodsAcceptanceId":"{{JointId(12):D}}","invoicedQuantity":"1","uninvoicedQuantity":"1","dispatchNo":"SENTETIK-IRS-1","invoiceIds":["{{JointId(51):D}}"],"reason":"SENTETIK"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal((JointId(1), "5", JointId(11), JointId(12), "1", "1", "SENTETIK-IRS-1", JointId(51), "SENTETIK-key"), (owner.Order, owner.Asked!.ExpectedVersion,
            owner.Asked.SupplierReturnId, owner.Asked.GoodsAcceptanceId, owner.Asked.InvoicedQuantity, owner.Asked.UninvoicedQuantity, owner.Asked.DispatchNo,
            Assert.Single(owner.Asked.InvoiceIds), owner.Metadata!.IdempotencyKey));
        Assert.Equal(File.ReadAllText(HostExample().Replace("joint-closure", "return-share", StringComparison.Ordinal)).ReplaceLineEndings("\n").TrimEnd('\n'),
            JsonSerializer.Serialize(await response.Content.ReadFromJsonAsync<JsonElement>(), new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }));

        using var decided = await client.SendAsync(Post($"{path}/{JointId(41):D}/decision", "SENTETIK-key-2", """{"approved":true,"reason":null}"""));
        Assert.Equal((HttpStatusCode.OK, JointId(41), true), (decided.StatusCode, owner.Claim, owner.Decided!.Approved));
        using var read = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode); AssertPrivateNoStore(read);
        using var query = await client.GetAsync(path + "?companyId=" + CompanyA);
        Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);
    }

    [Theory]
    [InlineData(409, PurchaseReturnShares.SamePerson)]
    [InlineData(409, PurchaseReturnShares.Changed)]
    [InlineData(422, PurchaseReturnShares.Exceeds)]
    public async Task Return_share_refusals_keep_their_public_code_and_a_bad_body_never_reaches_the_owner(int status, string code)
    {
        var owner = new ReturnShareHttpOwner { Failure = new(status, code) }; using var host = ReturnShareHost(owner); using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{JointId(1):D}/return-shares/{JointId(41):D}/decision";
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

    private WebApplicationFactory<Program> ReturnShareHost(ReturnShareHttpOwner owner) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services => { services.RemoveAll<IPurchaseReturnShareServiceV1>(); services.AddScoped<IPurchaseReturnShareServiceV1>(_ => owner); }));

    private sealed class ReturnShareHttpOwner : IPurchaseReturnShareServiceV1
    {
        public PurchasingServiceException? Failure { get; init; }
        public Guid Order { get; private set; }
        public Guid Claim { get; private set; }
        public RequestPurchaseReturnShareV1? Asked { get; private set; }
        public DecidePurchaseReturnShareV1? Decided { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }

        public Task<PurchaseReturnSharesViewV1> GetReturnSharesAsync(Guid orderId, CancellationToken cancellationToken = default) => Task.FromResult(View());

        public Task<PurchaseReturnShareResponseV1> RequestReturnShareAsync(Guid orderId, RequestPurchaseReturnShareV1 request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        { Order = orderId; Asked = request; Metadata = metadata; return Answer(); }

        public Task<PurchaseReturnShareResponseV1> DecideReturnShareAsync(Guid orderId, Guid claimId, DecidePurchaseReturnShareV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        { Order = orderId; Claim = claimId; Decided = request; Metadata = metadata; return Answer(); }

        private Task<PurchaseReturnShareResponseV1> Answer() => Failure is { } failure ? throw failure
            : Task.FromResult(new PurchaseReturnShareResponseV1(JointId(41), View(), false, "SENTETIK-original"));

        private static PurchaseReturnSharesViewV1 View()
        {
            var at = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
            return new(JointId(1), "5", true, [new(JointId(11), JointId(12), JointId(13), 1, JointId(31), JointId(30), "2", at.AddDays(-1), PurchaseReturnShareStatesV1.Waiting, "2", "2",
                [new(JointId(51), "SENTETIK-F-1", new(2026, 12, 1), "8")],
                [new(JointId(40), "Refused", "0", "2", "SENTETIK-IRS-0", [], "SENTETIK", at, "SENTETIK yanlış irsaliye", at.AddHours(1), false, false, false),
                    new(JointId(41), "Requested", "1", "1", "SENTETIK-IRS-1", [JointId(51)], "SENTETIK", at.AddHours(2), null, null, false, true, true)])]);
        }
    }
}
