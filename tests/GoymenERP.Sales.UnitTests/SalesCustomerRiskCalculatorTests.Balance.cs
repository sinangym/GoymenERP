using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D492 golden (SAT-D488–SAT-D491, SAT-D494, SAT-D47, S19): the risk's balance component = open receivables − received
/// advances/unallocated payments − open supplier invoices, every amount in TL at the check day's rate, floored at 0 BEFORE the
/// shipped, remainder and this-order stages are added. SENTETIK amounts; rates are test values, never real TCMB figures.
/// </summary>
public sealed partial class SalesCustomerRiskCalculatorBalanceTests
{
    private static readonly Guid Try = Guid.Parse("c0000000-0000-4000-8000-000000000001");
    private static readonly Guid Usd = Guid.Parse("c0000000-0000-4000-8000-000000000002");
    private static readonly Guid Eur = Guid.Parse("c0000000-0000-4000-8000-000000000003");
    private const int Scale = 2;
    private static readonly SalesRiskCurrency Local = new(Try, Scale);

    private static SalesRiskInput In(params (Guid Currency, decimal Amount)[] amounts) =>
        SalesRiskInput.Available([.. amounts.Select(amount => new SalesRiskAmount(amount.Currency, amount.Amount))], SalesRiskTaxBasis.IncludingTax);

    private static SalesRiskInput Tl(params decimal[] amounts) => In([.. amounts.Select(amount => (Try, amount))]);

    private static SalesRiskInput Limit(decimal amount, Guid? currency = null) =>
        SalesRiskInput.Available([new SalesRiskAmount(currency ?? Try, amount)], null);

    private static SalesRiskExchangeRates Rates(params (Guid Currency, decimal Rate)[] rates) =>
        new(Try, rates.ToDictionary(rate => rate.Currency, rate => ExchangeRate.Of(rate.Currency, Try, rate.Rate)));

    [Fact]
    public void Golden_1_a_negative_balance_counts_as_zero_and_the_open_order_remainder_is_added_on_top()
    {
        // Receivables 10 000 TL; a received advance 4 000 TL and an open supplier invoice 9 000 TL → balance −3 000 → 0.
        // The approved, unshipped remainder 2 500 and this order 1 000 are added after the floor: 3 500, not 500.
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(10000m), Tl(), Tl(2500m), Tl(1000m), Limit(3500m),
            balanceDeductions: Tl(4000m, 9000m));

