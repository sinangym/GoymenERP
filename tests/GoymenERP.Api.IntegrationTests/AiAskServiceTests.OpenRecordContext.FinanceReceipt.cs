using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B1_receipt_context_reuses_exact_native_owner_shared_gateway_and_answer_receipt_without_amount_grant()
    {
        var f = new ReceiptContextRig(); f.Owner.Authority.Revoke(FinancePermissionNames.AmountRead);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((FinanceReceiptSummaryAiToolV1.TargetKind, f.Owner.Id), (citation.TargetKind, citation.TargetId));
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        Assert.DoesNotContain("PRIVATE", source.ContentJson); Assert.DoesNotContain("amount", source.ContentJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(f.Owner.Id, f.Owner.Owner.ReadId); Assert.Equal(1, f.Owner.Owner.Calls);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("source")] [InlineData("permission")] [InlineData("pin")] [InlineData("planned-other-id")] [InlineData("late-permission")]
    public async Task B1_receipt_context_cannot_become_a_company_list_or_release_stale_or_unprivileged_metadata(string fault)
    {
        var f = new ReceiptContextRig(); var request = f.Request();
        if (fault == "source") request = request with { OpenRecordContext = request.OpenRecordContext! with { ExpectedSourceVersion = "sha256:" + new string('0',64) } };
        if (fault == "permission") f.Owner.Authority.Revoke(FinancePermissionNames.DraftRead);
        if (fault == "planned-other-id") f.Common.Provider.Plan = _ => new([new(FinanceReceiptSummaryAiToolV1.ToolId, "1", "{\"sourceId\":\"" + Guid.NewGuid() + "\"}")]);
        if (fault == "late-permission") f.Composer.After = () => f.Owner.Authority.Revoke(FinancePermissionNames.DraftRead);
        var result = await f.Service(fault == "pin").AskAsync(request);
        Assert.Equal(fault == "source" ? AiAskStatusV1.ToolUnavailable : AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response); Assert.Empty(f.Common.ReceiptStore.Receipts);
        if (fault is "permission" or "pin" or "planned-other-id") Assert.Equal(0, f.Owner.Owner.Calls);
        if (fault != "late-permission") Assert.Empty(f.Composer.Requests);
    }

    private sealed class ReceiptContextRig
    {
        internal readonly Harness Common = new();
        internal readonly AiFinanceReceiptSummaryToolTests.Fixture Owner = new(companyId: Company);
        internal readonly MarginComposer Composer = new() { Text = "Kayıtlı tahsilat durumu Recorded [1]" };
        internal ReceiptContextRig()
        {
            Owner.User.Actor = Actor.ToString("D");
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId,request.Hint.ToolVersion,request.Hint.ArgumentsJson)]);
        }
        internal AiAskRequestV1 Request() => new("SENTETIK tahsilatın kayıtlı durumunu açıkla", null, null, null,
            OpenRecordContext: new(FinanceReceiptSummaryAiToolV1.TargetKind,Owner.Id));
        internal AiAskService Service(bool badPin = false)
        {
            var options = Harness.ReadyOptions();
            options.AllowedTools = [new() { ToolId = FinanceReceiptSummaryAiToolV1.ToolId,Version = "1",
                DescriptionSha256 = badPin ? new string('0',64) : AiToolDescriptionPinV1.Compute(Owner.Tool.Descriptor) }];
            return new(Options.Create(options),new TestHostEnvironment("Development"),Common.Provider,
                new AiToolCatalog([Owner.Tool],Options.Create(options)),new TestUser(Actor,Company),Common.CompanyScope,Owner.Authority,
                new FixedSessionResolver(),Common.Correlation,Common.Writer,TimeProvider.System,
                AiGatewayTestDoubles.Gateway(options,Common.GatewayStore,[Composer]),Common.ReceiptWriter);
        }
    }
}
