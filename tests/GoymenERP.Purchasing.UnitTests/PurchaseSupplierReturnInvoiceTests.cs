using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-080: the supplier return invoice document and its finalised event. SENTETIK amounts; the calculator has its own tests.</summary>
public sealed partial class PurchaseSupplierReturnInvoiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Acceptance = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid OrderLine = Guid.NewGuid();
    private static readonly Guid OriginalLine = Guid.NewGuid();
    private static readonly Guid Line = Guid.NewGuid();
    private static readonly Guid Currency = Guid.NewGuid();

    // 10 t × 40,00 TL/kg, %20 KDV; 2 t goes back: net 80.000 + KDV 16.000.
    private static PurchaseIncomingInvoice Original(bool accepted = true, Guid? functional = null, decimal? rate = null)
    {
        var amounts = new PurchaseInvoiceAmounts(400_000m, 80_000m, 0m);
        var tl = rate is { } value ? new PurchaseInvoiceAmounts(400_000m * value, 80_000m * value, 0m) : null;
        var unit = Guid.NewGuid();
        var supplier = Guid.NewGuid();
        var account = Guid.NewGuid();
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), Company, supplier, account, Currency, functional ?? Currency, 2, 2, rate,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-1", Guid.NewGuid(), new(2026, 12, 1)), amounts, tl,
            [new(OriginalLine, 1, Guid.NewGuid(), unit, 10_000m, "RawMaterial", "production-input", 20m, amounts, tl)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2027, 1, 1), 480_000m, tl?.Payable)], "recorder", Now);
        invoice.Match(1, [new(Company, OriginalLine, Acceptance, Order, OrderLine, 1, supplier, account, Currency, unit, 10_000m, 400_000m, rate,
            new(2026, 11, 30))], new(Guid.NewGuid(), 1, 0m, 0m), "matcher");
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        if (accepted) invoice.AcknowledgeFinance(3, invoice.AdmissionId!.Value, Now);
        return invoice;
    }

    private static PurchaseSupplierReturnInvoiceSource Source(decimal quantity = 2_000m, Guid? acceptance = null, Guid? returnLine = null) =>
        new(Guid.NewGuid(), returnLine ?? Guid.NewGuid(), acceptance ?? Acceptance, Order, OrderLine, Guid.NewGuid(), quantity, quantity);

    private static PurchaseSupplierReturnInvoice Draft(PurchaseIncomingInvoice? original = null, params PurchaseSupplierReturnInvoiceSource[] sources) =>
        PurchaseSupplierReturnInvoice.Draft(Guid.NewGuid(), original ?? Original(),
            [new(Line, 1, OriginalLine, sources.Length == 0 ? [Source()] : sources)], "maker", Now);

    private static PurchaseSupplierReturnInvoiceLineAmounts Priced(decimal? functionalRate = null) => new(Line,
        PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, new(80_000m, 16_000m, 0m),
        functionalRate is { } rate ? new(80_000m * rate, 16_000m * rate, 0m) : null);

    private static PurchaseSupplierReturnInvoiceOfficialLine[] Official(decimal vat = 16_000m) => [new(Line, 2_000m, new(80_000m, vat, 0m))];

    private static PurchaseSupplierReturnInvoice Finalized(PurchaseIncomingInvoice? original = null, decimal? rate = null)
    {
        var invoice = Draft(original);
        invoice.SetAmounts(1, [Priced(rate)]);
        invoice.Approve(2, "checker", Now);
        invoice.Finalize(3, new("SENTETIK-IADE-1", new(2026, 12, 22), null), Official(), "finalizer", Now);
        return invoice;
    }

    [Fact]
    public void A_draft_copies_the_identity_and_line_facts_of_the_original_invoice()
    {
        var original = Original();
        var draft = Draft(original);

        Assert.Equal(PurchaseSupplierReturnInvoiceStatus.Draft, draft.Status);
        Assert.Equal((original.Id, original.FinalizedVersion!.Value, original.AdmissionId!.Value, original.SupplierPartyId, original.CompanyAccountId),
            (draft.Original.InvoiceId, draft.Original.Version, draft.Original.AdmissionId, draft.Original.SupplierPartyId, draft.Original.CompanyAccountId));
        var line = Assert.Single(draft.Lines);
        Assert.Equal((original.Lines[0].ProductId, original.Lines[0].UnitId, "RawMaterial", "production-input", 20m, 2_000m),
            (line.ProductId, line.UnitId, line.ItemType, line.LinePurpose, line.VatPercent, line.Quantity));
        Assert.Null(draft.Amounts);
    }

    [Fact]
    public void Only_an_invoice_that_Finance_accepted_can_be_returned_against()
    {
        var error = Assert.Throws<PurchasingRuleException>(() => Draft(Original(accepted: false)));
        Assert.Equal(PurchaseSupplierReturnInvoice.OriginalNotAccepted, error.Code);
    }

    [Fact]
    public void A_source_must_be_a_receipt_share_this_invoice_line_billed_and_may_not_exceed_it()
    {
        var foreign = Assert.Throws<PurchasingRuleException>(() => Draft(null, Source(acceptance: Guid.NewGuid())));
        var tooMuch = Assert.Throws<PurchasingRuleException>(() => Draft(null, Source(6_000m), Source(4_000.001m)));
        var otherOrder = Assert.Throws<PurchasingRuleException>(() => Draft(null, Source() with { OrderId = Guid.NewGuid() }));
        Assert.All([foreign, tooMuch, otherOrder], error => Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, error.Code));
        Assert.Equal(10_000m, Draft(null, Source(6_000m), Source(4_000m)).Lines[0].Quantity);
    }

    [Fact]
    public void The_same_physical_return_line_is_not_billed_twice_in_one_line()
    {
        var returned = Guid.NewGuid();
        Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, Assert.Throws<PurchasingRuleException>(() =>
            Draft(null, Source(1_000m, returnLine: returned), Source(1_000m, returnLine: returned))).Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" gerekçe")]
    public void An_entered_quantity_carries_a_clean_reason(string reason) => Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch,
        Assert.Throws<PurchasingRuleException>(() => Draft(null, Source() with { QuantityReason = reason, PayableBeforeEntry = 1m })).Code);

    [Fact]
    public void Without_calculated_amounts_the_document_is_neither_approved_nor_finalised()
    {
        var draft = Draft();
        Assert.Equal(PurchaseSupplierReturnInvoice.AmountsUnavailable,
            Assert.Throws<PurchasingRuleException>(() => draft.Approve(1, "checker", Now)).Code);
        Assert.Equal(PurchaseSupplierReturnInvoice.StateConflict, Assert.Throws<PurchasingRuleException>(() =>
            draft.Finalize(1, new("SENTETIK-IADE-1", new(2026, 12, 22), null), Official(), "finalizer", Now)).Code);
        Assert.Equal(1, draft.Version);
    }

    [Fact]
    public void Amounts_need_every_line_once_the_currency_scale_and_a_positive_net()
    {
        var draft = Draft();
        Assert.Throws<PurchasingRuleException>(() => draft.SetAmounts(1, []));
        Assert.Throws<PurchasingRuleException>(() => draft.SetAmounts(1, [Priced(), Priced()]));
        Assert.Throws<PurchasingRuleException>(() => draft.SetAmounts(1, [Priced(30m)]));
        Assert.Throws<PurchasingRuleException>(() => draft.SetAmounts(1, [Priced() with { Amounts = new(0m, 0m, 0m) }]));
        Assert.Throws<ArgumentException>(() => draft.SetAmounts(1, [Priced() with { Amounts = new(80_000.001m, 16_000m, 0m) }]));
        draft.SetAmounts(1, [Priced()]);
        Assert.Equal((96_000m, 2L), (draft.Amounts!.Payable, draft.Version));
    }

    [Fact]
    public void The_preparer_cannot_approve_and_an_old_version_changes_nothing()
    {
        var draft = Draft();
        draft.SetAmounts(1, [Priced()]);
        Assert.Equal(PurchaseSupplierReturnInvoice.MakerChecker, Assert.Throws<PurchasingRuleException>(() => draft.Approve(2, " maker ", Now)).Code);
        Assert.Throws<PurchasingVersionConflictException>(() => draft.Approve(1, "checker", Now));
        Assert.Equal(PurchaseSupplierReturnInvoiceStatus.Draft, draft.Status);
        draft.Approve(2, "checker", Now);
        Assert.Throws<PurchasingRuleException>(() => draft.SetAmounts(3, [Priced()]));
    }

    [Fact]
    public void Finalisation_needs_the_official_number_and_date_and_freezes_the_document()
    {
        var invoice = Draft();
        invoice.SetAmounts(1, [Priced()]);
        invoice.Approve(2, "checker", Now);
        Assert.Throws<ArgumentException>(() => invoice.Finalize(3, new(" ", new(2026, 12, 22), null), Official(), "finalizer", Now));
        Assert.Throws<ArgumentException>(() => invoice.Finalize(3, new("X", default, null), Official(), "finalizer", Now));
        Assert.Throws<ArgumentException>(() => invoice.Finalize(3, new("X", new(2026, 12, 22), Guid.Empty), Official(), "finalizer", Now));
        invoice.Finalize(3, new("X", new(2026, 12, 22), Guid.NewGuid()), Official(), "finalizer", Now);
        Assert.Equal((PurchaseSupplierReturnInvoiceStatus.FinancePending, 4L), (invoice.Status, invoice.FinalizedVersion!.Value));
        Assert.Equal(PurchaseSupplierReturnInvoice.StateConflict,
            Assert.Throws<PurchasingRuleException>(() => invoice.Cancel(4, "maker", "gerekçe", Now)).Code);
    }

    private static readonly PurchaseSupplierReturnInvoiceReviewItem Review = new(Line,
        PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal, "Vat", 0.05m, 0.05m, 0.01m);

    [Fact]
    public void A_calculation_under_review_has_no_amounts_and_is_not_approved()
    {
        var draft = Draft();
        draft.SetAmounts(1, [Priced()]);
        draft.HoldForReview(2, [Review]);
        Assert.Null(draft.Amounts);
        Assert.Equal(PurchaseSupplierReturnInvoice.ReviewRequired, Assert.Throws<PurchasingRuleException>(() => draft.Approve(3, "checker", Now)).Code);
        Assert.Throws<PurchasingRuleException>(() => draft.HoldForReview(3, [Review with { LineId = Guid.NewGuid() }]));
    }

    [Fact]
    public void An_official_document_that_differs_on_a_line_is_kept_with_its_reason_and_never_booked()
    {
        var invoice = Draft();
        invoice.SetAmounts(1, [Priced()]);
        invoice.Approve(2, "checker", Now);
        PurchaseSupplierReturnInvoiceOfficialIdentity identity = new("X", new(2026, 12, 22), null);
        foreach (var lines in new[] { Official(15_999.99m), [Official()[0] with { Quantity = 1_999m }] })
            Assert.Equal(PurchaseSupplierReturnInvoice.OfficialMismatch,
                Assert.Throws<PurchasingRuleException>(() => invoice.Finalize(3, identity, lines, "finalizer", Now)).Code);
        Assert.Throws<ArgumentException>(() => invoice.Finalize(3, identity, [], "finalizer", Now));
        Assert.Throws<ArgumentException>(() => invoice.RecordDifference(3, identity, Official(15_999.99m), " ", "finalizer", Now));
        Assert.Throws<PurchasingRuleException>(() => invoice.RecordDifference(3, identity, Official(), "fark yok", "finalizer", Now));
        invoice.RecordDifference(3, identity, Official(15_999.99m), "tedarikçi farklı yuvarladı", "finalizer", Now);
        Assert.Equal((PurchaseSupplierReturnInvoiceStatus.Approved, 96_000m, 4L), (invoice.Status, invoice.Amounts!.Payable, invoice.Version));
        Assert.Null(invoice.Official);
        invoice.Finalize(4, identity, Official(), "finalizer", Now);
        Assert.Equal(PurchaseSupplierReturnInvoiceStatus.FinancePending, invoice.Status);
    }

    [Fact]
    public void Finance_answers_with_the_documents_own_identity()
    {
        var invoice = Finalized();
        Assert.Throws<PurchasingRuleException>(() => invoice.AcknowledgeFinance(4, Guid.NewGuid(), Now));
        invoice.AcknowledgeFinance(4, invoice.Id, Now);
        Assert.Equal(PurchaseSupplierReturnInvoiceStatus.FinanceAccepted, invoice.Status);
        Assert.Equal(4L, PurchaseSupplierReturnInvoiceFinalizedEventV1.From(invoice).Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_document_that_is_not_final_can_be_cancelled_with_a_reason(bool approved)
    {
        var invoice = Draft();
        invoice.SetAmounts(1, [Priced()]);
        if (approved) invoice.Approve(2, "checker", Now);
        Assert.Throws<ArgumentException>(() => invoice.Cancel(invoice.Version, "maker", " ", Now));
        invoice.Cancel(invoice.Version, "maker", " yanlış fatura ", Now);
        Assert.Equal((PurchaseSupplierReturnInvoiceStatus.Cancelled, "yanlış fatura"), (invoice.Status, invoice.CancellationReason));
        Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnInvoiceFinalizedEventV1.From(invoice));
    }

    [Fact]
    public void Every_state_survives_the_stored_json_and_a_tampered_history_does_not()
    {
        var draft = Draft();
        var repriced = Draft(); repriced.SetAmounts(1, [Priced()]); repriced.SetAmounts(2, [Priced()]);
        var approved = Draft(); approved.SetAmounts(1, [Priced()]); approved.Approve(2, "checker", Now);
        var final = Finalized();
        var accepted = Finalized(); accepted.AcknowledgeFinance(4, accepted.Id, Now);
        var cancelledUnpriced = Draft(); cancelledUnpriced.Cancel(1, "maker", "gerekçe", Now);
        var cancelledApproved = Draft(); cancelledApproved.SetAmounts(1, [Priced()]); cancelledApproved.Approve(2, "checker", Now);
        cancelledApproved.Cancel(3, "maker", "gerekçe", Now);
        var held = Draft(); held.HoldForReview(1, [Review]);
        var pricedAfterReview = Draft(); pricedAfterReview.HoldForReview(1, [Review]); pricedAfterReview.SetAmounts(2, [Priced()]);
        var disputed = Draft(); disputed.SetAmounts(1, [Priced()]); disputed.Approve(2, "checker", Now);
        disputed.RecordDifference(3, new("X", new(2026, 12, 22), null), Official(16_000.01m), "gerekçe", "finalizer", Now);
        var settled = PurchaseSupplierReturnInvoice.Restore(disputed.Capture());
        settled.Finalize(4, new("Y", new(2026, 12, 22), null), Official(), "finalizer", Now);
        var entered = Draft(null, Source() with { QuantityReason = "iadede adet yazılmamış", PayableBeforeEntry = 480_000m });
        var unpriced = Draft(null, Source() with { QuantityReason = "iadede adet yazılmamış" }); // The held amount was unknown, not zero.
        Assert.DoesNotContain("payableBeforeEntry\":0", JsonSerializer.Serialize(PurchaseSupplierReturnInvoiceWireV1.View(unpriced.Capture()), Json), StringComparison.Ordinal);
        Assert.Throws<PurchasingRuleException>(() => Draft(null, Source() with { PayableBeforeEntry = 1m })); // An amount without an entered quantity.
        foreach (var invoice in new[] { entered, unpriced, draft, repriced, approved, final, accepted, cancelledUnpriced, cancelledApproved, held, pricedAfterReview, disputed, settled })
        {
            var stored = JsonSerializer.Serialize(invoice.Capture(), Json);
            var restored = PurchaseSupplierReturnInvoice.Restore(JsonSerializer.Deserialize<PurchaseSupplierReturnInvoiceSnapshot>(stored, Json)!);
            Assert.Equal(stored, JsonSerializer.Serialize(restored.Capture(), Json));
        }

        Assert.ThrowsAny<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(approved.Capture() with { ApprovedBy = "maker" }));
        Assert.ThrowsAny<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(final.Capture() with { LineAmounts = null }));
        Assert.ThrowsAny<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(final.Capture() with { Version = 9 }));
        Assert.ThrowsAny<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(draft.Capture() with { Version = 2 }));
        Assert.ThrowsAny<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(draft.Capture() with
        { Status = PurchaseSupplierReturnInvoiceStatus.FinanceAccepted }));
    }

    [Fact]
    public void The_finalised_event_has_the_agreed_shape_and_no_account_code()
    {
        Assert.Equal(("purchasing", "purchasing.supplier-return-invoice.finalized.v1", 1), (PurchaseSupplierReturnInvoiceFinalizedEventV1.SourceName,
            PurchaseSupplierReturnInvoiceFinalizedEventV1.EventType, PurchaseSupplierReturnInvoiceFinalizedEventV1.SchemaVersion));
        var invoice = Finalized();
        var payload = PurchaseSupplierReturnInvoiceFinalizedEventV1.From(invoice);
        Assert.Equal((invoice.Id, invoice.Id, 80_000m, 16_000m, 96_000m), (payload.ReturnInvoiceId, payload.FinanceAcceptanceId, payload.Net, payload.Vat, payload.Payable));

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(payload, Json));
        Assert.Equal(["returnInvoiceId", "version", "companyId", "financeAcceptanceId", "originalInvoiceId", "originalInvoiceVersion",
            "originalAdmissionId", "partyId", "companyAccountId", "currencyId", "functionalCurrencyId", "originalInvoiceDate", "net", "vat",
            "withholding", "vatToCorrect", "payable",
            "officialDocumentNo", "officialDocumentDate", "preparedBy", "approvedBy", "finalizedBy", "finalizedAtUtc", "lines"], Names(document.RootElement));
        var line = document.RootElement.GetProperty("lines")[0];
        Assert.Equal(["lineId", "lineNo", "originalInvoiceLineId", "productId", "unitId", "itemType", "linePurpose", "quantity", "vatPercent",
            "net", "vat", "withholding", "vatToCorrect", "priceBasis", "sources"], Names(line));
        Assert.Equal("OriginalInvoiceLine", line.GetProperty("priceBasis").GetString());
        Assert.Equal(["supplierReturnId", "supplierReturnLineId", "goodsAcceptanceId", "orderId", "orderLineId", "inventoryMovementId",
            "quantity", "quantityKg"], Names(line.GetProperty("sources")[0]));
    }

    [Fact]
    public void A_foreign_currency_document_carries_the_original_rate_and_both_currencies()
    {
        var payload = PurchaseSupplierReturnInvoiceFinalizedEventV1.From(Finalized(Original(functional: Guid.NewGuid(), rate: 30m), 30m));
        Assert.Equal((30m, 96_000m, 2_880_000m), (payload.Rate, payload.Payable, payload.FunctionalPayable));
        Assert.Equal(2_400_000m, payload.Lines[0].FunctionalNet);
    }

    private static string[] Names(JsonElement element) => element.EnumerateObject().Select(property => property.Name).ToArray();
}
