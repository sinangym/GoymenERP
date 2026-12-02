using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingUnorderedCommercialReviewsHttpAcceptanceTests
{
    [Fact]
    public async Task Service_control_HTTP_uses_only_its_narrow_authority_lossless_preview_and_original_replay_metadata()
    {
        var owner = new ServiceControlHttpOwner(); using var host = ServiceControlHost(owner); using var client = CreateClient(host);
        var subject = new PurchaseUnorderedServiceControlSubjectV1(AcceptanceId, PurchaseOrderLineId, "1", PurchaseServiceOrderKind.ServicePurchase);
        using var preview = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, PurchasingEndpoints.UnorderedServiceControlsPath + "/preview")
        { Content = new StringContent(JsonSerializer.Serialize(subject, PurchasingJson.Options), System.Text.Encoding.UTF8, "application/json") });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode); AssertPrivateNoStore(preview); Assert.Null(owner.Metadata);
        var data = JsonDocument.Parse(await preview.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("9007199254740993.123456", data.GetProperty("quantity").GetString());
        Assert.Equal("9007199254740993", data.GetProperty("unitProfileVersion").GetString());
        var request = new RecordPurchaseUnorderedServiceControlV1(Guid.NewGuid(), "0", subject, PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN delivery control");
        using var response = await client.SendAsync(Post(PurchasingEndpoints.UnorderedServiceControlsPath, "service-control-native", JsonSerializer.Serialize(request, PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal("service-control-native", owner.Metadata!.IdempotencyKey);
        Assert.Equal("SYN-control-original", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed"))); Assert.Null(response.Headers.Location);
        using var retained = await client.GetAsync(PurchasingEndpoints.UnorderedServiceControlsPath + $"/{AcceptanceId:D}/{PurchaseOrderLineId:D}");
        Assert.Equal(HttpStatusCode.OK, retained.StatusCode); AssertPrivateNoStore(retained);
    }

    [Theory]
    [InlineData("unknown")] [InlineData("duplicate")] [InlineData("metadata")] [InlineData("query")] [InlineData("grant")]
    public async Task Service_control_transport_rejects_broadened_input_and_other_grants_without_calling_owner(string fault)
    {
        var owner = new ServiceControlHttpOwner(); using var host = ServiceControlHost(owner, fault != "grant"); using var client = CreateClient(host);
        var request = new RecordPurchaseUnorderedServiceControlV1(Guid.NewGuid(), "0", new(AcceptanceId, PurchaseOrderLineId, "1", PurchaseServiceOrderKind.ServicePurchase),
            PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN delivery");
        var body = JsonSerializer.Serialize(request, PurchasingJson.Options);
        if (fault == "unknown") body = body[..^1] + ",\"companyId\":\"" + CompanyA + "\"}";
        if (fault == "duplicate") body = body[..^1] + ",\"expectedVersion\":\"0\"}";
        using var http = Post(PurchasingEndpoints.UnorderedServiceControlsPath + (fault == "query" ? "?approve=true" : ""), "service-invalid", body);
        if (fault == "metadata") http.Headers.Remove("Idempotency-Key");
        using var response = await client.SendAsync(http);
        Assert.Equal(fault == "grant" ? HttpStatusCode.Forbidden : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, owner.RecordCalls); Assert.Null(owner.Metadata);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> ServiceControlHost(ServiceControlHttpOwner owner, bool granted = true) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPurchaseUnorderedServiceControlV1>(); services.AddSingleton<IPurchaseUnorderedServiceControlV1>(owner);
            services.RemoveAll<IErpAuthorizationService>(); services.AddSingleton<IErpAuthorizationService>(new ServiceControlHttpAuthority(granted));
        }));
    // Explicit transport owner only; actual issuer/SoD/claims/rollback use the native SQL fixture.
    private sealed class ServiceControlHttpOwner : IPurchaseUnorderedServiceControlV1
    {
        public int RecordCalls { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }
        private PurchaseUnorderedServiceControlRecordV1? retained;
        public Task<PurchaseUnorderedServiceControlRecordV1?> ReadRecordedAsync(Guid acceptanceId, Guid lineId, CancellationToken token = default) => Task.FromResult(retained);
        public Task<PurchaseUnorderedServiceControlFactsV1> ReadPreviewAsync(PurchaseUnorderedServiceControlSubjectV1 subject, CancellationToken token = default) => Task.FromResult(Facts(subject));
        public Task<PurchaseUnorderedServiceControlWriteV1> RecordAsync(RecordPurchaseUnorderedServiceControlV1 request, PurchasingCommandMetadata metadata, CancellationToken token = default)
        {
            RecordCalls++; Metadata = metadata; retained = new(1, request, Facts(request.Subject), "SYN-controller", DateTimeOffset.Parse("2026-11-29T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
            return Task.FromResult(new PurchaseUnorderedServiceControlWriteV1(retained, true, "SYN-control-original"));
        }
        private static PurchaseUnorderedServiceControlFactsV1 Facts(PurchaseUnorderedServiceControlSubjectV1 subject)
        {
            var at = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero); var profile = Guid.NewGuid();
            var source = new PurchaseUnorderedAcceptanceSourceV1(CompanyA, subject.AcceptanceId, subject.AcceptanceLineId, 1,
                Guid.NewGuid(), Guid.NewGuid(), new PurchaseUnorderedServiceSubjectV1(Guid.NewGuid(), "1"), UnitId,
                "9007199254740993.123456", "9007199254740993.123456", at, new(Guid.NewGuid(), 1, new string('a', 64), "SYN-line"), []) { Declaration = new(new(2026, 11, 29), null) };
            var occurrence = new PurchaseUnorderedAcceptanceRecordV1(source, "1", "1", new(profile, 9007199254740993L), "SYN-recorder", at);
            return new(occurrence, new(CompanyA, UnitId, "SAAT", "time", false, occurrence.UnitProfile, 6, true, new(2026, 1, 1), null), 9007199254740993.123456m);
        }
    }
    private sealed class ServiceControlHttpAuthority(bool granted) : IErpAuthorizationService
    {
        private static PermissionScope Scope(bool value) => new(value, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        private bool Allows(string permission, Guid company) => granted && company == CompanyA && permission == PurchaseUnorderedServiceControlContractV1.Permission;
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Allows(permission, companyId));
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) => Task.FromResult(Scope(Allows(permission, companyId)));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions, CancellationToken token = default) => Task.FromResult(new AuthorizationSnapshot("SYN-service-control", new HashSet<Guid> { CompanyA }, permissions.ToDictionary(x => x, x => Scope(Allows(x, companyId)), StringComparer.Ordinal)));
    }
}
