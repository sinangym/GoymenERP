using System.Globalization;
using System.Numerics;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>Lossless raw JSON-number quantity, not money. The published unit profile validates the actual scale later.
/// Decimal.TryParse alone may round an oversized mantissa, so compare its exact native ratio with the original digits.</summary>
public static class AccountingFiscalQuantityTextV1
{
    public static bool TryRead(string? raw, out decimal quantity)
    {
        quantity = 0;
        if (string.IsNullOrEmpty(raw)) return false;
        var dot = raw.IndexOf('.');
        var integer = dot < 0 ? raw : raw[..dot];
        var fraction = dot < 0 ? "" : raw[(dot + 1)..];
        if (integer.Length is < 1 or > 29 || integer.Length > 1 && integer[0] == '0'
            || !integer.All(char.IsAsciiDigit) || dot >= 0 && fraction.Length == 0
            || fraction.Length > UnitProfileInputLimitsV1.MaximumScale || !fraction.All(char.IsAsciiDigit)
            || !decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0) return false;
        var numerator = BigInteger.Parse(integer + fraction, NumberStyles.None, CultureInfo.InvariantCulture);
        var denominator = BigInteger.Pow(10, fraction.Length);
        if (!AccountingInventoryCostAmountsV1.TryRead(AccountingInventoryCostAmountsV1.FromDecimal(parsed), out var nativeN, out var nativeD)
            || nativeN * denominator != numerator * nativeD) return false;
        quantity = parsed; return true;
    }
}
