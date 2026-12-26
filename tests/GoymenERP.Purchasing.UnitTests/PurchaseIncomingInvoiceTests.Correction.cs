using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>ALS-D168: 10 received, 2 returned, 10 billed. The invoice waits, its corrected document of 8 ends it. SENTETIK.</summary>
public sealed partial class PurchaseIncomingInvoiceTests
{
    [Fact]
    public void A_waiting_invoice_ends_only_after_another_person_checked_the_finalised_corrected_document()
    {
        var (old, remaining) = Waiting(); var corrected = Corrected(old, 8m);
        Assert.Equal(PurchaseIncomingInvoice.CorrectionNotReady, Refused(() => old.SettleCorrection(2, corrected, remaining, "checker", "SENTETIK", Now)));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, Refused(() => old.LinkCorrection(2, corrected, "linker", Now))); // Not matched to the receipt yet.
        MatchTo(old, corrected, 8m);
        old.LinkCorrection(2, corrected, "linker", Now);
        Assert.Equal((3L, PurchaseIncomingInvoiceStatus.AwaitingCorrection, corrected.Id), (old.Version, old.Status, old.Closure!.Correction!.Current.CorrectedInvoiceId));
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, Refused(() => old.LinkCorrection(3, corrected, "linker", Now)));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionNotReady, Refused(() => old.SettleCorrection(3, corrected, remaining, "checker", "SENTETIK", Now))); // No debt yet.
        corrected.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        foreach (var person in new[] { "recorder", "linker", "corrected-recorder", "corrected-matcher" })
            Assert.Equal(PurchaseIncomingInvoice.MakerChecker, Refused(() => old.SettleCorrection(3, corrected, remaining, person, "SENTETIK", Now)));
        Assert.Throws<ArgumentException>(() => old.SettleCorrection(3, corrected, remaining, "checker", " ", Now));
        Assert.Throws<PurchasingVersionConflictException>(() => old.SettleCorrection(2, corrected, remaining, "checker", "SENTETIK", Now));
        old.SettleCorrection(3, corrected, remaining, "checker", " SENTETIK kontrol ", Now);
        Assert.Equal((4L, PurchaseIncomingInvoiceStatus.Closed, "checker", "SENTETIK kontrol"),
            (old.Version, old.Status, old.Closure!.Correction!.Settlement!.SettledBy, old.Closure.Correction.Settlement.Reason));
        Assert.Null(old.AdmissionId);
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, Refused(() => old.LinkCorrection(4, corrected, "linker", Now)));

        var stored = Stored(old);
        Assert.Equal((4L, PurchaseIncomingInvoiceStatus.Closed), (stored.Restore().Version, stored.Restore().Status));
        var view = PurchaseIncomingInvoiceWireV1.View(stored).Closure!.Correction!;
        Assert.Equal((corrected.Id, "SENTETIK-CORRECTED", "linker", "checker"), (view.CorrectedInvoiceId, view.OfficialNumber, view.LinkedBy, view.Settlement!.SettledBy));
        // A stored settlement without its link, by the linker, or on a status it does not explain is no history.
        var correction = stored.Closure!.Correction!;
        foreach (var broken in new[] { stored with { Closure = stored.Closure with { Correction = correction with { Settlement = null } } },
            stored with { Closure = stored.Closure with { Correction = correction with { Links = [] } } },
            stored with { Closure = stored.Closure with { Correction = correction with { Settlement = correction.Settlement! with { SettledBy = "linker" } } } },
            stored with { Status = PurchaseIncomingInvoiceStatus.AwaitingCorrection } })
            Assert.Throws<InvalidOperationException>(() => broken.Restore());
    }

    /// <summary>Each person who touched either document is refused alone, however the id was written; an unknown one stays closed.</summary>
    [Fact]
    public void Each_person_who_worked_on_either_document_is_refused_alone_whatever_the_form_of_the_id()
    {
        string Id(int digit) => $"{digit}aaaaaaa-0000-4000-8000-00000000000b";
        var (old, remaining) = Waiting(); var replaced = Corrected(old, 8m); MatchTo(old, replaced, 8m);
        var corrected = Corrected(old, 8m, recordedBy: Id(1)); MatchTo(old, corrected, 8m, matchedBy: Id(2));
        old.LinkCorrection(2, replaced, Id(3), Now); old.LinkCorrection(3, corrected, Id(4), Now); corrected.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        foreach (var person in new[] { Id(1), Id(2), Id(3), Id(4), Id(2).ToUpperInvariant(), Id(2).Replace("-", "", StringComparison.Ordinal), $"{{{Id(3)}}}", " RECORDER " })
            Assert.Equal(PurchaseIncomingInvoice.MakerChecker, Refused(() => old.SettleCorrection(4, corrected, remaining, person, "SENTETIK", Now)));
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, Refused(() => old.SettleCorrection(4, corrected, remaining, Guid.Empty.ToString(), "SENTETIK", Now)));
        old.SettleCorrection(4, corrected, remaining, Id(5), "SENTETIK", Now);
        var stored = Stored(old); var correction = stored.Closure!.Correction!;
        Assert.Equal(PurchaseIncomingInvoiceStatus.Closed, stored.Restore().Status);
        foreach (var person in new[] { Id(3).ToUpperInvariant(), Id(4), "Recorder" })
            Assert.Throws<InvalidOperationException>(() => (stored with { Closure = stored.Closure with { Correction = correction with {
                Settlement = correction.Settlement! with { SettledBy = person } } } }).Restore());
    }

    [Theory]
    [InlineData(7.999, 8, PurchaseIncomingInvoice.CorrectionIncomplete)]
    [InlineData(8, 8, null)]
    [InlineData(5, 5, null)] // 3 more went back meanwhile: only what is still here has to be billed.
    public void The_corrected_document_bills_at_least_the_goods_that_stayed(decimal billed, decimal here, string? code)
    {
        var (old, _) = Waiting(); var corrected = Corrected(old, billed); MatchTo(old, corrected, billed);
        corrected.Finalize(2, Guid.NewGuid(), "finalizer", Now); old.LinkCorrection(2, corrected, "linker", Now);
        var remaining = new Dictionary<Guid, decimal> { [old.Closure!.Returns[0].AcceptanceId] = here };
        if (code is null) old.SettleCorrection(3, corrected, remaining, "checker", "SENTETIK", Now);
        else Assert.Equal(code, Refused(() => old.SettleCorrection(3, corrected, remaining, "checker", "SENTETIK", Now)));
        Assert.Equal(code is null ? PurchaseIncomingInvoiceStatus.Closed : PurchaseIncomingInvoiceStatus.AwaitingCorrection, old.Status);
    }

    [Fact]
    public void Only_a_later_document_of_the_same_supplier_account_currency_and_receipt_corrects_and_a_new_link_replaces_the_old_one()
    {
        var (old, remaining) = Waiting();
        foreach (var wrong in new[] { Corrected(old, 8m, supplier: Guid.NewGuid()), Corrected(old, 8m, account: Guid.NewGuid()), Corrected(old, 8m, currency: Guid.NewGuid()),
            Corrected(old, 8m, company: Guid.NewGuid()), Corrected(old, 8m, recorded: Now.AddTicks(-1)) })
        {
            MatchTo(old, wrong, 8m);
            Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, Refused(() => old.LinkCorrection(2, wrong, "linker", Now)));
        }
        var otherReceipt = Corrected(old, 8m); MatchTo(old, otherReceipt, 8m, Guid.NewGuid());
        Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, Refused(() => old.LinkCorrection(2, otherReceipt, "linker", Now)));
        Assert.Equal(2L, old.Version);

        var first = Corrected(old, 8m); MatchTo(old, first, 8m); var second = Corrected(old, 8m); MatchTo(old, second, 8m);
        first.Finalize(2, Guid.NewGuid(), "finalizer", Now); second.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        old.LinkCorrection(2, first, "linker", Now); old.LinkCorrection(3, second, "linker-2", Now);
        Assert.Equal([first.Id, second.Id], Stored(old).Restore().Closure!.Correction!.Links.Select(link => link.CorrectedInvoiceId));
        // The check is of the document that is linked now, not of the one the person saw before.
        Assert.Equal(PurchaseIncomingInvoice.CorrectionNotReady, Refused(() => old.SettleCorrection(4, first, remaining, "checker", "SENTETIK", Now)));
        old.SettleCorrection(4, second, remaining, "checker", "SENTETIK", Now);
        Assert.Equal(5L, Stored(old).Restore().Version);
    }

    [Fact]
    public void A_waiting_invoice_closes_without_a_corrected_one_only_when_all_its_goods_went_back()
    {
        var (old, _) = Waiting(); var corrected = Corrected(old, 8m); MatchTo(old, corrected, 8m); old.LinkCorrection(2, corrected, "linker", Now);
        var first = old.Closure!.Returns[0];
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, Refused(() => old.CloseForReturnedGoods(3, [first], "manager", "SENTETIK", Now)));
        Assert.Equal(PurchaseIncomingInvoiceStatus.AwaitingCorrection, old.Status);
        old.CloseForReturnedGoods(3, [first, Returned(old, 8m)], "manager", "SENTETIK kalanı da iade", Now);
        Assert.Equal((4L, PurchaseIncomingInvoiceStatus.Closed, PurchaseInvoiceClosureKind.GoodsReturned), (old.Version, old.Status, old.Closure!.Kind));
        var stored = Stored(old);
        Assert.Equal((4L, corrected.Id), (stored.Restore().Version, stored.Restore().Closure!.Waited!.Correction!.Current.CorrectedInvoiceId)); // What it waited for stays on the record.
        Assert.Throws<InvalidOperationException>(() => (stored with { Closure = stored.Closure! with { Waited = null } }).Restore());
    }

    /// <summary>A chain that comes back to itself is a broken record: 503 instead of an endless request, and never an answer.</summary>
    [Fact]
    public void A_broken_chain_of_corrections_is_unavailable_and_an_intact_one_names_its_first_invoice()
    {
        var a = Stored(Waiting().Old); var b = Stored(Waiting().Old); var c = Stored(Waiting().Old);
        PurchaseIncomingInvoiceSnapshot After(PurchaseIncomingInvoiceSnapshot invoice, Guid previous) => invoice with { Closure = invoice.Closure! with { PreviousInvoiceId = previous } };
        Assert.Equal([a.Id, a.Id, a.Id], PurchaseInvoiceClosureUses.Chains([a, After(b, a.Id), After(c, b.Id)]).OrderBy(item => item.Key == a.Id ? 0 : 1).Select(item => item.Value));
        PurchaseIncomingInvoiceSnapshot[] broken = [After(a, c.Id), After(b, a.Id), After(c, b.Id)];
        var refused = Assert.Throws<PurchasingServiceException>(() => PurchaseInvoiceClosureUses.Taken(broken, Guid.NewGuid(), null));
        Assert.Equal((503, "service_unavailable"), (refused.Status, refused.Code));
    }

    [Fact]
    public void An_unknown_expected_amount_stays_unknown_and_only_Finance_makes_the_confirmed_debt()
    {
        var (old, _) = Waiting(); var corrected = Corrected(old, 8m); MatchTo(old, corrected, 8m); old.LinkCorrection(2, corrected, "linker", Now);
        PurchaseInvoiceCorrectionReceiptV1 Receipt(decimal? net) => new(Guid.NewGuid(), "SENTETIK-PO", 1, Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), 10m, 2m, 8m, 0m, net);
        PurchaseInvoiceCorrectionViewV1 View(params decimal?[] nets) => PurchaseInvoiceCorrectionWireV1.View(PurchaseIncomingInvoiceSnapshot.Capture(old),
            new([.. nets.Select(Receipt)], [corrected], new HashSet<Guid>()));
        Assert.Equal(("120.01", null), (View(80.004m, 40.004m).ExpectedNet, View(80m).ConfirmedPayable)); // Rounded once, over the whole.
        var unknown = View(80m, null);
        Assert.Equal((null, "80.00", null), (unknown.ExpectedNet, unknown.Receipts[0].ExpectedNet, unknown.Receipts[1].ExpectedNet));
        Assert.Equal(("10", "2", "8", "0"), (unknown.Receipts[0].AcceptedQuantity, unknown.Receipts[0].ReturnedQuantity, unknown.Receipts[0].RemainingQuantity, unknown.Receipts[0].InvoicedQuantity));
        corrected.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        Assert.Null(View(80m).ConfirmedPayable); // Waits for Finance.
        corrected.AcknowledgeFinance(3, corrected.AdmissionId!.Value, Now);
        Assert.Equal(("80.00", "96.00"), (View(80m).ExpectedNet, View(80m).ConfirmedPayable));
        Assert.True(Assert.Single(View(80m).Documents).Linked);
    }

    private static (PurchaseIncomingInvoice Old, IReadOnlyDictionary<Guid, decimal> Remaining) Waiting()
    {
        var old = Invoice(); var goods = Returned(old, 2m);
        old.CloseForReturnedGoods(1, [goods], "manager", "SENTETIK 2 iade", Now);
        return (old, new Dictionary<Guid, decimal> { [goods.AcceptanceId] = 8m });
    }

    private static PurchaseIncomingInvoice Corrected(PurchaseIncomingInvoice old, decimal quantity, Guid? supplier = null, Guid? account = null, Guid? currency = null,
        Guid? company = null, DateTimeOffset? recorded = null, string recordedBy = "corrected-recorder")
    {
        var amounts = new PurchaseInvoiceAmounts(decimal.Round(quantity * 10m, 2), decimal.Round(quantity * 2m, 2), 0m);
        var money = currency ?? old.CurrencyId;
        return PurchaseIncomingInvoice.Record(Guid.NewGuid(), company ?? old.CompanyId, supplier ?? old.SupplierPartyId, account ?? old.CompanyAccountId, money, money, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('b', 64), "SENTETIK-CORRECTED", Guid.NewGuid(), new(2026, 11, 18)), amounts, null,
            [new(Guid.NewGuid(), 1, old.Lines[0].ProductId, old.Lines[0].UnitId, quantity, "material", "resale", 20m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 18), amounts.Payable, null)], recordedBy, recorded ?? Now);
    }

    private static void MatchTo(PurchaseIncomingInvoice old, PurchaseIncomingInvoice corrected, decimal quantity, Guid? receipt = null, string matchedBy = "corrected-matcher") =>
        corrected.Match(1, [Match(corrected) with { AcceptanceId = receipt ?? old.Closure!.Returns[0].AcceptanceId, Quantity = quantity,
            ExpectedNet = decimal.Round(quantity * 10m, 2) }], Policy(), matchedBy);

    private static PurchaseIncomingInvoiceSnapshot Stored(PurchaseIncomingInvoice invoice) =>
        JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)))!;

    private static string Refused(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;
}
