using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B1_unhinted_label_context_binds_native_record_and_actual_receipt()
    {
        var f = new LabelSummaryRig(); var result = await f.Service().AskAsync(f.ContextRequest());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((InventoryLabelSummaryAiToolV1.TargetKind, Target), (citation.TargetKind, citation.TargetId));
        Assert.Equal(Target, f.Owner.LastId); Assert.Equal(1, f.Owner.Calls);
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
    }

    [Theory]
    [InlineData("foreign-id")] [InlineData("company-argument")] [InlineData("other-tool")]
    public async Task B1_label_context_plan_drift_is_refused_before_owner_or_receipt(string fault)
    {
        var f = new LabelSummaryRig();
        f.Common.Provider.Plan = request => new([new(fault == "other-tool" ? "inventory.stock-positions.v1" : request.Hint!.ToolId,
            "1", fault == "company-argument" ? JsonSerializer.Serialize(new { labelId = Target, companyId = Company })
                : JsonSerializer.Serialize(new { labelId = fault == "foreign-id" ? Guid.NewGuid() : Target }))]);
        var result = await f.Service().AskAsync(f.ContextRequest());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response); Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Empty(f.Common.GatewayStore.Reservations);
    }

    [Fact]
    public async Task B1_label_context_stale_full_source_hash_cannot_be_replaced_with_current_row_version()
    {
        var f = new LabelSummaryRig(); var request = f.ContextRequest() with
            { OpenRecordContext = new(InventoryLabelSummaryAiToolV1.TargetKind, Target, "sha256:" + new string('a', 64)) };
        var result = await f.Service().AskAsync(request);
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response); Assert.Equal(1, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Empty(f.Common.GatewayStore.Reservations);
    }

    [Fact]
    public async Task B1_label_context_cannot_ground_another_native_label()
    {
        var f = new LabelSummaryRig(); f.Owner.Answer = f.Owner.Answer with { Identity = f.Owner.Answer.Identity with { LabelId = Guid.NewGuid() } };
        var result = await f.Service().AskAsync(f.ContextRequest());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response); Assert.Equal(1, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_native_inventory_label_binds_actual_identity_and_current_kg_to_answer_and_real_receipt()
    {
        var f = new LabelSummaryRig(); var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer); Assert.Equal(f.Composer.Text, answer.Text);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((InventoryLabelSummaryAiToolV1.TargetKind, Target), (citation.TargetKind, citation.TargetId));
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(Target, f.Owner.LastId);
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        Assert.DoesNotContain("PRIVATE", source.ContentJson); Assert.DoesNotContain("999999", source.ContentJson);
        using var content = JsonDocument.Parse(source.ContentJson);
        Assert.Equal("10.125", content.RootElement.GetProperty("balances").GetProperty("physicalKg").GetString());
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        Assert.Equal(Actor.ToString("D"), Assert.Single(f.Common.ReceiptStore.Identities).ActorId);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("id")] [InlineData("company")] [InlineData("version")] [InlineData("missing")]
    public async Task B1_invalid_inventory_label_has_no_grounding_model_or_receipt(string fault)
    {
        var f = new LabelSummaryRig(); var d = f.Owner.Answer;
        f.Owner.Answer = fault switch
        { "id" => d with { Identity = d.Identity with { LabelId = Guid.NewGuid() } },
            "company" => d with { Identity = d.Identity with { CompanyId = TestCompanyIds.CompanyB } },
            "version" => d with { LabelVersion = "1.0" }, _ => null! };
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response); Assert.Equal(1, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Theory]
    [InlineData(ErpPermissions.InventoryLabelsRead)] [InlineData(ErpPermissions.InventoryBalancesRead)]
    public async Task B1_each_inventory_permission_remains_required_during_composition(string permission)
    {
        var f = new LabelSummaryRig(); f.Composer.After = () => f.Authority.Revoke(permission);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response);
        Assert.Single(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_inventory_label_native_conflict_does_not_release_a_mixed_version_summary()
    {
        var f = new LabelSummaryRig(); f.Owner.Failure = new InventoryLabelDetailException(409, InventoryLabelDetailCodesV1.ReadConflict);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_inventory_label_notfound_is_not_a_fabricated_zero_stock_answer()
    {
        var f = new LabelSummaryRig(); f.Owner.Failure = new InventoryLabelDetailException(404, InventoryLabelDetailCodesV1.NotFound);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status); Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_inventory_label_requires_receipt_writer_before_visible_answer()
    {
        var f = new LabelSummaryRig(); var result = await f.Service(receipts: false).AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Unavailable, result.Status); Assert.Null(result.Response);
        Assert.Single(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_inventory_label_never_grounds_model_invented_cost()
    {
        var f = new LabelSummaryRig(); f.Composer.Text = "Stok maliyeti 987654321.123 [1]";
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status); Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_inventory_label_cost_selector_is_rejected_without_owner_or_receipt()
    {
        var f = new LabelSummaryRig(); using var args = JsonDocument.Parse($"{{\"labelId\":\"{Target}\",\"cost\":true}}");
        var result = await f.Service().AskAsync(f.Request() with { Arguments = args.RootElement.Clone() });
        Assert.Equal(AiAskStatusV1.Invalid, result.Status); Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    private sealed class LabelSummaryRig
    {
        public Harness Common { get; } = new();
        public AiInventoryLabelSummaryToolTests.NativeOwner Owner { get; } = new() { Answer = AiInventoryLabelSummaryToolTests.Detail(Target, Company) };
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead);
        public MarginComposer Composer { get; } = new() { Text = "Etiketin fiziksel miktarı 10.125 kg [1]" };
        private readonly AiRuntimeOptions options = Harness.ReadyOptions();
        private readonly InventoryLabelSummaryAiToolV1 tool;
        public LabelSummaryRig()
        {
            tool = new(Owner, Common.CompanyScope, new TestUser(Actor, Company), Authority, TimeProvider.System);
            // Controlled description pin; shipped catalog, DI and feature activation remain unchanged.
            options.AllowedTools = [new() { ToolId = InventoryLabelSummaryAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        public AiAskRequestV1 Request()
        {
            using var args = JsonDocument.Parse($"{{\"labelId\":\"{Target}\"}}");
            return new("Bu stok etiketinin kayıtlı fiziksel durumunu özetle", InventoryLabelSummaryAiToolV1.ToolId, "1", args.RootElement.Clone());
        }
        public AiAskRequestV1 ContextRequest() => new("Bu stok etiketini özetle", null, null, null,
            OpenRecordContext: new(InventoryLabelSummaryAiToolV1.TargetKind, Target));
        public AiAskService Service(bool receipts = true) => new(Options.Create(options), new TestHostEnvironment("Development"),
            Common.Provider, new AiToolCatalog([tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope,
            Authority, new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
            AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), receipts ? Common.ReceiptWriter : null);
    }
}
