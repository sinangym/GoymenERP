using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D167: the public boundary of the joint closure. The rules themselves are measured on real SQL.</summary>
public sealed partial class PurchasingMixedOrdersHttpAcceptanceTests
{
    [Fact]
    public async Task Joint_closure_routes_bind_the_request_and_the_answer_is_the_text_the_screen_test_reads()
    {
        var owner = new JointClosureHttpOwner(); using var host = JointClosureHost(owner); using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{JointId(1):D}/joint-closures";
        using var response = await client.SendAsync(Post(path, "SENTETIK-key",
            $$"""{"expectedVersion":"5","goodsLineId":"{{JointId(11):D}}","serviceOrders":[{"serviceOrderId":"{{JointId(20):D}}","expectedVersion":"3"}],"serviceLineIds":["{{JointId(21):D}}"],"noLinkedLine":false,"reason":"SENTETIK"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal((JointId(1), "5", JointId(11), "3", "SENTETIK-key"), (owner.Order, owner.Asked!.ExpectedVersion, owner.Asked.GoodsLineId!.Value,
            Assert.Single(owner.Asked.ServiceOrders).ExpectedVersion, owner.Metadata!.IdempotencyKey));
        Assert.Equal(File.ReadAllText(HostExample()).ReplaceLineEndings("\n").TrimEnd('\n'), JsonSerializer.Serialize(
            await response.Content.ReadFromJsonAsync<JsonElement>(), new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }));

        using var decided = await client.SendAsync(Post($"{path}/{JointId(41):D}/decision", "SENTETIK-key-2", """{"approved":true,"reason":null}"""));
        Assert.Equal((HttpStatusCode.OK, JointId(41), true), (decided.StatusCode, owner.Closure, owner.Decided!.Approved));
        using var read = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode); AssertPrivateNoStore(read);
        using var query = await client.GetAsync(path + "?companyId=" + CompanyA);
        Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);
    }

    [Theory]
    [InlineData(409, PurchaseJointClosure.MaterialUnreturned)]
    [InlineData(409, PurchaseJointClosure.SamePerson)]
    [InlineData(422, PurchaseJointClosure.NothingSelected)]
    [InlineData(503, PurchaseJointClosure.MaterialUnknown)]
    public async Task Joint_closure_refusals_keep_their_public_code_and_a_bad_body_never_reaches_the_owner(int status, string code)
    {
        var owner = new JointClosureHttpOwner { Failure = new(status, code) }; using var host = JointClosureHost(owner); using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{JointId(1):D}/joint-closures/{JointId(41):D}/decision";
        foreach (var body in new[] { """{"approved":false,"reason":null}""", """{"approved":true,"reason":null,"companyId":"1"}""", "{}" })
        {
            using var invalid = await client.SendAsync(Post(path, "SENTETIK-key", body));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        Assert.Null(owner.Decided);
        using var response = await client.SendAsync(Post(path, "SENTETIK-key", """{"approved":true,"reason":null}"""));
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        // Every 5xx keeps its reason inside: the screen shows it from the read instead (materialState Unavailable).
        Assert.Equal(status == 503 ? "service_unavailable" : code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private static Guid JointId(int value) => Guid.Parse($"10000000-0000-4000-8000-{value:D12}");
    private static string HostExample([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "frontend",
        "goymen-erp-web", "src", "purchasing", "examples", "joint-closure-host.json");

    private WebApplicationFactory<Program> JointClosureHost(JointClosureHttpOwner owner) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services => { services.RemoveAll<IPurchaseJointClosureServiceV1>(); services.AddScoped<IPurchaseJointClosureServiceV1>(_ => owner); }));

    private sealed class JointClosureHttpOwner : IPurchaseJointClosureServiceV1
    {
        public PurchasingServiceException? Failure { get; init; }
        public Guid Order { get; private set; }
        public Guid Closure { get; private set; }
        public RequestPurchaseJointClosureV1? Asked { get; private set; }
        public DecidePurchaseJointClosureV1? Decided { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }

        public Task<PurchaseJointClosureViewV1> GetJointClosureAsync(Guid orderId, CancellationToken cancellationToken = default) => Task.FromResult(View());

        public Task<PurchaseJointClosureResponseV1> RequestJointClosureAsync(Guid orderId, RequestPurchaseJointClosureV1 request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        { Order = orderId; Asked = request; Metadata = metadata; return Answer(); }

        public Task<PurchaseJointClosureResponseV1> DecideJointClosureAsync(Guid orderId, Guid closureId, DecidePurchaseJointClosureV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        { Order = orderId; Closure = closureId; Decided = request; Metadata = metadata; return Answer(); }

        private Task<PurchaseJointClosureResponseV1> Answer() => Failure is { } failure ? throw failure
            : Task.FromResult(new PurchaseJointClosureResponseV1(JointId(41), View(), false, "SENTETIK-original"));

        private static PurchaseJointClosureViewV1 View()
        {
            var at = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero); var unit = JointId(30);
            PurchaseJointClosureClosingLineV1 goods = new(null, null, JointId(11), 1, null, unit, null, "10", "6", "4"),
                work = new(JointId(20), "SENTETIK-HS-1", JointId(21), null, "SENTETIK dilme", unit, "kg", "10", "4", "6");
            return new(JointId(1), "5", true, false, false,
                [new(null, null, JointId(11), 1, null, unit, null, "10", "6", "4", true)],
                [new(JointId(20), "SENTETIK-HS-1", JointId(21), null, "SENTETIK dilme", unit, "kg", "10", "4", "6", true),
                    new(JointId(22), "SENTETIK-HS-2", JointId(23), null, "SENTETIK boya", unit, "kg", "2.5", "0", "2.5", false)],
                [new(JointId(20), "SENTETIK-HS-1", "3", nameof(PurchaseUnreturnedMaterialOutcomeV1.Found),
                    [new(JointId(50), JointId(51), nameof(PurchaseUnreturnedMaterialPlaceV1.OnTheWayBack), "SENTETIK-BOBIN", null, SharedWithOtherSource: true)]),
                    new(JointId(22), "SENTETIK-HS-2", "1", nameof(PurchaseUnreturnedMaterialOutcomeV1.Unavailable), [])],
                [new(JointId(40), "Refused", goods, [], true, "SENTETIK", at, "SENTETIK gelecek", at.AddHours(1), false, false, false),
                    new(JointId(41), "Requested", goods, [work], false, "SENTETIK", at.AddHours(2), null, null, false, true, true)]);
        }
    }
}
