using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>ALS-D162 (ASSUMPTION-ALSD162-1): the kilograms of a partly invoiced piece receipt. Synthetic figures only.</summary>
public sealed class PurchaseInvoiceWeightShareTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Acceptance = Guid.NewGuid();

    [Fact]
    public void Equal_pieces_without_a_contradiction_are_decided_at_once()
    {
        var ledger = Ledger();
        var step = ledger.Answer(0, new(true), 4_000m, false, "matcher", Now);

        Assert.Equal((false, false, PurchaseInvoiceWeightState.Decided), (step.NeedsApproval, step.HasDifference, ledger.State));
        Assert.Equal(new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1), ledger.Decision);
        Assert.False(Ledger().Answer(0, new(true, DocumentKg: 4_000m), 4_000m, false, "matcher", Now).NeedsApproval); // A figure that agrees.
    }

    [Theory]
    [InlineData(4001, null, null)] // Against the piece ratio.
    [InlineData(4000, 4001, null)] // Against each other.
    [InlineData(null, 3999, 3999)]
    public void Equal_pieces_with_a_contradicting_figure_wait_for_another_person(int? document, int? scale, int? label)
    {
        var ledger = Ledger();
        var answer = new PurchaseInvoiceWeightAnswer(true, document, scale, label);
        Assert.Throws<ArgumentException>(() => ledger.Answer(0, answer, 4_000m, false, "matcher", Now)); // Says why.
        var step = ledger.Answer(0, answer with { Reason = "SENTETIK" }, 4_000m, false, "matcher", Now);

        Assert.Equal((true, true, PurchaseInvoiceWeightState.ApprovalPending), (step.NeedsApproval, step.HasDifference, ledger.State));
        Assert.Null(ledger.Decision);
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, Assert.Throws<PurchasingRuleException>(() => ledger.Decide(1, true, null, 4_000m, "matcher", Now)).Code);
        ledger.Decide(1, true, null, 4_000m, "approver", Now);
        Assert.Equal(PurchaseInvoiceWeightBasis.EqualWeight, ledger.Decision!.Basis);
    }

    [Fact]
    public void Equal_pieces_with_a_figure_nobody_can_compare_yet_wait_and_are_approved_only_when_it_is_the_equal_share()
    {
        var ledger = Ledger();
        var answer = new PurchaseInvoiceWeightAnswer(true, DocumentKg: 5_000m);
        Assert.Throws<ArgumentException>(() => ledger.Answer(0, answer, null, false, "matcher", Now)); // Says why.
        var step = ledger.Answer(0, answer with { Reason = "SENTETIK" }, null, false, "matcher", Now);
        Assert.Equal((true, false, PurchaseInvoiceWeightState.ApprovalPending), (step.NeedsApproval, step.HasDifference, ledger.State));
        Assert.Equal(PurchaseInvoiceWeightLedger.EqualShareUnknown, Refused(1, null));
        Assert.Equal(PurchaseInvoiceWeightLedger.ContradictsEqualShare, Refused(1, 3_000m)); // The answer did not say so.
        Assert.Equal((1, null), (ledger.Version, ledger.Decision));

        // Entered again it says so, and the approver settles it: the figure does not count.
        Assert.True(ledger.Answer(1, answer with { Reason = "SENTETIK" }, 3_000m, false, "matcher", Now).HasDifference);
        ledger.Decide(2, true, null, 3_000m, "approver", Now);
        Assert.Equal(new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1), ledger.Decision);

        var agreeing = Ledger();
        agreeing.Answer(0, answer with { Reason = "SENTETIK" }, null, false, "matcher", Now);
        agreeing.Decide(1, true, null, 5_000m, "approver", Now);
        Assert.Equal(new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1, AgreedKg: 5_000m), agreeing.Decision);

        string Refused(int version, decimal? equal) =>
            Assert.Throws<PurchasingRuleException>(() => ledger.Decide(version, true, null, equal, "approver", Now)).Code;
    }

    [Fact]
    public void One_person_cannot_put_aside_a_waiting_entry_or_an_approved_weight_with_an_equal_answer()
    {
        var same = new PurchaseInvoiceWeightAnswer(true, Reason: "SENTETIK");
        var ledger = Ledger();
        ledger.Answer(0, new(true, DocumentKg: 5_000m, Reason: "SENTETIK"), 3_000m, false, "matcher", Now);
        ledger.Answer(1, new(false, Reason: "SENTETIK"), 3_000m, false, "matcher", Now); // No figure: the first entry is hidden, not decided.
        Assert.True(ledger.Answer(2, same, 3_000m, false, "matcher", Now).NeedsApproval);
        ledger.Decide(3, false, "SENTETIK", 3_000m, "approver", Now);
        Assert.False(ledger.Answer(4, same, 3_000m, false, "matcher", Now).NeedsApproval); // Refused by another person: nothing waits.

        var documented = Ledger();
        documented.Answer(0, new(false, 3_410m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK"), 3_000m, false, "matcher", Now);
        documented.Decide(1, true, null, 3_000m, "approver", Now);
        Assert.True(documented.Answer(2, same, 3_000m, false, "matcher", Now).NeedsApproval);
        Assert.Equal(new(PurchaseInvoiceWeightBasis.DocumentedWeight, 3_410m, 1), documented.Decision);
    }

    /// <summary>Four coils, 12,000 kg. The second invoice said "equal, 3,000 kg" while the first one was equal too.</summary>
    [Fact]
    public void An_equal_answer_stops_holding_when_the_equal_share_moves_away_from_its_figure()
    {
        var first = Bill(1m, 0, new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1));
        var second = Bill(1m, 1, new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1, AgreedKg: 3_000m));
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, 3_000m), Of(second, first, second));
        var moved = With(first, new(PurchaseInvoiceWeightBasis.DocumentedWeight, 3_600m, 2)); // 8,400 ÷ 3 = 2,800.
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null), Of(second, moved, second));
        Assert.True(PurchaseInvoiceReceiptWeight.Resolve(second, second.Matches[0], [moved, second]).Contradicted);
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, 2_800m), Of(With(second, new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1)), moved, second));

        var ledger = Ledger();
        ledger.Answer(0, new(true, DocumentKg: 3_000m), 3_000m, false, "matcher", Now);
        Assert.True(ledger.Answer(1, new(true, Reason: "SENTETIK"), 2_800m, false, "matcher", Now).NeedsApproval); // Leaving the figure out is no way round.
    }

    [Fact]
    public void Different_pieces_wait_for_a_figure_and_then_for_another_person()
    {
        var ledger = Ledger();
        ledger.Answer(0, new(false), 4_000m, false, "matcher", Now);
        Assert.Equal((PurchaseInvoiceWeightState.WeightMissing, null), (ledger.State, ledger.Decision));
        Assert.Equal(PurchaseInvoiceWeightLedger.ApprovalNotPending,
            Assert.Throws<PurchasingRuleException>(() => ledger.Decide(1, true, null, 4_000m, "approver", Now)).Code);

        Assert.Throws<ArgumentException>(() => ledger.Answer(1, new(false, DocumentKg: 4_210m, Reason: "SENTETIK"), 4_000m, false, "matcher", Now)); // Which one counts?
        Assert.Throws<ArgumentException>(() => ledger.Answer(1, new(false, DocumentKg: 4_210m, Source: PurchaseInvoiceWeightSource.Scale, Reason: "SENTETIK"), 4_000m, false, "matcher", Now));
        Assert.Throws<ArgumentException>(() => ledger.Answer(1, new(false, DocumentKg: 4_210.0001m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK"), 4_000m, false, "matcher", Now));
        var step = ledger.Answer(1, new(false, 4_210m, 4_205m, null, PurchaseInvoiceWeightSource.Scale, "SENTETIK kantar"), 4_000m, false, "matcher", Now);
        Assert.Equal((true, true), (step.NeedsApproval, step.HasDifference));
        Assert.Null(ledger.Decision);
        ledger.Decide(2, true, null, 4_000m, "approver", Now);
        Assert.Equal(new(PurchaseInvoiceWeightBasis.DocumentedWeight, 4_205m, 1), ledger.Decision);
    }

    [Fact]
    public void A_change_after_the_invoice_is_final_keeps_the_old_decision_until_it_is_approved_and_nothing_is_erased()
    {
        var ledger = Ledger();
        ledger.Answer(0, new(true), 4_000m, false, "matcher", Now);
        Assert.Throws<ArgumentException>(() => ledger.Answer(1, new(true), 4_000m, true, "matcher", Now)); // A change says why.
        var change = new PurchaseInvoiceWeightAnswer(false, 4_210m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK irsaliye");
        ledger.Answer(1, change, 4_000m, true, "matcher", Now);
        Assert.Equal((PurchaseInvoiceWeightState.ApprovalPending, new PurchaseInvoiceWeightDecision(PurchaseInvoiceWeightBasis.EqualWeight, null, 1)), (ledger.State, ledger.Decision));

        Assert.Throws<ArgumentException>(() => ledger.Decide(2, false, null, 4_000m, "approver", Now)); // A refusal says why.
        ledger.Decide(2, false, "SENTETIK belge yok", 4_000m, "approver", Now);
        Assert.Equal((PurchaseInvoiceWeightState.Decided, 1), (ledger.State, ledger.Decision!.DecisionNo));

        ledger.Answer(3, change, 4_000m, true, "matcher", Now);
        ledger.Decide(4, true, null, 4_000m, "approver", Now);
        Assert.Equal(new(PurchaseInvoiceWeightBasis.DocumentedWeight, 4_210m, 2), ledger.Decision);
        // Back to equal: in use, so again another person.
        Assert.True(ledger.Answer(5, new(true, Reason: "SENTETIK"), 4_000m, true, "matcher", Now).NeedsApproval);
        Assert.Throws<PurchasingVersionConflictException>(() => ledger.Decide(5, true, null, 4_000m, "approver", Now));

        var again = PurchaseInvoiceWeightLedger.Of(ledger.Steps);
        Assert.Equal((6, ledger.State, ledger.Decision), (again.Version, again.State, again.Decision));
        Assert.Throws<InvalidOperationException>(() => PurchaseInvoiceWeightLedger.Of(ledger.Steps.Skip(1)));
        Assert.Throws<InvalidOperationException>(() => PurchaseInvoiceWeightLedger.Of([ledger.Steps[1], ledger.Steps[1] with { StepNo = 1 }]));
    }

    /// <summary>Four coils, 12,000 kg. The first invoice bills one of them, the second the other three.</summary>
    [Fact]
    public void The_last_invoice_takes_all_that_the_earlier_ones_left_and_is_never_asked()
    {
        var first = Bill(1m, 0, new(PurchaseInvoiceWeightBasis.DocumentedWeight, 3_410m, 1));
        var last = Bill(3m, 1, null);
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 3_410m), Of(first, first, last));
        Assert.Equal((PurchaseInvoiceWeightBasis.RemainingWeight, 8_590m), Of(last, first, last));

        // Unanswered: neither share has a figure, although the piece ratio would give 3,000 and 9,000.
        var open = With(first, null);
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null), Of(open, open, last));
        Assert.Equal((PurchaseInvoiceWeightBasis.RemainingWeight, null), Of(last, open, last));
        Assert.Equal((PurchaseInvoiceWeightBasis.WholeReceipt, 12_000m), Of(Bill(4m, 0, null)));
    }

    [Fact]
    public void Equal_pieces_after_a_documented_weight_share_what_is_left()
    {
        var first = Bill(1m, 0, new(PurchaseInvoiceWeightBasis.DocumentedWeight, 3_410m, 1));
        var second = Bill(2m, 1, new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1));
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, 5_726.667m), Of(second, first, second)); // 8,590 × 2 ÷ 3, not 6,000.
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, 6_000m), Of(second, With(first, new(PurchaseInvoiceWeightBasis.EqualWeight, null, 1)), second));
    }

    [Theory]
    [InlineData(11_999, false)]
    [InlineData(12_000, true)] // Nothing would be left for three coils.
    [InlineData(12_001, true)]
    public void A_documented_weight_leaves_a_weight_for_the_pieces_that_are_left(int kilograms, bool impossible)
    {
        var bill = Bill(1m, 0, new(PurchaseInvoiceWeightBasis.DocumentedWeight, kilograms, 1));
        Assert.Equal(impossible, PurchaseInvoiceReceiptWeight.Resolve(bill, bill.Matches[0], [bill]).Impossible);
    }

    /// <summary>ALS-D159: only a figure with its source, always another person; the piece ratio is no answer.</summary>
    [Fact]
    public void The_weight_of_returned_goods_is_a_documented_figure_another_person_approves()
    {
        var ledger = Ledger();
        foreach (var answer in new PurchaseInvoiceWeightAnswer[] { new(true, Reason: "SENTETIK"), new(false, Reason: "SENTETIK"),
            new(true, 120m, Reason: "SENTETIK"), new(false, 120m, Reason: "SENTETIK"), new(false, 120m, Source: PurchaseInvoiceWeightSource.Document) })
            Assert.Throws<ArgumentException>(() => ledger.AnswerReturn(0, answer, "matcher", Now));
        Assert.Empty(ledger.Steps);
        var step = ledger.AnswerReturn(0, new(false, 120m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK irsaliye"), "matcher", Now);
        Assert.Equal((true, false, PurchaseInvoiceWeightState.ApprovalPending, null), (step.NeedsApproval, step.HasDifference, ledger.State, ledger.Decision));
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, Assert.Throws<PurchasingRuleException>(() => ledger.Decide(1, true, null, null, "matcher", Now)).Code);
        ledger.Decide(1, true, null, null, "approver", Now);
        Assert.Equal(120m, ledger.Decision!.DocumentedKg);
    }

    private static PurchaseInvoiceWeightLedger Ledger() => PurchaseInvoiceWeightLedger.Of([]);

    private static (PurchaseInvoiceWeightBasis, decimal?) Of(PurchaseIncomingInvoiceSnapshot invoice, params PurchaseIncomingInvoiceSnapshot[] related) =>
        PurchaseInvoiceReceiptWeight.Resolve(invoice, invoice.Matches[0], [.. related.Reverse()]) is var weight ? (weight.Basis, weight.Kilograms?.Round(6)) : default;

    private static PurchaseIncomingInvoiceSnapshot With(PurchaseIncomingInvoiceSnapshot invoice, PurchaseInvoiceWeightDecision? weight) =>
        invoice with { Matches = [invoice.Matches[0] with { Weight = weight }] };

    private static PurchaseIncomingInvoiceSnapshot Bill(decimal quantity, int hour, PurchaseInvoiceWeightDecision? weight)
    {
        var (company, line, unit, supplier, account, currency) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var amounts = new PurchaseInvoiceAmounts(quantity * 100m, 0m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), company, supplier, account, currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK", Guid.NewGuid(), new(2026, 12, 1)), amounts, null,
            [new(line, 1, Guid.NewGuid(), unit, quantity, "RawMaterial", "production-input", 0m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2027, 1, 1), amounts.Payable, null)], "recorder", Now);
        invoice.Match(1, [new(company, line, Acceptance, Guid.NewGuid(), Guid.NewGuid(), 1, supplier, account, currency, unit, quantity, amounts.Net, null,
            new(2026, 11, 30), AcceptedQuantity: 4m, ReceiptAdjustments: [], Kilograms: new(false, 12_000m))], new(Guid.NewGuid(), 1, 0m, 0m), "matcher");
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now.AddHours(hour));
        return With(PurchaseIncomingInvoiceSnapshot.Capture(invoice), weight);
    }
}
