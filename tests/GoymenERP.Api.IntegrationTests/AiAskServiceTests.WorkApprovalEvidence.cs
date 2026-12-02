using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.Api.WorkRuntime.Ai;
using GoymenERP.BuildingBlocks.Ai;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task Work_context_uses_one_native_snapshot_projection_and_actual_answer_receipt_without_human_preview()
    {
        var rig = new WorkEvidenceRig();
        rig.Owner.AddSensitiveProof();
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        Assert.Equal(Assert.Single(rig.Common.ReceiptStore.Receipts).AnswerId, result.Response!.Answer!.AnswerId);
        var grounding = Assert.Single(Assert.Single(rig.Composer.Requests).Sources);
        var source = Assert.Single(result.Response.ToolResults).Source;
        Assert.NotNull(source);
        Assert.Equal(AiDataClassV1.Confidential.ToString(), source.DataClass);
        Assert.Equal(WorkApprovalEvidenceAiToolV1.TargetKind, source.TargetKind);
        Assert.DoesNotContain("SENTETIK private label", grounding.ContentJson);
        Assert.DoesNotContain("123456789", grounding.ContentJson);
        Assert.DoesNotContain("999.99", grounding.ContentJson);
        using var json = JsonDocument.Parse(grounding.ContentJson);
        Assert.False(json.RootElement.GetProperty("durationAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("duration").ValueKind);
        Assert.False(json.RootElement.GetProperty("recommendationEnabled").GetBoolean());
        Assert.False(rig.Owner.OwnerWritten);
    }

    [Theory]
    [InlineData("compose", "permission")]
    [InlineData("compose", "version")]
    [InlineData("compose", "maker")]
    [InlineData("receipt", "permission")]
    [InlineData("receipt", "version")]
    [InlineData("release", "permission")]
    [InlineData("release", "version")]
    public async Task Work_native_owner_is_revalidated_after_model_before_receipt_and_before_release(string boundary, string change)
    {
        var rig = new WorkEvidenceRig();
        void Mutate()
        {
            if (change == "permission") rig.Owner.Revoke();
            if (change == "version") rig.Owner.SetVersion("8");
            if (change == "maker") rig.Owner.SetMaker(Actor.ToString("D"));
        }
        IAiAnswerReceiptWriterV1? receipt = null;
        if (boundary == "compose") rig.Composer.After = Mutate;
        if (boundary == "receipt") rig.Common.ReceiptStore.BeforeCommit = Mutate;
        if (boundary == "release") receipt = new ReleaseRacingReceiptWriter(Mutate);
        var result = await rig.Service(receipt).AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response);
        Assert.Single(rig.Composer.Requests);
        Assert.Empty(rig.Common.ReceiptStore.Receipts);
        if (receipt is ReleaseRacingReceiptWriter committed) Assert.True(committed.Committed);
        Assert.False(rig.Owner.OwnerWritten);
    }

    [Fact]
    public async Task Explicit_Work_tool_read_cannot_bypass_dynamic_post_model_authority_fence_by_omitting_context()
    {
        var rig = new WorkEvidenceRig();
        Assert.True(AiOpenRecordContextBindingV1.TryBind(rig.Request().OpenRecordContext!, out var binding));
        var hint = binding!.Hint();
        using var arguments = JsonDocument.Parse(hint.ArgumentsJson);
        rig.Composer.After = rig.Owner.Revoke;
        var result = await rig.Service().AskAsync(new("Kaynak kodlarını açıkla", hint.ToolId, hint.ToolVersion, arguments.RootElement.Clone()));
        Assert.Equal(AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response);
        Assert.Empty(rig.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public void Work_context_binds_native_kind_item_and_version_and_does_not_extend_legacy_families()
    {
        var rig = new WorkEvidenceRig();
        var context = rig.Request().OpenRecordContext!;
        Assert.True(AiOpenRecordContextBindingV1.TryBind(context, out var binding));
        Assert.True(binding!.Matches(binding.ToolId, binding.ToolVersion, binding.Hint().ArgumentsJson, 1024));
        Assert.False(binding.Matches(binding.ToolId, binding.ToolVersion, binding.Hint().ArgumentsJson.Replace("\"7\"", "\"8\""), 1024));
        Assert.False(AiOpenRecordContextBindingV1.TryBind(context with { WorkApproval = null }, out _));
        Assert.False(AiOpenRecordContextBindingV1.TryBind(context with { WorkApproval = new("unknown.approval.v1", "7") }, out _));
        Assert.False(AiOpenRecordContextBindingV1.TryBind(context with { TargetKind = "sales.order.draft-summary" }, out _));
        Assert.DoesNotContain("workApproval", JsonSerializer.Serialize(new AiOpenRecordContextV1("sales.order.draft-summary", Target), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    private sealed class WorkEvidenceRig
    {
        internal Harness Common { get; } = new();
        internal WorkDecisionHostTests.EvidenceFixture Owner { get; } = new(Company, Actor.ToString("D"));
        internal MarginComposer Composer { get; } = new() { Text = "Kaynak kodu finance.rule [1]" };
        private readonly WorkApprovalEvidenceAiToolV1 tool;
        internal WorkEvidenceRig()
        {
            // No inbox kind is registered in this fixture. The actual native query returns Invalid before
            // consulting its unneeded ports; the exact owner read still supplies proof with duration unavailable.
            var query = new WorkInboxReadQueryV1(Common.CompanyScope, new TestUser(Actor, Company), Common.Correlation,
                Common.Authority, null!, null!, null!, null!, null!, TimeProvider.System,
                NullLogger<WorkInboxReadQueryV1>.Instance, []);
            tool = new(Owner.Host, query, Common.CompanyScope, new TestUser(Actor, Company), Common.Authority, TimeProvider.System);
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        internal AiAskRequestV1 Request() => new("Bu kaydın kaynak kodlarını açıkla", null, null, null,
            OpenRecordContext: new(WorkApprovalEvidenceAiToolV1.TargetKind, Owner.Id, WorkApproval: new(Owner.Kind, "7")));
        internal AiAskService Service(IAiAnswerReceiptWriterV1? receipt = null)
        {
            var options = Harness.ReadyOptions();
            options.MaxDataClass = AiDataClassV1.Confidential;
            options.AllowedTools = [new() { ToolId = tool.Descriptor.ToolId, Version = "1", DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
            return new(Options.Create(options), new TestHostEnvironment("Development"), Common.Provider,
                new AiToolCatalog([tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope,
                Common.Authority, new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
                AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), receipt ?? Common.ReceiptWriter);
        }
    }
}
