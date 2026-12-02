using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task B1_invoice_context_consumes_native_owner_shared_gateway_and_actual_answer_receipt()
    {
        var f = new InvoiceContextRig();
        var result = await f.Service().AskAsync(f.Request());
        Assert.Equal(AiAskStatusV1.Answered, result.Status);
        var answer = Assert.IsType<AiAnswerV1>(result.Response!.Answer);
        Assert.Equal(Assert.Single(f.Common.ReceiptStore.Receipts).AnswerId, answer.AnswerId);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal((PurchasingInvoiceStatusAiToolV1.TargetKind, f.Owner.Id), (citation.TargetKind, citation.TargetId));
        var source = Assert.Single(Assert.Single(f.Composer.Requests).Sources);
        Assert.Equal(AiSourceVersionV1.Of([source.ContentJson]), citation.SourceVersion);
        Assert.DoesNotContain("PRIVATE", source.ContentJson);
        Assert.Equal(f.Owner.Id, f.Owner.Owner.ReadId); Assert.Equal(1, f.Owner.Owner.Calls);
        f.Common.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("source")]
    [InlineData("permission")]
    [InlineData("price-permission")]
    [InlineData("pin")]
    [InlineData("planned-other-id")]
    [InlineData("late-permission")]
    public async Task B1_invoice_context_never_falls_back_to_an_unbound_company_query_or_releases_stale_sources(string fault)
    {
        var f = new InvoiceContextRig(); var request = f.Request();
        if (fault == "source") request = request with { OpenRecordContext = request.OpenRecordContext! with { ExpectedSourceVersion = "sha256:" + new string('0', 64) } };
        if (fault == "permission") f.Owner.Authority.Revoke(PurchaseIncomingInvoicePermissionNamesV1.Read);
        if (fault == "price-permission") f.Owner.Authority.Revoke(PurchasingPermissionManifestV1.OrdersPriceRead);
        if (fault == "planned-other-id") f.Common.Provider.Plan = _ => new([new(PurchasingInvoiceStatusAiToolV1.ToolId, "1", "{\"invoiceId\":\"" + Guid.NewGuid() + "\"}")]);
        if (fault == "late-permission") f.Composer.After = () => f.Owner.Authority.Revoke(PurchaseIncomingInvoicePermissionNamesV1.Read);
        var result = await f.Service(fault == "pin").AskAsync(request);
        Assert.Equal(fault == "source" ? AiAskStatusV1.ToolUnavailable : AiAskStatusV1.Refused, result.Status);
        Assert.Null(result.Response); Assert.Empty(f.Common.ReceiptStore.Receipts);
        if (fault is "permission" or "price-permission" or "pin" or "planned-other-id") Assert.Equal(0, f.Owner.Owner.Calls);
        if (fault != "late-permission") Assert.Empty(f.Composer.Requests);
    }

    private sealed class InvoiceContextRig
    {
        internal readonly Harness Common = new();
        internal readonly AiPurchasingInvoiceStatusToolTests.Fixture Owner = new(companyId: Company);
        internal readonly MarginComposer Composer = new() { Text = "Kayıtlı fatura durumu Matched [1]" };
        internal InvoiceContextRig()
        {
            Owner.User.Actor = Actor.ToString("D");
            Common.Provider.Plan = request => new([new(request.Hint!.ToolId, request.Hint.ToolVersion, request.Hint.ArgumentsJson)]);
        }
        internal AiAskRequestV1 Request() => new("SENTETIK fatura hangi aşamada", null, null, null,
            OpenRecordContext: new(PurchasingInvoiceStatusAiToolV1.TargetKind, Owner.Id));
        internal AiAskService Service(bool badPin = false)
        {
            var options = Harness.ReadyOptions(); options.MaxDataClass = AiDataClassV1.Confidential;
            options.AllowedTools = [new() { ToolId = PurchasingInvoiceStatusAiToolV1.ToolId, Version = "1",
                DescriptionSha256 = badPin ? new string('0', 64) : AiToolDescriptionPinV1.Compute(Owner.Tool.Descriptor) }];
            return new(Options.Create(options), new TestHostEnvironment("Development"), Common.Provider,
                new AiToolCatalog([Owner.Tool], Options.Create(options)), new TestUser(Actor, Company), Common.CompanyScope, Owner.Authority,
                new FixedSessionResolver(), Common.Correlation, Common.Writer, TimeProvider.System,
                AiGatewayTestDoubles.Gateway(options, Common.GatewayStore, [Composer]), Common.ReceiptWriter);
        }
    }
}
