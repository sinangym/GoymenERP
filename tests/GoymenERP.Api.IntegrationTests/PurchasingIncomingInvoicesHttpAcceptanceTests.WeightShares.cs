using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingIncomingInvoicesHttpAcceptanceTests
{
    private const string WeightShare = "\"invoiceLineId\":\"0f2f3f59-3f4c-4f0e-9d5e-0a5f3ad5a001\",\"goodsAcceptanceId\":\"0f2f3f59-3f4c-4f0e-9d5e-0a5f3ad5a002\"";

    [Theory]
    [InlineData("answer", "\"expectedVersion\":\"0\",\"sameWeight\":true,\"companyId\":\"b0d19f04-3b9d-4871-9ca6-c0ba77c12760\"")]
    [InlineData("answer", "\"expectedVersion\":0,\"sameWeight\":true")]
    [InlineData("answer", "\"expectedVersion\":\"00\",\"sameWeight\":true")]
    [InlineData("answer", "\"expectedVersion\":\"0\"")] // Not answered is not "different".
    [InlineData("answer", "\"expectedVersion\":\"0\",\"sameWeight\":false,\"documentKg\":4210,\"source\":\"Document\",\"reason\":\"SENTETIK\"")]
    [InlineData("answer", "\"expectedVersion\":\"0\",\"sameWeight\":false,\"documentKg\":\"4210,5\",\"source\":\"Document\",\"reason\":\"SENTETIK\"")]
    [InlineData("answer", "\"expectedVersion\":\"0\",\"sameWeight\":false,\"documentKg\":\"4210\",\"source\":\"Average\",\"reason\":\"SENTETIK\"")]
    [InlineData("answer", "\"adjustmentId\":\"00000000-0000-0000-0000-000000000000\",\"expectedVersion\":\"0\",\"sameWeight\":false")]
    [InlineData("decision", "\"expectedVersion\":\"1\"")] // Neither approved nor refused.
    [InlineData("decision", "\"expectedVersion\":\"1\",\"approve\":\"true\"")]
    public async Task Invoice_weight_commands_refuse_an_incomplete_or_inexact_body_before_the_owner(string action, string body)
    {
        var owner = new IncomingInvoiceHttpOwner();
        using var host = IncomingInvoiceHost(owner); using var client = CreateClient(host);
        using var response = await client.SendAsync(Post($"{PurchaseIncomingInvoiceWireV1.Path}/{owner.Id:D}/weight-shares/{action}", "SENTETIK-weight", "{" + WeightShare + "," + body + "}"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(owner.Metadata);
    }

    [Fact]
    public async Task Invoice_weights_are_read_answered_and_decided_with_exact_text_and_replay_headers()
    {
        var owner = new IncomingInvoiceHttpOwner { Replay = true };
        using var host = IncomingInvoiceHost(owner); using var client = CreateClient(host);
        var path = $"{PurchaseIncomingInvoiceWireV1.Path}/{owner.Id:D}/weight-shares";
        using var read = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        AssertPrivateNoStore(read);
        var share = (await read.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("shares")[0];
        Assert.Equal(("1", "WeightMissing", "Waiting", "12000", true, false), (share.GetProperty("version").GetString(), share.GetProperty("state").GetString(),
            share.GetProperty("basis").GetString(), share.GetProperty("receiptKg").GetString(), share.GetProperty("suggestDifferent").GetBoolean(), share.GetProperty("canDecide").GetBoolean()));
        // The names invoiceWeightContract.ts decodes, null fields included.
        Assert.Equal(["invoiceLineId", "goodsAcceptanceId", "goodsAcceptanceLineId", "version", "state", "basis", "quantity", "acceptedQuantity", "receiptKg",
            "shareKg", "equalShareKg", "suggestDifferent", "canDecide", "blockedCode", "steps", "returns"], share.EnumerateObject().Select(item => item.Name));
        Assert.Equal(["stepNo", "decisionNo", "kind", "sameWeight", "documentKg", "scaleKg", "labelKg", "source", "hasDifference", "reason", "recordedAtUtc"],
            share.GetProperty("steps")[0].EnumerateObject().Select(item => item.Name));
        Assert.Equal(["adjustmentId", "version", "state", "quantity", "returnedKg", "canDecide", "blockedCode", "steps"],
            share.GetProperty("returns")[0].EnumerateObject().Select(item => item.Name));
        using var filtered = await client.GetAsync(path + "?companyId=" + CompanyA);
        Assert.Equal(HttpStatusCode.BadRequest, filtered.StatusCode);

        using var answered = await client.SendAsync(Post(path + "/answer", "SENTETIK-weight",
            "{" + WeightShare + ",\"expectedVersion\":\"0\",\"sameWeight\":false,\"documentKg\":\"3410.125\",\"source\":\"Document\",\"reason\":\"SENTETIK\"}"));
        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
        Assert.Equal((false, "3410.125", "Document"), (owner.WeightAnswer!.SameWeight, owner.WeightAnswer.DocumentKg, owner.WeightAnswer.Source));
        Assert.Equal("true", Assert.Single(answered.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-original", Assert.Single(answered.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        using var decided = await client.SendAsync(Post(path + "/decision", "SENTETIK-decide", "{" + WeightShare + ",\"goodsAcceptanceLineId\":\"0f2f3f59-3f4c-4f0e-9d5e-0a5f3ad5a003\",\"adjustmentId\":\"0f2f3f59-3f4c-4f0e-9d5e-0a5f3ad5a004\",\"expectedVersion\":\"1\",\"approve\":true}"));
        Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
        Assert.Equal((true, (Guid?)new Guid("0f2f3f59-3f4c-4f0e-9d5e-0a5f3ad5a003")), (owner.WeightDecision!.Approve, owner.WeightDecision.GoodsAcceptanceLineId));
        Assert.Equal((null, null, (Guid?)new Guid("0f2f3f59-3f4c-4f0e-9d5e-0a5f3ad5a004")),
            (owner.WeightAnswer.GoodsAcceptanceLineId, owner.WeightAnswer.AdjustmentId, owner.WeightDecision.AdjustmentId));
        AssertPrivateNoStore(decided);
    }

    [Fact]
    public async Task Weights_waiting_for_approval_are_listed_with_the_reason_that_stops_them()
    {
        var owner = new IncomingInvoiceHttpOwner();
        using var host = IncomingInvoiceHost(owner); using var client = CreateClient(host);
        using var read = await client.GetAsync(PurchaseIncomingInvoiceWireV1.Path + "/pending-weights");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        AssertPrivateNoStore(read);
        var page = await read.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["truncated", "items"], page.EnumerateObject().Select(item => item.Name));
        var pending = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(["invoiceId", "officialNumber", "invoiceLineId", "lineNo", "goodsAcceptanceId", "goodsAcceptanceLineId", "adjustmentId", "enteredAtUtc", "ownEntry", "blockedCode"],
            pending.EnumerateObject().Select(item => item.Name));
        Assert.Equal("purchasing_invoice_weight_used_by_final_return_invoice", pending.GetProperty("blockedCode").GetString());
        using var filtered = await client.GetAsync(PurchaseIncomingInvoiceWireV1.Path + "/pending-weights?companyId=" + CompanyA);
        Assert.Equal(HttpStatusCode.BadRequest, filtered.StatusCode);
        owner.FailureStatus = 503;
        using var failed = await client.GetAsync(PurchaseIncomingInvoiceWireV1.Path + "/pending-weights");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(503)]
    public async Task Invoice_weight_failures_stay_private(int status)
    {
        var owner = new IncomingInvoiceHttpOwner { FailureStatus = status };
        using var host = IncomingInvoiceHost(owner); using var client = CreateClient(host);
        using var response = await client.SendAsync(Post($"{PurchaseIncomingInvoiceWireV1.Path}/{owner.Id:D}/weight-shares/decision", "SENTETIK-decide",
            "{" + WeightShare + ",\"expectedVersion\":\"1\",\"approve\":true}"));
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        AssertSafePurchasingOwnerFailure(await response.Content.ReadFromJsonAsync<JsonElement>(), status);
        AssertPrivateNoStore(response);
    }

    private sealed partial class IncomingInvoiceHttpOwner
    {
        public PurchaseInvoiceWeightAnswerRequestV1? WeightAnswer { get; private set; }
        public PurchaseInvoiceWeightDecisionRequestV1? WeightDecision { get; private set; }

        public Task<PurchaseInvoiceWeightSharesViewV1> ReadWeightSharesAsync(Guid invoiceId, CancellationToken cancellationToken = default) => Task.FromResult(Weights());

        public Task<PurchaseInvoiceWeightShareCommandResponseV1> AnswerWeightAsync(Guid invoiceId, PurchaseInvoiceWeightAnswerRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) { WeightAnswer = request; return Weighed(metadata); }

        public Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideWeightAsync(Guid invoiceId, PurchaseInvoiceWeightDecisionRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) { WeightDecision = request; return Weighed(metadata); }

        public Task<PurchaseInvoicePendingWeightsV1> ReadPendingWeightsAsync(CancellationToken cancellationToken = default) =>
            FailureStatus is { } status ? throw new PurchasingServiceException(status, "SENTETIK-internal")
                : Task.FromResult(new PurchaseInvoicePendingWeightsV1(false, [new(Id, "SENTETIK-1", Guid.NewGuid(), 1, Guid.NewGuid(), null, Guid.NewGuid(),
                    new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero), false, PurchaseInvoiceWeightLedger.UsedByFinalReturnInvoice)]));

        private Task<PurchaseInvoiceWeightShareCommandResponseV1> Weighed(PurchasingCommandMetadata metadata)
        {
            Metadata = metadata;
            return FailureStatus is { } status ? throw new PurchasingServiceException(status, "SENTETIK-internal")
                : Task.FromResult(new PurchaseInvoiceWeightShareCommandResponseV1(Weights(), Replay, "SENTETIK-original"));
        }

        private PurchaseInvoiceWeightSharesViewV1 Weights() => new(Id, "3", [new(Guid.NewGuid(), Guid.NewGuid(), null, "1", nameof(PurchaseInvoiceWeightState.WeightMissing),
            nameof(PurchaseInvoiceWeightBasis.Waiting), "1", "4", "12000", null, "3000", true, false, null,
            [new(1, 1, nameof(PurchaseInvoiceWeightStepKind.Answer), false, null, null, null, null, false, null, new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero))],
            [new(Guid.NewGuid(), "0", nameof(PurchaseInvoiceWeightState.AnswerMissing), "1", null, false, null, [])])]);
    }
}
