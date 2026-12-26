using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>AG-029 (FNS-D163/D164/D189/D205): the statement's informational TL equivalents (SENTETIK story and rates).</summary>
public sealed partial class PartyLedgerServiceTests
{
    private static readonly DateOnly RateDay = new(2026, 9, 30);

    [Fact]
    public async Task AG029_each_row_gets_its_own_rounded_TL_at_the_chosen_days_rate_and_the_block_sums_those_rows()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();
        var rates = new Rates(Currency, new() { [(RateDay, Usd)] = 40.0000m });

        PartyLedgerView ledger;
        await using (var reader = run.Ledger("reader", Company, rates: rates))
            ledger = (await reader.Service.ReadAuthorizedAsync(reader.Context, Request() with { RateDay = RateDay },
                CancellationToken.None)).Ledger!;

        var usd = ledger.Currencies.Single(block => block.CurrencyId == Usd);
        Assert.Equal(["3020.00"], usd.Entries.Select(entry => entry.TryAmount));
        Assert.Equal(new PartyLedgerCurrencyTryV1(PartyTryEquivalentState.Calculated, RateDay, "40.0000", "0", "3020.00", null,
            new PartyLedgerTryBalanceV1(PartyLedgerBalanceSide.Credit, "3020.00")), usd.TryEquivalent);
        // The balance itself stays in USD: the TL figure never enters it.
        Assert.Equal("75.5", usd.ClosingBalance.Amount.Money!.Amount);
        Assert.Equal([(RateDay, Usd)], rates.Asked);

        // The company's own currency is its own TL equivalent: the rows' amounts, no rate.
        var local = ledger.Currencies.Single(block => block.CurrencyId == Currency);
        Assert.All(local.Entries, entry => Assert.Equal(entry.Amount.Money!.Amount, entry.TryAmount));
        Assert.Equal((PartyTryEquivalentState.Calculated, (string?)null), (local.TryEquivalent!.State, local.TryEquivalent.Rate));
        Assert.True(FinanceExactDecimalText.Equal(local.DebitTotal.Money!.Amount, local.TryEquivalent.DebitTotal!));
        Assert.True(FinanceExactDecimalText.Equal(local.CreditTotal.Money!.Amount, local.TryEquivalent.CreditTotal!));
    }

    [Fact]
    public async Task AG029_a_missing_rate_says_kur_yok_for_the_whole_block_and_hidden_amounts_hide_their_TL()
    {
        await using var run = new Run();
        await run.SeedStoryAsync();

        await using (var reader = run.Ledger("reader", Company, rates: new Rates(Currency, [])))
        {
            var ledger = (await reader.Service.ReadAuthorizedAsync(reader.Context, Request() with { RateDay = RateDay },
                CancellationToken.None)).Ledger!;
            var usd = ledger.Currencies.Single(block => block.CurrencyId == Usd);
            Assert.Equal(new PartyLedgerCurrencyTryV1(PartyTryEquivalentState.Unavailable, RateDay, null, null, null, null, null),
                usd.TryEquivalent);
            Assert.All(usd.Entries, entry => Assert.Null(entry.TryAmount));
        }

        await using (var blind = run.Ledger("blind", Company, new DenyAmount(), new Rates(Currency, new() { [(RateDay, Usd)] = 40m })))
        {
            var ledger = (await blind.Service.ReadAuthorizedAsync(blind.Context, Request() with { RateDay = RateDay },
                CancellationToken.None)).Ledger!;
            Assert.All(ledger.Currencies, block =>
            {
                Assert.Equal(PartyTryEquivalentState.Withheld, block.TryEquivalent!.State);
                Assert.All(block.Entries, entry => Assert.Null(entry.TryAmount));
            });
        }
    }

    [Theory]
    // The proje example (FNS-D164): 100.00 + 50.25 USD at 40.0000 → 4,000.00 + 2,010.00 = 6,010.00.
    [InlineData("100.00", "4000.00")]
    [InlineData("50.25", "2010.00")]
    [InlineData("0.01", "0.40")]
    [InlineData("0.0125", "0.50")]
    public void AG029_the_row_TL_is_the_one_calculators_kurus_half_up_value(string amount, string tl) =>
        Assert.Equal(tl, FinanceFunctionalAmountCalculator.TlValue(amount, "40.0000"));

    private sealed class Rates(Guid local, Dictionary<(DateOnly, Guid), decimal> rates) : IFinanceTryRateSourceV1
    {
        public List<(DateOnly, Guid)> Asked { get; } = [];
        public Guid TryCurrencyId => local;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            return Task.FromResult(rates.TryGetValue((rateDay, currencyId), out var rate)
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, rate)
                : FinanceTryRateAnswerV1.None);
        }
    }
}
