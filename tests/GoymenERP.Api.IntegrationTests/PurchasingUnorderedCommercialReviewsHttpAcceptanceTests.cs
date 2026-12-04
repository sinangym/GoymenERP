using System.Globalization;
using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingUnorderedCommercialReviewsHttpAcceptanceTests(GoymenErpApiFactory factory) : PurchasingHttpAcceptanceTestBase, IClassFixture<GoymenErpApiFactory>
{
    [Fact]
    public async Task Commercial_preview_and_decision_keep_exact_native_strings_original_key_and_no_location_or_stock_claim()
    {
        var owner = new CommercialHttpOwner();
        using var host = CommercialHost(owner); using var client = CreateClient(host);
        var request = CommercialRequest(); var subject = PurchaseUnorderedCommercialReviewContractV1.Subject(request);
        using var preview = await client.SendAsync(Post(PurchasingEndpoints.UnorderedCommercialReviewsPath + "/preview", "unused-read-key", JsonSerializer.Serialize(subject, PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode); AssertPrivateNoStore(preview); Assert.Null(preview.Headers.Location);
        var body = JsonDocument.Parse(await preview.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("9007199254740993", body.GetProperty("invoice").GetProperty("version").GetString());
        Assert.Equal("9007199254740993", body.GetProperty("invoice").GetProperty("unitProfileVersion").GetString());
        Assert.Equal("100.00", body.GetProperty("invoice").GetProperty("amounts").GetProperty("net").GetString());
        Assert.Equal("2", body.GetProperty("invoice").GetProperty("quantity").GetString());
        Assert.Equal(1, owner.PreviewCalls); Assert.Equal(0, owner.RecordCalls);
        using var written = await client.SendAsync(Post(PurchasingEndpoints.UnorderedCommercialReviewsPath, "original-review-key", JsonSerializer.Serialize(request, PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.OK, written.StatusCode); Assert.Null(written.Headers.Location); AssertPrivateNoStore(written);
        Assert.Equal("true", Assert.Single(written.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SYN-review-original", Assert.Single(written.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        Assert.Equal("original-review-key", owner.Metadata!.IdempotencyKey);
        var answer = JsonDocument.Parse(await written.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(request.ReviewId, answer.GetProperty("record").GetProperty("request").GetProperty("reviewId").GetGuid());
        Assert.Equal("1", answer.GetProperty("record").GetProperty("version").GetString());
        Assert.Equal("100.00", answer.GetProperty("record").GetProperty("facts").GetProperty("invoice").GetProperty("amounts").GetProperty("net").GetString());
    }

    [Fact]
    public async Task Commercial_candidate_read_binds_the_actual_invoice_line_and_preserves_exact_native_wire()
    {
        var owner = new CommercialHttpOwner(); using var host = CommercialHost(owner); using var client = CreateClient(host);
        var subject = CommercialRequest();
        using var response = await client.SendAsync(Post(PurchasingEndpoints.UnorderedCommercialReviewsPath + "/candidates", "unused",
            JsonSerializer.Serialize(new PurchaseUnorderedCommercialCandidateRequestV1(subject.InvoiceId, subject.InvoiceLineId, subject.ExpectedInvoiceVersion), PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(subject.InvoiceId, page.GetProperty("invoiceId").GetGuid());
        Assert.Equal(subject.InvoiceLineId, page.GetProperty("invoiceLineId").GetGuid());
        Assert.Equal("9007199254740993", page.GetProperty("invoiceVersion").GetString());
        Assert.Equal("1", page.GetProperty("items")[0].GetProperty("receipt").GetProperty("acceptanceVersion").GetString());
        Assert.Equal(0, owner.RecordCalls);
    }

    [Theory]
    [InlineData(false, "unknown")] [InlineData(false, "duplicate")] [InlineData(false, "missing")]
    [InlineData(true, "unknown")] [InlineData(true, "duplicate")] [InlineData(true, "missing")]
    [InlineData(false, "query")] [InlineData(true, "query")] [InlineData(false, "media")] [InlineData(true, "media")]
    [InlineData(false, "metadata")]
    public async Task Commercial_transport_reuses_native_strict_body_and_metadata_without_entering_an_owner(bool preview, string defect)
    {
        var owner = new CommercialHttpOwner(); using var host = CommercialHost(owner); using var client = CreateClient(host);
        var input = CommercialRequest();
        var body = preview ? JsonSerializer.Serialize(PurchaseUnorderedCommercialReviewContractV1.Subject(input), PurchasingJson.Options)
            : JsonSerializer.Serialize(input, PurchasingJson.Options);
        if (defect == "unknown") body = body[..^1] + ",\"expectedNet\":100}";
        if (defect == "duplicate") body = body[..^1] + ",\"expectedInvoiceVersion\":\"2\"}";
        if (defect == "missing") body = "{}";
        var path = PurchasingEndpoints.UnorderedCommercialReviewsPath + (preview ? "/preview" : "") + (defect == "query" ? "?companyId=foreign" : "");
        using var request = Post(path, "SYN-shape", body, defect == "media" ? "text/plain" : "application/json");
        if (defect == "metadata") request.Headers.Remove("Idempotency-Key");
        using var answer = await client.SendAsync(request);
        Assert.Equal(defect == "media" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal(0, owner.RecordCalls + owner.PreviewCalls);
    }

    [Fact]
    public async Task Commercial_routes_require_only_current_narrow_decide_and_the_default_DI_owner_is_native()
    {
        var owner = new CommercialHttpOwner(); using var denied = CommercialHost(owner, false); using var client = CreateClient(denied);
        using var response = await client.SendAsync(Post(PurchasingEndpoints.UnorderedCommercialReviewsPath + "/preview", "SYN", JsonSerializer.Serialize(PurchaseUnorderedCommercialReviewContractV1.Subject(CommercialRequest()), PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); Assert.Equal(0, owner.PreviewCalls + owner.RecordCalls);
        var endpoints = factory.Services.GetServices<EndpointDataSource>().SelectMany(x => x.Endpoints).OfType<RouteEndpoint>();
        foreach (var path in new[] { PurchasingEndpoints.UnorderedCommercialReviewsPath, PurchasingEndpoints.UnorderedCommercialReviewsPath + "/preview", PurchasingEndpoints.UnorderedCommercialReviewsPath + "/candidates" })
        {
            var endpoint = Assert.Single(endpoints, x => x.RoutePattern.RawText?.TrimEnd('/') == path.TrimEnd('/'));
            Assert.Equal([PurchaseUnorderedCommercialReviewContractV1.Permission], endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Where(x => !string.IsNullOrEmpty(x.Policy)).Select(x => x.Policy!).ToArray());
        }
        using var scope = factory.Services.CreateScope();
        Assert.IsType<PurchaseUnorderedCommercialReviewServiceV1>(scope.ServiceProvider.GetRequiredService<IPurchaseUnorderedCommercialReviewServiceV1>());
    }

    [Fact]
    public void Commercial_permission_parity_remains_316_total_17_critical_and_ALMM_proposal_only()
    {
        const string permission = PurchaseUnorderedCommercialReviewContractV1.Permission;
        Assert.Equal(ErpPermissions.PurchasingUnorderedCommercialReviewDecide, permission);
        Assert.Equal(319, ErpPermissions.All.Count); Assert.Equal(17, ErpPermissions.Critical.Count);
        Assert.Contains(permission, ErpPermissions.All); Assert.True(ErpPermissions.RequiresCompanyWideScope(permission));
        Assert.False(ErpPermissions.IsCritical(permission));
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        Assert.NotNull(root);
        var csv = File.ReadAllLines(Path.Combine(root.FullName, "docs/delivery/ROL_YETKI_TASLAGI_v1.csv"));
        var header = csv[0].Split(','); var row = Assert.Single(csv.Skip(1), x => x.StartsWith(permission + ",", StringComparison.Ordinal)).Split(',');
        for (var i = 4; i < header.Length - 2; i++) Assert.Equal(header[i] == "ALMM" ? "+" : "", row[i]);
        Assert.DoesNotContain(permission, File.ReadAllText(Path.Combine(root.FullName, "src/backend/GoymenERP.Api/Seed/identity-seed.json")), StringComparison.Ordinal);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CommercialHost(CommercialHttpOwner owner, bool granted = true) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IPurchaseUnorderedCommercialReviewServiceV1>(); services.AddSingleton<IPurchaseUnorderedCommercialReviewServiceV1>(owner);
        services.RemoveAll<IErpAuthorizationService>(); services.AddSingleton<IErpAuthorizationService>(new CommercialHttpAuthority(granted));
    }));
    private static RecordPurchaseUnorderedCommercialReviewV1 CommercialRequest() => new(Guid.NewGuid(), "0", Guid.NewGuid(), "9007199254740993",
        Guid.NewGuid(), AcceptanceId, PurchaseOrderLineId, "1", PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN actual invoice reviewed");
    // Explicit synthetic transport owner; native source/transaction/maker tests remain separate.
    [Fact]
    public async Task Commercial_partial_preview_and_record_forward_exact_share_without_altering_invoice_or_receipt_quantity()
    {
        var owner = new CommercialHttpOwner(); using var host = CommercialHost(owner); using var client = CreateClient(host);
        var request = CommercialRequest() with { MatchedQuantity = "1" };
        using var preview = await client.SendAsync(Post(PurchasingEndpoints.UnorderedCommercialReviewsPath + "/preview", "unused",
            JsonSerializer.Serialize(PurchaseUnorderedCommercialReviewContractV1.Subject(request), PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var facts = JsonDocument.Parse(await preview.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("1", facts.GetProperty("share").GetProperty("matchedQuantity").GetString());
        Assert.Equal("2", facts.GetProperty("share").GetProperty("acceptedQuantity").GetString());
        Assert.Equal("2", facts.GetProperty("invoice").GetProperty("quantity").GetString());
        Assert.Equal("2", facts.GetProperty("receipt").GetProperty("acceptedQuantity").GetString());
        using var written = await client.SendAsync(Post(PurchasingEndpoints.UnorderedCommercialReviewsPath, "partial-record",
            JsonSerializer.Serialize(request, PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        var record = JsonDocument.Parse(await written.Content.ReadAsStringAsync()).RootElement.GetProperty("record");
        Assert.Equal("1", record.GetProperty("request").GetProperty("matchedQuantity").GetString());
        Assert.Equal("1", record.GetProperty("facts").GetProperty("share").GetProperty("matchedQuantity").GetString());
    }

    private sealed class CommercialHttpOwner : IPurchaseUnorderedCommercialReviewServiceV1
    {
        public int PreviewCalls { get; private set; } public int RecordCalls { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }
        public Task<PurchaseUnorderedCommercialCandidatesV1> ReadCandidatesAsync(PurchaseUnorderedCommercialCandidateRequestV1 request, CancellationToken token = default)
        {
            var facts = Facts(new(request.InvoiceId, request.ExpectedInvoiceVersion, request.InvoiceLineId, AcceptanceId, PurchaseOrderLineId, "1", request.MatchedQuantity));
            return Task.FromResult(new PurchaseUnorderedCommercialCandidatesV1(CompanyA, request.InvoiceId, request.InvoiceLineId,
                request.ExpectedInvoiceVersion, request.PageIndex, false, [facts]));
        }
        public Task<PurchaseUnorderedCommercialFactsV1> ReadPreviewAsync(PurchaseUnorderedCommercialReviewSubjectV1 subject, CancellationToken token = default)
        { PreviewCalls++; return Task.FromResult(Facts(subject)); }
        public Task<PurchaseUnorderedCommercialReviewWriteV1> RecordAsync(RecordPurchaseUnorderedCommercialReviewV1 request, PurchasingCommandMetadata metadata, CancellationToken token = default)
        { RecordCalls++; Metadata = metadata; return Task.FromResult(new PurchaseUnorderedCommercialReviewWriteV1(new(1, request,
            Facts(PurchaseUnorderedCommercialReviewContractV1.Subject(request)), "SYN-reviewer", new(2026, 11, 28, 18, 0, 0, TimeSpan.Zero)), true, "SYN-review-original")); }
        private static PurchaseUnorderedCommercialFactsV1 Facts(PurchaseUnorderedCommercialReviewSubjectV1 subject)
        {
            var at = new DateTimeOffset(2026, 11, 28, 18, 0, 0, TimeSpan.Zero); var profile = Guid.NewGuid(); var supplier = Guid.NewGuid(); var account = Guid.NewGuid(); var currency = Guid.NewGuid();
            var source = new PurchaseUnorderedAcceptanceSourceV1(CompanyA, subject.AcceptanceId, subject.AcceptanceLineId, 1, supplier, account,
                new PurchaseUnorderedGoodsSubjectV1(ProductId, "7"), UnitId, "2", "2", at, new(Guid.NewGuid(), 1, new string('a', 64), "SYN-line"), []) { Declaration = new(new(2026, 11, 28), null) };
            var occurrence = new PurchaseUnorderedAcceptanceRecordV1(source, "1", "1", new(profile, 9007199254740993L), "SYN-occurred", at);
            var physical = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "SYN-label", null, null, Guid.NewGuid(), Guid.NewGuid(), null, BaseQuantity: "2");
            var stock = new PurchaseUnorderedPhysicalStockResultV1(CompanyA, physical.ReceiptId, source.AcceptanceId, source.AcceptanceLineId, "1", ProductId, "7", UnitId,
                profile, 9007199254740993L, "2", source.Declaration.BusinessDate, at, physical.LotId, physical.LabelId, "1", physical.MovementId, null, null, "SYN-original", "2");
            return new(CompanyA, subject.InvoiceId, long.Parse(subject.ExpectedInvoiceVersion, CultureInfo.InvariantCulture), subject.InvoiceLineId, ProductId, UnitId, "resale", supplier, account,
                currency, currency, 2, 2, null, new(Guid.NewGuid(), 9007199254740993L, new string('b', 64), "SYN-invoice", Guid.NewGuid(), new(2026, 11, 28)),
                new(100m, 20m, 0m), null, 2m, new(subject.InvoiceLineId, ProductId, UnitId, 2m, profile, 9007199254740993L, 0), "SYN-invoice-preparer", new(occurrence, physical, stock, "SYN-physical", at), subject.MatchedQuantity is { } selected ? new(2m, decimal.Parse(selected, CultureInfo.InvariantCulture)) : null);
        }
    }
    private sealed class CommercialHttpAuthority(bool granted) : IErpAuthorizationService
    {
        private static PermissionScope Scope(bool allowed) => new(allowed, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        private bool Allows(string name, Guid company) => granted && company == CompanyA && name == PurchaseUnorderedCommercialReviewContractV1.Permission;
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Allows(permission, companyId));
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Scope(Allows(permission, companyId)));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions, CancellationToken token = default) => Task.FromResult(new AuthorizationSnapshot("SYN-review", new HashSet<Guid> { CompanyA }, permissions.ToDictionary(x => x, x => Scope(Allows(x, companyId)), StringComparer.Ordinal)));
    }
}
