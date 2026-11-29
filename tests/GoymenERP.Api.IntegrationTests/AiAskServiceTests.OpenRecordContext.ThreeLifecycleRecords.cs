using GoymenERP.Api.Ai;
using GoymenERP.BuildingBlocks.Ai;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Theory]
    [InlineData("request")] [InlineData("service")] [InlineData("return")]
    public async Task B1_remaining_three_record_contexts_consume_native_owner_shared_gateway_and_answer_receipt(string family)
    {
        var f = new ThreeLifecycleRig(family);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered,result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId,answer.AnswerId);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((f.Owner.TargetKind,f.Owner.Id),(citation.TargetKind,citation.TargetId));
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]),citation.SourceVersion);
        Assert.DoesNotContain("PRIVATE",source.ContentJson); Assert.Equal(1,f.Owner.Owner.Calls);
        f.Common.AssertEveryEventIsValid();
    }
    [Theory]
    [InlineData("request","source")] [InlineData("service","source")] [InlineData("return","source")]
    [InlineData("request","permission")] [InlineData("service","permission")] [InlineData("return","permission")]
    [InlineData("request","planned-other-id")] [InlineData("service","planned-other-id")] [InlineData("return","planned-other-id")]
    [InlineData("request","late-permission")] [InlineData("service","late-permission")] [InlineData("return","late-permission")]
    public async Task B1_remaining_record_contexts_never_fall_back_to_a_company_list_or_release_stale_or_unauthorized_proof(string family,string fault)
    {
        var f = new ThreeLifecycleRig(family); var request = f.Request();
        if (fault == "source") request = request with { OpenRecordContext = request.OpenRecordContext! with { ExpectedSourceVersion = "sha256:" + new string('0',64) } };
        if (fault == "permission") f.Owner.Authority.Revoke(f.Owner.Permission);
        if (fault == "planned-other-id") f.Common.Provider.Plan = _ => new([new(f.Owner.Tool.Descriptor.ToolId,"1","{\"" + f.Owner.IdField + "\":\"" + Guid.NewGuid() + "\"}")]);
        if (fault == "late-permission") f.Composer.After = () => f.Owner.Authority.Revoke(f.Owner.Permission);
        var result = await f.Service().AskAsync(request);
        Assert.Equal(fault == "source" ? AiAskStatusV1.ToolUnavailable : AiAskStatusV1.Refused,result.Status);
        Assert.Null(result.Response); Assert.Empty(f.Common.ReceiptStore.Receipts);
        if (fault is "permission" or "planned-other-id") Assert.Equal(0,f.Owner.Owner.Calls);
        if (fault != "late-permission") Assert.Empty(f.Composer.Requests);
    }
    private sealed class ThreeLifecycleRig
    {
        internal readonly Harness Common = new();
        internal readonly AiThreeRecordLifecycleToolTests.Fixture Owner;
        internal readonly MarginComposer Composer = new() { Text = "Kayıtlı süreç durumu [1]" };
        internal ThreeLifecycleRig(string family)
        {
            Owner = new(family,Company); Owner.User.Actor = Actor.ToString("D");
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId,request.Hint.ToolVersion,request.Hint.ArgumentsJson)]);
        }
        internal AiAskRequestV1 Request() => new("SENTETIK bu kaydın kayıtlı sürecini açıkla",null,null,null,
            OpenRecordContext:new(Owner.TargetKind,Owner.Id));
        internal AiAskService Service()
        {
            var options = Harness.ReadyOptions(); options.AllowedTools = [new() { ToolId = Owner.Tool.Descriptor.ToolId,Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(Owner.Tool.Descriptor) }];
            return new(Options.Create(options),new TestHostEnvironment("Development"),Common.Provider,
                new AiToolCatalog([Owner.Tool],Options.Create(options)),new TestUser(Actor,Company),Common.CompanyScope,Owner.Authority,
                new FixedSessionResolver(),Common.Correlation,Common.Writer,TimeProvider.System,
                AiGatewayTestDoubles.Gateway(options,Common.GatewayStore,[Composer]),Common.ReceiptWriter);
        }
    }
}
