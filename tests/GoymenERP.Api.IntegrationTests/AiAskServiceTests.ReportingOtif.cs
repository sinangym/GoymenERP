using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B4_OTIF_uses_native_page_grounding_and_actual_receipt_writer_before_visible_answer()
    {
        var rig = new OtifRig(); var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        Assert.NotNull(result.Response); var answer = Assert.IsType<AiAnswerV1>(result.Response.Answer);
        Assert.Equal(rig.Composer.Text, answer.Text);
        Assert.NotNull(answer.AnswerId);
        var receipt = Assert.Single(rig.Common.ReceiptStore.Receipts);
        Assert.Equal(receipt.AnswerId, answer.AnswerId);
        Assert.Equal("Panel", receipt.Feature);
        Assert.Equal(Actor.ToString("D"), Assert.Single(rig.Common.ReceiptStore.Identities).ActorId);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((ReportingOtifAiToolV1.ToolId, Company, ReportingOtifAiToolV1.TargetKind),
            (citation.ToolId, citation.TargetId, citation.TargetKind));
        Assert.Equal(1, rig.Owner.Owner.Calls);
        var source = Assert.Single(Assert.Single(rig.Composer.Requests).Sources);
        using var content = JsonDocument.Parse(source.ContentJson);
        var scopes = content.RootElement.GetProperty("summaryScopes").EnumerateArray().ToArray();
        Assert.Equal("native-owner-scan-window", scopes.Single(item => item.GetProperty("id").GetString() == "unmeasuredLines").GetProperty("scope").GetString());
        Assert.All(scopes.Where(item => item.GetProperty("id").GetString() != "unmeasuredLines"),
            item => Assert.Equal("selected-page", item.GetProperty("scope").GetString()));
        Assert.True(content.RootElement.GetProperty("table").GetProperty("hasMore").GetBoolean());
        rig.Common.AssertEveryEventIsValid();
    }

    [Fact]
    public async Task B4_OTIF_model_invented_number_is_not_released_and_creates_no_receipt()
    {
        var rig = new OtifRig(); rig.Composer.Text = "OTIF 99999999.123 [1]";
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(rig.Common.ReceiptStore.Receipts);
        Assert.Equal(1, rig.Owner.Owner.Calls);
    }

    [Fact]
    public async Task B4_OTIF_without_receipt_owner_stays_unavailable_after_grounded_composition()
    {
        var rig = new OtifRig(); var result = await rig.Service(receipts: false).AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Unavailable, result.Status);
        Assert.Null(result.Response); Assert.Empty(rig.Common.ReceiptStore.Receipts);
        Assert.Single(rig.Composer.Requests);
    }

    [Fact]
    public async Task B4_OTIF_reports_permission_revoked_during_composition_suppresses_native_numbers()
    {
        var rig = new OtifRig(); rig.Composer.After = () => rig.Authority.Revoke(ErpPermissions.SalesReportsRead);
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response);
        Assert.Empty(rig.Common.ReceiptStore.Receipts); Assert.Single(rig.Composer.Requests);
    }

    [Fact]
    public async Task B4_OTIF_unknown_measure_is_invalid_without_owner_or_model_call()
    {
        var rig = new OtifRig(); using var invalid = JsonDocument.Parse(rig.Owner.Arguments.Insert(1, "\"measure\":\"whole-period-total\","));
        var result = await rig.Service().AskAsync(rig.Request() with { Arguments = invalid.RootElement.Clone() });
        Assert.Equal(AiAskStatusV1.Invalid, result.Status); Assert.Equal(0, rig.Owner.Owner.Calls);
        Assert.Empty(rig.Composer.Requests); Assert.Empty(rig.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B4_OTIF_missing_catalog_pin_remains_closed_without_registration_or_activation_changes()
    {
        var rig = new OtifRig(); rig.Options.AllowedTools[0].DescriptionSha256 = null;
        var result = await rig.Service().AskAsync(rig.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Equal(0, rig.Owner.Owner.Calls);
        Assert.Empty(rig.Composer.Requests); Assert.Empty(rig.Common.GatewayStore.Reservations);
    }

    private sealed class OtifRig
    {
        public Harness Common { get; } = new();
        public AiReportingOtifToolTests.Fixture Owner { get; } = new();
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, ErpPermissions.SalesReportsRead);
        public MarginComposer Composer { get; } = new() { Text = "Seçili sayfanın ölçülen satırlarında OTIF 100 [1]" };
        public AiRuntimeOptions Options { get; } = Harness.ReadyOptions();
        private readonly ReportingOtifAiToolV1 tool;
        public OtifRig()
        {
            Owner.Owner.Answer = AiReportingOtifToolTests.Table(Company);
            tool = new(Owner.Service, Common.CompanyScope, new TestUser(Actor, Company), Authority);
            Options.MaxDataClass = AiDataClassV1.Confidential;
            // Synthetic reviewed description pin only. Shipped catalog and AllowedTools remain untouched.
            Options.AllowedTools = [new() { ToolId = ReportingOtifAiToolV1.ToolId, Version = ReportingOtifAiToolV1.ToolVersion,
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
        }
        public AiAskRequestV1 Request()
        {
            using var arguments = JsonDocument.Parse(Owner.Arguments);
            return new("Seçili OTIF rapor sayfasını açıkla", ReportingOtifAiToolV1.ToolId, ReportingOtifAiToolV1.ToolVersion, arguments.RootElement.Clone());
        }
        public AiAskService Service(bool receipts = true) => new(Microsoft.Extensions.Options.Options.Create(Options),
            new TestHostEnvironment("Development"), Common.Provider,
            new AiToolCatalog([tool], Microsoft.Extensions.Options.Options.Create(Options)),
            new TestUser(Actor, Company), Common.CompanyScope, Authority, new FixedSessionResolver(), Common.Correlation,
            Common.Writer, TimeProvider.System, AiGatewayTestDoubles.Gateway(Options, Common.GatewayStore, [Composer]),
            receipts ? Common.ReceiptWriter : null);
    }
}
