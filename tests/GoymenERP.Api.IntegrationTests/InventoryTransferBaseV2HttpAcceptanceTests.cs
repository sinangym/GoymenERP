using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Errors;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Typed host transport over controlled native owners. No SQL or physical-stock acceptance claim.</summary>
public sealed class InventoryTransferBaseV2HttpAcceptanceTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private const string Transfers = "/api/v2/inventory/transfers", Documents = "/api/v2/inventory/transfer-receipt-documents";
    private static readonly Guid TransferId = Guid.Parse("7b000000-0000-4000-8000-000000000001");
    private static readonly Guid LineId = Guid.Parse("7b000000-0000-4000-8000-000000000002");
    private static readonly Guid LabelId = Guid.Parse("7b000000-0000-4000-8000-000000000003");
    private static readonly Guid LocationId = Guid.Parse("7b000000-0000-4000-8000-000000000004");
    private static readonly Guid DocumentId = Guid.Parse("7b000000-0000-4000-8000-000000000005");
    private static readonly Guid UnitId = Guid.Parse("7b000000-0000-4000-8000-000000000006");
    private static readonly Guid ProfileId = Guid.Parse("7b000000-0000-4000-8000-000000000007");
    private static readonly DateTimeOffset At = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
    private const string Quantity = "1.0000000000000000000000000001", Version = "9223372036854775806";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("plan")]
    [InlineData("dispatch")]
    [InlineData("cancel")]
    [InlineData("accept")]
    [InlineData("create-document")]
    [InlineData("finalize-document")]
    public async Task Exact_native_owner_and_lossless_request_are_forwarded_with_original_key_and_permission(string operation)
    {
        var owner = new Owner();
        using var host = Host(owner);
        using var client = Client(host);
        using var response = await client.SendAsync(Post(Path(operation), Body(operation), "SENTETIK-original-key"));
        Assert.Equal(operation == "finalize-document" ? HttpStatusCode.OK : HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl is { Private: true, NoStore: true });
        var call = Assert.Single(owner.Calls);
        Assert.Equal(operation, call.Operation);
        Assert.Equal("SENTETIK-original-key", call.Metadata.IdempotencyKey);
        Assert.Equal(operation == "cancel" ? InventoryPermissionManifestV1.StockTransferCancel : InventoryPermissionManifestV1.StockTransferWrite,
            call.Metadata.PermissionCode);
        Assert.Equal(Body(operation), JsonSerializer.Serialize(call.Request, call.Request.GetType(), Json));
        using var wire = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var transfer = operation.Contains("document", StringComparison.Ordinal) ? wire.RootElement.GetProperty("document") : wire.RootElement;
        Assert.Equal(TransferId, transfer.GetProperty("transferId").GetGuid());
        Assert.Equal(Quantity, transfer.GetProperty("lines")[0].GetProperty(operation.Contains("document", StringComparison.Ordinal) ? "receivedQuantity" : "plannedQuantity").GetString());
        Assert.False(transfer.GetProperty("lines")[0].TryGetProperty("plannedKg", out _));
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("create-document")]
    public async Task Actual_native_optional_bucket_evidence_is_forwarded_without_numeric_coercion(string operation)
    {
        var body = Body(operation).Replace("\"receivedQuantity\":\"" + Quantity + "\"",
            "\"receivedQuantity\":\"" + Quantity + "\",\"buckets\":[{\"sequence\":1,\"receivedQuantity\":\"" + Quantity + "\"}]");
        var owner = new Owner(); using var host = Host(owner); using var client = Client(host);
        using var response = await client.SendAsync(Post(Path(operation), body, "SENTETIK-buckets"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var call = Assert.Single(owner.Calls);
        Assert.Equal(body, JsonSerializer.Serialize(call.Request, call.Request.GetType(), Json));
    }

    [Theory]
    [InlineData("accept", "number")]
    [InlineData("accept", "foreign")]
    [InlineData("create-document", "number")]
    [InlineData("create-document", "foreign")]
    public async Task Native_bucket_contract_rejects_extra_owner_fields_and_numeric_quantity(string operation, string fault)
    {
        var bucket = fault == "number" ? "{\"sequence\":1,\"receivedQuantity\":1}"
            : "{\"sequence\":1,\"receivedQuantity\":\"1\",\"companyId\":\"foreign\"}";
        var body = Body(operation).Replace("\"receivedQuantity\":\"" + Quantity + "\"",
            "\"receivedQuantity\":\"" + Quantity + "\",\"buckets\":[" + bucket + "]");
        var owner = new Owner(); using var host = Host(owner); using var client = Client(host);
        using var response = await client.SendAsync(Post(Path(operation), body, "SENTETIK-invalid-buckets"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task Native_Get_requires_actual_write_authority_and_releases_only_V2_quantities()
    {
        var owner = new Owner();
        using var host = Host(owner, [InventoryPermissionManifestV1.StockTransferWrite]);
        using var client = Client(host);
        using var response = await client.GetAsync($"{Transfers}/{TransferId:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, owner.Reads);
        Assert.True(response.Headers.CacheControl is { Private: true, NoStore: true });
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(Version, body.RootElement.GetProperty("version").GetString());
        Assert.Equal(UnitId, body.RootElement.GetProperty("lines")[0].GetProperty("unitId").GetGuid());
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("dispatch")]
    [InlineData("cancel")]
    [InlineData("accept")]
    [InlineData("create-document")]
    [InlineData("finalize-document")]
    public async Task Durable_native_replay_has_original_correlation_without_new_HTTP_effect(string operation)
    {
        var owner = new Owner { Replay = true };
        using var host = Host(owner);
        using var client = Client(host);
        using var response = await client.SendAsync(Post(Path(operation), Body(operation), "SENTETIK-retry"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-original-correlation", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        Assert.Single(owner.Calls);
    }

    [Theory]
    [InlineData("plan", null)]
    [InlineData("accept", " padded")]
    [InlineData("create-document", "a,b")]
    public async Task Invalid_native_key_is_rejected_before_owner(string operation, string? key)
    {
        var owner = new Owner(); using var host = Host(owner); using var client = Client(host);
        using var response = await client.SendAsync(Post(Path(operation), Body(operation), key));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); Assert.Empty(owner.Calls);
    }

    [Theory]
    [InlineData("plan", "unknown")]
    [InlineData("plan", "missing")]
    [InlineData("plan", "number")]
    [InlineData("accept", "unknown")]
    [InlineData("accept", "missing")]
    [InlineData("accept", "number")]
    [InlineData("create-document", "unknown")]
    [InlineData("create-document", "number")]
    public async Task Strict_V2_body_never_accepts_company_override_legacy_KG_or_numeric_quantity(string operation, string fault)
    {
        var body = Body(operation);
        if (fault == "unknown") body = body.Insert(1, "\"companyId\":\"" + TestCompanyIds.CompanyB + "\",");
        if (fault == "missing") body = body.Replace("\"plannedQuantity\":\"" + Quantity + "\"", "\"plannedKg\":\"" + Quantity + "\"")
            .Replace("\"receivedQuantity\":\"" + Quantity + "\"", "\"receivedKg\":\"" + Quantity + "\"");
        if (fault == "number") body = body.Replace("\"" + Quantity + "\"", Quantity);
        var owner = new Owner(); using var host = Host(owner); using var client = Client(host);
        using var response = await client.SendAsync(Post(Path(operation), body, "SENTETIK-strict"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); Assert.Empty(owner.Calls);
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("cancel")]
    [InlineData("accept")]
    [InlineData("create-document")]
    public async Task No_authority_or_foreign_company_never_reaches_native_owner(string operation)
    {
        var owner = new Owner();
        using var denied = Host(owner, []); using var client = Client(denied);
        using var response = await client.SendAsync(Post(Path(operation), Body(operation), "SENTETIK-no-grant"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var host = Host(owner); using var foreign = Client(host, TestCompanyIds.CompanyB);
        using var foreignResponse = await foreign.SendAsync(Post(Path(operation), Body(operation), "SENTETIK-foreign"));
        Assert.Equal(HttpStatusCode.Forbidden, foreignResponse.StatusCode);
        Assert.Empty(owner.Calls);
        Assert.True(foreignResponse.Headers.CacheControl is { Private: true, NoStore: true });
    }

    [Fact]
    public async Task Balances_read_does_not_bypass_native_V2_write_read_policy_and_write_does_not_cancel()
    {
        var owner = new Owner(); using var host = Host(owner, [ErpPermissions.InventoryBalancesRead]); using var client = Client(host);
        using var read = await client.GetAsync($"{Transfers}/{TransferId:D}");
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode); Assert.Equal(0, owner.Reads);
        using var write = Host(owner, [InventoryPermissionManifestV1.StockTransferWrite]); using var writer = Client(write);
        using var cancel = await writer.SendAsync(Post(Path("cancel"), Body("cancel"), "SENTETIK-cancel"));
        Assert.Equal(HttpStatusCode.Forbidden, cancel.StatusCode); Assert.Empty(owner.Calls);
    }

    [Theory]
    [InlineData(409, InventoryTransferCodesV1.CancelConfirmationMissing, 409)]
    [InlineData(409, InventoryTransferCodesV1.CancelWindowUnreadable, 409)]
    [InlineData(403, InventoryTransferCodesV1.Forbidden, 403)]
    [InlineData(409, InventoryTransferCodesV1.OutgoingDocumentNotFinal, 503)]
    public async Task Cancel_native_confirmation_and_late_authority_refusals_remain_closed(int status, string code, int expected)
    {
        var owner = new Owner { Failure = new InventoryTransferException(status, code) };
        using var host = Host(owner); using var client = Client(host);
        using var response = await client.SendAsync(Post(Path("cancel"), Body("cancel"), "SENTETIK-cancel-refused"));
        Assert.Equal((HttpStatusCode)expected, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (expected == 409) Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        // A late 403 or an out-of-set refusal is a platform problem: it carries only the platform's own safe code
        // (the owner's "forbidden" and the platform's are the same word, so the exact platform code is the proof).
        else Assert.Equal(expected == 403 ? ErpProblemCodes.Forbidden : ErpProblemCodes.ServiceUnavailable,
            body.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reverse_plans_a_new_native_transfer_bound_to_the_exact_acceptance_occurrence(bool replay)
    {
        var owner = new Owner { Replay = replay }; using var host = Host(owner); using var client = Client(host);
        var request = new ReverseInventoryTransferV2(LabelId, Version, At, "SENTETIK reverse reason",
            [new(LineId, LineId, 3, Version, Quantity)]);
        using var response = await client.SendAsync(Post($"{Transfers}/{TransferId:D}/reverse", JsonSerializer.Serialize(request, Json), "SENTETIK-reverse"));
        Assert.Equal(replay ? HttpStatusCode.OK : HttpStatusCode.Created, response.StatusCode);
        var call = Assert.Single(owner.Calls);
        Assert.Equal("reverse", call.Operation);
        Assert.Equal(JsonSerializer.Serialize(request, Json), JsonSerializer.Serialize(call.Request, call.Request.GetType(), Json));
        Assert.Equal(InventoryPermissionManifestV1.StockTransferWrite, call.Metadata.PermissionCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(3, body.RootElement.GetProperty("reversal").GetProperty("lines")[0].GetProperty("originalAcceptanceSequence").GetInt32());
        Assert.Equal(TransferId, body.RootElement.GetProperty("reversal").GetProperty("originalTransferId").GetGuid());
        Assert.Equal(replay, response.Headers.Contains("Idempotency-Replayed"));
    }

    [Fact]
    public async Task Recorded_cancel_window_refusal_retains_native_replay_headers()
    {
        var owner = new Owner { Failure = new InventoryTransferException(409, InventoryTransferCodesV1.CancelWindowClosed, true, "SENTETIK-closed") };
        using var host = Host(owner); using var client = Client(host);
        using var response = await client.SendAsync(Post(Path("cancel"), Body("cancel"), "SENTETIK-closed-key"));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-closed", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
    }

    [Fact]
    public async Task Native_typed_document_reload_uses_real_document_identity_and_bounded_owner_cursor()
    {
        var owner = new Owner(); using var host = Host(owner); using var client = Client(host);
        using var read = await client.GetAsync($"{Documents}/{DocumentId:D}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var body = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        Assert.Equal("inventory.transfer-receipt-document.v2", body.RootElement.GetProperty("sourceVersion").GetString());
        using var list = await client.GetAsync($"{Documents}/by-transfer/{TransferId:D}?cursor=SENTETIK-bound-cursor");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal((TransferId, "SENTETIK-bound-cursor"), Assert.Single(owner.DocumentLists));
        using var invalid = await client.GetAsync($"{Documents}/by-transfer/{TransferId:D}?cursor=x&cursor=y");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode); Assert.Single(owner.DocumentLists);
        Assert.True(list.Headers.CacheControl is { Private: true, NoStore: true });
    }

    private WebApplicationFactory<Program> Host(Owner owner, string[]? permissions = null) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IInventoryTransferCommandV2>(); services.AddSingleton<IInventoryTransferCommandV2>(owner);
        services.RemoveAll<IInventoryTransferReceiptDocumentsV2>(); services.AddSingleton<IInventoryTransferReceiptDocumentsV2>(owner);
        services.RemoveAll<IErpAuthorizationService>(); services.AddSingleton<IErpAuthorizationService>(new Authority(permissions ??
            [InventoryPermissionManifestV1.StockTransferWrite, InventoryPermissionManifestV1.StockTransferCancel]));
    }));
    private static HttpClient Client(WebApplicationFactory<Program> host, Guid? company = null)
    {
        var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", (company ?? TestCompanyIds.CompanyA).ToString("D")); return client;
    }
    private static HttpRequestMessage Post(string path, string body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key); return request;
    }
    private static string Path(string operation) => operation switch
    {
        "plan" => Transfers, "dispatch" => $"{Transfers}/{TransferId:D}/dispatch", "cancel" => $"{Transfers}/{TransferId:D}/cancel-dispatch",
        "accept" => $"{Transfers}/{TransferId:D}/receive-lines/{LineId:D}", "create-document" => Documents,
        "finalize-document" => $"{Documents}/{DocumentId:D}/finalize", _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };
    private static string Body(string operation)
    {
        object body = operation switch
        {
            "plan" => new PlanInventoryTransferV2(TransferId, LocationId, "Company", TestCompanyIds.CompanyA,
                LabelId, "Company", TestCompanyIds.CompanyA, At, [new(LineId, LabelId, Version, Quantity)]),
            "dispatch" => new DispatchInventoryTransferV1(Version, At, DocumentId, Version),
            "cancel" => new CancelInventoryTransferDispatchV1(Version, At, "SENTETIK native reason"),
            "accept" => new AcceptInventoryTransferLineV2(Version, At, new(InventoryTransferReceiptDocumentV1.Kind, DocumentId, LineId), Version, Quantity),
            "create-document" => new CreateInventoryTransferReceiptDocumentV2(DocumentId, TransferId, Version, At, [new(LineId, LineId, Quantity)]),
            "finalize-document" => new FinalizeInventoryTransferReceiptDocumentV1(Version, Version, "SENTETIK native reason"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        return JsonSerializer.Serialize(body, body.GetType(), Json);
    }
    private static InventoryTransferViewV2 View() => new(TransferId, TestCompanyIds.CompanyA, Version, "Planned", LocationId, "Company",
        TestCompanyIds.CompanyA, LocationId, "Company", TestCompanyIds.CompanyA, At, null,
        [new(LineId, LabelId, Version, UnitId, ProfileId, Version, 28, Quantity, null, "0", null, "Planned")]);
    private sealed record Call(string Operation, object Request, InventoryCommandMetadata Metadata);
    private sealed class Owner : IInventoryTransferCommandV2, IInventoryTransferReceiptDocumentsV2
    {
        internal bool Replay; internal InventoryTransferException? Failure; internal int Reads; internal List<Call> Calls { get; } = [];
        internal List<(Guid, string?)> DocumentLists { get; } = [];
        public Task<InventoryTransferViewV2> GetBaseAsync(Guid id, CancellationToken token = default) { Reads++; return Task.FromResult(View()); }
        private Task<InventoryTransferResultV2> Transfer(string operation, object request, InventoryCommandMetadata metadata)
        { Calls.Add(new(operation, request, metadata)); return Failure is null ? Task.FromResult(new InventoryTransferResultV2(View(), Replay, "SENTETIK-original-correlation")) : Task.FromException<InventoryTransferResultV2>(Failure); }
        public Task<InventoryTransferResultV2> PlanBaseAsync(PlanInventoryTransferV2 r, InventoryCommandMetadata m, CancellationToken t = default) => Transfer("plan", r, m);
        public Task<InventoryTransferResultV2> DispatchBaseAsync(Guid id, DispatchInventoryTransferV1 r, InventoryCommandMetadata m, CancellationToken t = default) => Transfer("dispatch", r, m);
        public Task<InventoryTransferResultV2> CancelBaseDispatchAsync(Guid id, CancelInventoryTransferDispatchV1 r, InventoryCommandMetadata m, CancellationToken t = default) => Transfer("cancel", r, m);
        public Task<InventoryTransferResultV2> AcceptBaseAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 r, InventoryCommandMetadata m, CancellationToken t = default) => Transfer("accept", r, m);
        public Task<InventoryTransferReverseResultV2> ReverseBaseAsync(Guid originalId, ReverseInventoryTransferV2 request, InventoryCommandMetadata metadata, CancellationToken token = default)
        {
            Calls.Add(new("reverse", request, metadata));
            return Task.FromResult(new InventoryTransferReverseResultV2(View() with { TransferId = request.ReverseTransferId },
                new(request.ReverseTransferId, originalId, request.Reason, request.Lines.Select(line => new InventoryTransferReversalLineViewV2(
                    line.LineId, line.OriginalLineId, line.OriginalAcceptanceSequence, Quantity, line.PlannedQuantity, DocumentId, LineId)).ToArray()),
                Replay, "SENTETIK-original-correlation"));
        }
        private Task<InventoryTransferReceiptDocumentResultV2> Document(string operation, object request, InventoryCommandMetadata metadata)
        {
            Calls.Add(new(operation, request, metadata));
            return Task.FromResult(new InventoryTransferReceiptDocumentResultV2(DocumentView(), Replay, "SENTETIK-original-correlation"));
        }
        private static InventoryTransferReceiptDocumentViewV2 DocumentView() => new(TestCompanyIds.CompanyA, DocumentId, TransferId, Version, "Draft", Version,
            At, [new(LineId, LineId, LabelId, UnitId, ProfileId, Version, 28, Quantity, Quantity)], "SENTETIK-owner", At, null, null, null,
            "inventory.transfer-receipt-document.v2");
        public Task<InventoryTransferReceiptDocumentViewV2?> ReadBaseAsync(Guid id, CancellationToken token = default) =>
            Task.FromResult<InventoryTransferReceiptDocumentViewV2?>(DocumentView());
        public Task<InventoryTransferReceiptDocumentsV2> ListBaseAsync(Guid id, string? cursor = null, CancellationToken token = default)
        {
            DocumentLists.Add((id, cursor));
            return Task.FromResult(new InventoryTransferReceiptDocumentsV2(TestCompanyIds.CompanyA, id, [DocumentView()], false));
        }

        public Task<InventoryTransferReceiptDocumentResultV2> CreateBaseAsync(CreateInventoryTransferReceiptDocumentV2 r, InventoryCommandMetadata m, CancellationToken t = default) => Document("create-document", r, m);
        public Task<InventoryTransferReceiptDocumentResultV2> FinalizeBaseAsync(Guid id, FinalizeInventoryTransferReceiptDocumentV1 r, InventoryCommandMetadata m, CancellationToken t = default) => Document("finalize-document", r, m);
    }
    private sealed class Authority(string[] permissions) : IErpAuthorizationService
    {
        private PermissionScope Scope(string permission, Guid company) => company == TestCompanyIds.CompanyA && permissions.Contains(permission, StringComparer.Ordinal)
            ? new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied;
        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(Scope(permission, companyId).IsGranted);
        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(Scope(permission, companyId));
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthorizationSnapshot("SENTETIK-V2-HTTP", new HashSet<Guid> { TestCompanyIds.CompanyA }, names.ToDictionary(name => name, name => Scope(name, companyId), StringComparer.Ordinal)));
    }
}
