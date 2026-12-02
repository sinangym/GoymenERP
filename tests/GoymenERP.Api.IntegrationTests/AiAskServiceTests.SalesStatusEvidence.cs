using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B1_exact_sales_record_native_gate_reaches_grounded_answer_and_actual_receipt_without_price_permission()
    {
        var f = new SalesStatusEvidenceRig(); var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(f.Composer.Text, answer.Text);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((SalesDraftSummaryAiToolV1.TargetKind, Target), (citation.TargetKind, citation.TargetId));
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(1, f.Owner.StatusCalls);
        Assert.Equal(Target, f.Owner.LastId); Assert.Equal(Target, f.Owner.LastStatusId);
        var grounding = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        using var data = JsonDocument.Parse(grounding.ContentJson);
        Assert.Equal(SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance,
            data.RootElement.GetProperty("statusEvidence").GetProperty("invoicingGate").GetString());
        Assert.DoesNotContain("PRIVATE", grounding.ContentJson);
        Assert.DoesNotContain("999999.99", grounding.ContentJson);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        Assert.Equal(Actor.ToString("D"), Assert.Single(f.Common.ReceiptStore.Identities).ActorId);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("version")] [InlineData("revision")] [InlineData("missing")]
    public async Task B1_inconsistent_or_missing_native_status_has_no_grounded_source_model_call_or_receipt(string fault)
    {
        var f = new SalesStatusEvidenceRig();
        f.Owner.StatusAnswer = fault switch
        {
            "version" => f.Owner.StatusAnswer with { DraftVersion = "8" },
            "revision" => f.Owner.StatusAnswer with { Revision = "Rev.1" },
            _ => null!
        };
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(1, f.Owner.StatusCalls);
    }

    [Fact]
    public async Task B1_new_status_evidence_still_requires_real_receipt_before_visible_answer()
    {
        var f = new SalesStatusEvidenceRig(); var result = await f.Service(receipts: false).AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Unavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Single(f.Composer.Requests);
    }

    [Fact]
    public async Task B1_native_read_permission_revoked_during_composition_hides_every_status_field()
    {
        var f = new SalesStatusEvidenceRig(); f.Composer.After = () => f.Authority.Revoke(SalesPermissionManifestV1.DraftsRead);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Single(f.Composer.Requests);
    }

    [Fact]
    public async Task B1_status_evidence_cannot_ground_model_invented_numbers()
    {
        var f = new SalesStatusEvidenceRig(); f.Composer.Text = "Bekleyen tutar 987654321.123 [1]";
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_expected_source_hash_is_checked_against_full_new_status_evidence_not_ui_row_version()
    {
        var f = new SalesStatusEvidenceRig();
        var result = await f.Service().AskAsync(f.Request() with
        {
            OpenRecordContext = new(SalesDraftSummaryAiToolV1.TargetKind, Target, "sha256:" + new string('a', 64))
        });
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    private sealed class SalesStatusEvidenceRig
    {
        public Harness Common { get; } = new();
        public AiSalesDraftSummaryToolTests.SummaryOwnerProxy Owner { get; } = AiSalesDraftSummaryToolTests.StatusEvidenceOwner(Target, Company);
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, SalesPermissionManifestV1.DraftsRead);
        public MarginComposer Composer { get; } = new() { Text = "Faturalama kapısı AwaitingCustomerAcceptance [1]" };
        private readonly AiRuntimeOptions options = Harness.ReadyOptions();
        private readonly SalesDraftSummaryAiToolV1 tool;
        public SalesStatusEvidenceRig()
        {
            tool = new((ISalesDraftService)Owner, Common.CompanyScope, new TestUser(Actor, Company), Authority, TimeProvider.System);
            options.AllowedTools = [new() { ToolId = SalesDraftSummaryAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        public AiAskRequestV1 Request() => new("Bu siparişin faturalama kapısı ne durumda?", null, null, null,
            OpenRecordContext: new(SalesDraftSummaryAiToolV1.TargetKind, Target));
        public AiAskService Service(bool receipts = true) => new(Options.Create(options), new TestHostEnvironment("Development"),
            Common.Provider, new AiToolCatalog([tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope,
            Authority, new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
            AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), receipts ? Common.ReceiptWriter : null);
    }
}
