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

public sealed partial class PurchasingIncomingInvoicesHttpAcceptanceTests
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

    [Fact]
    public async Task Unordered_match_options_reload_is_metadata_free_lossless_and_uses_only_Match()
    {
        var owner = new IncomingInvoiceHttpOwner(); using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        using var response = await client.GetAsync(UnorderedInvoiceOptionsPath(owner) + "?expectedVersion=9007199254740993&pageIndex=0");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal("9007199254740993", owner.OptionsVersion); Assert.Null(owner.Metadata);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("9007199254740993", body.GetProperty("invoiceVersion").GetString());
        Assert.Equal("9007199254740993", body.GetProperty("items")[0].GetProperty("unitProfileVersion").GetString());
        Assert.Equal("100.00", body.GetProperty("items")[0].GetProperty("amounts").GetProperty("net").GetString());
        Assert.Equal("10", body.GetProperty("items")[0].GetProperty("quantity").GetString());
        Assert.False(response.Headers.Contains("Idempotency-Replayed"));
        var endpoint = Assert.Single(factory.Services.GetServices<EndpointDataSource>().SelectMany(x => x.Endpoints).OfType<RouteEndpoint>(),
            x => x.RoutePattern.RawText == PurchaseIncomingInvoiceWireV1.Path + "/{id:guid}/unordered-match-options");
        Assert.Equal([PurchaseIncomingInvoicePermissionNamesV1.Match], endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Where(x => !string.IsNullOrEmpty(x.Policy)).Select(x => x.Policy!).ToArray());
    }

    [Theory]
    [InlineData("?expectedVersion=01")]
    [InlineData("?expectedVersion=0")]
    [InlineData("?expectedVersion=1&companyId=foreign")]
    [InlineData("?expectedVersion=1&expectedVersion=1")]
    [InlineData("?expectedVersion=1&pageIndex=-1")]
    [InlineData("?expectedVersion=1&pageIndex=00")]
    [InlineData("?expectedVersion=1&pageIndex=0&pageIndex=0")]
    [InlineData("")]
    public async Task Unordered_match_options_rejects_foreign_or_noncanonical_query_before_owner(string query)
    {
        var owner = new IncomingInvoiceHttpOwner(); using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        using var response = await client.GetAsync(UnorderedInvoiceOptionsPath(owner) + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); Assert.Null(owner.OptionsVersion); Assert.Null(owner.Metadata);
    }

    private WebApplicationFactory<Program> UnorderedInvoiceHost(IncomingInvoiceHttpOwner owner, bool granted = true) =>
        IncomingInvoiceHost(owner).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IErpAuthorizationService>(); services.AddSingleton<IErpAuthorizationService>(new UnorderedInvoiceHttpAuthority(granted));
        }));
    private static string UnorderedInvoicePath(IncomingInvoiceHttpOwner owner) => PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}/unordered-matching";
    private static string UnorderedInvoiceOptionsPath(IncomingInvoiceHttpOwner owner) => PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}/unordered-match-options";
    private sealed partial class IncomingInvoiceHttpOwner
    {
        public string? OptionsVersion { get; private set; }
        public Task<PurchaseUnorderedInvoiceMatchOptionsV1> ReadUnorderedMatchOptionsAsync(Guid id, string expectedVersion,
            int pageIndex = 0, CancellationToken token = default)
        {
            Assert.Equal(Id, id); OptionsVersion = expectedVersion;
            return Task.FromResult(new PurchaseUnorderedInvoiceMatchOptionsV1(id, expectedVersion, pageIndex, false,
                [new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                    Guid.NewGuid(), "9007199254740993", "10", Guid.NewGuid(), new("100.00", "20.00", "0.00", "120.00"), null)]));
        }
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
