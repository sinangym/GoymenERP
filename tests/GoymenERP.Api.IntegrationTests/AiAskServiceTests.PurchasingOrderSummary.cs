using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B1_unhinted_purchasing_context_uses_native_exact_record_and_receipt()
    {
        var f = new PurchaseSummaryRig(); var result = await f.Service().AskAsync(f.ContextRequest());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((PurchasingOrderSummaryAiToolV1.TargetKind, Target), (citation.TargetKind, citation.TargetId));
        Assert.Equal(Target, f.Owner.LastId); Assert.Equal(1, f.Owner.Calls);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
    }

    [Theory]
    [InlineData("foreign-id")] [InlineData("company-argument")] [InlineData("other-tool")]
    public async Task B1_purchase_context_plan_drift_refuses_before_native_owner_or_receipt(string fault)
    {
        var f = new PurchaseSummaryRig();
        f.Common.Provider.Plan = request => new([new(fault == "other-tool" ? "purchasing.order-status.v1" : request.Hint!.ToolId,
            "1", fault == "company-argument" ? JsonSerializer.Serialize(new { orderId = Target, companyId = Company })
                : JsonSerializer.Serialize(new { orderId = fault == "foreign-id" ? Guid.NewGuid() : Target }))]);
        var result = await f.Service().AskAsync(f.ContextRequest());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response); Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Empty(f.Common.GatewayStore.Reservations);
    }

    [Fact]
    public async Task B1_purchase_context_expected_digest_is_full_owner_source_hash_not_row_version()
    {
        var f = new PurchaseSummaryRig(); var request = f.ContextRequest() with
            { OpenRecordContext = new(PurchasingOrderSummaryAiToolV1.TargetKind, Target, "sha256:" + new string('a', 64)) };
        var result = await f.Service().AskAsync(request);
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response); Assert.Equal(1, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Empty(f.Common.GatewayStore.Reservations);
    }

    [Fact]
    public async Task B1_purchase_context_cannot_release_another_owner_record()
    {
        var f = new PurchaseSummaryRig(); f.Owner.Answer = f.Owner.Answer with { Order = f.Owner.Answer.Order with { Id = Guid.NewGuid() } };
        var result = await f.Service().AskAsync(f.ContextRequest());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response); Assert.Equal(1, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_purchase_order_exact_native_record_grounds_answer_and_real_receipt_without_price_permission()
    {
        var f = new PurchaseSummaryRig(); var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(f.Composer.Text, answer.Text);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((PurchasingOrderSummaryAiToolV1.TargetKind, Target), (citation.TargetKind, citation.TargetId));
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(Target, f.Owner.LastId);
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        Assert.DoesNotContain("PRIVATE", source.ContentJson); Assert.DoesNotContain("999999", source.ContentJson);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        Assert.Equal(Actor.ToString("D"), Assert.Single(f.Common.ReceiptStore.Identities).ActorId);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("identity")] [InlineData("version")] [InlineData("missing")]
    public async Task B1_invalid_purchase_snapshot_has_no_source_model_or_receipt(string fault)
    {
        var f = new PurchaseSummaryRig(); var detail = f.Owner.Answer;
        f.Owner.Answer = fault switch
        { "identity" => detail with { Order = detail.Order with { Id = Guid.NewGuid() } },
            "version" => detail with { Order = detail.Order with { Version = "1.0" } }, _ => null! };
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.ToolUnavailable, result.Status); Assert.Null(result.Response);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts); Assert.Equal(1, f.Owner.Calls);
    }

    [Fact]
    public async Task B1_purchase_native_notfound_does_not_become_a_fabricated_empty_order()
    {
        var f = new PurchaseSummaryRig(); f.Owner.Failure = new PurchasingServiceException(404, "not_found");
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status); Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_purchase_without_receipt_writer_is_unavailable_after_composition()
    {
        var f = new PurchaseSummaryRig(); var result = await f.Service(receipts: false).AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Unavailable, result.Status); Assert.Null(result.Response);
        Assert.Single(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_purchase_permission_revoked_during_composition_hides_answer_and_receipt()
    {
        var f = new PurchaseSummaryRig(); f.Composer.After = () => f.Authority.Revoke(PurchasingPermissionManifestV1.OrdersRead);
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Refused, result.Status); Assert.Null(result.Response); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_purchase_invented_money_is_not_grounded_by_recorded_quantity_source()
    {
        var f = new PurchaseSummaryRig(); f.Composer.Text = "Sipariş tutarı 123456789.987 [1]";
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status); Assert.Equal(AiAskOutcomesV1.CannotAnswer, result.Response!.Outcome);
        Assert.Null(result.Response.Answer); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    [Fact]
    public async Task B1_purchase_unknown_price_selector_never_reads_owner()
    {
        var f = new PurchaseSummaryRig(); using var args = JsonDocument.Parse($"{{\"orderId\":\"{Target}\",\"price\":true}}");
        var result = await f.Service().AskAsync(f.Request() with { Arguments = args.RootElement.Clone() });
        Assert.Equal(AiAskStatusV1.Invalid, result.Status); Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(f.Composer.Requests); Assert.Empty(f.Common.ReceiptStore.Receipts);
    }

    private sealed class PurchaseSummaryRig
    {
        public Harness Common { get; } = new();
        public AiPurchasingOrderSummaryToolTests.NativeOwner Owner { get; } = new() { Answer = AiPurchasingOrderSummaryToolTests.Detail(Target, Company) };
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, PurchasingPermissionManifestV1.OrdersRead);
        public MarginComposer Composer { get; } = new() { Text = "Sipariş durumu Approved [1]" };
        private readonly AiRuntimeOptions options = Harness.ReadyOptions();
        private readonly PurchasingOrderSummaryAiToolV1 tool;
        public PurchaseSummaryRig()
        {
            tool = new(Owner, Common.CompanyScope, new TestUser(Actor, Company), Authority, TimeProvider.System);
            // Controlled reviewed pin; no shipped catalog, runtime registration or feature activation.
            options.AllowedTools = [new() { ToolId = PurchasingOrderSummaryAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }];
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        public AiAskRequestV1 ContextRequest() => new("Bu satın alma kaydını özetle", null, null, null,
            OpenRecordContext: new(PurchasingOrderSummaryAiToolV1.TargetKind, Target));
        public AiAskRequestV1 Request()
        {
            using var args = JsonDocument.Parse($"{{\"orderId\":\"{Target}\"}}");
            return new("Bu satın alma siparişinin kayıtlı durumunu özetle", PurchasingOrderSummaryAiToolV1.ToolId, "1", args.RootElement.Clone());
        }
        public AiAskService Service(bool receipts = true) => new(Options.Create(options), new TestHostEnvironment("Development"),
            Common.Provider, new AiToolCatalog([tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope,
            Authority, new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
            AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), receipts ? Common.ReceiptWriter : null);
    }
}
