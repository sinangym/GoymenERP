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

/// <summary>Q06 over HTTP with a synthetic store: who records a customer's permission and who decides it. No SQL.</summary>
public sealed class InventorySubcontractOwnerPermissionHttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private const string Path = InventorySubcontractOwnerPermissionApiV1.Path;
    private static readonly Guid Order = Guid.Parse("7e000000-0000-4000-8000-000000000001");
    private static readonly Guid Label = Guid.Parse("7e000000-0000-4000-8000-000000000002");
    private static readonly Guid Customer = Guid.Parse("7e000000-0000-4000-8000-000000000003");
    private static readonly Guid Permission = Guid.Parse("7e000000-0000-4000-8000-000000000004");
    private static readonly string Decision = $"{Path}/{Permission:D}/decision";
    private static readonly RecordInventorySubcontractOwnerPermissionV1 Request = new(Permission, Order, Customer, "5000", null, "SENTETIK izin");

    [Fact]
    public async Task Whoever_sends_transfers_records_and_whoever_approves_subcontract_orders_decides()
    {
        var store = new Store();
        using var recorded = await SendAsync(store, ErpPermissions.InventoryStockTransferWrite, Path, Request);
        Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        Assert.True(recorded.Headers.CacheControl is { Private: true, NoStore: true });
        Assert.Equal(["decisionReason", "document", "isOwnRecord", "ownerPartyId", "permissionId", "quantityKg", "reason", "recordedAtUtc", "status", "subcontractOrderId"],
            JsonDocument.Parse(await recorded.Content.ReadAsStringAsync()).RootElement.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.Equal([Label], store.Labels);

        var decision = new DecideInventorySubcontractOwnerPermissionV1(true, "SENTETIK karar");
        using var decided = await SendAsync(store, ErpPermissions.PurchasingOrdersApprove, Decision, decision);
        Assert.Equal(HttpStatusCode.Created, decided.StatusCode);
        Assert.Equal([ErpPermissions.InventoryStockTransferWrite, ErpPermissions.PurchasingOrdersApprove], store.Permissions);

        using var wrongRecorder = await SendAsync(store, ErpPermissions.PurchasingOrdersApprove, Path, Request);
        using var wrongDecider = await SendAsync(store, ErpPermissions.InventoryStockTransferWrite, Decision, decision);
        using var foreign = await SendAsync(store, ErpPermissions.InventoryStockTransferWrite, Path, Request, TestCompanyIds.CompanyB);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden),
            (wrongRecorder.StatusCode, wrongDecider.StatusCode, foreign.StatusCode));

        // Both see the permissions of an order; only whoever decides sees all that wait.
        foreach (var (permission, waiting) in new[] { (ErpPermissions.InventoryStockTransferWrite, HttpStatusCode.Forbidden), (ErpPermissions.PurchasingOrdersApprove, HttpStatusCode.OK) })
        {
            using var ofOrder = await SendAsync(store, permission, $"{Path}?subcontractOrderId={Order:D}");
            using var all = await SendAsync(store, permission, $"{Path}/waiting");
            Assert.Equal((HttpStatusCode.OK, waiting), (ofOrder.StatusCode, all.StatusCode));
        }

        using var stranger = await SendAsync(store, ErpPermissions.InventoryLabelsRead, $"{Path}?subcontractOrderId={Order:D}");
        Assert.Equal(HttpStatusCode.Forbidden, stranger.StatusCode);
    }

    [Fact]
    public async Task An_unknown_order_an_open_body_and_a_refusal_of_the_store_are_told_apart()
    {
        const string write = ErpPermissions.InventoryStockTransferWrite;
        var store = new Store();
        using var unknown = await SendAsync(store, write, Path, Request with { SubcontractOrderId = Guid.NewGuid() });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, InventoryTransferSubcontractCodesV1.OrderNotFound), (unknown.StatusCode, await CodeAsync(unknown)));
        using var open = await SendAsync(store, write, Path, new { Request.PermissionId, Request.SubcontractOrderId, Request.OwnerPartyId, Request.QuantityKg, Request.Document, Request.Reason, extra = 1 });
        Assert.Equal((HttpStatusCode.BadRequest, 0), (open.StatusCode, store.Permissions.Count));
        store.Refusal = InventorySubcontractOwnerPermissionCodesV1.SelfApproval;
        using var self = await SendAsync(store, ErpPermissions.PurchasingOrdersApprove, Decision, new DecideInventorySubcontractOwnerPermissionV1(true, "SENTETIK"));
        Assert.Equal((HttpStatusCode.Conflict, store.Refusal), (self.StatusCode, await CodeAsync(self)));
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage answer) =>
        JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    private async Task<HttpResponseMessage> SendAsync(Store store, string permission, string path, object? body = null, Guid? company = null)
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IInventorySubcontractOwnerPermissionStoreV1>();
            services.AddSingleton<IInventorySubcontractOwnerPermissionStoreV1>(store);
            services.RemoveAll<IInventorySubcontractOrderReadPortV1>();
            services.AddSingleton<IInventorySubcontractOrderReadPortV1>(new Orders());
            services.RemoveAll<IErpAuthorizationService>();
            services.AddSingleton<IErpAuthorizationService>(new Authority(permission));
            services.RemoveAll<IErpAuthorityRevalidationService>();
            services.AddSingleton<IErpAuthorityRevalidationService>(new Authority(permission));
        }));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", (company ?? TestCompanyIds.CompanyA).ToString("D"));
        if (body is null) return await client.GetAsync(path);
        client.DefaultRequestHeaders.Add("Idempotency-Key", $"SENTETIK-{Guid.NewGuid():N}");
        return await client.PostAsync(path, new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"));
    }

    private sealed class Orders : IInventorySubcontractOrderReadPortV1
    {
        public Task<InventorySubcontractOrderV1?> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(orderId == Order ? new InventorySubcontractOrderV1(Order, Guid.NewGuid(), false, false, [new(Label, Guid.NewGuid(), 5000m)]) : null);
    }

    private sealed class Store : IInventorySubcontractOwnerPermissionStoreV1
    {
        public List<string> Permissions { get; } = [];
        public IReadOnlyCollection<Guid> Labels { get; private set; } = [];
        public string? Refusal { get; set; }

        private static InventorySubcontractOwnerPermissionV1 View(string status, string? decision) =>
            new(Permission, Order, Customer, "5000", null, "SENTETIK izin", status, false, DateTimeOffset.UnixEpoch, decision);

        private async Task<InventorySubcontractOwnerPermissionResultV1> StoredAsync(InventoryCommandMetadata metadata, InventorySubcontractOwnerPermissionV1 view,
            Func<CancellationToken, Task> fence)
        {
            await fence(CancellationToken.None);
            if (Refusal is { } code) throw new InventoryTransferException(409, code);
            Permissions.Add(metadata.PermissionCode);
            return new(view, false, metadata.CorrelationId);
        }

        public Task<InventorySubcontractOwnerPermissionResultV1> RecordSubcontractOwnerPermissionAsync(RecordInventorySubcontractOwnerPermissionV1 request,
            IReadOnlyCollection<Guid> orderLabelIds, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
            CancellationToken cancellationToken = default)
        {
            Labels = orderLabelIds;
            return StoredAsync(metadata, View("PendingApproval", null), freshAuthorityFence);
        }

        public Task<InventorySubcontractOwnerPermissionResultV1> DecideSubcontractOwnerPermissionAsync(Guid permissionId,
            DecideInventorySubcontractOwnerPermissionV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
            CancellationToken cancellationToken = default) => StoredAsync(metadata, View("Approved", request.Reason), freshAuthorityFence);

        public Task<InventorySubcontractOwnerPermissionsV1> ReadSubcontractOwnerPermissionsAsync(Guid? subcontractOrderId, string actorId,
            CancellationToken cancellationToken = default) => Task.FromResult(new InventorySubcontractOwnerPermissionsV1([], false));
    }

    private sealed class Authority(string held) : IErpAuthorizationService, IErpAuthorityRevalidationService
    {
        private PermissionScope Scope(string permission, Guid company) => company == TestCompanyIds.CompanyA && permission == held
            ? new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied;

        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId).IsGranted);

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-owner-permission", new HashSet<Guid> { TestCompanyIds.CompanyA },
                names.ToDictionary(name => name, name => Scope(name, companyId), StringComparer.Ordinal)));

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));
    }
}
