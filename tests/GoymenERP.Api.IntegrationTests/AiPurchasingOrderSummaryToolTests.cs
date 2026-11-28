using System.Text.Json;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

// Controlled existing native read port; no Purchasing mutation, physical stock or SQL acceptance.
public sealed class AiPurchasingOrderSummaryToolTests
{
    [Fact]
    public async Task One_exact_native_snapshot_has_canonical_full_content_hash_without_supplier_price_or_reason()
    {
        var f = new Fixture(); var result = await f.Read();
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome); Assert.Equal(1, f.Owner.Calls); Assert.Equal(f.Id, f.Owner.LastId);
        Assert.Equal(f.Id, result.Source!.TargetId); Assert.Equal(PurchasingOrderSummaryAiToolV1.TargetKind, result.Source.TargetKind);
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source.SourceVersion);
        var data = JsonSerializer.Deserialize<PurchasingOrderSummaryAiContentV1>(result.ContentJson!, Json)!;
        Assert.Equal("9007199254740993", data.Version); Assert.Equal("Approved", data.Status);
        var line = Assert.Single(data.Lines); Assert.Equal("10.000", line.Ordered); Assert.Equal("1.25", line.Remaining);
        Assert.Equal(new[] { "lineCount", "lines", "orderId", "status", "version" },
            JsonDocument.Parse(result.ContentJson!).RootElement.EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("PRIVATE", result.ContentJson); Assert.DoesNotContain("999999", result.ContentJson);
        Assert.DoesNotContain(f.Owner.Answer.Order.SupplierPartyId.ToString(), result.ContentJson);
        Assert.Equal(new[] { PurchasingPermissionManifestV1.OrdersRead }, f.Tool.Descriptor.RequiredPermissions);
    }

    [Theory]
    [InlineData("{}")] [InlineData("[]")] [InlineData("bad")]
    [InlineData("{\"orderId\":null}")] [InlineData("{\"orderId\":7}")]
    [InlineData("{\"orderId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public async Task Invalid_explicit_selection_does_not_default_or_read(string args)
    { var f = new Fixture(); Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(args)).Outcome); Assert.Equal(0, f.Owner.Calls); Assert.Equal(0, f.Authority.Calls); }

    [Theory]
    [InlineData("companyId")] [InlineData("price")] [InlineData("orderId")]
    public async Task Unknown_and_duplicate_fields_are_rejected_before_IO(string field)
    { var f = new Fixture(); Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(f.Arguments.Insert(1, $"\"{field}\":\"{f.Id}\","))).Outcome); Assert.Equal(0, f.Owner.Calls); }

    [Theory]
    [InlineData("missing")] [InlineData("company")] [InlineData("id")] [InlineData("version")]
    [InlineData("status")] [InlineData("line-count")] [InlineData("quantity")] [InlineData("line-id")]
    [InlineData("kind")] [InlineData("parent")] [InlineData("product-version")] [InlineData("duplicate")]
    public async Task Malformed_or_foreign_native_snapshot_has_no_source(string fault)
    {
        var f = new Fixture(); var d = f.Owner.Answer; var line = d.Lines[0];
        f.Owner.Answer = fault switch
        {
            "missing" => null!, "company" => d with { Order = d.Order with { CompanyId = TestCompanyIds.CompanyB } },
            "id" => d with { Order = d.Order with { Id = Guid.NewGuid() } },
            "version" => d with { Order = d.Order with { Version = "01" } },
            "status" => d with { Order = d.Order with { Status = "Ready" } },
            "line-count" => d with { Order = d.Order with { LineCount = 2 } },
            "quantity" => d with { Lines = [line with { Ordered = "1e2" }] },
            "line-id" => d with { Lines = [line with { LineId = Guid.Empty }] },
            "kind" => d with { Lines = [line with { Kind = "Service" }] },
            "parent" => d with { Lines = [line with { Kind = "Technical", ParentLineId = Guid.NewGuid() }] },
            "product-version" => d with { Lines = [line with { ProductVersion = " " }] },
            _ => d with { Order = d.Order with { LineCount = 2 }, Lines = [line, line] }
        };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, answer.Outcome); Assert.Null(answer.Source); Assert.Null(answer.ContentJson);
    }

    [Theory]
    [InlineData("ordered")] [InlineData("technical")] [InlineData("committed")]
    [InlineData("accepted")] [InlineData("remaining")] [InlineData("cancelled")] [InlineData("closed")]
    public async Task Every_native_commercial_share_refuses_negative_text_without_recomputing_it(string field)
    {
        var f = new Fixture(); var line = f.Owner.Answer.Lines[0];
        line = field switch
        {
            "ordered" => line with { Ordered = "-0.01" }, "technical" => line with { Technical = "-0.01" },
            "committed" => line with { Committed = "-0.01" }, "accepted" => line with { Accepted = "-0.01" },
            "remaining" => line with { Remaining = "-0.01" }, "cancelled" => line with { Cancelled = "-0.01" },
            _ => line with { Closed = "-0.01" }
        };
        f.Owner.Answer = f.Owner.Answer with { Lines = [line] };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.ContentJson); Assert.Null(result.Source); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("Draft")] [InlineData("Approved")] [InlineData("Cancelled")]
    public async Task Closed_native_statuses_are_reported_without_derived_readiness(string status)
    {
        var f = new Fixture(); f.Owner.Answer = f.Owner.Answer with { Order = f.Owner.Answer.Order with { Status = status } };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, answer.Outcome);
        Assert.Equal(status, JsonDocument.Parse(answer.ContentJson!).RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain("ready", answer.ContentJson!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Native_technical_parent_and_all_quantity_texts_are_retained_without_recalculation()
    {
        var f = new Fixture(); var line = f.Owner.Answer.Lines[0];
        var technical = line with { LineId = Guid.NewGuid(), LineNo = 2, Kind = "Technical", ParentLineId = line.LineId };
        f.Owner.Answer = f.Owner.Answer with { Order = f.Owner.Answer.Order with { LineCount = 2 }, Lines = [line, technical] };
        var answer = await f.Read(); var data = JsonSerializer.Deserialize<PurchasingOrderSummaryAiContentV1>(answer.ContentJson!, Json)!;
        Assert.Equal(line.LineId, data.Lines[1].ParentLineId); Assert.Equal(line.Ordered, data.Lines[1].Ordered);
        Assert.Equal(line.Cancelled, data.Lines[1].Cancelled); Assert.Equal(line.Closed, data.Lines[1].Closed);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("logout")] [InlineData("membership")]
    public async Task Owner_callback_context_loss_releases_nothing(string fault)
    { var f = new Fixture(); f.Owner.After = () => f.Drift(fault); Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(1, f.Owner.Calls); }

    [Theory]
    [InlineData("actor")] [InlineData("company")]
    public async Task Final_normal_completing_authority_callback_rechecks_captured_context(string fault)
    { var f = new Fixture(); f.Authority.After = n => { if (n == 3) f.Drift(fault); }; Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(3, f.Authority.Calls); }

    [Fact]
    public async Task Permission_loss_during_owner_and_scoped_permission_both_deny()
    {
        var f = new Fixture(); f.Owner.After = () => f.Authority.Granted = false;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        f = new Fixture(); f.Authority.Wide = false; Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData(401, AiToolOutcomeV1.Denied)] [InlineData(403, AiToolOutcomeV1.Denied)]
    [InlineData(404, AiToolOutcomeV1.NotFound)] [InlineData(409, AiToolOutcomeV1.Conflict)] [InlineData(503, AiToolOutcomeV1.Unavailable)]
    public async Task Native_failure_is_preserved_after_fresh_authority(int status, AiToolOutcomeV1 outcome)
    { var f = new Fixture(); f.Owner.Failure = new PurchasingServiceException(status, "native"); Assert.Equal(outcome, (await f.Read()).Outcome); Assert.Equal(2, f.Authority.Calls); }

    [Fact]
    public async Task Native_failure_does_not_override_revoked_authority_and_missing_owner_is_closed()
    {
        var f = new Fixture(); f.Owner.Failure = new PurchasingServiceException(404, "not_found"); f.Authority.After = n => { if (n == 1) f.Authority.Granted = false; };
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        var tool = new PurchasingOrderSummaryAiToolV1(null, f.Company, f.User, f.Authority, TimeProvider.System);
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await tool.ReadAsync(new(f.Arguments), f.Context)).Outcome);
    }

    [Fact]
    public async Task External_lines_mutated_by_permission_callback_cannot_change_detached_source()
    {
        var f = new Fixture(); var lines = f.Owner.Answer.Lines.ToList(); f.Owner.Answer = f.Owner.Answer with { Lines = lines };
        f.Authority.After = n => { if (n == 2) lines.Clear(); };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, answer.Outcome);
        Assert.Single(JsonSerializer.Deserialize<PurchasingOrderSummaryAiContentV1>(answer.ContentJson!, Json)!.Lines); Assert.Empty(lines);
    }

    [Fact]
    public async Task Source_hash_changes_with_actual_version_or_quantity_but_not_omitted_private_fields()
    {
        var f = new Fixture(); var first = await f.Read(); var detail = f.Owner.Answer;
        f.Owner.Answer = detail with { Order = detail.Order with { DocumentNumber = "OTHER-PRIVATE" },
            Lines = [detail.Lines[0] with { Price = null, Closure = null }] };
        Assert.Equal(first.Source!.SourceVersion, (await f.Read()).Source!.SourceVersion);
        f.Owner.Answer = detail with { Order = detail.Order with { Version = "9007199254740994" } };
        Assert.NotEqual(first.Source.SourceVersion, (await f.Read()).Source!.SourceVersion);
        f.Owner.Answer = detail with { Lines = [detail.Lines[0] with { Accepted = "8.7500" }] };
        Assert.NotEqual(first.Source.SourceVersion, (await f.Read()).Source!.SourceVersion);
    }

    [Theory]
    [InlineData(0)] [InlineData(2)] [InlineData(3)]
    public async Task Cancellation_from_normal_completing_callback_never_releases_data(int stage)
    {
        var f = new Fixture(); using var cancel = new CancellationTokenSource();
        if (stage == 0) cancel.Cancel(); else f.Authority.After = n => { if (n == stage) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancel.Token));
        Assert.Equal(stage == 0 ? 0 : 1, f.Owner.Calls);
    }

    [Fact]
    public async Task Authority_exception_and_cancellation_ignoring_owner_are_fail_closed()
    {
        var f = new Fixture(); f.Authority.Failure = new InvalidOperationException("controlled");
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
        f = new Fixture(); using var cancel = new CancellationTokenSource(); f.Owner.After = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancel.Token));
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static PurchaseOrderDetailView Detail(Guid id, Guid company) => new(new(id, company, "Approved", "9007199254740993",
        Guid.NewGuid(), Guid.NewGuid(), null, new(2026, 11, 28), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 1)
        { DocumentNumber = "PRIVATE-SUPPLIER" },
        [new(Guid.NewGuid(), 1, "General", null, null, Guid.NewGuid(), "7", Guid.NewGuid(), "10.000", "0", "10", "8.75", "1.25")
            { Cancelled = "0.00", Closed = "0.000", Price = new("999999.99", Guid.NewGuid(), null, null, "999999.99", "9999999.90"),
                Closure = new("PRIVATE-ACTOR", DateTimeOffset.UnixEpoch, "PRIVATE-REASON") }]);
    internal sealed class Fixture
    {
        public Guid Id { get; } = Guid.NewGuid();
        public AiReportingOtifToolTests.TestCompany Company { get; } = new();
        public AiReportingOtifToolTests.TestUser User { get; } = new();
        public NativeOwner Owner { get; } = new(); public NativeAuthority Authority { get; } = new();
        public PurchasingOrderSummaryAiToolV1 Tool { get; }
        private readonly string actor;
        public string Arguments => JsonSerializer.Serialize(new { orderId = Id });
        public AiServerContextV1 Context => new(TestCompanyIds.CompanyA, actor, "session", "scope", "authority", "correlation", null, null, null);
        public Fixture() { actor = User.Actor; Owner.Answer = Detail(Id, TestCompanyIds.CompanyA); Tool = new(Owner, Company, User, Authority, TimeProvider.System); }
        public Task<AiReadResultV1> Read(string? args = null, CancellationToken token = default) => Tool.ReadAsync(new(args ?? Arguments), Context, token);
        public void Drift(string fault)
        { if (fault == "actor") User.Actor = Guid.NewGuid().ToString(); if (fault == "company") Company.Set(TestCompanyIds.CompanyB); if (fault == "logout") User.IsAuthenticated = false; if (fault == "membership") User.Access = false; }
    }
    internal sealed class NativeOwner : IPurchasingOrderRecordReadSourceV1
    {
        public PurchaseOrderDetailView Answer = null!; public Exception? Failure; public Action? After; public int Calls; public Guid LastId;
        public Task<PurchaseOrderDetailView> GetOrderDetailAsync(Guid orderId, CancellationToken cancellationToken = default)
        { Calls++; LastId = orderId; After?.Invoke(); return Failure is { } error ? Task.FromException<PurchaseOrderDetailView>(error) : Task.FromResult(Answer); }
        public Task<PurchaseOrderListResponse> GetOrderListAsync(PurchaseOrderListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException("No list scan.");
    }
    internal sealed class NativeAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted = true, Wide = true; public int Calls; public Action<int>? After; public Exception? Failure;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(PurchasingPermissionManifestV1.OrdersRead, permission); Assert.Equal(TestCompanyIds.CompanyA, companyId); Calls++;
            if (Failure is { } error) return Task.FromException<PermissionScope>(error);
            var scope = new PermissionScope(Granted, Wide, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
            After?.Invoke(Calls); return Task.FromResult(scope);
        }
    }
}
