using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task Accounting_journal_context_consumes_one_native_exact_owner_and_actual_answer_receipt()
    {
        var rig = new AccountingJournalContextRig();
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(Assert.Single(rig.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((AccountingJournalSummaryAiToolV1.TargetKind, rig.Owner.Id), (citation.TargetKind, citation.TargetId));
        var grounding = Assert.Single(Assert.Single(rig.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([grounding.ContentJson]), citation.SourceVersion);
        Assert.Equal(1, rig.Owner.Owner.Calls);
        Assert.Equal(rig.Owner.Id, rig.Owner.Owner.ReadId);
        Assert.Equal("KayÄ±tlÄ± borÃ§ 12345678901234567890.1200 [1]", answer.Text);
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("permission")]
    [InlineData("pin")]
    public async Task Accounting_journal_context_does_not_release_stale_or_unauthorized_record_or_activate_catalogue(string fault)
    {
        var rig = new AccountingJournalContextRig();
        if (fault == "permission") rig.Owner.Authority.Revoke(AccountingPermissionManifestV1.JournalsRead);
        var request = rig.Request();
        if (fault == "stale") request = request with { OpenRecordContext = request.OpenRecordContext! with { ExpectedSourceVersion = "sha256:" + new string('0', 64) } };
        var result = await rig.Service(badPin: fault == "pin").AskAsync(request);
        Assert.Equal(fault == "stale" ? AiAskStatusV1.ToolUnavailable : AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response);
        Assert.Empty(rig.Common.ReceiptStore.Receipts);
        Assert.Empty(rig.Composer.Requests);
        if (fault != "stale") Assert.Equal(0, rig.Owner.Owner.Calls);
    }

    [Fact]
    public async Task Accounting_journal_context_does_not_read_an_owner_after_its_company_context_changes()
    {
        var rig = new AccountingJournalContextRig();
        rig.Owner.Company.Set(OtherCompany);
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response);
        Assert.Equal(0, rig.Owner.Owner.Calls);
        Assert.Empty(rig.Common.ReceiptStore.Receipts);
        Assert.Empty(rig.Composer.Requests);
    }

    private sealed class AccountingJournalContextRig
    {
        internal Harness Common = new();
        internal AiAccountingJournalSummaryToolTests.Fixture Owner = new();
        internal MarginComposer Composer = new() { Text = "KayÄ±tlÄ± borÃ§ 12345678901234567890.1200 [1]" };
        internal AccountingJournalContextRig()
        {
            // The owner, its user membership and the common Ask context must share one company.
            // The reusable direct-tool fixture defaults to CompanyA, unlike this Ask harness.
            Owner.Company.Set(Company);
            Owner.User = new(Company) { Actor = Actor.ToString("D") };
            Owner.Tool = new(Owner.Owner, Owner.Company, Owner.User, Owner.Authority);
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        internal AiAskRequestV1 Request() => new("SENTETIK fiÅŸin kayÄ±tlÄ± kaynak ve tutarÄ±nÄ± aÃ§Ä±kla", null, null, null,
            OpenRecordContext: new(AccountingJournalSummaryAiToolV1.TargetKind, Owner.Id));
        internal AiAskService Service(bool badPin = false)
        {
            var options = Harness.ReadyOptions(); options.MaxDataClass = AiDataClassV1.Confidential;
            options.AllowedTools = [new() { ToolId = AccountingJournalSummaryAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = badPin ? new string('0', 64) : AiToolDescriptionPinV1.Compute(Owner.Tool.Descriptor) }];
            return new(Options.Create(options), new TestHostEnvironment("Development"), Common.Provider,
                new AiToolCatalog([Owner.Tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope, Owner.Authority,
                new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
                AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), Common.ReceiptWriter);
        }
    }
}
