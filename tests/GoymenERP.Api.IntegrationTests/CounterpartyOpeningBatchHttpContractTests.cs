using System.Net;
using System.Text;
using GoymenERP.Api.Contracts;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-c (YOL-D51) on the real Cari routes (a stubbed owner proves the HTTP shape, not SQL or authority acceptance): the
/// first submit is 201 without replay headers and a replay of the same key is 200 with <c>Idempotency-Replayed</c> and the
/// original correlation; a decision and an exclusion replay carry the same headers; a refused approval names its closed
/// code and lines, a code outside the closed set is a code-less 503; the line page binds only offset and limit (any other
/// key is 400 with the page code); the Cari
/// client contract still guards every write; and a body that is not JSON is 415. SENTETIK values only.
/// </summary>
public sealed class CounterpartyOpeningBatchHttpContractTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private const string Path = "/api/v1/counterparties/opening-batches";
    private const string Sha = "cdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcd";
    private static readonly Guid BatchId = Guid.Parse("44444444-5555-4666-8777-888888888888");

    [Fact]
    public async Task Submit_is_201_first_and_200_with_both_replay_headers_on_a_replay()
    {
        var stub = new Stub(); using var host = Host(stub);
        using var client = Client(host);

        using var first = await client.SendAsync(Submit("SENTETIK-cari-submit"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        Assert.False(first.Headers.Contains("Idempotency-Original-Correlation-Id"));
        Assert.True(first.Headers.CacheControl is { Private: true, NoStore: true });

        stub.ReplaySubmit = true;
        using var replay = await client.SendAsync(Submit("SENTETIK-cari-submit"));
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

        using var replay = await client.SendAsync(Decide("SENTETIK-cari-decide"));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("SENTETIK-original-decide", replay.Headers.GetValues("Idempotency-Original-Correlation-Id").Single());

        stub.Refusal = new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.Stale,
            [new CounterpartyOpeningBatchIssueV1(4, "taxId", CounterpartyOpeningBatchCodesV1.AccountExists)]);
        using var stale = await client.SendAsync(Decide("SENTETIK-cari-decide-2"));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var body = await stale.Content.ReadAsStringAsync();
        Assert.Contains(CounterpartyOpeningBatchCodesV1.Stale, body, StringComparison.Ordinal);
        Assert.Contains(CounterpartyOpeningBatchCodesV1.AccountExists, body, StringComparison.Ordinal);

        // A code outside the closed set never leaks: it is a code-less 503.
        stub.Refusal = new CounterpartyOpeningBatchException(409, "SENTETIK_unknown_code");
        using var unknown = await client.SendAsync(Decide("SENTETIK-cari-decide-3"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unknown.StatusCode);
        Assert.DoesNotContain("SENTETIK_unknown_code", await unknown.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_exclusion_replay_carries_the_replay_headers_and_a_line_not_pending_is_422_naming_it()
    {
        var stub = new Stub { ReplayDecision = true }; using var host = Host(stub);
        using var client = Client(host);

        using var replay = await client.SendAsync(Exclude("SENTETIK-cari-exclude"));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());

        stub.Refusal = new CounterpartyOpeningBatchException(422, CounterpartyOpeningBatchCodesV1.LinesInvalid,
            [new CounterpartyOpeningBatchIssueV1(3, "lineNumbers", CounterpartyOpeningBatchCodesV1.LineNotPending),
                new CounterpartyOpeningBatchIssueV1(4, "lineNumbers", CounterpartyOpeningBatchCodesV1.LineNotBlocked)]);
        using var refused = await client.SendAsync(Exclude("SENTETIK-cari-exclude-2"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains(CounterpartyOpeningBatchCodesV1.LinesInvalid, body, StringComparison.Ordinal);
        Assert.Contains(CounterpartyOpeningBatchCodesV1.LineNotPending, body, StringComparison.Ordinal);
        Assert.Contains(CounterpartyOpeningBatchCodesV1.LineNotBlocked, body, StringComparison.Ordinal);

        stub.Refusal = new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.NotIncomplete);
        using var complete = await client.GetAsync($"{Path}/{BatchId:D}/pending-lines");
        Assert.Equal(HttpStatusCode.Conflict, complete.StatusCode);
        Assert.Contains(CounterpartyOpeningBatchCodesV1.NotIncomplete, await complete.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_line_page_binds_offset_and_limit_only_and_other_routes_take_no_query()
    {
        var stub = new Stub(); using var host = Host(stub);
        using var client = Client(host);

        using var page = await client.GetAsync($"{Path}/{BatchId:D}/review/lines?offset=100&limit=50");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal((true, 100, 50), stub.LastPage);
        using var defaults = await client.GetAsync($"{Path}/{BatchId:D}/lines");
        Assert.Equal(HttpStatusCode.OK, defaults.StatusCode);
        Assert.Equal((false, 0, 100), stub.LastPage);

        using var unknown = await client.GetAsync($"{Path}/{BatchId:D}/lines?offset=0&sort=name");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Contains(CounterpartyOpeningBatchCodesV1.PageInvalid, await unknown.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var twice = await client.GetAsync($"{Path}/{BatchId:D}/lines?limit=1&limit=2");
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        using var queried = await client.GetAsync($"{Path}/review-queue?offset=0");
        Assert.Equal(HttpStatusCode.BadRequest, queried.StatusCode);
        Assert.Equal((false, 0, 100), stub.LastPage);
    }

    [Fact]
    public async Task Writes_need_the_Cari_client_contract_and_a_JSON_body()
    {
        var stub = new Stub(); using var host = Host(stub);
        using var client = Client(host);

        var request = Submit("SENTETIK-cari-no-contract");
        request.Headers.Remove(CounterpartyClientContract.HeaderName);
        client.DefaultRequestHeaders.Remove(CounterpartyClientContract.HeaderName);
        using var missing = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, missing.StatusCode);
        Assert.Contains(CounterpartyClientContract.RequiredCode, await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(stub.Submitted);

        client.DefaultRequestHeaders.Add(CounterpartyClientContract.HeaderName, CounterpartyClientContract.Version);
        var text = new HttpRequestMessage(HttpMethod.Post, $"{Path}/preview")
        {
            Content = new StringContent("sourceSystem,sourceId", Encoding.UTF8, "text/csv"),
        };
        using var unsupported = await client.SendAsync(text);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, unsupported.StatusCode);
    }

    private static HttpClient Client(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        return client;
    }

    private static HttpRequestMessage Submit(string key) => Post(Path, key,
        $"{{\"fileName\":\"SENTETIK.csv\",\"content\":\"U0VOVEVUSUs=\",\"expectedContentSha256\":\"{Sha}\"}}");

    private static HttpRequestMessage Decide(string key) => Post($"{Path}/{BatchId:D}/decision", key,
        $"{{\"approve\":true,\"expectedVersion\":1,\"contentSha256\":\"{Sha}\",\"reason\":null}}");

    private static HttpRequestMessage Exclude(string key) => Post($"{Path}/{BatchId:D}/exclusions", key,
        $"{{\"expectedVersion\":2,\"contentSha256\":\"{Sha}\",\"lineNumbers\":[3],\"reason\":\"SENTETIK\"}}");

    private static HttpRequestMessage Post(string url, string key, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Idempotency-Key", key);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private WebApplicationFactory<Program> Host(Stub stub) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // Synthetic HTTP authority only; the registered names are not seeded role grants.
            services.RemoveAll<IErpAuthorizationService>();
            services.AddSingleton<IErpAuthorizationService>(new HttpAuthority());
            services.RemoveAll<ICounterpartyOpeningBatchServiceV1>();
            services.AddSingleton<ICounterpartyOpeningBatchServiceV1>(stub);
        }));

    private static CounterpartyOpeningBatchViewV1 View(string status) => new(BatchId, status, "SENTETIK.csv", Sha, 1, 1, 1, 0, 0, 0,
        "SENTETIK-preparer", DateTimeOffset.Parse("2026-12-03T08:00:00Z"),
        status == CounterpartyOpeningBatchStatusesV1.Submitted ? null : "SENTETIK-approver",
        status == CounterpartyOpeningBatchStatusesV1.Submitted ? null : DateTimeOffset.Parse("2026-12-03T09:00:00Z"), null,
        status == CounterpartyOpeningBatchStatusesV1.Submitted ? 1 : 2, status == CounterpartyOpeningBatchStatusesV1.Approved ? 1 : 0, 0, null);

    private sealed class HttpAuthority : IErpAuthorizationService
    {
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId).IsGranted);
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scope(permission, companyId));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-cari-opening-batch", new HashSet<Guid> { TestCompanyIds.CompanyA },
                permissions.ToDictionary(permission => permission, permission => Scope(permission, companyId), StringComparer.Ordinal)));
        private static PermissionScope Scope(string permission, Guid companyId) =>
            companyId == TestCompanyIds.CompanyA && (permission == ErpPermissions.CounterpartyPartiesCreate
                || permission == ErpPermissions.CounterpartyPartiesRead || permission == ErpPermissions.CounterpartyOpeningBatchesApprove)
                ? new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied;
    }

    private sealed class Stub : ICounterpartyOpeningBatchServiceV1
    {
        public bool ReplaySubmit { get; set; }
        public bool ReplayDecision { get; set; }
        public bool Submitted { get; private set; }
        public CounterpartyOpeningBatchException? Refusal { get; set; }
        public (bool ForDecision, int Offset, int Limit) LastPage { get; private set; }

        public Task<CounterpartyOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used");

        public Task<CounterpartyOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content, string expectedContentSha256,
            CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
        {
            Submitted = true;
            return Task.FromResult(new CounterpartyOpeningBatchSubmitResultV1(View(CounterpartyOpeningBatchStatusesV1.Submitted), ReplaySubmit,
                ReplaySubmit ? "SENTETIK-original-submit" : null));
        }

        public Task<CounterpartyOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId, DecideCounterpartyOpeningBatchV1 request,
            CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
        {
            if (Refusal is not null) throw Refusal;
            return Task.FromResult(new CounterpartyOpeningBatchDecisionOutcomeV1(
                new CounterpartyOpeningBatchDecisionResultV1(View(CounterpartyOpeningBatchStatusesV1.Approved), 1, 1), ReplayDecision,
                ReplayDecision ? "SENTETIK-original-decide" : null));
        }

        public Task<CounterpartyOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used");

        public Task<CounterpartyOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
            CancellationToken cancellationToken)
        {
            LastPage = (forDecision, offset, limit);
            return Task.FromResult(new CounterpartyOpeningBatchLinesV1(batchId, 1, 0, offset, []));
        }

        public Task<CounterpartyOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CounterpartyOpeningBatchQueueV1([]));

        public Task<CounterpartyOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken) =>
            throw (Exception?)Refusal ?? new InvalidOperationException("not used");

        public Task<CounterpartyOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeCounterpartyOpeningBatchLinesV1 request,
            CounterpartyCommandMetadata metadata, CancellationToken cancellationToken) => DecideAsync(batchId,
            new DecideCounterpartyOpeningBatchV1(true, request.ExpectedVersion, request.ContentSha256, null), metadata, cancellationToken);
    }
}
