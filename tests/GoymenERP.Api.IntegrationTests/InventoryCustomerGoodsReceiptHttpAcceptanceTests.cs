using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerGoodsReceiptCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D38 (AG-042): the HTTP rules of the customer goods receipt over a synthetic service. No real grant exists.</summary>
public sealed class InventoryCustomerGoodsReceiptHttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private const string Root = InventoryCustomerGoodsReceiptApiV1.Path;
    private static readonly Guid Receipt = Guid.Parse("8a420000-0000-4000-8000-000000000001");
    private static readonly Guid Line = Guid.Parse("8a420000-0000-4000-8000-000000000002");
    private static readonly string Reversal = $"{Root}/{Receipt:D}/lines/{Line:D}/reversal";
    private static readonly string Body = $$"""
        {"receiptId":"{{Receipt:D}}","ownerPartyId":"{{Line:D}}","ownerCompanyAccountId":"{{Line:D}}","locationId":"{{Line:D}}",
         "receivedOn":"2026-12-22","documentNumber":"IRS-1","documentDate":"2026-12-21","weighingTicketNumber":"T-9",
         "lines":[{"labelCode":"SYN-1","productId":"{{Line:D}}","productVersion":"1","quantityKg":"1250.5"}]}
        """;

    [Fact]
    public async Task A_first_receipt_is_201_and_its_replay_is_200_with_the_original_correlation()
    {
        var service = new Service();
        using var client = Client(service);
        using var first = await PostAsync(client, Root, Body);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        Assert.True(first.Headers.CacheControl?.NoStore);
        using var json = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal((Receipt, "1250.5"), (json.RootElement.GetProperty("receiptId").GetGuid(), json.RootElement.GetProperty("totalKg").GetString()));

        service.Replay = true;
        using var replay = await PostAsync(client, Reversal, """{"expectedLabelVersion":"1","reason":"SENTETIK"}""");
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(("true", "SENTETIK-original"), (Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")),
            Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id"))));
        Assert.Equal(["record", "reverse"], service.Calls);
    }

    [Fact]
    public async Task A_missing_key_an_unknown_field_and_another_media_type_never_reach_the_service()
    {
        var service = new Service();
        using var client = Client(service);
        using var noKey = await PostAsync(client, Root, Body, key: null);
        using var unknown = await PostAsync(client, Root, Body.Replace("\"receivedOn\"", "\"price\":\"1\",\"receivedOn\"", StringComparison.Ordinal));
        using var media = await PostAsync(client, Root, Body, mediaType: "text/plain");
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType),
            (noKey.StatusCode, unknown.StatusCode, media.StatusCode));
        Assert.Equal(Codes.ValidationFailed, await CodeAsync(noKey));
        Assert.Empty(service.Calls);
    }

    [Theory]
    [InlineData(409, Codes.LabelCodeTaken, 409, Codes.LabelCodeTaken)]
    [InlineData(422, Codes.OwnerIneligible, 422, Codes.OwnerIneligible)]
    [InlineData(404, Codes.NotFound, 404, null)]
    [InlineData(403, Codes.Forbidden, 403, "forbidden")]
    // A reversal code is not a code of the record operation: it is not disclosed, the answer is the platform's plain 503.
    [InlineData(409, Codes.AlreadyReversed, 503, "service_unavailable")]
    public async Task A_refusal_keeps_its_published_code_and_nothing_else_is_disclosed(int thrown, string code, int status, string? published)
    {
        using var client = Client(new Service { Refusal = new(thrown, code) });
        using var response = await PostAsync(client, Root, Body);
        Assert.Equal((status, published), ((int)response.StatusCode, await CodeAsync(response)));
    }

    /// <summary>Each command needs its own name; a reader without them reads but writes nothing.</summary>
    [Fact]
    public async Task Record_and_reversal_are_separate_grants_and_reading_needs_neither()
    {
        var service = new Service();
        using var reader = Client(service, ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead);
        using var list = await reader.GetAsync(Root);
        using var record = await PostAsync(reader, Root, Body);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden), (list.StatusCode, record.StatusCode));
        using var recorder = Client(service, ErpPermissions.InventoryCustomerGoodsReceiptRecord);
        using var reversal = await PostAsync(recorder, Reversal, """{"expectedLabelVersion":"1","reason":"SENTETIK"}""");
        using var read = await recorder.GetAsync(Root);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (reversal.StatusCode, read.StatusCode));
        Assert.Equal(["list"], service.Calls);
    }

    /// <summary>A waiting record is written under the record grant and read with the stock reads; it answers like a receipt.</summary>
    [Fact]
    public async Task A_waiting_record_is_201_its_replay_200_and_the_waiting_goods_are_listed_apart()
    {
        const string arrivals = InventoryCustomerGoodsReceiptApiV1.ArrivalsPath;
        var body = $$"""
            {"arrivalId":"{{Receipt:D}}","ownerPartyId":"{{Line:D}}","ownerCompanyAccountId":"{{Line:D}}","locationId":"{{Line:D}}",
             "arrivedAtUtc":"2026-12-22T08:00:00Z","temporaryReference":"GEC-1","documentMissing":true,"weighingMissing":false,
             "responsiblePerson":"SENTETIK","declaredKg":"5000"}
            """;
        var service = new Service();
        using var recorder = Client(service, ErpPermissions.InventoryCustomerGoodsReceiptRecord);
        using var first = await PostAsync(recorder, arrivals, body);
        service.Replay = true;
        using var replay = await PostAsync(recorder, arrivals, body);
        using var incomplete = await PostAsync(recorder, arrivals, body.Replace("\"temporaryReference\":\"GEC-1\",", "", StringComparison.Ordinal));
        using var unread = await recorder.GetAsync(arrivals);
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Forbidden),
            (first.StatusCode, replay.StatusCode, incomplete.StatusCode, unread.StatusCode));
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        using var reader = Client(service, ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead);
        using var list = await reader.GetAsync(arrivals);
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal("GEC-1", Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToArray())
            .GetProperty("temporaryReference").GetString());
        Assert.Equal(["wait", "wait", "waiting"], service.Calls);
    }

    private HttpClient Client(Service service, params string[] granted)
    {
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IErpAuthorizationService>();
            services.AddSingleton<IErpAuthorizationService>(new Authority(granted.Length > 0 ? granted :
                [ErpPermissions.InventoryCustomerGoodsReceiptRecord, ErpPermissions.InventoryCustomerGoodsReceiptReverse]));
            services.RemoveAll<IInventoryCustomerGoodsReceiptServiceV1>();
            services.AddSingleton<IInventoryCustomerGoodsReceiptServiceV1>(service);
        })).CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        return client;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string body,
        string? key = "SENTETIK-receipt", string mediaType = "application/json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed class Service : IInventoryCustomerGoodsReceiptServiceV1
    {
        public List<string> Calls { get; } = [];
        public bool Replay { get; set; }
        public InventoryCustomerGoodsReceiptException? Refusal { get; init; }

        public Task<InventoryCustomerGoodsReceiptResultV1> RecordAsync(RecordInventoryCustomerGoodsReceiptV1 request,
            InventoryCommandMetadata transport, CancellationToken cancellationToken = default) => Answer("record");

        public Task<InventoryCustomerGoodsReceiptResultV1> ReverseLineAsync(Guid receiptId, Guid lineId,
            ReverseInventoryCustomerGoodsReceiptLineV1 request, InventoryCommandMetadata transport,
            CancellationToken cancellationToken = default) => Answer("reverse");

        public Task<InventoryCustomerGoodsReceiptViewV1> ReadAsync(Guid receiptId, CancellationToken cancellationToken = default) =>
            Task.FromResult(View());

        public Task<InventoryCustomerGoodsReceiptListV1> ListAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("list");
            return Task.FromResult(new InventoryCustomerGoodsReceiptListV1(TestCompanyIds.CompanyA, [], false));
        }

        public Task<InventoryCustomerGoodsArrivalResultV1> RecordArrivalAsync(RecordInventoryCustomerGoodsArrivalV1 request,
            InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
        {
            Calls.Add("wait");
            return Task.FromResult(new InventoryCustomerGoodsArrivalResultV1(Waiting(), Replay, "SENTETIK-original"));
        }

        public Task<InventoryCustomerGoodsArrivalListV1> ListArrivalsAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("waiting");
            return Task.FromResult(new InventoryCustomerGoodsArrivalListV1(TestCompanyIds.CompanyA, [Waiting()], false));
        }

        private static InventoryCustomerGoodsArrivalViewV1 Waiting() => new(Receipt, TestCompanyIds.CompanyA, Line, Line, null, null, Line,
            null, null, DateTimeOffset.UnixEpoch, "GEC-1", true, false, "SENTETIK", "5000", null, DateTimeOffset.UnixEpoch, null);

        private Task<InventoryCustomerGoodsReceiptResultV1> Answer(string call)
        {
            Calls.Add(call);
            return Refusal is null ? Task.FromResult(new InventoryCustomerGoodsReceiptResultV1(View(), Replay, "SENTETIK-original"))
                : Task.FromException<InventoryCustomerGoodsReceiptResultV1>(Refusal);
        }

        private static InventoryCustomerGoodsReceiptViewV1 View() => new(Receipt, TestCompanyIds.CompanyA, Line, Line, null, null, Line,
            null, null, new(2026, 12, 22), "IRS-1", new(2026, 12, 21), "T-9", null, DateTimeOffset.UnixEpoch, "1250.5", []);
    }

    private sealed class Authority(string[] granted) : IErpAuthorizationService
    {
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId).IsGranted);

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-receipt", new HashSet<Guid> { TestCompanyIds.CompanyA },
                permissions.ToDictionary(permission => permission, permission => Scope(permission, companyId), StringComparer.Ordinal)));

        private PermissionScope Scope(string permission, Guid companyId) =>
            companyId == TestCompanyIds.CompanyA && granted.Contains(permission, StringComparer.Ordinal)
                ? new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied;
    }
}
