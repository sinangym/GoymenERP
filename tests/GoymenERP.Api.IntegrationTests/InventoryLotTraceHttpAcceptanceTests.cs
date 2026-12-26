using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D174 over HTTP with a synthetic store: who may read the sources of a label and what is answered. No SQL.</summary>
public sealed class InventoryLotTraceHttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private static readonly Guid LabelId = Guid.Parse("7d000000-0000-4000-8000-000000000001");
    private static readonly string[] Both = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];

    [Fact]
    public async Task The_sources_of_a_label_are_read_with_the_label_permissions_only()
    {
        var known = new InventoryLabelLotTraceV1(LabelId, true, [new(Guid.NewGuid(), LabelId, "SENTETIK", Guid.NewGuid(), null, null, null, "TR", "S235JR", "QualityControlPending", "1")]);
        using var answer = await ReadAsync(() => known, Both);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.True(answer.Headers.CacheControl is { Private: true, NoStore: true });
        var source = JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("sources")[0];
        Assert.Equal(["acceptanceId", "coilNumber", "declaredQuality", "heatNumber", "labelCode", "labelId", "lotId", "lotTraceVersion", "originCountryCode", "productId", "traceHold"],
            source.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));

        foreach (var permission in Both)
        {
            using var refused = await ReadAsync(() => known, [permission]);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var foreign = await ReadAsync(() => known, Both, TestCompanyIds.CompanyB);
        using var missing = await ReadAsync(() => null, Both);
        using var broken = await ReadAsync(() => throw new InvalidOperationException("SENTETIK gizli ayrinti"), Both);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.ServiceUnavailable), (foreign.StatusCode, missing.StatusCode, broken.StatusCode));
        Assert.DoesNotContain("gizli", await broken.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private async Task<HttpResponseMessage> ReadAsync(Func<InventoryLabelLotTraceV1?> read, string[] permissions, Guid? company = null)
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var authority = new Authority(permissions);
            services.RemoveAll<IInventoryLotTraceReadPortV1>();
            services.AddSingleton<IInventoryLotTraceReadPortV1>(new Store(read));
            services.RemoveAll<IErpAuthorizationService>();
            services.AddSingleton<IErpAuthorizationService>(authority);
        }));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", (company ?? TestCompanyIds.CompanyA).ToString("D"));
        return await client.GetAsync($"/api/v1/inventory/labels/{LabelId:D}/lot-trace");
    }

    private sealed class Store(Func<InventoryLabelLotTraceV1?> read) : IInventoryLotTraceReadPortV1
    {
        public Task<IReadOnlyList<InventoryLotTraceStateV1>> ReadLotsAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<InventoryLabelLotTraceV1?> ReadLabelAsync(Guid labelId, CancellationToken cancellationToken = default) =>
            Task.FromResult(labelId == LabelId ? read() : null);
    }

    private sealed class Authority(string[] permissions) : IErpAuthorizationService
    {
        private PermissionScope Scope(string permission, Guid company) => company == TestCompanyIds.CompanyA && permissions.Contains(permission, StringComparer.Ordinal)
            ? new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied;

        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId).IsGranted);

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-cost-class", new HashSet<Guid> { TestCompanyIds.CompanyA },
                names.ToDictionary(name => name, name => Scope(name, companyId), StringComparer.Ordinal)));

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));
    }
}
