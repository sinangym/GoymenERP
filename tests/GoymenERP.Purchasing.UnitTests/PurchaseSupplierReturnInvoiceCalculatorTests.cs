using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-080: the examples of the Q-20261222-06 decision (22 December 2026) and the rules around them.</summary>
public sealed class PurchaseSupplierReturnInvoiceCalculatorTests
{
    private static readonly Guid Currency = Guid.NewGuid();
    private static readonly Guid Functional = Guid.NewGuid();

    private static PurchaseInvoiceLine Line(decimal quantity, PurchaseInvoiceAmounts amounts, PurchaseInvoiceAmounts? functional = null) =>
        new(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), quantity, "RawMaterial", "production-input", 20m, amounts, functional);

    private static PurchaseSupplierReturnInvoiceOriginal Original(decimal? rate = null, int scale = 2) => new(Guid.NewGuid(), 4, Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Currency, rate is null ? Currency : Functional, scale, 2, rate, new(2026, 12, 1));

    private static PurchaseSupplierReturnInvoiceCalculatedLine Calculate(PurchaseInvoiceLine line, decimal quantity,
        params PurchaseSupplierReturnInvoicePrior[] priors) => PurchaseSupplierReturnInvoiceCalculator.Calculate(line, Original(), priors, quantity);

    private static PurchaseSupplierReturnInvoicePrior Prior(decimal quantity, PurchaseSupplierReturnInvoiceCalculatedLine line) =>
        new(quantity, line.Amounts, line.FunctionalAmounts);

    [Fact]
    public void Partial_withholding_corrects_only_the_part_of_the_VAT_that_was_not_withheld()
    {
        // 100.000 net, 20 % VAT, 5/10 withheld; 20 % of the goods go back.
        var result = Calculate(Line(10_000m, new(100_000m, 20_000m, 10_000m)), 2_000m);
        Assert.Empty(result.Review);
        Assert.Equal(new PurchaseInvoiceAmounts(20_000m, 4_000m, 2_000m), result.Amounts);
        Assert.Equal((2_000m, 22_000m), (result.Amounts.Vat - result.Amounts.Withholding, result.Amounts.Payable));
    }

    [Fact]
    public void Two_of_ten_tonnes_give_the_agreed_ninety_six_thousand() =>
        Assert.Equal(96_000m, Calculate(Line(10_000m, new(400_000m, 80_000m, 0m)), 2_000m).Amounts.Payable);

    [Fact]
    public void The_last_return_takes_what_the_approved_ones_left()
    {
        var line = Line(3_000m, new(100_000m, 20_000m, 0m));
        var first = Calculate(line, 1_000m);
        var second = Calculate(line, 1_000m, Prior(1_000m, first));
        var last = Calculate(line, 1_000m, Prior(1_000m, first), Prior(1_000m, second));
        Assert.Equal([33_333.33m, 33_333.33m, 33_333.34m], new[] { first, second, last }.Select(item => item.Amounts.Net));
        Assert.Equal([6_666.67m, 6_666.67m, 6_666.66m], new[] { first, second, last }.Select(item => item.Amounts.Vat));
        Assert.True(last.IsLastReturn && !first.IsLastReturn && last.Review.Count == 0);
    }

    [Fact]
    public void Whichever_return_comes_last_takes_the_odd_kurus_and_the_line_closes_exactly()
    {
        // 316,12 on three equal shares: two of 105,37 and one of 105,38, in the order in which the documents count.
        var line = Line(3m, new(316.12m, 0m, 0m));
        var priors = new List<PurchaseSupplierReturnInvoicePrior>();
        foreach (var expected in new[] { 105.37m, 105.37m, 105.38m })
        {
            var result = Calculate(line, 1m, [.. priors]);
            Assert.Equal((0, expected), (result.Review.Count, result.Amounts.Net));
            priors.Insert(0, Prior(1m, result)); // The order in which the earlier ones are read changes nothing.
        }

        Assert.Equal(316.12m, priors.Sum(prior => prior.Amounts.Net));
        // Two shares on the first document leave the same remainder for the last one.
        var pair = Calculate(line, 2m);
        Assert.Equal((210.75m, 105.37m), (pair.Amounts.Net, Calculate(line, 1m, Prior(2m, pair)).Amounts.Net));
    }

    [Fact]
    public void Five_kurus_of_VAT_on_seven_pieces_is_caught_at_the_sixth_return()
    {
        var line = Line(7m, new(700m, 0.05m, 0m));
        var priors = new List<PurchaseSupplierReturnInvoicePrior>();
        for (var step = 1; step <= 5; step++)
        {
            var result = Calculate(line, 1m, [.. priors]);
            Assert.Equal((0, 0.01m), (result.Review.Count, result.Amounts.Vat));
            priors.Add(Prior(1m, result));
        }

        var review = Assert.Single(Calculate(line, 1m, [.. priors]).Review);
        Assert.Equal((PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal, "Vat", 0.05m, 0.05m, 0.01m),
            (review.Reason, review.Component, review.Original, review.Prior, review.Calculated));
        // The last two pieces on one document close the line exactly.
        var together = Calculate(line, 2m, [.. priors]);
        Assert.Empty(together.Review);
        Assert.Equal(new PurchaseInvoiceAmounts(200m, 0m, 0m), together.Amounts);
    }

    [Fact]
    public void Half_a_kurus_rounds_away_from_zero_at_the_invoices_own_scale()
    {
        Assert.Equal(0.13m, Calculate(Line(2m, new(0.25m, 0m, 0m)), 1m).Amounts.Net);
        Assert.Equal(0.125m, PurchaseSupplierReturnInvoiceCalculator.Calculate(Line(2m, new(0.25m, 0m, 0m)), Original(scale: 3), [], 1m).Amounts.Net);
    }

    [Fact]
    public void A_foreign_line_keeps_its_recorded_functional_amounts_and_needs_the_recorded_rate()
    {
        var line = Line(3m, new(100m, 20m, 0m), new(3_512.34m, 702.47m, 0m));
        var first = PurchaseSupplierReturnInvoiceCalculator.Calculate(line, Original(35.1234m), [], 1m);
        var rest = PurchaseSupplierReturnInvoiceCalculator.Calculate(line, Original(35.1234m), [Prior(1m, first)], 2m);
        Assert.Equal(new PurchaseInvoiceAmounts(1_170.78m, 234.16m, 0m), first.FunctionalAmounts);
        Assert.Equal(new PurchaseInvoiceAmounts(2_341.56m, 468.31m, 0m), rest.FunctionalAmounts);
        Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnInvoiceCalculator.Calculate(line, Original(), [], 1m));
    }

    [Fact]
    public void A_free_line_or_more_than_the_line_waits_for_a_review()
    {
        Assert.Contains(Calculate(Line(5m, new(0m, 0m, 0m)), 1m).Review, item => item.Reason == PurchaseSupplierReturnInvoiceReviewReasons.NetNotPositive);
        var line = Line(5m, new(500m, 100m, 0m));
        Assert.Contains(Calculate(line, 3m, new PurchaseSupplierReturnInvoicePrior(3m, new(300m, 60m, 0m), null)).Review,
            item => item.Reason == PurchaseSupplierReturnInvoiceReviewReasons.QuantityExceedsLine);
        Assert.Throws<ArgumentOutOfRangeException>(() => Calculate(line, 0m));
    }

    [Fact]
    public void A_last_return_whose_withholding_would_pass_its_VAT_waits_for_a_review() =>
        Assert.Contains(Calculate(Line(2m, new(100m, 20m, 10m)), 1m, new PurchaseSupplierReturnInvoicePrior(1m, new(50m, 15m, 4m), null)).Review,
            item => item.Reason == PurchaseSupplierReturnInvoiceReviewReasons.WithholdingExceedsVat);

    // 400.000 net and 80.000 VAT for 10.000 kg (40 per kg); 800 kg go back as a quantity return (SAT-D441).
    private static PurchaseSupplierReturnPricedLine QuantityReturn(decimal? orderPrice, PurchaseSupplierReturnQuantityPriceChoice choice,
        decimal ordinary = 0m, params PurchaseSupplierReturnInvoicePrior[] priors) => PurchaseSupplierReturnInvoiceCalculator.Price(
        Line(10_000m, new(400_000m, 80_000m, 0m)), Original(), priors, ordinary == 0m
            ? [new(800m, true, orderPrice)] : [new(800m, true, orderPrice), new(ordinary)], choice);

    [Fact]
    public void An_open_quantity_return_price_shows_both_candidates_and_holds_the_larger_one()
    {
        var open = QuantityReturn(43.75m, PurchaseSupplierReturnQuantityPriceChoices.Current); // 32.000 or 35.000 net.
        Assert.Equal([(PurchaseSupplierReturnQuantityPriceChoices.ByInvoiceLine, 32_000m), (PurchaseSupplierReturnQuantityPriceChoices.BySelectedOrder, 35_000m)],
            open.Calculated.Review.Select(item => (item.Component, item.Calculated)));
        Assert.All(open.Calculated.Review, item => Assert.Equal(PurchaseSupplierReturnInvoiceReviewReasons.QuantityReturnPriceUndecided, item.Reason));
        Assert.Equal(42_000m, open.HoldPayable);
        Assert.Equal(38_400m, QuantityReturn(30m, PurchaseSupplierReturnQuantityPriceChoices.Current).HoldPayable);
        var unknown = QuantityReturn(null, PurchaseSupplierReturnQuantityPriceChoices.Current);
        Assert.Equal((1, null), (unknown.Calculated.Review.Count, unknown.HoldPayable));
    }

    [Theory]
    [InlineData(PurchaseSupplierReturnQuantityPriceChoice.AwaitDecision)]
    [InlineData(PurchaseSupplierReturnQuantityPriceChoice.OriginalInvoiceLine)]
    [InlineData(PurchaseSupplierReturnQuantityPriceChoice.SelectedOrderNetPrice)]
    public void Equal_prices_never_wait_for_the_decision(PurchaseSupplierReturnQuantityPriceChoice choice)
    {
        var result = QuantityReturn(40m, choice);
        Assert.Empty(result.Calculated.Review);
        Assert.Equal((PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, new PurchaseInvoiceAmounts(32_000m, 6_400m, 0m), 38_400m),
            (result.Basis, result.Calculated.Amounts, result.HoldPayable));
    }

    [Fact]
    public void The_one_choice_switches_the_price_of_the_quantity_return_only()
    {
        var byInvoice = QuantityReturn(43.75m, PurchaseSupplierReturnQuantityPriceChoice.OriginalInvoiceLine);
        Assert.Equal((0, 38_400m), (byInvoice.Calculated.Review.Count, byInvoice.Calculated.Amounts.Payable));
        var byOrder = QuantityReturn(43.75m, PurchaseSupplierReturnQuantityPriceChoice.SelectedOrderNetPrice, ordinary: 1_000m);
        Assert.Empty(byOrder.Calculated.Review);
        Assert.Equal((PurchaseSupplierReturnInvoicePriceBasis.SelectedOrderNetPrice, new PurchaseInvoiceAmounts(75_000m, 15_000m, 0m), 90_000m),
            (byOrder.Basis, byOrder.Calculated.Amounts, byOrder.HoldPayable)); // 35.000 + 40.000
        // The original line still bounds it: 370.000 already returned leaves 30.000, not 35.000.
        var tooMuch = QuantityReturn(43.75m, PurchaseSupplierReturnQuantityPriceChoice.SelectedOrderNetPrice, 0m, new PurchaseSupplierReturnInvoicePrior(9_000m, new(370_000m, 74_000m, 0m), null));
        Assert.Contains(tooMuch.Calculated.Review, item => item is { Reason: PurchaseSupplierReturnInvoiceReviewReasons.ComponentExceedsOriginal, Component: "Net" });
    }
}
