using System.Globalization;
using System.Numerics;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The one backend calculator of a foreign-currency amount's TL value (YOL-D105: amount × the item's own invoice rate;
/// FNS-D164: each item on its own, rounded to kuruş, 2 decimals, half up, ,005 and above up, as SAT-D11's AwayFromZero).
/// Exact: the inputs are exact positive decimal text and the product is computed in integers, never in binary or decimal
/// floating point, so no size overflows and nothing is rounded before the one final rounding.
/// </summary>
internal static class FinanceFunctionalAmountCalculator
{
    internal const int KurusScale = 2;

    /// <summary>The TL value of <paramref name="amount"/> at <paramref name="rate"/>, or null when either is not exact positive text.</summary>
    public static string? TlValue(string amount, string rate)
    {
        if (!FinanceExactDecimalText.TryParsePositive(amount, out var a) || !FinanceExactDecimalText.TryParsePositive(rate, out var r))
            return null;
        var product = a.Unscaled * r.Unscaled;
        var scale = a.Scale + r.Scale;
        BigInteger rounded;
        if (scale <= KurusScale)
            rounded = product * BigInteger.Pow(10, KurusScale - scale);
        else
        {
            var divisor = BigInteger.Pow(10, scale - KurusScale);
            var quotient = BigInteger.DivRem(product, divisor, out var remainder);
            rounded = remainder * 2 >= divisor ? quotient + 1 : quotient;
        }

        var digits = rounded.ToString(CultureInfo.InvariantCulture).PadLeft(KurusScale + 1, '0');
        return digits.Insert(digits.Length - KurusScale, ".");
    }
}
