namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// The TRY side of a cross-currency allocation (FX-D, FNS-D159): the TRY the foreign amount is worth at the day's rate,
/// the TRY of the item it closes, and the rounding difference between them (zero unless the closing rule applies).
/// </summary>
public sealed record CrossCurrencySettlementFiguresV1(decimal TryAmount, decimal ClosedTryAmount, decimal RoundingDifference);

/// <summary>
/// FX-D (FNS-D159, FNS-D164; SINAN-CEVAP Issue #1189 "Yuvarlama farkı kur farkına"): the one calculator of the TRY side.
/// <list type="bullet">
/// <item>TRY amount = foreign amount × the day's TCMB forex selling rate, rounded to kuruş, midpoint away from zero.</item>
/// <item>A foreign source settling a TRY item closes the item when what remains after it is more than zero and less than
/// the TRY value of one hundredth of the foreign currency at that rate (no fixed tolerance: the limit follows the rate).
/// The remainder is then a rounding difference, recorded with the realized exchange differences.</item>
/// </list>
/// Null when the rate or the amount is not positive or a product does not fit.
/// </summary>
public static class CrossCurrencySettlementCalculatorV1
{
    /// <summary>The smallest foreign amount a caller can name: one hundredth of the currency.</summary>
    public const decimal ForeignMinorUnit = 0.01m;

    public static decimal? TryAmount(decimal foreignAmount, decimal rate)
    {
        if (foreignAmount <= 0m || rate <= 0m)
        {
            return null;
        }

        try
        {
            return RealizedExchangeDifferenceCalculatorV1.Round(foreignAmount * rate);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>A foreign source settling a TRY item whose reachable remainder is <paramref name="tryOutstanding"/>.</summary>
    public static CrossCurrencySettlementFiguresV1? SettleTryItem(decimal foreignAmount, decimal rate, decimal tryOutstanding)
    {
        if (TryAmount(foreignAmount, rate) is not { } tryAmount || tryOutstanding < 0m)
        {
            return null;
        }

        var remainder = tryOutstanding - tryAmount;
        decimal limit;
        try
        {
            limit = ForeignMinorUnit * rate;
        }
        catch (OverflowException)
        {
            return null;
        }

        return remainder > 0m && remainder < limit
            ? new CrossCurrencySettlementFiguresV1(tryAmount, tryOutstanding, remainder)
            : new CrossCurrencySettlementFiguresV1(tryAmount, tryAmount, 0m);
    }
}
