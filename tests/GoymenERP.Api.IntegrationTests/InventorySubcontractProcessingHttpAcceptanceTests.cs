using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ProcessingApi = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingApiV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D127 over HTTP with a synthetic service: permissions of the routes, strict bodies, replay and the published codes. No SQL.</summary>
public sealed class InventorySubcontractProcessingHttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private static readonly Guid Id = Guid.Parse("7d000000-0000-4000-8000-000000000001");
    private static readonly string Decide = $"{ProcessingApi.Path}/{Id:D}/decision", Reverse = $"{ProcessingApi.Path}/{Id:D}/reverse";
    private static readonly string Record = $$"""
        {"processingId":"{{Id}}","subcontractOrderId":"{{Id}}","documentNumber":"IRS-1","process":"Paint","receivedOn":"2026-12-20","locationId":"{{Id}}",
         "inputs":[{"labelId":"{{Id}}","expectedLabelVersion":"1","quantityKg":"10"}],
         "outputs":[{"outputClass":"GoodProduct","productId":"{{Id}}","productVersion":"1","labelCode":"K-1","quantityKg":"10"}],"lossKg":"0","lossReason":null}
        """;
    private static readonly string Link = $$"""{"subcontractOrderId":"{{Id}}","invoiceLineIds":["{{Id}}"],"processingIds":["{{Id}}"]}""";
    private const string Approval = """{"approve":true,"reason":"SENTETIK"}""", Undo = """{"reason":"SENTETIK"}""";

    [Fact]
    public async Task Every_command_needs_its_own_permission_and_reaches_the_service_once()
    {
        foreach (var (path, body, permission, other) in new[]
        {
            (ProcessingApi.Path, Record, ErpPermissions.InventoryStockTransferWrite, ErpPermissions.ManufacturingOrdersCloseExceptionApprove),
            (Decide, Approval, ErpPermissions.ManufacturingOrdersCloseExceptionApprove, ErpPermissions.InventoryStockTransferWrite),
            (Reverse, Undo, ErpPermissions.InventoryStockTransferWrite, ErpPermissions.ManufacturingOrdersCloseExceptionApprove),
            (ProcessingApi.ServiceCostPath, Link, ErpPermissions.InventoryStockTransferWrite, ErpPermissions.ManufacturingOrdersCloseExceptionApprove),
        })
        {
            var service = new Service();
            using var host = Host(service, permission);
            using var client = Client(host);
            using var response = await client.SendAsync(Post(path, body, "SENTETIK-key"));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.True(response.Headers.CacheControl is { Private: true, NoStore: true });
            var metadata = Assert.Single(service.Calls);
            Assert.Equal(("SENTETIK-key", permission), (metadata.IdempotencyKey, metadata.PermissionCode));

            using var without = Host(service, other);
            using var refused = Client(without);
            using var forbidden = await refused.SendAsync(Post(path, body, "SENTETIK-other"));
            using var foreign = Client(host, TestCompanyIds.CompanyB);
            using var elsewhere = await foreign.SendAsync(Post(path, body, "SENTETIK-foreign"));
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (forbidden.StatusCode, elsewhere.StatusCode));
            Assert.Single(service.Calls);
        }
    }

    [Fact]
    public async Task Bodies_are_strict_and_a_key_is_needed()
    {
        var service = new Service();
        using var host = Host(service, ErpPermissions.InventoryStockTransferWrite, ErpPermissions.ManufacturingOrdersCloseExceptionApprove);
        using var client = Client(host);
        foreach (var (path, body, key) in new[]
        {
            (ProcessingApi.Path, Record.Replace("\"lossKg\":\"0\",", ""), "SENTETIK-1"),
            (ProcessingApi.Path, Record.Insert(1, "\"companyId\":\"x\","), "SENTETIK-2"),
            (Decide, """{"approve":true}""", "SENTETIK-3"),
            (ProcessingApi.ServiceCostPath, Link.Insert(1, "\"serviceTl\":\"1\","), "SENTETIK-4"),
            (ProcessingApi.Path, Record, null),
        })
        {
            using var response = await client.SendAsync(Post(path, body, key));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(service.Calls);
    }

    [Fact]
    public async Task A_replay_names_its_first_correlation_and_a_refusal_carries_the_published_code()
    {
        var service = new Service { Replay = true };
        using var host = Host(service, ErpPermissions.InventoryStockTransferWrite);
        using var client = Client(host);
        foreach (var (path, body) in new[] { (ProcessingApi.Path, Record), (ProcessingApi.ServiceCostPath, Link) })
        {
            using var replay = await client.SendAsync(Post(path, body, "SENTETIK-again"));
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first", Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        foreach (var code in new[]
        {
            InventorySubcontractProcessingCodesV1.KilogramsNotBalanced, InventorySubcontractProcessingCodesV1.DocumentAlreadyRecorded,
            InventorySubcontractProcessingCodesV1.MaterialNotEnough, InventorySubcontractProcessingCodesV1.GoodsUsed,
            InventorySubcontractProcessingCodesV1.CostAlreadyRecorded, InventorySubcontractProcessingCodesV1.ServiceInvoiceNotAvailable,
        })
        {
            service.Failure = new(409, code);
            using var refused = await client.SendAsync(Post(ProcessingApi.Path, Record, "SENTETIK-refused"));
            Assert.Equal((HttpStatusCode.Conflict, code), (refused.StatusCode, (await BodyAsync(refused)).GetProperty("code").GetString()));
        }

        service.Failure = new(404, InventorySubcontractProcessingCodesV1.NotFound);
        using var missing = await client.SendAsync(Post(Reverse, Undo, "SENTETIK-missing"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task The_waiting_returns_are_for_who_approves_and_the_products_for_who_records()
    {
        var products = $"{ProcessingApi.Path}/references/products?asOf=2026-12-20&limit=25";
        using var approving = Host(new Service(), ErpPermissions.ManufacturingOrdersCloseExceptionApprove);
        using var approver = Client(approving);
        using var waiting = await approver.GetAsync(ProcessingApi.WaitingPath);
        Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
        Assert.True(waiting.Headers.CacheControl is { Private: true, NoStore: true });
        Assert.Equal(0, (await BodyAsync(waiting)).GetProperty("items").GetArrayLength());
        using var noProducts = await approver.GetAsync(products);
        Assert.Equal(HttpStatusCode.Forbidden, noProducts.StatusCode);

        using var recording = Host(new Service(), ErpPermissions.InventoryStockTransferWrite);
        using var recorder = Client(recording);
        using var notWaiting = await recorder.GetAsync(ProcessingApi.WaitingPath);
        using var offered = await recorder.GetAsync(products);
        Assert.Equal(HttpStatusCode.Forbidden, notWaiting.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, offered.StatusCode);
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static HttpRequestMessage Post(string path, string body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return request;
    }

    private WebApplicationFactory<Program> Host(Service service, params string[] permissions) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        var authority = new Authority(permissions);
        services.RemoveAll<IInventorySubcontractProcessingServiceV1>();
        services.AddSingleton<IInventorySubcontractProcessingServiceV1>(service);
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
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-subcontract", new HashSet<Guid> { TestCompanyIds.CompanyA },
                names.ToDictionary(name => name, name => Scope(name, companyId), StringComparer.Ordinal)));
    }

    private sealed class Service : IInventorySubcontractProcessingServiceV1
    {
        public List<InventoryCommandMetadata> Calls { get; } = [];
        public bool Replay { get; init; }
        public InventoryTransferException? Failure { get; set; }

        public Task<InventorySubcontractProcessingsV1> ReadAsync(Guid subcontractOrderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventorySubcontractProcessingsV1(subcontractOrderId, [], false, [], null));

        public Task<InventorySubcontractProcessingsWaitingV1> ReadWaitingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventorySubcontractProcessingsWaitingV1([]));

        public Task<InventorySubcontractProcessingResultV1> RecordAsync(RecordInventorySubcontractProcessingV1 request, InventoryCommandMetadata transport,
            CancellationToken cancellationToken = default) => Task.FromResult(Answer(transport));

        public Task<InventorySubcontractProcessingResultV1> DecideAsync(Guid processingId, DecideInventorySubcontractProcessingV1 request,
            InventoryCommandMetadata transport, CancellationToken cancellationToken = default) => Task.FromResult(Answer(transport));

        public Task<InventorySubcontractProcessingResultV1> ReverseAsync(Guid processingId, ReverseInventorySubcontractProcessingV1 request,
            InventoryCommandMetadata transport, CancellationToken cancellationToken = default) => Task.FromResult(Answer(transport));

        public Task<InventorySubcontractServiceCostResultV1> LinkServiceCostAsync(LinkInventorySubcontractServiceCostV1 request,
            InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
        {
            Called(transport);
            return Task.FromResult(new InventorySubcontractServiceCostResultV1(request.SubcontractOrderId, request.ProcessingIds, Replay, "SENTETIK-first"));
        }

        private InventorySubcontractProcessingResultV1 Answer(InventoryCommandMetadata transport)
        {
            Called(transport);
            return new(new(Id, Id, Id, "IRS-1", "Paint", InventorySubcontractProcessingStatusesV1.Recorded, new(2026, 12, 20), Id, "10", "10", "0", "0", "0", "2", null, true,
                DateTimeOffset.UnixEpoch, null, [], [], null), Replay, "SENTETIK-first");
        }

        private void Called(InventoryCommandMetadata transport)
        {
            if (Failure is not null) throw Failure;
            Calls.Add(transport);
        }
    }
}
