using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using System.Text.Json;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>ALS-D157: goods that went back unbilled never become a debt, and their invoice closes with its reason. SENTETIK.</summary>
public sealed partial class PurchaseIncomingInvoiceTests
{
    // Invoice 10, received 10, returned 2: the invoice bills 100.00, 20.00 of it for goods that went back.
    [Fact]
    public void An_invoice_that_bills_returned_goods_is_refused_before_anybody_can_approve_the_difference()
    {
        var invoice = Invoice();
        var share = Match(invoice) with { Quantity = 8m, ExpectedNet = 80m, AcceptedQuantity = 10m,
            ReceiptAdjustments = [new(Guid.NewGuid(), 2m, true)], ReturnedOnOrderLine = 2m };
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsBilled,
            Assert.Throws<PurchasingRuleException>(() => invoice.Match(1, [share], Policy(), "matcher")).Code);
        Assert.Equal((1L, PurchaseIncomingInvoiceStatus.Recorded), (invoice.Version, invoice.Status));

        // The goods may also have gone back from another receipt of the order line.
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsBilled, Assert.Throws<PurchasingRuleException>(() => invoice.Match(1,
            [share with { AcceptedQuantity = 8m, ReceiptAdjustments = [] }], Policy(), "matcher")).Code);

        // Two receipts of one line name the same returns once: 9 matched, 2 returned, 1 billed too much.
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsBilled, Assert.Throws<PurchasingRuleException>(() => invoice.Match(1,
            [share, share with { AcceptanceId = Guid.NewGuid(), Quantity = 1m, ExpectedNet = 10m, AcceptedQuantity = 1m, ReceiptAdjustments = [] }],
            Policy(), "matcher")).Code);
    }

    [Fact]
    public void A_quantity_difference_without_a_return_or_within_the_tolerance_stays_approvable()
    {
        var plain = Invoice();
        plain.Match(1, [Match(plain) with { Quantity = 8m, ExpectedNet = 80m, ReturnedOnOrderLine = 0m }], Policy(), "matcher");
        Assert.Contains(plain.Variances, item => item.Kind == "Quantity");

        // 0.001 of 10 is one kuruş of the net; the company's tolerance decides, not a number in the code.
        var weighed = Invoice();
        var share = Match(weighed) with { Quantity = 9.999m, ExpectedNet = 99.99m, ReturnedOnOrderLine = 2m };
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsBilled, Assert.Throws<PurchasingRuleException>(() =>
            weighed.Match(1, [share], new(Guid.NewGuid(), 1, 0.009m, 0m), "matcher")).Code);
        weighed.Match(1, [share], new(Guid.NewGuid(), 1, 0.01m, 0m), "matcher");
        Assert.Equal("Quantity", Assert.Single(weighed.Variances).Kind);

        // The invoice that left the returned goods out has no difference at all.
        var right = Invoice();
        right.Match(1, [Match(right) with { ReturnedOnOrderLine = 2m }], Policy(), "matcher");
        Assert.Empty(right.Variances);
    }

    [Theory]
    [InlineData(10, PurchaseInvoiceClosureKind.GoodsReturned)]
    [InlineData(2, PurchaseInvoiceClosureKind.CorrectedInvoiceExpected)]
    public void An_unmatched_invoice_of_returned_goods_closes_or_waits_with_its_reason_and_survives_storage(decimal returned, PurchaseInvoiceClosureKind kind)
    {
        // ALS-D168: only a wholly returned invoice is over; a part that stayed keeps it open.
        var status = kind == PurchaseInvoiceClosureKind.GoodsReturned ? PurchaseIncomingInvoiceStatus.Closed : PurchaseIncomingInvoiceStatus.AwaitingCorrection;
        var invoice = Invoice(); var goods = Returned(invoice, returned);
        invoice.CloseForReturnedGoods(1, [goods], "manager", " SENTETIK mal geri gitti ", Now);
        Assert.Equal((2L, status, kind, "SENTETIK mal geri gitti", "manager"),
            (invoice.Version, invoice.Status, invoice.Closure!.Kind, invoice.Closure.Reason, invoice.Closure.ClosedBy));

        var json = JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice));
        var stored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(json)!;
        Assert.Equal(status, stored.Restore().Status);
        Assert.Equal(goods, Assert.Single(stored.Restore().Closure!.Returns));
        Assert.Throws<InvalidOperationException>(() => (stored with { Closure = null }).Restore());
        Assert.Throws<InvalidOperationException>(() => (stored with { Status = PurchaseIncomingInvoiceStatus.Recorded, Version = 1 }).Restore());
        var other = kind == PurchaseInvoiceClosureKind.GoodsReturned ? PurchaseInvoiceClosureKind.CorrectedInvoiceExpected : PurchaseInvoiceClosureKind.GoodsReturned;
        Assert.Throws<InvalidOperationException>(() => (stored with { Closure = stored.Closure! with { Kind = other } }).Restore());

        var view = PurchaseIncomingInvoiceWireV1.View(stored);
        Assert.Equal((status.ToString(), kind.ToString(), "SENTETIK mal geri gitti"), (view.Status, view.Closure!.Kind, view.Closure.Reason));
        // Nothing can follow: no match, no approval, no debt.
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, Assert.Throws<PurchasingRuleException>(() => invoice.Match(2, [Match(invoice)], Policy(), "matcher")).Code);
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, Assert.Throws<PurchasingRuleException>(() => invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now)).Code);
    }

    [Fact]
    public void A_closure_uses_only_what_the_invoice_bills_and_refuses_a_return_it_has_no_goods_for()
    {
        // The invoice bills 10: 4 of the first return and 6 of the second one's 9 are used, a third one explains nothing.
        var invoice = Invoice(); var first = Returned(invoice, 4m); var second = Returned(invoice, 9m);
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, Assert.Throws<PurchasingRuleException>(() =>
            invoice.CloseForReturnedGoods(1, [first, second, Returned(invoice, 1m)], "manager", "SENTETIK", Now)).Code);
        Assert.Equal((1L, (PurchaseInvoiceClosure?)null), (invoice.Version, invoice.Closure));
        invoice.CloseForReturnedGoods(1, [first, second], "manager", "SENTETIK", Now);
        Assert.Equal((PurchaseInvoiceClosureKind.GoodsReturned, 4m, 6m), (invoice.Closure!.Kind, invoice.Closure.Returns[0].Quantity, invoice.Closure.Returns[1].Quantity));
        Assert.Equal([4m, 6m], PurchaseIncomingInvoiceSnapshot.Capture(invoice).Restore().Closure!.Returns.Select(item => item.Quantity));
    }

    /// <summary>The corrected invoice was wrong again: the goods that stayed still have no invoice, even when this one bills only returned goods.</summary>
    [Fact]
    public void An_invoice_that_corrects_a_closed_one_keeps_expecting_a_corrected_invoice_and_names_the_earlier_one()
    {
        var earlier = Guid.NewGuid(); var invoice = Invoice(); var goods = Returned(invoice, 10m);
        foreach (var wrong in new[] { Guid.Empty, invoice.Id })
            Assert.Equal(PurchaseIncomingInvoice.PreviousNotAwaitingCorrection, Assert.Throws<PurchasingRuleException>(() =>
                invoice.CloseForReturnedGoods(1, [goods], "manager", "SENTETIK", Now, wrong)).Code);
        invoice.CloseForReturnedGoods(1, [goods], "manager", "SENTETIK", Now, earlier);
        Assert.Equal((PurchaseInvoiceClosureKind.CorrectedInvoiceExpected, (Guid?)earlier), (invoice.Closure!.Kind, invoice.Closure.PreviousInvoiceId));

        var stored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)))!;
        Assert.Equal(earlier, stored.Restore().Closure!.PreviousInvoiceId);
        Assert.Throws<InvalidOperationException>(() => (stored with { Closure = stored.Closure! with { PreviousInvoiceId = null } }).Restore());
        Assert.Equal(earlier, PurchaseIncomingInvoiceWireV1.View(stored).Closure!.PreviousInvoiceId);
        // A closure without an earlier invoice keeps its stored and wire form.
        var alone = Invoice(); alone.CloseForReturnedGoods(1, [Returned(alone, 10m)], "manager", "SENTETIK", Now);
        var snapshot = PurchaseIncomingInvoiceSnapshot.Capture(alone);
        Assert.DoesNotContain("previous", JsonSerializer.Serialize(snapshot) + JsonSerializer.Serialize(PurchaseIncomingInvoiceWireV1.View(snapshot), PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_open_invoice_shows_no_closure_and_its_wire_form_is_unchanged()
    {
        var snapshot = PurchaseIncomingInvoiceSnapshot.Capture(Invoice());
        Assert.DoesNotContain("closure", JsonSerializer.Serialize(PurchaseIncomingInvoiceWireV1.View(snapshot), PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("closure", JsonSerializer.Serialize(snapshot), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Closing_needs_another_person_a_reason_a_return_of_the_same_goods_and_an_unmatched_invoice()
    {
        var invoice = Invoice(); var goods = Returned(invoice, 10m);
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, Code(() => invoice.CloseForReturnedGoods(1, [goods], "recorder", "SENTETIK", Now)));
        Assert.Throws<ArgumentException>(() => invoice.CloseForReturnedGoods(1, [goods], "manager", " ", Now));
        foreach (var wrong in new PurchaseInvoiceReturnedGoods[][] { [], [goods, goods], [goods with { ProductId = Guid.NewGuid() }],
            [goods with { UnitId = Guid.NewGuid() }], [goods with { Quantity = 0m }] })
            Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, Code(() => invoice.CloseForReturnedGoods(1, wrong, "manager", "SENTETIK", Now)));
        Assert.Equal((1L, (PurchaseInvoiceClosure?)null), (invoice.Version, invoice.Closure));

        invoice.Match(1, [Match(invoice)], Policy(), "matcher");
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, Code(() => invoice.CloseForReturnedGoods(2, [goods], "manager", "SENTETIK", Now)));

        static string Code(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;
    }

    private static PurchaseInvoiceReturnedGoods Returned(PurchaseIncomingInvoice invoice, decimal quantity) => new(Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), invoice.Lines[0].ProductId, invoice.Lines[0].UnitId, quantity);
}
