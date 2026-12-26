using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D168 over HTTP. The browser's decoder test reads the file this host answer is compared with. SENTETIK.</summary>
public sealed partial class PurchasingIncomingInvoicesHttpAcceptanceTests
{
    [Fact]
    public async Task Invoice_correction_answers_what_the_browser_reads_and_takes_only_the_document_and_the_reason()
    {
        var owner = new IncomingInvoiceHttpOwner();
        using var host = IncomingInvoiceHost(owner); using var client = CreateClient(host);
        var path = $"{PurchaseIncomingInvoiceWireV1.Path}/{CorrectionId(1):D}";
        using var view = await client.GetAsync(path + "/correction");
        Assert.Equal(HttpStatusCode.OK, view.StatusCode); AssertPrivateNoStore(view);
        using var filtered = await client.GetAsync(path + "/correction?companyId=" + CompanyA);
        Assert.Equal(HttpStatusCode.BadRequest, filtered.StatusCode);

        var corrected = CorrectionId(2);
        foreach (var (route, wrong) in new (string, object)[] { ("link", new { expectedVersion = "2" }), ("link", new { expectedVersion = "2", correctedInvoiceId = Guid.Empty }),
            ("link", new { expectedVersion = "2", correctedInvoiceId = corrected, linkedBy = "SENTETIK" }), ("settlement", new { expectedVersion = "3", correctedInvoiceId = corrected }),
            ("settlement", new { expectedVersion = "3", correctedInvoiceId = corrected, reason = " " }), ("settlement", new { expectedVersion = "03", correctedInvoiceId = corrected, reason = "SENTETIK" }),
            ("settlement", new { expectedVersion = "3", correctedInvoiceId = corrected, reason = "SENTETIK", net = "80.00" }) })
        {
            using var refused = await client.SendAsync(Post($"{path}/correction-{route}", "SENTETIK-wrong", JsonSerializer.Serialize(wrong)));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
        Assert.Null(owner.Metadata);
        using var linked = await client.SendAsync(Post(path + "/correction-link", "SENTETIK-link", JsonSerializer.Serialize(new { expectedVersion = "2", correctedInvoiceId = corrected })));
        Assert.Equal((HttpStatusCode.OK, corrected, "2", "SENTETIK-link"), (linked.StatusCode, owner.Linked, owner.Version, owner.Metadata!.IdempotencyKey));
        using var settled = await client.SendAsync(Post(path + "/correction-settlement", "SENTETIK-settle",
            JsonSerializer.Serialize(new { expectedVersion = "3", correctedInvoiceId = corrected, reason = "SENTETIK kontrol" })));
        Assert.Equal((HttpStatusCode.OK, corrected, "SENTETIK kontrol"), (settled.StatusCode, owner.Settled!.CorrectedInvoiceId, owner.Settled.Reason));

        var answer = new
        {
            waiting = (await linked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invoice"),
            correction = await view.Content.ReadFromJsonAsync<JsonElement>(),
            settled = (await settled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invoice"),
        };
        Assert.Equal(File.ReadAllText(CorrectionHostExample()).ReplaceLineEndings("\n").TrimEnd('\n'),
            JsonSerializer.Serialize(answer, new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }));
    }

    [Theory]
    [InlineData(409, PurchaseIncomingInvoice.CorrectionMismatch)]
    [InlineData(409, PurchaseIncomingInvoice.CorrectionAlreadyUsed)]
    [InlineData(409, PurchaseIncomingInvoice.CorrectionNotReady)]
    [InlineData(409, PurchaseIncomingInvoice.CorrectionIncomplete)]
    [InlineData(409, PurchaseIncomingInvoice.MakerChecker)]
    public async Task An_invoice_correction_refusal_keeps_its_code(int status, string code)
    {
        var owner = new IncomingInvoiceHttpOwner { CorrectionFailure = new(status, code) };
        using var host = IncomingInvoiceHost(owner); using var client = CreateClient(host);
        using var response = await client.SendAsync(Post($"{PurchaseIncomingInvoiceWireV1.Path}/{CorrectionId(1):D}/correction-settlement", "SENTETIK-refused",
            JsonSerializer.Serialize(new { expectedVersion = "3", correctedInvoiceId = CorrectionId(2), reason = "SENTETIK" })));
        Assert.Equal((status, code), ((int)response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()));
    }

    private static Guid CorrectionId(int value) => Guid.Parse($"10000000-0000-4000-8000-{value:D12}");
    private static string CorrectionHostExample([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "frontend",
        "goymen-erp-web", "src", "purchasing", "examples", "invoice-correction-host.json");

    private sealed partial class IncomingInvoiceHttpOwner
    {
        private static readonly DateTimeOffset CorrectionTime = DateTimeOffset.Parse("2026-12-24T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        public PurchasingServiceException? CorrectionFailure { get; init; }
        public Guid Linked { get; private set; }
        public PurchaseInvoiceCorrectionSettlementRequestV1? Settled { get; private set; }

        public Task<PurchaseInvoiceCorrectionViewV1> ReadCorrectionAsync(Guid invoiceId, CancellationToken cancellationToken = default)
        {
            var (old, corrected) = Correcting(settled: false);
            return Task.FromResult(PurchaseInvoiceCorrectionWireV1.View(PurchaseIncomingInvoiceSnapshot.Capture(old), new(
                [new(CorrectionId(21), "SENTETIK-PO", 1, CorrectionId(23), CorrectionTime, CorrectionId(9), CorrectionId(10), 10m, 2m, 8m, 8m, 80m)],
                [corrected, Record(5, "SENTETIK-OTHER", 8m)], new HashSet<Guid> { CorrectionId(5) })));
        }

        public Task<PurchaseIncomingInvoiceOperationResultV1> LinkCorrectionAsync(Guid invoiceId, PurchaseInvoiceCorrectionLinkRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        { (Linked, Version, Metadata) = (request.CorrectedInvoiceId, request.ExpectedVersion, metadata); return Answered(settled: false); }

        public Task<PurchaseIncomingInvoiceOperationResultV1> SettleCorrectionAsync(Guid invoiceId, PurchaseInvoiceCorrectionSettlementRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        { Settled = request; return CorrectionFailure is { } refused ? throw refused : Answered(settled: true); }

        private static Task<PurchaseIncomingInvoiceOperationResultV1> Answered(bool settled) => Task.FromResult(
            new PurchaseIncomingInvoiceOperationResultV1(PurchaseIncomingInvoiceSnapshot.Capture(Correcting(settled).Old), false, "SENTETIK-original", null));

        /// <summary>10 received, 2 returned, 10 billed; the corrected invoice bills 8.</summary>
        private static (PurchaseIncomingInvoice Old, PurchaseIncomingInvoice Corrected) Correcting(bool settled)
        {
            var old = Record(1, "SENTETIK-WRONG", 10m); var corrected = Record(2, "SENTETIK-RIGHT", 8m);
            old.CloseForReturnedGoods(1, [new(CorrectionId(20), CorrectionId(23), CorrectionId(21), CorrectionId(22), CorrectionId(9), CorrectionId(10), 2m)], "SENTETIK-closer", "SENTETIK 2 iade", CorrectionTime);
            corrected.Match(1, [new(corrected.CompanyId, corrected.Lines[0].Id, CorrectionId(23), CorrectionId(21), CorrectionId(22), 1, corrected.SupplierPartyId,
                corrected.CompanyAccountId, corrected.CurrencyId, CorrectionId(10), 8m, 80m, null, new(2026, 12, 20))], new(CorrectionId(30), 1, 0m, 0m), "SENTETIK-matcher");
            corrected.Finalize(2, CorrectionId(31), "SENTETIK-finalizer", CorrectionTime);
            corrected.AcknowledgeFinance(3, CorrectionId(31), CorrectionTime);
            old.LinkCorrection(2, corrected, "SENTETIK-linker", CorrectionTime);
            if (settled) old.SettleCorrection(3, corrected, new Dictionary<Guid, decimal> { [CorrectionId(23)] = 8m }, "SENTETIK-checker", "SENTETIK kontrol", CorrectionTime);
            return (old, corrected);
        }

        private static PurchaseIncomingInvoice Record(int id, string number, decimal quantity)
        {
            var amounts = new PurchaseInvoiceAmounts(quantity * 10m, quantity * 2m, 0m);
            return PurchaseIncomingInvoice.Record(CorrectionId(id), CompanyA, CorrectionId(3), CorrectionId(4), CorrectionId(6), CorrectionId(6), 2, 2, null,
                new(CorrectionId(id + 100), 1, new string('a', 64), number, CorrectionId(id + 200), new(2026, 12, 22)), amounts, null,
                [new(CorrectionId(id + 300), 1, CorrectionId(9), CorrectionId(10), quantity, "material", "resale", 20m, amounts, null)],
                [new(CorrectionId(id + 400), CorrectionId(7), 1, new(2027, 1, 22), amounts.Payable, null)], "SENTETIK-recorder", CorrectionTime);
        }
    }
}
