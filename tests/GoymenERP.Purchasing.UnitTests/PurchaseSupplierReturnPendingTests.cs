using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-080 / R6: which returned goods wait for a return invoice, and when their amount may be answered. SENTETIK.</summary>
public sealed class PurchaseSupplierReturnPendingTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Acceptance = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid OrderLine = Guid.NewGuid();
    private static readonly Guid Currency = SettingsCurrencyIdentitiesV1.TurkishLira;

    private static PurchaseIncomingInvoiceSnapshot Invoice(decimal quantity = 10m, Guid? deductedReturn = null, decimal? accepted = null, decimal price = 10m,
        decimal? weighedKg = null, Guid? currencyId = null)
    {
        var (line, unit, supplier, account, currency) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), currencyId ?? Currency);
        var amounts = new PurchaseInvoiceAmounts(quantity * price, 0m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), Company, supplier, account, currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK", Guid.NewGuid(), new(2026, 12, 1)), amounts, null,
            [new(line, 1, Guid.NewGuid(), unit, quantity, "RawMaterial", "production-input", 0m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2027, 1, 1), amounts.Payable, null)], "recorder", Now);
        invoice.Match(1, [new(Company, line, Acceptance, Order, OrderLine, 1, supplier, account, currency, unit, quantity, amounts.Net, null,
            new(2026, 11, 30), AcceptedQuantity: accepted ?? quantity,
            ReceiptAdjustments: deductedReturn is { } id ? [new(id, 2m, true)] : [],
            Kilograms: weighedKg is { } weighed ? new(false, weighed) : null) { Weight = Equal }], new(Guid.NewGuid(), 1, 0m, 0m), "matcher");
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        invoice.AcknowledgeFinance(3, invoice.AdmissionId!.Value, Now);
        return PurchaseIncomingInvoiceSnapshot.Capture(invoice);
    }

    /// <summary>ALS-D162: the pieces were declared equal in weight, the answer every ratio needs.</summary>
    private static PurchaseInvoiceWeightDecision Equal => new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1);

    private static PurchaseSupplierReturnRow Return(PurchaseSupplierReturnStatus status = PurchaseSupplierReturnStatus.Recorded, decimal kg = 2m,
        decimal? undo = null) => new()
    {
        CompanyId = Company, ReturnId = Guid.NewGuid(), ReturnLineId = Guid.NewGuid(), OrderId = Order, LineId = OrderLine,
        GoodsAcceptanceId = Acceptance, MovementId = Guid.NewGuid(), Status = (int)status, QuantityKg = kg, UndoQuantity = undo,
    };

    private static PurchaseSupplierReturnPortion Portion(PurchaseSupplierReturnRow row, bool kilogram = true) =>
        Assert.Single(PurchaseSupplierReturnPortion.Of(row, _ => kilogram));

    private static PurchaseSupplierReturnInvoiceShareRow Share(PurchaseSupplierReturnPortion portion, Guid document,
        PurchaseIncomingInvoiceSnapshot original, decimal kg) => new()
    {
        CompanyId = Company, ReturnInvoiceId = document, SupplierReturnId = portion.SupplierReturnId, SupplierReturnLineId = portion.SupplierReturnLineId,
        OriginalInvoiceId = original.Id, OriginalInvoiceLineId = original.Lines[0].Id, GoodsAcceptanceId = portion.GoodsAcceptanceId, Quantity = kg, QuantityKg = kg,
    };

    private static Dictionary<Guid, PurchaseSupplierReturnInvoiceRow> Documents(params PurchaseSupplierReturnInvoiceRow[] rows) =>
        rows.ToDictionary(row => row.ReturnInvoiceId);

    // A real document against the original invoice; the calculator priced it (10 per kg, no VAT).
    private static PurchaseSupplierReturnInvoiceRow Document(PurchaseIncomingInvoiceSnapshot original, PurchaseSupplierReturnPortion portion,
        decimal quantity, PurchaseSupplierReturnInvoiceStatus status)
    {
        var line = Guid.NewGuid();
        var invoice = PurchaseSupplierReturnInvoice.Draft(Guid.NewGuid(), original.Restore(), [new(line, 1, original.Lines[0].Id,
            [new(portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId, Order, OrderLine, portion.InventoryMovementId,
                quantity, quantity)])], "maker", Now);
        PurchaseInvoiceAmounts amounts = new(quantity * 10m, 0m, 0m);
        invoice.SetAmounts(1, [new(line, PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, amounts, null)]);
        if (status > PurchaseSupplierReturnInvoiceStatus.Draft) invoice.Approve(2, "checker", Now);
        if (status > PurchaseSupplierReturnInvoiceStatus.Approved)
            invoice.Finalize(3, new("SENTETIK-IADE", new(2026, 12, 22), null), [new(line, quantity, amounts)], "finalizer", Now);
        if (status > PurchaseSupplierReturnInvoiceStatus.FinancePending) invoice.AcknowledgeFinance(4, invoice.Id, Now);
        return new()
        {
            CompanyId = Company, ReturnInvoiceId = invoice.Id, OriginalInvoiceId = original.Id, Status = (int)invoice.Status, Version = invoice.Version,
            PayableAmount = invoice.Amounts!.Payable, PreparedBy = invoice.PreparedBy, ApprovedBy = invoice.ApprovedBy,
            OfficialDocumentNo = invoice.Official?.DocumentNo, SnapshotJson = JsonSerializer.Serialize(invoice.Capture(), Json),
        };
    }

    [Fact]
    public void Candidates_are_the_billed_returned_goods_without_a_living_document()
    {
        var invoice = Invoice(5m);
        var portion = Portion(Return(kg: 8m)); // Three of the eight belong to another invoice of the receipt.
        var item = Assert.Single(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [portion], []));
        Assert.Equal((invoice.Lines[0].Id, portion.SupplierReturnLineId, "5", "5"), (item.OriginalInvoiceLineId, item.SupplierReturnLineId, item.Quantity, item.QuantityKg));

        Assert.Equal("3", Assert.Single(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [portion],
            [Share(portion, Guid.NewGuid(), invoice, 2m)])).Quantity);
        Assert.Empty(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [portion], [Share(portion, Guid.NewGuid(), invoice, 5m)]));
        // Pieces without a recorded purchase quantity are shown, but nobody can bill a guess.
        Assert.Null(Assert.Single(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [Portion(Return(kg: 2m), kilogram: false)], [])).Quantity);
        Assert.Empty(PurchaseSupplierReturnPendingReadPort.Candidates(invoice, [Portion(Return(PurchaseSupplierReturnStatus.Recorded, 2m)) with { GoodsAcceptanceId = Guid.NewGuid() }], []));
    }

    private static string Allocation(string pendingKg, params (Guid Event, Guid Invoice, Guid Line, string Kg)[] sources) => JsonSerializer.Serialize(new
    {
        Selection = new PurchaseSupplierReturnCostAllocationV1("v1", new(false, pendingKg, pendingKg),
            sources.Select(source => new PurchaseSupplierReturnInvoicedSourceSelectionV1(source.Event, false, source.Kg, source.Kg)).ToArray()),
        InvoiceSources = sources.Select(source => new PurchaseSupplierReturnInvoiceSourceLabelV1(source.Event, source.Invoice, source.Line, "SENTETIK", 1)).ToArray(),
    }, Json);

    [Fact]
    public void An_uninvoiced_return_is_held_back_at_the_original_lines_amount()
    {
        var invoice = Invoice();
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(Return())], [], Documents());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (answer.State, answer.PendingPayable));
        var waiting = Assert.Single(answer.Returns);
        Assert.Equal((2m, null, false), (waiting.QuantityKg, waiting.ReturnInvoiceId, waiting.SharedWithOtherInvoices));
    }

    [Theory] // 2 kg of a line billed at 10: this invoice says 20.
    [InlineData(null, "20", null)] // The one bill of the goods.
    [InlineData("10", "20", null)] // Equal prices: nothing is open.
    [InlineData("12", "24", "PriceUndecided")] // Another invoice billed them dearer: the larger candidate is held.
    [InlineData("8", "20", "PriceUndecided")]
    public void A_quantity_return_takes_the_invoice_price_and_waits_only_while_several_invoices_price_the_goods(string? other, string expected, string? reason)
    {
        var invoice = Invoice(accepted: 20m);
        PurchaseIncomingInvoiceSnapshot[] related = other is null ? [invoice] : [invoice, Invoice(accepted: 20m, price: Number(other))];
        var portion = Portion(Return()) with { IsQuantityReturn = true };
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, related, [portion], [], Documents());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, Number(expected), reason),
            (answer.State, answer.PendingPayable, answer.HoldReasons is null ? null : string.Join(',', answer.HoldReasons)));
        // The goods' own invoice is not in doubt for a return that names its receipt (lineage).
        Assert.Equal(20m, PurchaseSupplierReturnPendingReadPort.Answer(invoice, related, [portion with { IsQuantityReturn = false }], [], Documents()).PendingPayable);

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void A_line_priced_by_weight_is_billed_by_the_kilograms_that_went_back()
    {
        var invoice = Invoice(accepted: 20m, weighedKg: 400m); // Half of the receipt: 10 pieces, 200 kg, net 100: 0.50 per kg.
        var portion = Portion(Return(kg: 50m), kilogram: false) with { IsQuantityReturn = true, PricedPerKilogram = true };
        Assert.Equal((2m, 2.5m, null), Values(portion.Share(invoice, [invoice], 2m, 50m))); // Two heavy pieces: 25.00, not 20.00.
        Assert.Equal((2m, null, null), Values(portion.Share(Invoice(), [], 2m, 50m))); // No weight on the bill: never estimated.
        // The other half at 1.00 per kg: 50 kg are 50.00 there.
        var other = portion.Share(invoice, [invoice, Invoice(accepted: 20m, price: 20m, weighedKg: 400m)], 2m, 50m);
        Assert.Equal(50m, other.AmountQuantity * other.OtherPrice!.UnitPrice);
        Assert.Null(portion.Share(invoice, [invoice, Invoice(accepted: 20m, weighedKg: 400m)], 2m, 50m).OtherPrice);

        static (decimal, ExactRatio?, PurchaseSupplierReturnOtherInvoicePrice?) Values(PurchaseSupplierReturnPricedShare share) =>
            (share.Quantity, share.AmountQuantity, share.OtherPrice);
    }

    /// <summary>An exact half kuruş rounds up: no quotient in between may fall just under it.</summary>
    [Theory]
    [InlineData("1.3", "38.94")] // 38.935
    [InlineData("3.3", "98.84")] // 98.835
    [InlineData("0.1", "3.00")] // 2.995
    public void A_half_kurus_of_a_weight_share_is_rounded_once_from_the_exact_amount(string kg, string net)
    {
        var bill = Invoice(7m, price: 20_665.50m / 7m, weighedKg: 690m);
        bill = bill with { Lines = [bill.Lines[0] with { Amounts = new(20_665.50m, 0m, 0m) }] };
        var portion = Portion(Return(kg: 690m, undo: 7m), kilogram: false) with { PricedPerKilogram = true };
        var priced = PurchaseSupplierReturnInvoiceCalculator.Price(bill.Lines[0], PurchaseSupplierReturnPendingReadPort.Original(bill), [],
            [portion.Share(bill, [bill], 1m, Text(kg))]);
        Assert.Equal(Text(net), priced.Calculated.Amounts.Net);

        static decimal Text(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>SAT-D536: 10 lengths, 1,000 kg at 30 TL per kg. A length is billed by its own weight, whatever the kind of the return.</summary>
    [Theory]
    [InlineData("120", "3600")] // Not 3,000, a tenth of the bill.
    [InlineData("80", "2400")]
    public void An_ordinary_return_of_a_line_priced_by_weight_is_billed_and_held_by_its_kilograms(string kilograms, string expected)
    {
        var (kg, net) = (Text(kilograms), Text(expected));
        var invoice = Invoice(accepted: 20m, price: 3000m, weighedKg: 2000m);
        var portion = Portion(Return(kg: kg, undo: 1m), kilogram: false) with { PricedPerKilogram = true };
        PurchaseIncomingInvoiceSnapshot[] related = [invoice, Invoice(accepted: 20m, price: 9000m, weighedKg: 2000m)]; // Its receipt is named: no doubt.
        var priced = PurchaseSupplierReturnInvoiceCalculator.Price(invoice.Lines[0], PurchaseSupplierReturnPendingReadPort.Original(invoice), [],
            [portion.Share(invoice, related, 1m, kg)]);
        Assert.Empty(priced.Calculated.Review);
        Assert.Equal((net, net), (priced.Calculated.Amounts.Net, priced.HoldPayable));
        // What Finance holds back is the same figure.
        Assert.Equal(net, PurchaseSupplierReturnPendingReadPort.Answer(invoice, related, [portion], [], Documents()).PendingPayable);

        // No weight on the bill, or goods that went back before it without a recorded weight: the whole line stays held.
        foreach (var unknown in new[] { Invoice(price: 3000m), Invoice(price: 3000m, accepted: 12m, weighedKg: 1200m, deductedReturn: Guid.NewGuid()) })
        {
            var waiting = PurchaseSupplierReturnInvoiceCalculator.Price(unknown.Lines[0], PurchaseSupplierReturnPendingReadPort.Original(unknown), [],
                [portion.Share(unknown, [unknown], 1m, kg)]);
            Assert.Equal(PurchaseSupplierReturnInvoiceReviewReasons.BilledWeightUnknown, Assert.Single(waiting.Calculated.Review).Reason);
            Assert.Equal(30_000m, PurchaseSupplierReturnPendingReadPort.Answer(unknown, [unknown], [portion], [], Documents()).PendingPayable);
        }

        static decimal Text(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// SAT-D536: 10 lengths, 1,000 kg received; one of 120 kg went back before the invoice, which billed the other nine at 30 TL per kg.
    /// They weigh 880 kg, not nine tenths of 1,000, and nobody enters that.
    /// </summary>
    [Fact]
    public void A_return_before_the_invoice_takes_its_recorded_weight_off_the_billed_weight()
    {
        var before = Return(kg: 120m, undo: 2m);
        var stored = Invoice(9m, before.ReturnId, accepted: 11m, price: 26_400m / 9m, weighedKg: 1000m);
        var portion = Portion(Return(kg: 80m, undo: 1m), kilogram: false) with { PricedPerKilogram = true };
        var invoice = PurchaseSupplierReturnPendingReadPort.WithReturnedWeights(stored, [before]);
        var priced = Price(invoice);
        Assert.Empty(priced.Calculated.Review);
        Assert.Equal(2_400m, priced.Calculated.Amounts.Net); // By the average it would be 2,346.67.
        Assert.Equal(2_400m, PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [], Documents()).PendingPayable);

        // The weight is never stored with the invoice.
        Assert.DoesNotContain("returnedKg", System.Text.Json.JsonSerializer.Serialize(invoice, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
            StringComparison.OrdinalIgnoreCase);

        // Another quantity, another receipt, a return that was not recorded, or no return at all: nothing is assumed.
        var otherReceipt = Return(kg: 120m, undo: 2m);
        otherReceipt.ReturnId = before.ReturnId;
        otherReceipt.GoodsAcceptanceId = Guid.NewGuid();
        var refused = Return(PurchaseSupplierReturnStatus.Rejected, kg: 120m, undo: 2m);
        refused.ReturnId = before.ReturnId;
        var otherQuantity = Return(kg: 120m, undo: 1m);
        otherQuantity.ReturnId = before.ReturnId;
        PurchaseSupplierReturnRow[][] unproven = [[], [otherReceipt], [refused], [otherQuantity]];
        Assert.All(unproven, returns => Assert.Equal(PurchaseSupplierReturnInvoiceReviewReasons.BilledWeightUnknown,
            Assert.Single(Price(PurchaseSupplierReturnPendingReadPort.WithReturnedWeights(stored, returns)).Calculated.Review).Reason));

        // Six of the nine were invoiced: 880 × 6 ÷ 9 = 586.667 kg (ALS-D122), so 80 kg of 17,600 are 2,400.00.
        var part = PurchaseSupplierReturnPendingReadPort.WithReturnedWeights(Invoice(6m, before.ReturnId, accepted: 11m, price: 17_600m / 6m, weighedKg: 1000m), [before]);
        part = part with { Lines = [part.Lines[0] with { Amounts = new(17_600m, 0m, 0m) }] };
        Assert.Empty(Price(part).Calculated.Review);
        Assert.Equal(2_400.00m, Price(part).Calculated.Amounts.Net);
        Assert.Equal(586.667m, Billed(part));
        // Taken from goods an earlier invoice had billed: it did not leave with these.
        before.CostAllocationJson = """{"selection":{"pending":{"takeAll":true},"invoicedSources":[{"sourceEventId":"11111111-1111-1111-1111-111111111111","takeAll":true}]},"invoiceSources":[]}""";
        Assert.Null(Billed(PurchaseSupplierReturnPendingReadPort.WithReturnedWeights(part, [before])));

        PurchaseSupplierReturnPricedLine Price(PurchaseIncomingInvoiceSnapshot bill) => PurchaseSupplierReturnInvoiceCalculator.Price(bill.Lines[0],
            PurchaseSupplierReturnPendingReadPort.Original(bill), [], [portion.Share(bill, [bill], 1m, 80m)]);
    }

    private static decimal? Billed(PurchaseIncomingInvoiceSnapshot invoice, params PurchaseIncomingInvoiceSnapshot[] related) =>
        PurchaseSupplierReturnPortion.BilledKilograms(invoice, invoice.Lines[0], related)?.Round(6);

    /// <summary>The same rows Inventory's cost share is pinned with (ADET_KG_FORMUL_GOLDEN_V1_EK1 §5).</summary>
    [Theory]
    [InlineData("E22", 100, "1250.4", 20, "249.87", 0, "40", "500.265")]
    [InlineData("E24", 100, "1250.4", 20, "250.08", 0, "40", "500.16")]
    [InlineData("E25", 100, "1250.4", 0, null, 0, "40", "500.16")]
    [InlineData("E26", 100, "1250.4", 30, "249.87", 0, "40", "571.731")]
    [InlineData("E27", 100, "1250.4", 20, "249.87", 1, "40,40", "500.16,500.37")] // The return is between the two invoices.
    [InlineData("E28", 4, "1100", 1, "100", 0, "1,1,1", "333.333,333.334,333.333")]
    [InlineData("SAT-D536", 10, "1000", 1, "120", 0, "6,3", "586.667,293.333")] // Together the 880 kg that were left.
    [InlineData("E29", 3, "1000", 0, null, 0, "1,1,1", "333.333,333.333,333.334")]
    public void Golden_EK1_the_kilograms_a_partial_invoice_billed_are_the_ones_its_cost_uses(string row, int accepted, string weighed, int undo,
        string? undoKg, int returnAfter, string invoiced, string expected)
    {
        var back = Return(kg: undoKg is null ? 1m : Text(undoKg), undo: undo);
        var bills = invoiced.Split(',').Select((quantity, index) =>
        {
            var bill = Invoice(Text(quantity), accepted: accepted, weighedKg: Text(weighed));
            return bill with
            {
                FinalizedAtUtc = Now.AddHours(index),
                Matches = [bill.Matches[0] with { ReceiptAdjustments = undo == 0 || index < returnAfter ? [] : [new(back.ReturnId, undo, true) { ReturnedKg = back.QuantityKg }] }],
            };
        }).ToArray();
        Assert.Equal((row, expected), (row, string.Join(',', bills.Select(bill => Billed(bill, [.. bills.Reverse()])!.Value
            .ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)))));

        static decimal Text(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void An_invoice_after_one_whose_kilograms_are_unknown_has_unknown_kilograms_too()
    {
        var first = Invoice(4m, accepted: 10m, weighedKg: 1000m) with { FinalizedAtUtc = Now };
        var second = Invoice(3m, accepted: 10m, weighedKg: 1000m) with { FinalizedAtUtc = Now.AddHours(1) };
        second = second with { Matches = [second.Matches[0] with { ReceiptAdjustments = [] }] };
        first = first with { Matches = [first.Matches[0] with { ReceiptAdjustments = [] }] };
        Assert.Equal(300m, Billed(second, first, second));

        first = first with { Matches = [first.Matches[0] with { ReceiptAdjustments = [new(Guid.NewGuid(), 1m, true)] }] }; // No recorded weight.
        Assert.Null(Billed(first, first, second));
        Assert.Null(Billed(second, first, second));
    }

    [Fact]
    public void Successive_returns_by_weight_add_up_to_the_bill_to_the_kurus_and_never_pass_it()
    {
        var invoice = Invoice(3m, price: 3333.37m, weighedKg: 333.333m); // Net 10,000.11.
        var priors = new List<PurchaseSupplierReturnInvoicePrior>();
        foreach (var kg in new[] { 111.117m, 99.999m, 122.217m })
        {
            var priced = Price(1m, kg);
            Assert.Empty(priced.Calculated.Review);
            priors.Add(new(1m, priced.Calculated.Amounts, null));
        }

        Assert.Equal(invoice.Lines[0].Amounts.Net, priors.Sum(prior => prior.Amounts.Net));
        priors.RemoveAt(2);
        // More kilograms than the bill has left, although a length is left: the document stops, it never passes the bill.
        Assert.Contains(Price(0.5m, 200m).Calculated.Review, item => item.Reason == PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal);

        PurchaseSupplierReturnPricedLine Price(decimal quantity, decimal kg) => PurchaseSupplierReturnInvoiceCalculator.Price(invoice.Lines[0],
            PurchaseSupplierReturnPendingReadPort.Original(invoice), priors, [(Portion(Return(kg: kg, undo: quantity), kilogram: false) with
                { PricedPerKilogram = true }).Share(invoice, [invoice], quantity, kg)]);
    }

    [Fact]
    public void The_billed_price_is_known_only_when_finalised_invoices_bill_the_whole_receipt_at_one_price()
    {
        var half = Invoice(5m, accepted: 10m, price: 40m);
        Assert.Equal(new(40m, false), Billed([half, Invoice(5m, accepted: 10m, price: 40m)]));
        Assert.Null(Billed([half])); // The other half is not invoiced.
        Assert.Null(Billed([half, Invoice(5m, accepted: 10m, price: 41m)]));
        Assert.Null(Billed([]));
        Assert.Null(Billed([Invoice(price: 40m) with { Status = PurchaseIncomingInvoiceStatus.Matched }]));
        Assert.Null(Billed([Invoice(price: 40m, currencyId: Guid.NewGuid())]));
        Assert.Equal(new(2m, true), Billed([Invoice(price: 40m, weighedKg: 200m)], byWeight: true));
        Assert.Null(Billed([Invoice(price: 40m)], byWeight: true));

        // 1,000,000 for 3,000 kg: the recorded amount is the invoice's own, not 333.3333 × 3,000 = 999,999.90.
        var exact = PurchaseSupplierReturnPortion.BilledPrice([Invoice(price: 100_000m, weighedKg: 3000m)], Acceptance, 10m, true)!;
        var price = PurchaseSupplierReturnQuantityPriceRuleV1.ResolveBilled(new(true, true, true, 41m), exact);
        Assert.Equal((333.3333m, 1_000_000m), (price.UnitPriceTry, PurchaseSupplierReturnQuantityPriceRuleV1.Amount(3000m, price)));

        static PurchaseSupplierReturnBilledPriceV1? Billed(PurchaseIncomingInvoiceSnapshot[] invoices, bool byWeight = false) =>
            PurchaseSupplierReturnPortion.BilledPrice(invoices, Acceptance, 10m, byWeight) is { } answer ? answer with { Exact = null } : null;
    }

    [Fact]
    public void An_unknown_quantity_holds_the_most_it_can_be_and_never_zero()
    {
        var invoice = Invoice();
        var row = Return();
        foreach (var portion in new[] { Portion(row, kilogram: false), Portion(row) with { Quantity = 0m, MostQuantity = null } })
        {
            var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [], Documents());
            Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 100m), (answer.State, answer.PendingPayable));
            Assert.Equal([PurchaseSupplierReturnHoldReasonsV1.QuantityUnknown], answer.HoldReasons);
        }

        var bounded = Portion(row) with { Quantity = null, MostQuantity = 3m };
        Assert.Equal(30m, PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [bounded], [], Documents()).PendingPayable);
        row.LineageMode = (int)PurchaseSupplierReturnLineageModeV1.Quantity;
        Assert.True(Portion(row).IsQuantityReturn);
    }

    [Fact]
    public void Several_returns_of_one_receipt_never_hold_more_than_the_invoice_billed()
    {
        var invoice = Invoice(3m, accepted: 10m); // The other 7 of the receipt are on another invoice.
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(Return()), Portion(Return())], [], Documents());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 30m), (answer.State, answer.PendingPayable));
    }

    /// <summary>FNS-D277: the held amount again, by the orders the goods came under; the goods of two orders on one line are nobody's proved part.</summary>
    [Fact]
    public void The_held_amount_names_the_order_only_while_all_of_a_lines_goods_are_one_orders()
    {
        var (invoice, other) = (Invoice(), Guid.NewGuid());
        List<PurchaseSupplierReturnAmountPart> Parts(PurchaseSupplierReturnPortion[] portions, PurchaseSupplierReturnInvoiceShareRow[] shares, params PurchaseSupplierReturnInvoiceRow[] rows)
        {
            var parts = new List<PurchaseSupplierReturnAmountPart>();
            Assert.Equal(PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], portions, shares, Documents(rows), parts).PendingPayable, parts.Sum(part => part.Amount));
            return parts;
        }

        var (first, second) = (Portion(Return()), Portion(Return(kg: 3m)));
        var one = Assert.Single(Parts([first, second], []));
        Assert.Equal((Order, 50m), (Assert.Single(one.Orders), one.Amount));
        var both = Assert.Single(Parts([first, second with { OrderId = other }], []));
        Assert.Equal((2, 50m), (both.Orders.Count, both.Amount));

        // A document in Finance is told by its own frozen lines; the rest of the goods beside it.
        var document = Document(invoice, first, 2m, PurchaseSupplierReturnInvoiceStatus.FinancePending);
        var parts = Parts([first, second with { OrderId = other }], [Share(first, document.ReturnInvoiceId, invoice, 2m)], document);
        Assert.Equal([(Order, 20m), (other, 30m)], parts.Select(part => (Assert.Single(part.Orders), part.Amount)));
        var accepted = new List<PurchaseSupplierReturnAmountPart>();
        PurchaseSupplierReturnAmountPart.Add(accepted, Document(invoice, first, 2m, PurchaseSupplierReturnInvoiceStatus.FinanceAccepted), Company);
        Assert.Equal((Order, 20m), (Assert.Single(Assert.Single(accepted).Orders), accepted[0].Amount));
    }

    /// <summary>4 units billed at 100; more than 4 went back, the rest of the receipt is another invoice's. "kg@" is a quantity return.</summary>
    [Theory]
    [InlineData("4;4@", "105", "420", "PriceUndecided,ReturnUndecided")] // Read in the other order this held 400: 20 too much could be paid.
    [InlineData("4;4@", "95", "400", "PriceUndecided")] // This invoice's price is the higher one either way.
    [InlineData("1.103@;1.111@;2.507@", "105.01", "420.04", "PriceUndecided")] // One price: 4 x 105.01, whichever return was cut.
    [InlineData("4;4", "105", "400", null)] // Exact.
    [InlineData("4;4@", "100", "400", null)] // One price: nothing is open.
    [InlineData("1;2@", "105", "310", "PriceUndecided")] // All of it fits: every return counts in full.
    [InlineData("4;4@", null, null, "PriceUndecided,ReturnUndecided")] // A bill in another currency cannot be compared: nothing bounds the amount.
    public void The_order_the_returns_are_read_in_never_changes_the_amount(string returns, string? other, string? expected, string? reasons)
    {
        var invoice = Invoice(4m, accepted: 20m, price: 100m);
        var portions = returns.Split(';').Select(text => text.Split('@')).Select(part => Portion(Return(kg: Number(part[0]))) with
        {
            IsQuantityReturn = part.Length > 1,
        }).ToArray();
        var second = other is null ? Invoice(4m, accepted: 20m, currencyId: Guid.NewGuid()) : Invoice(4m, accepted: 20m, price: Number(other));
        var answers = Orders(portions).Select(order => PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice, second], order, [], Documents())).ToArray();
        Assert.Equal([expected is null ? null : Number(expected)], answers.Select(answer => answer.PendingPayable).Distinct());
        Assert.Single(answers.Select(answer => answer.State).Distinct());
        Assert.All(answers, answer => Assert.Equal(answers[0].Returns, answer.Returns));
        Assert.All(answers, answer => Assert.Equal(reasons, answer.HoldReasons is null ? null : string.Join(',', answer.HoldReasons)));

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        static IEnumerable<PurchaseSupplierReturnPortion[]> Orders(PurchaseSupplierReturnPortion[] items) => items.Length < 2 ? [items]
            : items.SelectMany((item, index) => Orders([.. items[..index], .. items[(index + 1)..]]).Select(rest => (PurchaseSupplierReturnPortion[])[item, .. rest]));
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnStatus.PendingCostException)]
    [InlineData(PurchaseSupplierReturnStatus.Rejected)]
    public void Goods_that_never_left_wait_for_nothing(PurchaseSupplierReturnStatus status) =>
        Assert.Empty(PurchaseSupplierReturnPortion.Of(Return(status), _ => true));

    [Fact]
    public void A_return_the_invoice_already_deducted_was_never_billed()
    {
        var row = Return(undo: 2m);
        var invoice = Invoice(8m, row.ReturnId, accepted: 10m);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [Portion(row)], [], Documents()).State);
    }

    [Fact]
    public void A_receipt_billed_by_two_invoices_waits_on_both_until_one_is_chosen()
    {
        var (first, second) = (Invoice(6m), Invoice(4m));
        var portion = Portion(Return());
        foreach (var invoice in new[] { first, second })
            Assert.True(Assert.Single(PurchaseSupplierReturnPendingReadPort.Answer(invoice, [first, second], [portion], [], Documents()).Returns).SharedWithOtherInvoices);

        var document = Document(first, portion, 2m, PurchaseSupplierReturnInvoiceStatus.Approved);
        var documents = Documents(document);
        var shares = new[] { Share(portion, document.ReturnInvoiceId, first, 2m) };
        var chosen = PurchaseSupplierReturnPendingReadPort.Answer(first, [first, second], [portion], shares, documents);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (chosen.State, chosen.PendingPayable));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(second, [first, second], [portion], shares, documents).State);
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.Draft, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.Approved, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.FinancePending, PurchaseSupplierReturnPendingStatesV1.Amount)]
    [InlineData(PurchaseSupplierReturnInvoiceStatus.FinanceAccepted, PurchaseSupplierReturnPendingStatesV1.None)]
    public void The_amount_waits_in_every_state_until_the_Finance_acceptance_ends_it(PurchaseSupplierReturnInvoiceStatus status, string expected)
    {
        var invoice = Invoice();
        var portion = Portion(Return());
        var document = Document(invoice, portion, 2m, status);
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [Share(portion, document.ReturnInvoiceId, invoice, 2m)],
            Documents(document));
        Assert.Equal((expected, expected == PurchaseSupplierReturnPendingStatesV1.None ? null : 20m), (answer.State, answer.PendingPayable));
    }

    [Fact]
    public void A_partly_invoiced_return_holds_the_document_and_the_rest_without_counting_either_twice()
    {
        var invoice = Invoice();
        var portion = Portion(Return());
        var document = Document(invoice, portion, 1.5m, PurchaseSupplierReturnInvoiceStatus.Approved);
        var answer = PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion], [Share(portion, document.ReturnInvoiceId, invoice, 1.5m)],
            Documents(document));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 20m), (answer.State, answer.PendingPayable));
        Assert.Equal([1.5m, 0.5m], answer.Returns.Select(item => item.QuantityKg));
        Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnPendingReadPort.Answer(invoice, [invoice], [portion],
            [Share(portion, document.ReturnInvoiceId, invoice, 3m)], Documents(document)));
    }

    [Fact]
    public void The_preparers_source_choice_excludes_the_not_invoiced_part_and_the_other_invoices()
    {
        var (named, other) = (Invoice(6m), Invoice(4m));
        var row = Return(undo: 2m);
        row.CostAllocationJson = Allocation("0.5", (Guid.NewGuid(), named.Id, named.Lines[0].Id, "1.5"));
        var portion = Portion(row);
        Assert.Equal((1.5m, 1.5m), (portion.BilledKg, portion.Quantity));
        Assert.False(Assert.Single(PurchaseSupplierReturnPendingReadPort.Answer(named, [named, other], [portion], [], Documents()).Returns).SharedWithOtherInvoices);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(other, [named, other], [portion], [], Documents()).State);

        row.CostAllocationJson = Allocation("2");
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None,
            PurchaseSupplierReturnPendingReadPort.Answer(named, [named], [Portion(row)], [], Documents()).State);
    }

    [Fact]
    public void A_lineage_return_waits_per_receipt_part_and_a_piece_quantity_is_never_derived_from_kilograms()
    {
        var row = Return(kg: 5m);
        row.LineagePartsJson = JsonSerializer.Serialize(new[]
        {
            new PurchaseSupplierReturnLineagePartV1(Acceptance, Order, OrderLine, row.ReturnLineId, row.MovementId, 3m,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 1m, PendingKg: "1", Invoiced: [new(Guid.NewGuid(), "2")]),
            new PurchaseSupplierReturnLineagePartV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 1m),
        }, Json);
        var parts = PurchaseSupplierReturnPortion.Of(row, line => line == OrderLine);
        Assert.Equal([(2m, 2m), (2m, null)], parts.Select(part => (part.BilledKg, part.Quantity)));
        Assert.Null(Portion(Return(), kilogram: false).Quantity);
        Assert.Equal(7m, Portion(Return(undo: 7m), kilogram: false).Quantity);
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnLineageModeV1.Quantity, true)]
    [InlineData(PurchaseSupplierReturnLineageModeV1.Lineage, false)]
    public void A_return_stored_with_its_receipt_part_keeps_its_kind(PurchaseSupplierReturnLineageModeV1 mode, bool quantityReturn)
    {
        var row = Return(kg: 5m);
        row.LineageMode = (int)mode;
        row.LineagePartsJson = JsonSerializer.Serialize(new[]
        {
            new PurchaseSupplierReturnLineagePartV1(Acceptance, Order, OrderLine, row.ReturnLineId, row.MovementId, 5m,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 1m, SupplierUnitPriceTry: quantityReturn ? 11m : null),
        }, Json);
        var portion = Portion(row);
        Assert.Equal(quantityReturn, portion.IsQuantityReturn);
    }

    [Fact]
    public void The_migration_is_pure_DDL_and_its_Down_refuses_while_a_record_or_event_exists()
    {
        var migration = new AddSupplierReturnInvoices();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        foreach (var fact in new[] { "THROW 52624", "[SupplierReturnInvoices]", "[SupplierReturnInvoiceAttempts]", PurchaseSupplierReturnInvoiceFinalizedEventV1.EventType })
            Assert.Contains(fact, guard.Sql, StringComparison.Ordinal);
        var share = Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>(), index => index.Name == "UX_SupplierReturnInvoiceShares_LivingShare");
        Assert.True(share.IsUnique);
        Assert.Equal("[Released] = 0", share.Filter);
    }

    /// <summary>ALS-D157: a returned portion waits for a return invoice, for the supplier's own invoice, or for nothing.</summary>
    [Fact]
    public void Returned_goods_wait_for_an_invoice_until_one_covers_or_leaves_them_out()
    {
        var row = Return(undo: 2m); var portion = Portion(row);
        Assert.Equal(("PurchaseInvoice", 2m, 2m), Wait([], []));
        Assert.Null(Wait([], [], settled: 2m));
        // A closed invoice used 1.5 of the 2: the rest still waits, its kilograms in the same ratio.
        Assert.Equal(("PurchaseInvoice", 0.5m, 0.5m), Wait([], [], settled: 1.5m));
        // The invoice left the returned goods out: settled. It billed them: a return invoice is due until one covers them.
        Assert.Null(Wait([Invoice(8m, deductedReturn: row.ReturnId, accepted: 10m)], []));
        var billed = Invoice();
        Assert.Equal(("ReturnInvoice", 2m, 2m), Wait([billed], []));
        Assert.Equal(("ReturnInvoice", 0.5m, 0.5m), Wait([billed], [Share(portion, Guid.NewGuid(), billed, 1.5m)]));
        Assert.Null(Wait([billed], [Share(portion, Guid.NewGuid(), billed, 2m)]));

        (string, decimal?, decimal)? Wait(PurchaseIncomingInvoiceSnapshot[] invoices, PurchaseSupplierReturnInvoiceShareRow[] shares, decimal settled = 0m) =>
            PurchaseSupplierReturnPendingReadPort.Awaited(portion, invoices, shares, row.UndoQuantity, settled);
    }
}
