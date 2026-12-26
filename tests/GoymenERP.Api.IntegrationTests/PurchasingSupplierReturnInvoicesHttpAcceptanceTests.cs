using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-080 over HTTP: binding, headers and problem answers of the supplier return invoice endpoints. SENTETIK.</summary>
public sealed class PurchasingSupplierReturnInvoicesHttpAcceptanceTests(GoymenErpApiFactory factory) : PurchasingHttpAcceptanceTestBase,
    IClassFixture<GoymenErpApiFactory>
{
    private const string Path = PurchaseSupplierReturnInvoiceWireV1.Path;
    private const string Official = "\"official\":{\"documentNo\":\"SENTETIK-IADE-1\",\"documentDate\":\"2026-12-22\",\"ettn\":null,\"lines\":[{\"lineId\":\"30000000-0000-0000-0000-000000000003\",\"quantity\":\"2000\",\"net\":\"80000.00\",\"vat\":\"16000.00\",\"withholding\":\"0.00\"}]}";
    private const string Create = "{\"originalInvoiceId\":\"10000000-0000-0000-0000-000000000001\",\"lines\":[{\"originalInvoiceLineId\":\"30000000-0000-0000-0000-000000000003\",\"shares\":[{\"supplierReturnId\":\"20000000-0000-0000-0000-000000000002\",\"supplierReturnLineId\":\"40000000-0000-0000-0000-000000000004\",\"quantity\":\"2000\",\"quantityKg\":\"2000\"}]}]}";
    private const string Version = "{\"expectedVersion\":\"3\"}";

    [Theory]
    [InlineData("", Create, "create")]
    [InlineData("/pricing", Version, "pricing")]
    [InlineData("/approval", Version, "approval")]
    [InlineData("/differences", "{\"expectedVersion\":\"3\"," + Official + ",\"reason\":\"SENTETIK\"}", "difference")]
    [InlineData("/finalization", "{\"expectedVersion\":\"3\"," + Official + ",\"allocations\":[{\"openItemId\":\"50000000-0000-0000-0000-000000000005\",\"amount\":\"96000.00\"}]}", "finalization")]
    [InlineData("/finance-admission", Version, "finance")]
    [InlineData("/cancellation", "{\"expectedVersion\":\"3\",\"reason\":\"SENTETIK\"}", "cancellation")]
    public async Task Every_command_reaches_its_own_operation_with_the_key_and_answers_exact_amounts_and_replay_headers(string step, string body, string operation)
    {
        var owner = new Owner();
        using var host = Host(owner); using var client = CreateClient(host);
        using var response = await client.SendAsync(Post(step.Length == 0 ? Path : $"{Path}/{owner.Id:D}{step}", "SENTETIK-key", body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((operation, "SENTETIK-key"), (owner.Operation, owner.Metadata!.IdempotencyKey));
        Assert.Equal(step.Length == 0 ? null : owner.Id, owner.Asked);
        Assert.Equal(step.Length == 0 ? null : "3", owner.Version);
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
        var amounts = answer.GetProperty("invoice").GetProperty("amounts");
        Assert.Equal(("80000.00", "16000.00", "96000.00"), (amounts.GetProperty("net").GetString(), amounts.GetProperty("vatToCorrect").GetString(),
            amounts.GetProperty("payable").GetString()));
        Assert.Equal("unavailable", answer.GetProperty("financeOutcome").GetString());
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-original", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        AssertPrivateNoStore(response);
    }

    [Theory]
    [InlineData("", "ListAsync")]
    [InlineData("?originalInvoiceId=10000000-0000-0000-0000-000000000001&status=Draft&pageIndex=2", "ListAsync:10000000-0000-0000-0000-000000000001:Draft:2")]
    [InlineData("/candidates?originalInvoiceId=10000000-0000-0000-0000-000000000001", "CandidatesAsync:10000000-0000-0000-0000-000000000001")]
    [InlineData("/awaiting?pageIndex=1", "AwaitingAsync:1")]
    [InlineData("/20000000-0000-0000-0000-000000000002", "ReadAsync:20000000-0000-0000-0000-000000000002")]
    [InlineData("/20000000-0000-0000-0000-000000000002/finance-installments", "InstallmentsAsync:20000000-0000-0000-0000-000000000002")]
    public async Task Reads_reach_the_owner_with_their_filters_and_are_never_stored(string query, string expected)
    {
        var owner = new Owner();
        using var host = Host(owner); using var client = CreateClient(host);
        using var response = await client.GetAsync(Path + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, owner.Operation);
        AssertPrivateNoStore(response);
    }

    [Theory]
    [InlineData("?companyId=b0d19f04-3b9d-4871-9ca6-c0ba77c12760")]
    [InlineData("?status=Draft&status=Approved")]
    [InlineData("/candidates?originalInvoiceId=10000000-0000-0000-0000-000000000001&supplierId=1")]
    [InlineData("/candidates")]
    public async Task Unknown_repeated_or_missing_query_parameters_never_reach_the_owner(string query)
    {
        var owner = new Owner();
        using var host = Host(owner); using var client = CreateClient(host);
        using var response = await client.GetAsync(Path + query);
        Assert.Equal((HttpStatusCode.BadRequest, null), (response.StatusCode, owner.Operation));
    }

    [Theory]
    [InlineData("/approval", "{\"expectedVersion\":3}")]
    [InlineData("/approval", "{\"expectedVersion\":\"3\",\"companyId\":\"b0d19f04-3b9d-4871-9ca6-c0ba77c12760\"}")]
    [InlineData("/pricing", "{\"expectedVersion\":\"3\",\"net\":\"1.00\"}")]
    [InlineData("/finalization", "{\"expectedVersion\":\"3\",\"amount\":\"1.00\"," + Official + "}")]
    [InlineData("/approval", "not-json")]
    public async Task A_client_company_amount_or_malformed_body_is_refused_before_the_owner(string step, string body)
    {
        var owner = new Owner();
        using var host = Host(owner); using var client = CreateClient(host);
        using var response = await client.SendAsync(Post($"{Path}/{owner.Id:D}{step}", "SENTETIK-key", body));
        Assert.Equal((HttpStatusCode.BadRequest, null), (response.StatusCode, owner.Operation));
    }

    [Fact]
    public async Task A_command_without_an_idempotency_key_or_with_another_media_type_is_refused_before_the_owner()
    {
        var owner = new Owner();
        using var host = Host(owner); using var client = CreateClient(host);
        using var keyless = new HttpRequestMessage(HttpMethod.Post, $"{Path}/{owner.Id:D}/approval") { Content = new StringContent(Version, System.Text.Encoding.UTF8, "application/json") };
        using var missing = await client.SendAsync(keyless);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var media = await client.SendAsync(Post($"{Path}/{owner.Id:D}/approval", "SENTETIK-key", Version, "text/plain"));
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, null), (media.StatusCode, owner.Operation));
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(409)]
    [InlineData(503)]
    public async Task Failures_hide_owner_internals_on_reads_and_commands(int status)
    {
        var owner = new Owner { FailureStatus = status };
        using var host = Host(owner); using var client = CreateClient(host);
        using var command = await client.SendAsync(Post($"{Path}/{owner.Id:D}/approval", "SENTETIK-key", Version));
        using var read = await client.GetAsync($"{Path}/{owner.Id:D}");
        foreach (var response in new[] { command, read })
        {
            Assert.Equal((HttpStatusCode)status, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (status == 409) Assert.Equal(PurchaseSupplierReturnInvoice.MakerChecker, body.GetProperty("code").GetString());
            AssertSafePurchasingOwnerFailure(body, status);
            AssertPrivateNoStore(response);
        }
    }

    [Fact]
    public async Task The_real_service_refuses_a_user_without_the_permission()
    {
        using var client = CreateClient(factory); // The permission is registered and granted to nobody.
        using var response = await client.SendAsync(Post($"{Path}/{Guid.NewGuid():D}/approval", "SENTETIK-key", Version));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task An_anonymous_caller_is_refused()
    {
        var owner = new Owner();
        using var host = Host(owner); using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Company-Id", CompanyA.ToString("D"));
        using var response = await client.GetAsync(Path);
        Assert.Equal((HttpStatusCode.Unauthorized, null), (response.StatusCode, owner.Operation));
    }

    private WebApplicationFactory<Program> Host(Owner owner) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IPurchaseSupplierReturnInvoiceServiceV1>();
        services.AddScoped<IPurchaseSupplierReturnInvoiceServiceV1>(_ => owner);
    }));

    private sealed class Owner : IPurchaseSupplierReturnInvoiceServiceV1
    {
        public Guid Id { get; } = Guid.NewGuid();
        public int? FailureStatus { get; init; }
        public string? Operation { get; private set; }
        public Guid? Asked { get; private set; }
        public string? Version { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }

        public Task<PurchaseSupplierReturnInvoicePageV1> ListAsync(Guid? originalInvoiceId, string? status, int pageIndex, CancellationToken cancellationToken = default) =>
            Read(originalInvoiceId is null ? nameof(ListAsync) : $"{nameof(ListAsync)}:{originalInvoiceId}:{status}:{pageIndex}", new PurchaseSupplierReturnInvoicePageV1(pageIndex, false, [View()]));
        public Task<PurchaseSupplierReturnInvoiceViewV1> ReadAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default) =>
            Read($"{nameof(ReadAsync)}:{returnInvoiceId}", View());
        public Task<PurchaseSupplierReturnInvoiceCandidatesV1> CandidatesAsync(Guid originalInvoiceId, CancellationToken cancellationToken = default) =>
            Read($"{nameof(CandidatesAsync)}:{originalInvoiceId}", new PurchaseSupplierReturnInvoiceCandidatesV1(originalInvoiceId, []));
        public Task<PurchaseSupplierReturnAwaitingInvoicePageV1> AwaitingAsync(int pageIndex, CancellationToken cancellationToken = default) =>
            Read($"{nameof(AwaitingAsync)}:{pageIndex}", new PurchaseSupplierReturnAwaitingInvoicePageV1(pageIndex, false, []));
        public Task<PurchaseSupplierReturnInvoiceInstallmentsV1> InstallmentsAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default) =>
            Read($"{nameof(InstallmentsAsync)}:{returnInvoiceId}", new PurchaseSupplierReturnInvoiceInstallmentsV1(false, "0.00", "96000.00", []));
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> CreateAsync(PurchaseSupplierReturnInvoiceCreateRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Answer("create", null, null, metadata);
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RepriceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceVersionRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Answer("pricing", returnInvoiceId, request.ExpectedVersion, metadata);
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> ApproveAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceVersionRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Answer("approval", returnInvoiceId, request.ExpectedVersion, metadata);
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RecordDifferenceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceDifferenceRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Answer("difference", returnInvoiceId, request.ExpectedVersion, metadata);
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> FinalizeAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceFinalizeRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Assert.Equal(("16000.00", "96000.00"), (Assert.Single(request.Official.Lines).Vat, Assert.Single(request.Allocations!).Amount));
            return Answer("finalization", returnInvoiceId, request.ExpectedVersion, metadata);
        }
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RetryFinanceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceFinanceRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Answer("finance", returnInvoiceId, request.ExpectedVersion, metadata);
        public Task<PurchaseSupplierReturnInvoiceCommandResponseV1> CancelAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceCancelRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            Answer("cancellation", returnInvoiceId, request.ExpectedVersion, metadata);

        private Task<T> Read<T>(string operation, T value) { Operation = operation; Fail(); return Task.FromResult(value); }

        private Task<PurchaseSupplierReturnInvoiceCommandResponseV1> Answer(string operation, Guid? asked, string? version, PurchasingCommandMetadata metadata)
        {
            (Operation, Asked, Version, Metadata) = (operation, asked, version, metadata);
            Fail();
            return Task.FromResult(new PurchaseSupplierReturnInvoiceCommandResponseV1(View(), true, "SENTETIK-original", "unavailable"));
        }

        private void Fail()
        {
            if (FailureStatus is { } status)
                throw new PurchasingServiceException(status, status == 409 ? PurchaseSupplierReturnInvoice.MakerChecker : "SENTETIK-internal");
        }

        private PurchaseSupplierReturnInvoiceViewV1 View() => new(Id, CompanyA, "4", "FinancePending", PurchaseOrderId, new(2026, 12, 1), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, new("80000.00", "16000.00", "0.00", "16000.00", "96000.00"), null, [], [], [], null,
            "SENTETIK-maker", DateTimeOffset.Parse("2026-12-22T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture), null, null, null, null, null);
    }
}
