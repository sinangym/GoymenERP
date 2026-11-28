using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingHttpAcceptanceTests
{
    [Fact]
    public async Task Unordered_invoice_match_binds_only_review_ids_and_exact_version_to_native_replay_contract()
    {
        var owner = new IncomingInvoiceHttpOwner { Replay = true };
        using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        var ids = new[] { Guid.NewGuid() };
        using var response = await client.SendAsync(Post(UnorderedInvoicePath(owner), "SYN-unordered-key",
            JsonSerializer.Serialize(new { expectedVersion = "9007199254740993", reviewIds = ids })));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal("9007199254740993", owner.UnorderedSelection!.ExpectedVersion);
        Assert.Equal(ids, owner.UnorderedSelection.ReviewIds);
        Assert.Equal("SYN-unordered-key", owner.Metadata!.IdempotencyKey);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-original", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("100.00", body.GetProperty("invoice").GetProperty("amounts").GetProperty("net").GetString());
    }

    [Theory]
    [InlineData("unknown")] [InlineData("duplicate")] [InlineData("missing")] [InlineData("bad-version")]
    [InlineData("empty")] [InlineData("duplicate-review")] [InlineData("query")] [InlineData("metadata")] [InlineData("media")]
    public async Task Unordered_invoice_match_rejects_bad_transport_before_the_owner(string defect)
    {
        var owner = new IncomingInvoiceHttpOwner(); using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        var id = Guid.NewGuid(); var body = JsonSerializer.Serialize(new { expectedVersion = "1", reviewIds = new[] { id } });
        if (defect == "unknown") body = body[..^1] + ",\"expectedNet\":100}";
        if (defect == "duplicate") body = body[..^1] + ",\"expectedVersion\":\"2\"}";
        if (defect == "missing") body = "{}";
        if (defect == "bad-version") body = body.Replace("\"1\"", "\"01\"", StringComparison.Ordinal);
        if (defect == "empty") body = "{\"expectedVersion\":\"1\",\"reviewIds\":[]}";
        if (defect == "duplicate-review") body = JsonSerializer.Serialize(new { expectedVersion = "1", reviewIds = new[] { id, id } });
        using var request = Post(UnorderedInvoicePath(owner) + (defect == "query" ? "?companyId=foreign" : ""), "SYN-unordered-key", body,
            defect == "media" ? "text/plain" : "application/json");
        if (defect == "metadata") request.Headers.Remove("Idempotency-Key");
        using var response = await client.SendAsync(request);
        Assert.Equal(defect == "media" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(owner.UnorderedSelection); Assert.Null(owner.Metadata);
    }

    [Fact]
    public async Task Unordered_match_route_requires_native_Match_and_default_DI_keeps_the_real_owner()
    {
        var owner = new IncomingInvoiceHttpOwner(); using var host = UnorderedInvoiceHost(owner, false); using var client = CreateClient(host);
        using var response = await client.SendAsync(Post(UnorderedInvoicePath(owner), "SYN-key",
            JsonSerializer.Serialize(new { expectedVersion = "1", reviewIds = new[] { Guid.NewGuid() } })));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); Assert.Null(owner.UnorderedSelection);
        var endpoint = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(x => x.Endpoints).OfType<RouteEndpoint>(),
            x => x.RoutePattern.RawText == PurchaseIncomingInvoiceWireV1.Path + "/{id:guid}/unordered-matching");
        Assert.Equal([PurchaseIncomingInvoicePermissionNamesV1.Match], endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Where(x => !string.IsNullOrEmpty(x.Policy)).Select(x => x.Policy!).ToArray());
        using var scope = factory.Services.CreateScope();
        Assert.IsType<PurchaseUnorderedInvoiceMatchSourceV1>(scope.ServiceProvider.GetRequiredService<IPurchaseUnorderedInvoiceMatchSourceV1>());
    }

    private WebApplicationFactory<Program> UnorderedInvoiceHost(IncomingInvoiceHttpOwner owner, bool granted = true) =>
        IncomingInvoiceHost(owner).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IErpAuthorizationService>(); services.AddSingleton<IErpAuthorizationService>(new UnorderedInvoiceHttpAuthority(granted));
        }));
    private static string UnorderedInvoicePath(IncomingInvoiceHttpOwner owner) => PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}/unordered-matching";
    private sealed partial class IncomingInvoiceHttpOwner
    {
        public PurchaseIncomingInvoiceUnorderedMatchRequestV1? UnorderedSelection { get; private set; }
        public Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedAsync(Guid id, PurchaseIncomingInvoiceUnorderedMatchRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken token = default)
        { Assert.Equal(Id, id); UnorderedSelection = request; return Answer(request.ExpectedVersion, metadata); }
    }
    private sealed class UnorderedInvoiceHttpAuthority(bool granted) : IErpAuthorizationService
    {
        private static PermissionScope Scope(bool allowed) => new(allowed, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        private bool Allows(string name, Guid company) => granted && company == CompanyA && name == PurchaseIncomingInvoicePermissionNamesV1.Match;
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Allows(permission, companyId));
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Scope(Allows(permission, companyId)));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions, CancellationToken token = default) =>
            Task.FromResult(new AuthorizationSnapshot("SYN-match", new HashSet<Guid> { CompanyA }, permissions.ToDictionary(x => x, x => Scope(Allows(x, companyId)), StringComparer.Ordinal)));
    }
}
