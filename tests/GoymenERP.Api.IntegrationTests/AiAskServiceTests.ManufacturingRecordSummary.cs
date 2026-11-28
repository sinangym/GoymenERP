using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Application.Ai;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task B1_manufacturing_exact_owner_record_uses_existing_Ask_gateway_and_real_receipt(bool plan)
    {
        var f = new ManufacturingRecordRig(plan);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((f.Kind, Target), (citation.TargetKind, citation.TargetId));
        Assert.Equal(Target, f.Owner.LastId); Assert.Equal(1, f.Owner.Calls);
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        using var json = JsonDocument.Parse(source.ContentJson);
        Assert.Equal("9007199254740993", json.RootElement.GetProperty("version").GetString());
        Assert.Equal(new[] { "companyId", "process", "recordId", "status", "version", "workCenterId" },
            json.RootElement.EnumerateObject().Select(field => field.Name));
        Assert.DoesNotContain("PRIVATE", source.ContentJson);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData(false, "id")] [InlineData(true, "id")]
    [InlineData(false, "company")] [InlineData(true, "company")]
    [InlineData(false, "version")] [InlineData(true, "version")]
    [InlineData(false, "process")] [InlineData(true, "process")]
    [InlineData(false, "status")] [InlineData(true, "status")]
    [InlineData(false, "work-center")] [InlineData(true, "work-center")]
    [InlineData(false, "missing")] [InlineData(true, "missing")]
    public async Task B1_manufacturing_malformed_or_foreign_snapshot_cannot_ground_an_answer(bool plan, string fault)
    {
        var f = new ManufacturingRecordRig(plan); f.Owner.Fault = fault;
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        Assert.Equal(1, f.Owner.Calls); Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Theory]
    [InlineData(false, "id")] [InlineData(true, "id")]
    [InlineData(false, "company")] [InlineData(true, "company")]
    [InlineData(false, "duplicate")] [InlineData(true, "duplicate")]
    [InlineData(false, "tool")] [InlineData(true, "tool")]
    public async Task B1_manufacturing_untrusted_plan_cannot_change_record_or_read_a_company_list(bool plan, string fault)
    {
        var f = new ManufacturingRecordRig(plan);
        f.Common.Provider.Plan = request =>
        {
            var args = fault switch
            {
                "company" => JsonSerializer.Serialize(new Dictionary<string, object> { [f.Field] = Target, ["companyId"] = Company }),
                "duplicate" => "{\"" + f.Field + "\":\"" + Target + "\",\"" + f.Field + "\":\"" + Target + "\"}",
                "id" => JsonSerializer.Serialize(new Dictionary<string, Guid> { [f.Field] = Guid.NewGuid() }),
                _ => request.Hint!.ArgumentsJson,
            };
            return new([new(fault == "tool" ? ManufacturingOrderStatusAiTool.ToolId : request.Hint!.ToolId, "1", args)]);
        };
        Assert.Equal(AiAskStatusV1.Refused, (await f.Service().AskAsync(f.Request())).Status);
        Assert.Equal(0, f.Owner.Calls); Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task B1_manufacturing_stale_source_digest_does_not_become_a_row_version_or_fallback(bool plan)
    {
        var f = new ManufacturingRecordRig(plan);
        var request = f.Request() with { OpenRecordContext = new(f.Kind, Target, "sha256:" + new string('a', 64)) };
        Assert.Equal(AiAskStatusV1.ToolUnavailable, (await f.Service().AskAsync(request)).Status);
        Assert.Equal(1, f.Owner.Calls); Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Theory]
    [InlineData(false, "before")] [InlineData(true, "before")]
    [InlineData(false, "read")] [InlineData(true, "read")]
    [InlineData(false, "compose")] [InlineData(true, "compose")]
    [InlineData(false, "company")] [InlineData(true, "company")]
    public async Task B1_manufacturing_current_owner_authority_is_required_through_response_release(bool plan, string phase)
    {
        var f = new ManufacturingRecordRig(plan, mutableCompany: phase == "company");
        if (phase == "before") f.Authority.Revoke(f.Permission);
        if (phase == "read") f.Owner.After = () => f.Authority.Revoke(f.Permission);
        if (phase == "compose") f.Composer.After = () => f.Authority.Revoke(f.Permission);
        if (phase == "company") f.Owner.After = () => f.Common.CompanyScope.Set(OtherCompany);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Common.ReceiptStore.Receipts);
        Assert.Equal(phase == "before" ? 0 : 1, f.Owner.Calls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task B1_manufacturing_notfound_is_not_an_empty_record_and_general_mode_cannot_read_ERP(bool plan)
    {
        var f = new ManufacturingRecordRig(plan); f.Owner.Status = ManufacturingApiStatus.NotFound;
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status); Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
        f = new ManufacturingRecordRig(plan);
        Assert.Equal(AiAskStatusV1.Invalid, (await f.Service().AskAsync(f.Request() with { Mode = AiAskModesV1.GeneralChat })).Status);
        Assert.Equal(0, f.Owner.Calls);
    }

    // Native DTO seam plus the existing shared gateway/receipt/authority/composer fixtures; no second execution engine.
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task B1_manufacturing_owner_ignoring_cancellation_cannot_release_record(bool plan)
    {
        var f = new ManufacturingRecordRig(plan); using var cancellation = new CancellationTokenSource();
        f.Owner.After = cancellation.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(cancellation.Token));
        Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData(false, "{}")] [InlineData(true, "{}")]
    [InlineData(false, "[]")] [InlineData(true, "[]")]
    [InlineData(false, "{\"orderId\":null}")] [InlineData(true, "{\"planId\":null}")]
    public async Task B1_manufacturing_missing_exact_identity_never_defaults_to_a_list(bool plan, string args)
    {
        var f = new ManufacturingRecordRig(plan);
        Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(arguments: args)).Outcome);
        Assert.Equal(0, f.Owner.Calls);
    }

    private sealed class ManufacturingRecordRig
    {
        public Harness Common { get; } = new();
        public ManufacturingRecordOwner Owner { get; } = new();
        public FakeAuthority Authority { get; }
        public MarginComposer Composer { get; }
        public string Kind { get; }
        public string Field { get; }
        public string Permission { get; }
        private readonly ManufacturingRecordSummaryAiToolV1 tool;
        private readonly AiRuntimeOptions options = Harness.ReadyOptions();
        public ManufacturingRecordRig(bool plan, bool mutableCompany = false)
        {
            // Production context is immutable; reuse the shared race double only for the deliberate drift test.
            if (mutableCompany) Common.CompanyScope = new ContextMutableCompanyScope(Company);
            Kind = plan ? ManufacturingRecordSummaryAiToolV1.PlanTargetKind : ManufacturingRecordSummaryAiToolV1.OrderTargetKind;
            Field = plan ? ManufacturingRecordSummaryAiToolV1.PlanIdField : ManufacturingRecordSummaryAiToolV1.OrderIdField;
            Permission = plan ? ErpPermissions.ManufacturingPlansRead : ErpPermissions.ManufacturingOrdersRead;
            Authority = new(ErpPermissions.AiPanelUse, Permission);
            Composer = new() { Text = "Durum " + (plan ? "Draft" : "Open") + " [1]" };
            tool = new(plan ? ManufacturingRecordKindV1.Plan : ManufacturingRecordKindV1.Order, Owner,
                Common.CompanyScope, new TestUser(Actor, Company), Authority, TimeProvider.System);
            options.AllowedTools = [new() { ToolId = tool.Descriptor.ToolId, Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        public AiAskRequestV1 Request() => new("Bu üretim kaydının durumunu açıkla", null, null, null,
            OpenRecordContext: new(Kind, Target));
        public Task<AiReadResultV1> Read(CancellationToken token = default, string? arguments = null) => tool.ReadAsync(
            new(arguments ?? JsonSerializer.Serialize(new Dictionary<string, Guid> { [Field] = Target })),
            new(Company, Actor.ToString("D"), "session", "scope", "authority", "correlation", null, null, null), token);
        public AiAskService Service() => new(Options.Create(options), new TestHostEnvironment("Development"), Common.Provider,
            new AiToolCatalog([tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope, Authority,
            new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
            AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), Common.ReceiptWriter);
    }

    private sealed class ManufacturingRecordOwner : IManufacturingAiReadSourceV1
    {
        public string? Fault { get; set; }
        public ManufacturingApiStatus Status { get; set; } = ManufacturingApiStatus.Ok;
        public Action? After { get; set; }
        public int Calls { get; private set; }
        public Guid LastId { get; private set; }
        public Task<ManufacturingApiResult<PlanViewV1>> GetPlanAsync(Guid planId, CancellationToken cancellationToken)
        {
            Calls++; LastId = planId;
            var row = new PlanViewV1(Fault == "id" ? Guid.NewGuid() : Target, Fault == "company" ? OtherCompany : Company,
                Fault == "work-center" ? Guid.Empty : Target, Fault == "process" ? "PRIVATE" : "Slitting",
                Fault == "status" ? "Open" : "Draft", Fault == "version" ? 0 : 9007199254740993L,
                [], null, null, null, PreparedBy: "PRIVATE-PERSON");
            After?.Invoke();
            return Task.FromResult(new ManufacturingApiResult<PlanViewV1>(Status, Fault == "missing" ? null : row, false, null));
        }
        public Task<ManufacturingApiResult<OrderViewV1>> GetOrderAsync(Guid orderId, CancellationToken cancellationToken)
        {
            Calls++; LastId = orderId;
            var row = new OrderViewV1(Fault == "id" ? Guid.NewGuid() : Target, Fault == "company" ? OtherCompany : Company, Target,
                Fault == "work-center" ? Guid.Empty : Target, Fault == "process" ? "PRIVATE" : "Paint",
                Fault == "status" ? "Draft" : "Open", Fault == "version" ? 0 : 9007199254740993L,
                null, new(null, null, null, null), [], "PRIVATE-COST", null, null, CancellationReason: "PRIVATE-REASON");
            After?.Invoke();
            return Task.FromResult(new ManufacturingApiResult<OrderViewV1>(Status, Fault == "missing" ? null : row, false, null));
        }
        public Task<ManufacturingApiResult<OrderListViewV1>> ListOrdersAsync(int pageSize, string? cursor, string? status,
            CancellationToken cancellationToken) => throw new NotSupportedException("Exact context must never scan a company list.");
        public Task<ManufacturingApiResult<PlanListViewV1>> ListPlansAsync(int pageSize, string? cursor, string? status,
            CancellationToken cancellationToken) => throw new NotSupportedException("Exact context must never scan a company list.");
        public Task<ManufacturingApiResult<PlanWorkCenterQueueViewV1>> GetPlanWorkCenterQueueAsync(Guid planId,
            CancellationToken cancellationToken) => throw new NotSupportedException("Exact context must never read a queue.");
    }
}