        Assert.Equal(SalesRiskOutcome.Within, evaluation.Outcome);
        Assert.Equal((2500m, 3500m), (evaluation.InLimitCurrency!.GrossRisk!.Value.Amount, evaluation.InLimitCurrency.GrossRiskWithThisOrder!.Value.Amount));
        // One kuruş more on the order is over: the debt we owe opens no room above the limit (SAT-D489).
        Assert.Equal(SalesRiskOutcome.Over, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(10000m), Tl(), Tl(2500m), Tl(1000.01m),
            Limit(3500m), balanceDeductions: Tl(4000m, 9000m)).Outcome);
    }

    [Fact]
    public void Golden_2_a_negative_balance_counts_as_zero_and_shipped_not_invoiced_is_added_on_top()
    {
        // Receivables 1 000 TL − supplier invoice 1 500 TL → −500 → 0; shipped-not-invoiced 800 is not netted against it.
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(1000m), Tl(800m), Tl(), Tl(), Limit(800m),
            balanceDeductions: Tl(1500m));

        Assert.Equal((SalesRiskOutcome.Within, 800m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRiskWithThisOrder!.Value.Amount));
    }

    [Fact]
    public void Golden_3_currencies_are_netted_in_TL_at_the_check_days_rate_each_amount_rounded_to_kurus_on_its_own()
    {
        // Receivables 1 000 USD + 5 000 TL; a USD advance 100 and a EUR supplier invoice 50.
        // USD 41.6543: 1 000 USD = 41 654.30 TL, 100 USD = 4 165.43 TL; EUR 48.3: 50 EUR = 2 415.00 TL.
        // Balance = 41 654.30 + 5 000 − 4 165.43 − 2 415.00 = 40 073.87 TL.
        var rates = Rates((Usd, 41.6543m), (Eur, 48.3m));
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, In((Usd, 1000m), (Try, 5000m)), Tl(), Tl(), Tl(),
            Limit(40073.87m), rates, In((Usd, 100m), (Eur, 50m)));

        Assert.Equal((SalesRiskOutcome.Within, 40073.87m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount));
        Assert.Empty(evaluation.Reasons);
    }

    [Fact]
    public void Golden_4_a_foreign_limit_takes_the_floored_TL_balance_converted_once()
    {
        // Limit in USD at 40: receivables 10 000 TL + 100 USD (4 000 TL) − advance 2 000 TL = 12 000 TL → 300.00 USD.
        var rates = Rates((Usd, 40m));
        var usdLimit = new SalesRiskCurrency(Usd, Scale);
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, usdLimit, In((Try, 10000m), (Usd, 100m)), Tl(), Tl(), Tl(),
            Limit(300m, Usd), rates, Tl(2000m));

        Assert.Equal((SalesRiskOutcome.Within, 300m, Usd), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount,
            evaluation.InLimitCurrency.GrossRisk.Value.CurrencyId));
        Assert.Equal(12000m, evaluation.InLocalCurrency!.GrossRisk!.Value.Amount);

        // All in the limit's currency: netted there without a round trip (200 − 250 → 0 USD), plus a 10 USD order.
        var same = SalesCustomerRiskCalculator.Evaluate(Local, usdLimit, In((Usd, 200m)), In(), In(), In((Usd, 10m)), Limit(10m, Usd),
            Rates(), In((Usd, 250m)));
        Assert.Equal((SalesRiskOutcome.Within, 10m), (same.Outcome, same.InLimitCurrency!.GrossRiskWithThisOrder!.Value.Amount));
    }

    [Fact]
    public void Golden_6_an_uncollected_cheque_is_never_netted_and_is_added_after_the_floor()
    {
        // SINAN-CEVAP 7545199574 §3: 100 receivable of which 40 is covered by an uncollected cheque, 80 supplier debt:
        // balance 60 − 80 = −20 → 0; documentary risk 40 added after the floor → 40 (not 20, and not 100 − 80 = 20).
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(40m),
            balanceDeductions: Tl(80m), documentaryRisk: Tl(40m));
        Assert.Equal((SalesRiskOutcome.Within, 40m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount));
        // Without supplier debt the cheque is counted once: 60 + 40 = 100.
        Assert.Equal(100m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(), documentaryRisk: Tl(40m)).InLimitCurrency!.GrossRisk!.Value.Amount);
        // An unreadable instrument figure is unavailable, never zero.
        var broken = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(), documentaryRisk: SalesRiskInput.Unavailable("finance_open_item_unreadable"));
        Assert.Equal(SalesRiskOutcome.Unavailable, broken.Outcome);
        Assert.Contains(new SalesRiskReason(SalesRiskComponents.DocumentaryRisk, "finance_open_item_unreadable"), broken.Reasons);
    }

    [Fact]
    public void Golden_7_a_bounced_cheque_is_never_netted_and_is_added_after_the_floor()
    {
        // SINAN-CEVAP 7551598203: a bounced (or protested) cheque's 50 stays an open receivable but is documentary risk like an
        // uncollected one; with 80 supplier debt: balance 50 − 50 − 80 → 0, plus 50 → risk 50 (not 0).
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(50m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(80m), documentaryRisk: Tl(50m));
        Assert.Equal((SalesRiskOutcome.Within, 50m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount));
    }

    [Fact]
    public void Golden_8_an_opening_or_endorsed_cheque_is_only_added_never_taken_out_of_the_balance()
    {
        // P2-f3 (SINAN-CEVAP 7545199574 §1, 7555933914 items 2 and 5): the receivable of an opening or endorsed cheque is
        // already closed, so the cheque is added after the floor but not taken out of the balance. Opening cheque 40, no open
        // receivable, supplier debt 80: balance 0 − 80 → 0, risk 0 + 40 = 40.
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(80m), documentaryRisk: Tl(40m), documentaryRiskCovering: Tl());
        Assert.Equal((SalesRiskOutcome.Within, 40m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount));
        // Mixed: a normal uncollected cheque 30 (covers an open receivable of 30) and an opening cheque 40, receivable 100, no
        // deduction: balance 100 − 30 = 70, plus all cheques 70 → 140.
        Assert.Equal(140m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(), documentaryRisk: Tl(70m), documentaryRiskCovering: Tl(30m)).InLimitCurrency!.GrossRisk!.Value.Amount);
        // Null covering keeps the pre-P2-f meaning (all of it covers an open receivable): golden 6 unchanged, 40.
        Assert.Equal(40m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(80m), documentaryRisk: Tl(40m)).InLimitCurrency!.GrossRisk!.Value.Amount);
    }

    [Fact]
    public void Golden_10_an_endorsed_cheque_as_Finance_answers_it_closes_the_receivable_and_stays_in_the_risk()
    {
        // P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2), in the shape Finance's port answers: the invoice installment of 40
        // is still an open item (gross receivable 40), the endorsement closed it as customer credit (a deduction of 40 like
        // an unallocated collection), the endorsed cheque is documentary risk 40 and covers nothing (covering 0). With the
        // supplier debt 80: balance 40 − 40 − 80 → 0, risk 0 + 40 = 40.
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(40m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(40m, 80m), documentaryRisk: Tl(40m), documentaryRiskCovering: Tl());
        Assert.Equal((SalesRiskOutcome.Within, 40m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount));
        // Without supplier debt it is still 40 (counted once), never 80: balance 40 − 40 = 0, plus 40.
        Assert.Equal(40m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(40m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(40m), documentaryRisk: Tl(40m), documentaryRiskCovering: Tl()).InLimitCurrency!.GrossRisk!.Value.Amount);
        // The endorsed cheque came back unpaid: the credit is gone, the cheque covers the re-opened receivable — 40 − 40 → 0,
        // plus 40 → 40 (golden 7's shape).
        Assert.Equal(40m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(40m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(80m), documentaryRisk: Tl(40m), documentaryRiskCovering: Tl(40m)).InLimitCurrency!.GrossRisk!.Value.Amount);
    }

    [Fact]
    public void Golden_11_supplier_debt_closed_by_a_given_or_endorsed_cheque_is_not_deducted_in_a_dual_role_party()
    {
        // SINAN-CEVAP 7568133617 item 3 (SAT-D492 deducts only OPEN supplier debt), in the shape Finance's port answers.
        // Dual-role account: receivable 40, supplier invoice 80. Before the decision the 80 was deducted: 40 − 80 → 0.
        Assert.Equal(0m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(40m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(80m), documentaryRisk: Tl(), documentaryRiskCovering: Tl()).InLimitCurrency!.GrossRisk!.Value.Amount);
        // An own cheque of 80 given to that supplier closed the debt: Finance deducts 0 → risk 40.
        var given = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(40m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(0m), documentaryRisk: Tl(), documentaryRiskCovering: Tl());
        Assert.Equal((SalesRiskOutcome.Within, 40m), (given.Outcome, given.InLimitCurrency!.GrossRisk!.Value.Amount));
        // Endorsement variant: another customer's cheque of 80 endorsed to this account closed the supplier debt the same way;
        // the endorsed cheque is that OTHER customer's documentary risk, not this one's → risk 40.
        Assert.Equal(40m, SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(40m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(0m), documentaryRisk: Tl(), documentaryRiskCovering: Tl()).InLimitCurrency!.GrossRisk!.Value.Amount);
    }

    [Fact]
    public void Golden_9_a_covering_part_larger_than_the_documentary_risk_or_unanswered_makes_the_check_unavailable()
    {
        var tooLarge = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(), documentaryRisk: Tl(40m), documentaryRiskCovering: Tl(41m));
        Assert.Equal(SalesRiskOutcome.Unavailable, tooLarge.Outcome);
        Assert.Contains(new SalesRiskReason(SalesRiskComponents.DocumentaryRisk, SalesRiskReasonCodes.AmountInvalid), tooLarge.Reasons);
        var unanswered = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
            balanceDeductions: Tl(), documentaryRisk: Tl(40m),
            documentaryRiskCovering: SalesRiskInput.Unavailable("finance_open_item_unreadable"));
        Assert.Equal(SalesRiskOutcome.Unavailable, unanswered.Outcome);
    }

    [Fact]
    public void Golden_5_a_foreign_limit_never_rounds_the_intermediate_TL_values()
    {
        // Review A P1-1 (SAT-D206): USD limit at 40, EUR at 40.0199. 10 EUR = 400.199 TL exactly → 10.004975 USD → 10.00 USD,
        // never 400.20 TL → 10.005 → 10.01 USD. With a 0.01 EUR deduction: 399.798801 TL → 9.99497... → 9.99 USD.
        var rates = Rates((Usd, 40m), (Eur, 40.0199m));
        var usdLimit = new SalesRiskCurrency(Usd, Scale);
        var plain = SalesCustomerRiskCalculator.Evaluate(Local, usdLimit, In((Eur, 10m)), In(), In(), In(), Limit(10m, Usd), rates, In());
        Assert.Equal((SalesRiskOutcome.Within, 10.00m), (plain.Outcome, plain.InLimitCurrency!.GrossRisk!.Value.Amount));
        var netted = SalesCustomerRiskCalculator.Evaluate(Local, usdLimit, In((Eur, 10m)), In(), In(), In(), Limit(10m, Usd), rates,
            In((Eur, 0.01m)));
        Assert.Equal(9.99m, netted.InLimitCurrency!.GrossRisk!.Value.Amount);
        // A deduction rate missing names the deductions' part.
        var missing = SalesCustomerRiskCalculator.Evaluate(Local, usdLimit, In((Eur, 10m)), In(), In(), In(), Limit(10m, Usd),
            Rates((Usd, 40m), (Eur, 40m)), In((Try, 1m), ((Guid)Guid.Parse("c0000000-0000-4000-8000-000000000009"), 1m)));
        Assert.Contains(new SalesRiskReason(SalesRiskComponents.BalanceDeductions, SalesRiskReasonCodes.ExchangeRateUnavailable),
            missing.Reasons);
    }

    [Fact]
    public void No_rate_or_no_TL_scale_makes_the_balance_unavailable_never_netted_per_currency()
    {
        var noRate = SalesCustomerRiskCalculator.Evaluate(Local, Local, In((Usd, 100m)), Tl(), Tl(), Tl(), Limit(1000000m), Rates(),
            Tl(10m));
        Assert.Equal(SalesRiskOutcome.Unavailable, noRate.Outcome);
        Assert.Contains(new SalesRiskReason(SalesRiskComponents.OpenReceivables, SalesRiskReasonCodes.ExchangeRateUnavailable), noRate.Reasons);

        var usdLimit = new SalesRiskCurrency(Usd, Scale);
        var noLocal = SalesCustomerRiskCalculator.Evaluate(null, usdLimit, In((Usd, 100m)), In(), In(), In(), Limit(1000m, Usd),
            Rates((Usd, 40m)), Tl(10m));
        Assert.Equal(SalesRiskOutcome.Unavailable, noLocal.Outcome);
        Assert.Contains(new SalesRiskReason(SalesRiskComponents.OpenReceivables, SalesRiskReasonCodes.LocalCurrencyUnavailable),
            noLocal.Reasons);
    }

    [Fact]
    public void Deductions_that_did_not_answer_or_are_malformed_are_unavailable_never_zero()
    {
        foreach (var (deductions, code) in new[]
                 {
                     (SalesRiskInput.Unavailable("finance_open_item_unreadable"), "finance_open_item_unreadable"),
                     (SalesRiskInput.NoSource("no_source"), "no_source"),
                     (Tl(-1m), SalesRiskReasonCodes.AmountInvalid),
                 })
        {
            var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(100m), Tl(), Tl(), Tl(), Limit(1000m),
                balanceDeductions: deductions);
            Assert.Equal(SalesRiskOutcome.Unavailable, evaluation.Outcome);
            Assert.Contains(new SalesRiskReason(SalesRiskComponents.BalanceDeductions, code), evaluation.Reasons);
            Assert.Null(evaluation.InLimitCurrency!.GrossRisk);
        }
    }

    [Fact]
    public void Without_deductions_the_receivables_are_taken_as_answered()
    {
        var evaluation = SalesCustomerRiskCalculator.Evaluate(Local, Local, Tl(700m), Tl(), Tl(), Tl(), Limit(700m));
        Assert.Equal((SalesRiskOutcome.Within, 700m), (evaluation.Outcome, evaluation.InLimitCurrency!.GrossRisk!.Value.Amount));
    }
}
