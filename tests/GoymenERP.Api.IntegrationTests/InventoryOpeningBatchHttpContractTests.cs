using System.Net;
using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-b review A P2-2 on the real routes (a stubbed owner proves the HTTP shape, not SQL or authority acceptance): the first
/// submit is 201 without replay headers and a replay of the same key is 200 with <c>Idempotency-Replayed</c> and the original
/// correlation; a decision replay carries the same headers; a refused approval names its closed code and lines instead of a
/// code-less 503; YOL-D55's exclusion replays with the same headers and a line that is not pending is 422 naming it, and
/// the pending-line read refuses a batch that is not incomplete with its closed code. SENTETIK values only.
/// </summary>
public sealed class InventoryOpeningBatchHttpContractTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private static readonly Guid BatchId = Guid.Parse("33333333-4444-4555-8666-777777777777");
    private const string Sha = "abababababababababababababababababababababababababababababababab";

    [Fact]
    public async Task Submit_is_201_first_and_200_with_both_replay_headers_on_a_replay()
    {
        var stub = new Stub(); using var host = Host(stub);
        using var client = Client(host);

        using var first = await client.SendAsync(Submit("SENTETIK-submit"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        Assert.False(first.Headers.Contains("Idempotency-Original-Correlation-Id"));

        stub.ReplaySubmit = true;
        using var replay = await client.SendAsync(Submit("SENTETIK-submit"));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("SENTETIK-original-submit", replay.Headers.GetValues("Idempotency-Original-Correlation-Id").Single());
        Assert.Contains(BatchId.ToString("D"), await replay.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_decision_replay_carries_the_replay_headers_and_a_refusal_keeps_its_closed_code_and_lines()
    {
        var stub = new Stub { ReplayDecision = true }; using var host = Host(stub);
        using var client = Client(host);

        using var replay = await client.SendAsync(Decide("SENTETIK-decide"));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("SENTETIK-original-decide", replay.Headers.GetValues("Idempotency-Original-Correlation-Id").Single());

        stub.Refusal = new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.ApplyRefused,
            [new InventoryOpeningBatchIssueV1(2, "*", InventoryOpeningCodesV1.ProductIneligible)]);
        using var refused = await client.SendAsync(Decide("SENTETIK-decide-2"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains(InventoryOpeningBatchCodesV1.ApplyRefused, body, StringComparison.Ordinal);
        Assert.Contains(InventoryOpeningCodesV1.ProductIneligible, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_exclusion_replay_carries_the_replay_headers_and_a_line_not_pending_is_422_naming_it()
    {
        var stub = new Stub { ReplayDecision = true }; using var host = Host(stub);
        using var client = Client(host);

        using var replay = await client.SendAsync(Exclude("SENTETIK-exclude"));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("SENTETIK-original-decide", replay.Headers.GetValues("Idempotency-Original-Correlation-Id").Single());

        stub.Refusal = new InventoryOpeningBatchException(422, InventoryOpeningBatchCodesV1.LinesInvalid,
            [new InventoryOpeningBatchIssueV1(3, "lineNumbers", InventoryOpeningBatchCodesV1.LineNotPending),
                new InventoryOpeningBatchIssueV1(4, "lineNumbers", InventoryOpeningBatchCodesV1.LineNotBlocked)]);
        using var refused = await client.SendAsync(Exclude("SENTETIK-exclude-2"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains(InventoryOpeningBatchCodesV1.LinesInvalid, body, StringComparison.Ordinal);
        Assert.Contains(InventoryOpeningBatchCodesV1.LineNotPending, body, StringComparison.Ordinal);
        Assert.Contains(InventoryOpeningBatchCodesV1.LineNotBlocked, body, StringComparison.Ordinal);

        stub.Refusal = new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.NotIncomplete);
        using var complete = await client.GetAsync($"{InventoryOpeningBatchHttpCodesV1.Path}/{BatchId:D}/pending-lines");
        Assert.Equal(HttpStatusCode.Conflict, complete.StatusCode);
        Assert.Contains(InventoryOpeningBatchCodesV1.NotIncomplete, await complete.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static HttpRequestMessage Exclude(string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{InventoryOpeningBatchHttpCodesV1.Path}/{BatchId:D}/exclusions");
        request.Headers.Add("Idempotency-Key", key);
        request.Content = new StringContent($"{{\"expectedVersion\":2,\"contentSha256\":\"{Sha}\",\"lineNumbers\":[3],\"reason\":\"SENTETIK\"}}",
            Encoding.UTF8, "application/json");
        return request;
    }

    private static HttpClient Client(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        return client;
    }

    private static HttpRequestMessage Submit(string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, InventoryOpeningBatchHttpCodesV1.Path);
        request.Headers.Add("Idempotency-Key", key);
        request.Content = new StringContent(
            $"{{\"fileName\":\"SENTETIK.csv\",\"countedOn\":\"2026-12-31\",\"content\":\"U0VOVEVUSUs=\",\"expectedContentSha256\":\"{Sha}\"}}",
            Encoding.UTF8, "application/json");
        return request;
    }

    private static HttpRequestMessage Decide(string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{InventoryOpeningBatchHttpCodesV1.Path}/{BatchId:D}/decision");
        request.Headers.Add("Idempotency-Key", key);
        request.Content = new StringContent($"{{\"approve\":true,\"expectedVersion\":1,\"contentSha256\":\"{Sha}\",\"reason\":null}}",
            Encoding.UTF8, "application/json");
        return request;
    }

    private WebApplicationFactory<Program> Host(Stub stub) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // Synthetic HTTP authority only; the registered names are not seeded role grants.
            services.RemoveAll<IErpAuthorizationService>();
            services.AddSingleton<IErpAuthorizationService>(new HttpAuthority());
            services.RemoveAll<IInventoryOpeningBatchServiceV1>();
            services.AddSingleton<IInventoryOpeningBatchServiceV1>(stub);
        }));

    private static InventoryOpeningBatchViewV1 View(string status) => new(BatchId, status, "SENTETIK.csv", Sha, new DateOnly(2026, 12, 31),
        1, "1.000", "SENTETIK-preparer", DateTimeOffset.Parse("2026-12-02T17:00:00Z"),
        status == InventoryOpeningBatchStatusesV1.Submitted ? null : "SENTETIK-approver",
        status == InventoryOpeningBatchStatusesV1.Submitted ? null : DateTimeOffset.Parse("2026-12-02T18:00:00Z"), null,
        status == InventoryOpeningBatchStatusesV1.Submitted ? 1 : 2, status == InventoryOpeningBatchStatusesV1.Approved ? 1 : 0, 0, null);

    private sealed class HttpAuthority : IErpAuthorizationService
    {
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId).IsGranted);
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-opening-batch", new HashSet<Guid> { TestCompanyIds.CompanyA },
                permissions.ToDictionary(permission => permission, permission => Scope(permission, companyId), StringComparer.Ordinal)));
        private static PermissionScope Scope(string permission, Guid companyId) =>
            companyId == TestCompanyIds.CompanyA && (permission == ErpPermissions.InventoryOpeningStockRecord
                || permission == ErpPermissions.InventoryOpeningStockApprove)
                ? new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied;
    }

    private sealed class Stub : IInventoryOpeningBatchServiceV1
    {
        public bool ReplaySubmit { get; set; }
        public bool ReplayDecision { get; set; }
        public InventoryOpeningBatchException? Refusal { get; set; }

        public Task<InventoryOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, DateOnly countedOn, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used");

        public Task<InventoryOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content, DateOnly countedOn,
            string expectedContentSha256, InventoryCommandMetadata metadata, CancellationToken cancellationToken) =>
            Task.FromResult(new InventoryOpeningBatchSubmitResultV1(View(InventoryOpeningBatchStatusesV1.Submitted), ReplaySubmit,
                ReplaySubmit ? "SENTETIK-original-submit" : null));

        public Task<InventoryOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId, DecideInventoryOpeningBatchV1 request,
            InventoryCommandMetadata metadata, CancellationToken cancellationToken)
        {
            if (Refusal is not null) throw Refusal;
            return Task.FromResult(new InventoryOpeningBatchDecisionOutcomeV1(
                new InventoryOpeningBatchDecisionResultV1(View(InventoryOpeningBatchStatusesV1.Approved), 1, 1), ReplayDecision,
                ReplayDecision ? "SENTETIK-original-decide" : null));
        }

        public Task<InventoryOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used");

        public Task<InventoryOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used");

        public Task<InventoryOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken) =>
            throw (Exception?)Refusal ?? new InvalidOperationException("not used");

        public Task<InventoryOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeInventoryOpeningBatchLinesV1 request,
            InventoryCommandMetadata metadata, CancellationToken cancellationToken) => DecideAsync(batchId,
            new DecideInventoryOpeningBatchV1(true, request.ExpectedVersion, request.ContentSha256, null), metadata, cancellationToken);
    }
}
