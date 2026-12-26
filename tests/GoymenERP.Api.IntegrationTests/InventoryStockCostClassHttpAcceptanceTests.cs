using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D128 over HTTP with the real service and a synthetic store: who may do what, strict bodies, replay and the published codes. No SQL.</summary>
public sealed class InventoryStockCostClassHttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private static readonly Guid LabelId = Guid.Parse("7c000000-0000-4000-8000-000000000001");
    private static readonly string Give = $"/api/v1/inventory/labels/{LabelId:D}/cost-class", Change = Give + "-changes";
    private const string First = """{"costClass":"Trade","reason":"SENTETIK"}""",
        Correct = """{"kind":"Correction","fromCostClass":"Trade","toCostClass":"Production","reason":"SENTETIK"}""";

    [Fact]
    public async Task The_first_class_is_for_who_receives_goods_and_another_one_for_who_approves_counts()
    {
        foreach (var (path, body, permission, other) in new[]
        {
            (Give, First, ErpPermissions.PurchasingGoodsReceiptsRecord, ErpPermissions.InventoryStockCountApprove),
            (Change, Correct, ErpPermissions.InventoryStockCountApprove, ErpPermissions.PurchasingGoodsReceiptsRecord),
        })
        {
            var store = new Store();
            using var host = Host(store, permission);
            using var client = Client(host);
            using var response = await client.SendAsync(Post(path, body, "SENTETIK-key"));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.True(response.Headers.CacheControl is { Private: true, NoStore: true });
            var (move, metadata) = Assert.Single(store.Moves);
            Assert.Equal(("SENTETIK-key", permission), (metadata.IdempotencyKey, metadata.PermissionCode));
            Assert.Equal(path == Give ? new(InventoryStockCostClassChangeKindV1.FirstClass, null, "Trade", "SENTETIK")
                : new InventoryStockCostClassMoveV1(InventoryStockCostClassChangeKindV1.Correction, "Trade", "Production", "SENTETIK"), move);

            using var without = Host(store, other);
            using var refused = Client(without);
            using var forbidden = await refused.SendAsync(Post(path, body, "SENTETIK-other"));
            using var foreign = Client(host, TestCompanyIds.CompanyB);
            using var elsewhere = await foreign.SendAsync(Post(path, body, "SENTETIK-foreign"));
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (forbidden.StatusCode, elsewhere.StatusCode));
            Assert.Single(store.Moves);
        }
    }

    [Fact]
    public async Task A_first_class_cannot_be_passed_off_as_a_change_and_bodies_are_strict()
    {
        var store = new Store();
        using var host = Host(store, ErpPermissions.PurchasingGoodsReceiptsRecord, ErpPermissions.InventoryStockCountApprove);
        using var client = Client(host);
        foreach (var (path, body, key) in new[]
        {
            (Change, Correct.Replace("Correction", "FirstClass"), "SENTETIK-1"),
            (Change, Correct.Replace("\"fromCostClass\":\"Trade\",", ""), "SENTETIK-2"),
            (Give, First.Insert(1, "\"companyId\":\"x\","), "SENTETIK-3"),
            (Give, """{"costClass":"Trade"}""", "SENTETIK-4"),
            (Give, First, null),
        })
        {
            using var response = await client.SendAsync(Post(path, body, key));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(store.Moves);
    }

    [Fact]
    public async Task A_replay_names_its_first_correlation_and_a_refusal_carries_the_published_code()
    {
        var store = new Store { Replay = true };
        using var host = Host(store, ErpPermissions.InventoryStockCountApprove);
        using var client = Client(host);
        using (var replay = await client.SendAsync(Post(Change, Correct, "SENTETIK-again")))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first", Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        foreach (var code in new[]
        {
            InventoryStockCostClassChangeCodesV1.Changed, InventoryStockCostClassChangeCodesV1.NotApplicable, InventoryStockCostClassChangeCodesV1.NotInStock,
            InventoryStockCostClassChangeCodesV1.CostNotReady, InventoryStockCostClassChangeCodesV1.NotTraceable, InventoryStockCostClassChangeCodesV1.SamePerson,
        })
        {
            store.Failure = new(409, code);
            using var refused = await client.SendAsync(Post(Change, Correct, "SENTETIK-refused"));
            Assert.Equal((HttpStatusCode.Conflict, code), (refused.StatusCode, (await BodyAsync(refused)).GetProperty("code").GetString()));
        }

        store.Failure = new(404, InventoryLabelGenealogyCodesV1.LabelNotFound);
        using var missing = await client.SendAsync(Post(Change, Correct, "SENTETIK-missing"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task The_read_tells_whether_the_caller_may_send_the_command_that_applies()
    {
        var store = new Store();
        string[] read = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];
        Assert.False(await AllowedAsync(read));
        Assert.False(await AllowedAsync([.. read, ErpPermissions.InventoryStockCountApprove]));
        Assert.True(await AllowedAsync([.. read, ErpPermissions.PurchasingGoodsReceiptsRecord]));

        using var host = Host(store, ErpPermissions.PurchasingGoodsReceiptsRecord);
        using var client = Client(host);
        using var refused = await client.GetAsync(Give);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        async Task<bool> AllowedAsync(string[] permissions)
        {
            using var reading = Host(store, permissions);
            using var reader = Client(reading);
            using var response = await reader.GetAsync(Give);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl is { Private: true, NoStore: true });
            var body = await BodyAsync(response);
            Assert.Equal(["allowed", "choices", "command", "costClass", "labelId"], body.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
            Assert.Equal(JsonValueKind.Null, body.GetProperty("costClass").ValueKind);
            return body.GetProperty("allowed").GetBoolean();
        }
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static HttpRequestMessage Post(string path, string body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return request;
    }

    private WebApplicationFactory<Program> Host(Store store, params string[] permissions) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        var authority = new Authority(permissions);
        services.RemoveAll<IInventoryStockCostClassChangeStoreV1>();
        services.AddSingleton<IInventoryStockCostClassChangeStoreV1>(store);
        services.RemoveAll<IErpAuthorizationService>();
        services.AddSingleton<IErpAuthorizationService>(authority);
        services.RemoveAll<IErpAuthorityRevalidationService>();
        services.AddSingleton<IErpAuthorityRevalidationService>(authority);
    }));

    private static HttpClient Client(WebApplicationFactory<Program> host, Guid? company = null)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", (company ?? TestCompanyIds.CompanyA).ToString("D"));
        return client;
    }

    private sealed class Authority(string[] permissions) : IErpAuthorizationService, IErpAuthorityRevalidationService
    {
        private PermissionScope Scope(string permission, Guid company) => company == TestCompanyIds.CompanyA && permissions.Contains(permission, StringComparer.Ordinal)
            ? new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied;

        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId).IsGranted);

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-cost-class", new HashSet<Guid> { TestCompanyIds.CompanyA },
                names.ToDictionary(name => name, name => Scope(name, companyId), StringComparer.Ordinal)));
    }

    private sealed class Store : IInventoryStockCostClassChangeStoreV1
    {
        public List<(InventoryStockCostClassMoveV1, InventoryCommandMetadata)> Moves { get; } = [];
        public bool Replay { get; init; }
        public InventoryTransferException? Failure { get; set; }

        public async Task<InventoryStockCostClassChangeResultV1> ChangeStockCostClassAsync(Guid labelId, InventoryStockCostClassMoveV1 request,
            InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
        {
            await freshAuthorityFence(cancellationToken);
            if (Failure is not null) throw Failure;
            Moves.Add((request, metadata));
            return new(new(Guid.NewGuid(), request.Kind, Guid.NewGuid(), Guid.NewGuid(), request.FromCostClass, request.ToCostClass, "100", 4000m, [labelId], 0,
                request.Reason, metadata.ActorId, DateTimeOffset.UnixEpoch), Replay, "SENTETIK-first");
        }

        public Task<InventoryStockCostClassViewV1?> ReadStockCostClassAsync(Guid labelId, CancellationToken cancellationToken = default) =>
            Task.FromResult<InventoryStockCostClassViewV1?>(new(labelId, null, InventoryStockCostClassCommandV1.Give, false, [new("Trade", []), new("Production", [])]));
    }
}
