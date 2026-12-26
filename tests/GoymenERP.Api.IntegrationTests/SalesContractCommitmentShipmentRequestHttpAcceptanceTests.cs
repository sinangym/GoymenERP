using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A5 (K3 review findings p2-a/p2-b, 20 Dec 2026): the HTTP boundary of the 13 bağlantı and shipment request routes (AG-079/108/109)
/// over SENTETIK services (no database), the house pattern of the other Sales boundary tests: the idempotency key and the media
/// type answer before the service (400 command_metadata_invalid / 415); a body that is not strict is 400 validation_failed before
/// the service; the record answers 201 with its Location, every other command 200; a replay carries Idempotency-Replayed and the
/// original correlation; a service refusal of 401/403/404/503 is code-less on the wire and a 409/422 carries its code; the reads
/// answer 200, are code-less on 404, and the report refuses a query string. The services' own rules are unit-tested
/// (SalesContractCommitmentServiceTests, SalesShipmentRequestServiceTests); the composition (DI registration) is on the UX
/// sales-wiring branch, so this class registers the stubs itself. SENTETIK / NOT_ENV.
/// </summary>
public sealed class SalesContractCommitmentShipmentRequestHttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid Contract = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-0000000000c1");
    private static readonly Guid Second = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-0000000000c2");
    private static readonly Guid Order = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-0000000000d1");
    private static readonly Guid Line = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-0000000000d2");
    private static readonly Guid Request = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-0000000000d3");
    private static readonly Guid Unit = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-0000000000e1");

    /// <summary>(name, path, valid body, expected status, the service method it reaches)</summary>
    public static TheoryData<string> Commands => new()
    {
        "record", "bind", "revise", "withdraw", "propose", "approve", "reject", "request", "request-revise", "request-withdraw",
    };

    private static (string Path, string Body, HttpStatusCode Status, string Method) Route(string name) => name switch
    {
        "record" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment", $"{{\"unitId\":\"{Unit:D}\",\"quantity\":\"100\"}}",
            HttpStatusCode.Created, nameof(ISalesContractCommitmentService.RecordCommitmentAsync)),
        "bind" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment/allocations",
            $"{{\"expectedVersion\":\"1\",\"orderId\":\"{Order:D}\",\"orderLineId\":\"{Line:D}\",\"quantity\":\"20\"}}",
            HttpStatusCode.OK, nameof(ISalesContractCommitmentService.BindAllocationAsync)),
        "revise" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment/allocations/{Second:D}/revisions",
            "{\"expectedVersion\":\"2\",\"quantity\":\"22\"}", HttpStatusCode.OK, nameof(ISalesContractCommitmentService.ReviseAllocationAsync)),
        "withdraw" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment/allocations/{Second:D}/withdrawal",
            "{\"expectedVersion\":\"2\",\"reason\":\"SENTETIK\"}", HttpStatusCode.OK,
            nameof(ISalesContractCommitmentService.WithdrawAllocationAsync)),
        "propose" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment/increases", "{\"expectedVersion\":\"2\",\"quantity\":\"120\"}",
            HttpStatusCode.OK, nameof(ISalesContractCommitmentService.ProposeIncreaseAsync)),
        "approve" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment/increases/{Second:D}/approval", "{\"expectedVersion\":\"3\"}",
            HttpStatusCode.OK, nameof(ISalesContractCommitmentService.ApproveIncreaseAsync)),
        "reject" => ($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment/increases/{Second:D}/rejection",
            "{\"expectedVersion\":\"3\",\"reason\":\"SENTETIK\"}", HttpStatusCode.OK, nameof(ISalesContractCommitmentService.RejectIncreaseAsync)),
        "request" => ($"/api/v1/sales/drafts/{Order:D}/lines/{Line:D}/shipment-requests",
            "{\"expectedVersion\":\"0\",\"quantity\":\"8\",\"requestedDate\":\"2026-12-22\"}", HttpStatusCode.OK,
            nameof(ISalesShipmentRequestService.RequestAsync)),
        "request-revise" => ($"/api/v1/sales/drafts/{Order:D}/lines/{Line:D}/shipment-requests/{Request:D}/revisions",
            "{\"expectedVersion\":\"1\",\"quantity\":\"6\",\"requestedDate\":\"2026-12-22\"}", HttpStatusCode.OK,
            nameof(ISalesShipmentRequestService.ReviseAsync)),
        "request-withdraw" => ($"/api/v1/sales/drafts/{Order:D}/lines/{Line:D}/shipment-requests/{Request:D}/remainder-withdrawal",
            "{\"expectedVersion\":\"1\",\"reason\":\"SENTETIK\"}", HttpStatusCode.OK, nameof(ISalesShipmentRequestService.WithdrawRemainderAsync)),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task A_command_reaches_its_service_once_and_a_replay_carries_the_replay_headers(string name)
    {
        var (path, body, status, method) = Route(name);
        var stubs = new Stubs();
        using var host = CreateHost(stubs);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post(path, body, "SENTETIK-a5-http")))
        {
            Assert.Equal(status, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            Assert.True(response.Headers.CacheControl is { NoStore: true, Private: true });
            if (status == HttpStatusCode.Created)
            {
                Assert.EndsWith($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment", response.Headers.Location!.ToString());
            }
        }

        stubs.Replay = true;
        using (var again = await client.SendAsync(Post(path, body, "SENTETIK-a5-http")))
        {
            Assert.Equal(status, again.StatusCode);
            Assert.Equal("true", Assert.Single(again.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-a5-original", Assert.Single(again.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        Assert.Equal([method, method], stubs.Calls);
        Assert.All(stubs.Keys, key => Assert.Equal("SENTETIK-a5-http", key));
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task Without_the_key_or_as_another_media_type_a_command_answers_before_the_service(string name)
    {
        var (path, body, _, _) = Route(name);
        var stubs = new Stubs();
        using var host = CreateHost(stubs);
        using var client = CreateClient(host);

        using var missing = await client.SendAsync(Post(path, body, null));
        using var plain = await client.SendAsync(Post(path, body, "SENTETIK-a5-plain", "text/plain"));

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using (var problem = JsonDocument.Parse(await missing.Content.ReadAsStringAsync()))
        {
            Assert.Equal(SalesDraftProblemCodesV1.CommandMetadataInvalid, problem.RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, plain.StatusCode);
        Assert.Empty(stubs.Calls);
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task A_body_that_is_not_strict_answers_400_validation_failed_before_the_service(string name)
    {
        var (path, body, _, _) = Route(name);
        var stubs = new Stubs();
        using var host = CreateHost(stubs);
        using var client = CreateClient(host);

        foreach (var bad in new[] { body[..^1] + ",\"extra\":true}", "null", "{}", "[]" })
        {
            using var response = await client.SendAsync(Post(path, bad, "SENTETIK-a5-strict-" + bad.Length));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("validation_failed", problem.RootElement.GetProperty("code").GetString());
        }

        Assert.Empty(stubs.Calls);
    }

    [Theory]
    [InlineData("bind", 401)]
    [InlineData("bind", 403)]
    [InlineData("bind", 404)]
    [InlineData("bind", 503)]
    [InlineData("request", 403)]
    [InlineData("request", 404)]
    [InlineData("request-revise", 503)]
    [InlineData("approve", 503)]
    public async Task A_refusal_of_401_403_404_or_503_is_code_less_on_the_wire(string name, int status)
    {
        var (path, body, _, _) = Route(name);
        // A service code that must never reach the wire: 401/403 answer the platform's own public problem, 404/503 none.
        var leaked = status switch { 404 => "sales_secret_not_found", 503 => "permission_unregistered", _ => "sales_internal_reason" };
        var stubs = new Stubs { Refusal = new SalesDraftServiceException(status, leaked) };
        using var host = CreateHost(stubs);
        using var client = CreateClient(host);

        using var response = await client.SendAsync(Post(path, body, "SENTETIK-a5-codeless"));

        Assert.Equal(status, (int)response.StatusCode);
        Assert.DoesNotContain(leaked, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bind", 409, "version_conflict")]
    [InlineData("bind", 409, "same_key_payload_mismatch")]
    [InlineData("revise", 422, "sales_contract_commitment_exceeded")]
    [InlineData("request", 422, "sales_shipment_request_exceeds_line")]
    [InlineData("request-withdraw", 409, "version_conflict")]
    public async Task A_409_or_422_refusal_carries_its_code_and_a_replayed_refusal_the_replay_headers(string name, int status, string code)
    {
        var (path, body, _, _) = Route(name);
        var stubs = new Stubs
        {
            Refusal = new SalesDraftServiceException(status, code, [new SalesDraftFieldError("expectedVersion", code)], isReplay: true,
                originalCorrelationId: "SENTETIK-a5-original"),
        };
        using var host = CreateHost(stubs);
        using var client = CreateClient(host);

        using var response = await client.SendAsync(Post(path, body, "SENTETIK-a5-refused"));

        Assert.Equal(status, (int)response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
    }

    [Fact]
    public async Task The_reads_answer_200_and_a_missing_commitment_or_order_is_a_code_less_404()
    {
        var stubs = new Stubs();
        using var host = CreateHost(stubs);
        using var client = CreateClient(host);

        using (var commitment = await client.GetAsync($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment"))
        using (var report = await client.GetAsync(SalesContractCommitmentApiV1.RemainingReportPath))
        using (var requests = await client.GetAsync($"/api/v1/sales/drafts/{Order:D}/shipment-requests"))
        using (var queried = await client.GetAsync(SalesContractCommitmentApiV1.RemainingReportPath + "?limit=5"))
        {
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest),
                (commitment.StatusCode, report.StatusCode, requests.StatusCode, queried.StatusCode));
            using var view = JsonDocument.Parse(await commitment.Content.ReadAsStringAsync());
            Assert.Equal("80", view.RootElement.GetProperty("productUndeterminedQuantity").GetString());
        }

        stubs.Refusal = new SalesDraftServiceException(404, "not_found");
        using var missing = await client.GetAsync($"{SalesEndpoints.ContractsPath}/{Contract:D}/commitment");
        using var missingOrder = await client.GetAsync($"/api/v1/sales/drafts/{Order:D}/shipment-requests");
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (missing.StatusCode, missingOrder.StatusCode));
        Assert.Equal(["GetCommitmentAsync", "GetRemainingReportAsync", "GetOrderRequestsAsync", "GetCommitmentAsync",
            "GetOrderRequestsAsync"], stubs.Calls);
    }

    private static HttpRequestMessage Post(string path, string json, string? key, string mediaType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, mediaType) };
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return request;
    }

    private WebApplicationFactory<Program> CreateHost(Stubs stubs) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISalesContractCommitmentService>();
            services.RemoveAll<ISalesShipmentRequestService>();
            services.AddSingleton<ISalesContractCommitmentService>(stubs);
            services.AddSingleton<ISalesShipmentRequestService>(stubs);
        }));

    private static HttpClient CreateClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", CompanyA.ToString("D"));
        return client;
    }

    private static SalesContractCommitmentView Commitment() => new(Contract, 1, Guid.NewGuid(), Guid.NewGuid(), Unit, "100", "20", "80",
        "5", "15", "95", "3", "2", "SENTETIK-a5-seller", DateTimeOffset.UnixEpoch, [], []);

    private static SalesLineShipmentRequestsView LineView() =>
        new(Order, Line, Unit, "30", "8", "3", "22", true, "1", []);

    /// <summary>SENTETIK services: record each call, answer a fixed view (replayed when asked) or throw the configured refusal.</summary>
    private sealed class Stubs : ISalesContractCommitmentService, ISalesShipmentRequestService
    {
        public bool Replay { get; set; }

        public SalesDraftServiceException? Refusal { get; set; }

        public List<string> Calls { get; } = [];

        public List<string> Keys { get; } = [];

        private Task<SalesContractCommitmentCommandResult> Commit(string method, SalesCommandMetadata metadata)
        {
            Calls.Add(method);
            Keys.Add(metadata.IdempotencyKey);
            return Refusal is { } refusal ? Task.FromException<SalesContractCommitmentCommandResult>(refusal)
                : Task.FromResult(new SalesContractCommitmentCommandResult(Commitment(), Replay, "SENTETIK-a5-original"));
        }

        private Task<SalesShipmentRequestCommandResult> Ship(string method, SalesCommandMetadata metadata)
        {
            Calls.Add(method);
            Keys.Add(metadata.IdempotencyKey);
            return Refusal is { } refusal ? Task.FromException<SalesShipmentRequestCommandResult>(refusal)
                : Task.FromResult(new SalesShipmentRequestCommandResult(LineView(), Replay, "SENTETIK-a5-original"));
        }

        private Task<T> Read<T>(string method, T value)
        {
            Calls.Add(method);
            return Refusal is { } refusal ? Task.FromException<T>(refusal) : Task.FromResult(value);
        }

        public Task<SalesContractCommitmentCommandResult> RecordCommitmentAsync(Guid contractId, RecordSalesContractCommitmentRequest request,
            SalesCommandMetadata metadata, CancellationToken cancellationToken = default) => Commit(nameof(RecordCommitmentAsync), metadata);

        public Task<SalesContractCommitmentCommandResult> BindAllocationAsync(Guid contractId, BindSalesContractAllocationRequest request,
            SalesCommandMetadata metadata, CancellationToken cancellationToken = default) => Commit(nameof(BindAllocationAsync), metadata);

        public Task<SalesContractCommitmentCommandResult> ReviseAllocationAsync(Guid contractId, Guid allocationId,
            ReviseSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Commit(nameof(ReviseAllocationAsync), metadata);

        public Task<SalesContractCommitmentCommandResult> WithdrawAllocationAsync(Guid contractId, Guid allocationId,
            WithdrawSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Commit(nameof(WithdrawAllocationAsync), metadata);

        public Task<SalesContractCommitmentCommandResult> ProposeIncreaseAsync(Guid contractId,
            ProposeSalesContractCommitmentIncreaseRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Commit(nameof(ProposeIncreaseAsync), metadata);

        public Task<SalesContractCommitmentCommandResult> ApproveIncreaseAsync(Guid contractId, Guid proposalId,
            SalesDraftStateCommandRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Commit(nameof(ApproveIncreaseAsync), metadata);

        public Task<SalesContractCommitmentCommandResult> RejectIncreaseAsync(Guid contractId, Guid proposalId,
            SalesDraftStateCommandRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Commit(nameof(RejectIncreaseAsync), metadata);

        public Task<SalesContractCommitmentView> GetCommitmentAsync(Guid contractId, CancellationToken cancellationToken = default) =>
            Read(nameof(GetCommitmentAsync), Commitment());

        public Task<SalesContractCommitmentListResponse> GetRemainingReportAsync(CancellationToken cancellationToken = default) =>
            Read(nameof(GetRemainingReportAsync), new SalesContractCommitmentListResponse([Commitment()]));

        public Task<SalesShipmentRequestCommandResult> RequestAsync(Guid orderId, Guid orderLineId, CreateSalesShipmentRequestRequest request,
            SalesCommandMetadata metadata, CancellationToken cancellationToken = default) => Ship(nameof(RequestAsync), metadata);

        public Task<SalesShipmentRequestCommandResult> ReviseAsync(Guid orderId, Guid orderLineId, Guid requestId,
            ReviseSalesShipmentRequestRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Ship(nameof(ReviseAsync), metadata);

        public Task<SalesShipmentRequestCommandResult> WithdrawRemainderAsync(Guid orderId, Guid orderLineId, Guid requestId,
            WithdrawSalesShipmentRequestRemainderRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Ship(nameof(WithdrawRemainderAsync), metadata);

        public Task<SalesOrderShipmentRequestsResponse> GetOrderRequestsAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Read(nameof(GetOrderRequestsAsync), new SalesOrderShipmentRequestsResponse(orderId, [LineView()], []));
    }
}
