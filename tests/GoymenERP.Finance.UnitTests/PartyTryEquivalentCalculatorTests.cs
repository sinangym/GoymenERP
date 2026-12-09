using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-A golden (FNS-D163, FNS-D164, FNS-D160): the informational TL total of a party account's per-currency nets. Each
/// non-TRY line is net × the day's TCMB forex selling rate, rounded to kuruş half away from zero on its own; the rounded
/// lines are then added. A missing rate gives no total at all. SENTETIK currencies and rates only.
/// </summary>
public sealed class PartyTryEquivalentCalculatorTests
{
    private static readonly Guid Try = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Usd = Guid.Parse("23232323-2323-4232-8232-232323232323");
    private static readonly Guid Eur = Guid.Parse("24242424-2424-4242-8242-242424242424");
    private static readonly DateOnly Day = new(2026, 12, 9);

    public static TheoryData<string, string, string> SingleUsdLines => new()
    {
        // net USD, rate, TL line — ,005 and above goes up; below stays (FNS-D164 / SAT-D11 AwayFromZero).
        { "100", "34.5678", "3456.78" },
        { "1", "2.345", "2.35" },
        { "1", "2.3449", "2.34" },
        { "-1", "2.345", "-2.35" },
        { "-1", "2.3449", "-2.34" },
        { "0.01", "0.5", "0.01" },
        { "0.01", "0.4999", "0.00" },
        { "1250.75", "35.1234567891", "43930.66" },
    };

    [Theory]
    [MemberData(nameof(SingleUsdLines))]
    public void A_foreign_line_is_net_times_the_selling_rate_rounded_to_kurus_half_away_from_zero(string net, string rate,
        string expected)
    {
        var total = PartyTryEquivalentCalculatorV1.SignedTotal([new PartyCurrencyNetV1(Usd, decimal.Parse(net,
            System.Globalization.CultureInfo.InvariantCulture))], Try, Rates((Usd, rate)));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), total);
    }

    [Fact]
    public void Each_line_is_rounded_on_its_own_before_the_lines_are_added()
    {
        // 1 USD × 0.005 = 0.005 → 0.01 and 1 EUR × 0.005 = 0.005 → 0.01: the total is 0.02, not round(0.010) = 0.01.
        var total = PartyTryEquivalentCalculatorV1.SignedTotal(
            [new PartyCurrencyNetV1(Usd, 1m), new PartyCurrencyNetV1(Eur, 1m)], Try, Rates((Usd, "0.005"), (Eur, "0.005")));

        Assert.Equal(0.02m, total);
    }

    [Fact]
    public void A_debit_and_a_credit_line_offset_and_a_try_line_is_taken_as_it_is()
    {
        // TRY +1000.10 (debit), USD −20 × 34.5 = −690.00 (credit), EUR +3 × 37.12345 = 111.37035 → 111.37.
        var total = PartyTryEquivalentCalculatorV1.SignedTotal(
            [new PartyCurrencyNetV1(Try, 1000.10m), new PartyCurrencyNetV1(Usd, -20m), new PartyCurrencyNetV1(Eur, 3m)],
            Try, Rates((Usd, "34.5"), (Eur, "37.12345")));

        Assert.Equal(421.47m, total);
    }

    [Fact]
    public void A_missing_or_non_positive_rate_gives_no_total_but_a_zero_net_needs_no_rate()
    {
        Assert.Null(PartyTryEquivalentCalculatorV1.SignedTotal(
            [new PartyCurrencyNetV1(Try, 10m), new PartyCurrencyNetV1(Usd, 1m)], Try, Rates()));
        Assert.Null(PartyTryEquivalentCalculatorV1.SignedTotal(
            [new PartyCurrencyNetV1(Usd, 1m)], Try, Rates((Usd, "0"))));
        Assert.Equal(10m, PartyTryEquivalentCalculatorV1.SignedTotal(
            [new PartyCurrencyNetV1(Try, 10m), new PartyCurrencyNetV1(Usd, 0m)], Try, Rates()));
        Assert.Equal(0m, PartyTryEquivalentCalculatorV1.SignedTotal([], Try, Rates()));
    }

    [Fact]
    public void An_overflowing_product_gives_no_total()
    {
        Assert.Null(PartyTryEquivalentCalculatorV1.SignedTotal(
            [new PartyCurrencyNetV1(Usd, decimal.MaxValue)], Try, Rates((Usd, "2"))));
    }

    [Fact]
    public void The_wire_total_carries_the_side_and_a_non_negative_amount_with_two_decimals()
    {
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, Day, PartyLedgerBalanceSide.Debit,
            new MoneyText("421.47", Try)), PartyTryEquivalentCalculatorV1.Calculated(421.47m, Day, Try));
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, Day, PartyLedgerBalanceSide.Credit,
            new MoneyText("690.00", Try)), PartyTryEquivalentCalculatorV1.Calculated(-690m, Day, Try));
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, Day, PartyLedgerBalanceSide.Zero,
            new MoneyText("0.00", Try)), PartyTryEquivalentCalculatorV1.Calculated(0m, Day, Try));
    }

    private static Dictionary<Guid, decimal> Rates(params (Guid Currency, string Rate)[] rates) =>
        rates.ToDictionary(rate => rate.Currency,
            rate => decimal.Parse(rate.Rate, System.Globalization.CultureInfo.InvariantCulture));
}
