using GoymenERP.Api.Ai.Answers;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiDocumentDraftServiceTests
{
    [Fact]
    public async Task Final_document_receipt_is_bound_after_validation_with_actual_policy_and_no_prior_answer_identity()
    {
        var h = new Harness(); h.Runtime.PolicyRef = "SENTETIK-policy"; h.Runtime.PolicyVersion = 7;
        var receipt = Assert.IsType<DocumentReceiptFake>(h.Receipts);
        var result = await h.Service().DraftAsync(File(AiDocumentDraftKindsV1.IncomingInvoice, AiDocumentMediaTypesV1.Xml, UblInvoice()));
        var draft = Assert.IsType<AiDocumentDraftResponseV1>(result.Draft);
        Assert.Equal(receipt.AnswerId, draft.AnswerId); Assert.Equal("7", receipt.PolicyVersion);
        Assert.Null(receipt.Draft!.AnswerId); Assert.Equal(draft with { AnswerId = null }, receipt.Draft);
        Assert.Equal((Company, Actor.ToString("D"), "corr-ai-b3-sentetik"), (receipt.CompanyId, receipt.ActorId, receipt.CorrelationId));
        Assert.Equal(1, receipt.Calls); Assert.False(draft.CreatesRecord);
    }
    [Theory]
    [InlineData("missing")] [InlineData("legacy")] [InlineData("null")] [InlineData("empty")] [InlineData("fault")]
    public async Task Missing_or_unproven_receipt_never_labels_a_draft_successful(string failure)
    {
        var h = new Harness();
        if (failure == "missing") h.Receipts = null;
        else if (failure == "legacy") h.Receipts = new LegacyReceiptFake();
        else { var receipt = Assert.IsType<DocumentReceiptFake>(h.Receipts); receipt.AnswerId = failure == "empty" ? Guid.Empty : null; receipt.Fail = failure == "fault"; }
        var result = await h.Service().DraftAsync(Text(AiDocumentDraftKindsV1.SalesOrder, "Sipariş No: SENTETIK", AiDocumentTextSourcesV1.Pasted));
        Assert.Equal(AiDocumentDraftStatusV1.Unavailable, result.Status); Assert.Null(result.Draft);
        Assert.Equal(Company, Assert.Single(h.Store.Stored).CompanyId); // source write is not represented as rolled back
    }
    [Theory]
    [InlineData("permission")] [InlineData("company")] [InlineData("actor")] [InlineData("cancel")]
    public async Task Receipt_completion_must_pass_fresh_native_authority_before_visible_release(string change)
    {
        var h = new Harness(); using var cts = new CancellationTokenSource(); var receipt = Assert.IsType<DocumentReceiptFake>(h.Receipts);
        receipt.AfterRecord = () => { if (change == "permission") h.Authority.Revoke(ErpPermissions.SalesDraftsCreate);
            else if (change == "cancel") cts.Cancel(); else Drift(h, change); };
        if (change == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Service().DraftAsync(
            Text(AiDocumentDraftKindsV1.SalesOrder, "Sipariş No: SENTETIK", AiDocumentTextSourcesV1.Pasted), cts.Token));
        else
        {
            var result = await h.Service().DraftAsync(Text(AiDocumentDraftKindsV1.SalesOrder, "Sipariş No: SENTETIK", AiDocumentTextSourcesV1.Pasted));
            Assert.Equal(AiDocumentDraftStatusV1.Refused, result.Status); Assert.Null(result.Draft);
        }
        Assert.Equal(1, receipt.Calls); Assert.True(receipt.Recorded); // may already be durable; no rollback claim
    }
    private class LegacyReceiptFake : IAiAnswerReceiptWriterV1
    {
        public Task<Guid?> RecordAsync(Guid companyId, string actorId, string correlationId, AiGatewayAnswerV1 answer,
            Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new InvalidOperationException("No gateway receipt from B3.");
    }
    private sealed class DocumentReceiptFake : LegacyReceiptFake, IAiAnswerReceiptWriterV1
    {
        public Guid? AnswerId { get; set; } = Guid.NewGuid(); public bool Fail { get; set; }
        public int Calls { get; private set; } public bool Recorded { get; private set; } public Action? AfterRecord { get; set; }
        public AiDocumentDraftResponseV1? Draft { get; private set; } public string? PolicyVersion { get; private set; }
        public Guid CompanyId { get; private set; } public string? ActorId { get; private set; } public string? CorrelationId { get; private set; }
        public async Task<Guid?> RecordDocumentDraftAsync(Guid companyId, string actorId, string correlationId, AiDocumentDraftResponseV1 draft,
            string policyVersion, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            await fence(token); Calls++; Draft = draft; PolicyVersion = policyVersion; CompanyId = companyId; ActorId = actorId; CorrelationId = correlationId;
            if (Fail) throw new InvalidOperationException("SENTETIK receipt unavailable");
            Recorded = true; AfterRecord?.Invoke(); await fence(token); return AnswerId;
        }
    }
}
