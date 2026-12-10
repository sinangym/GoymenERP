using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>The two sides of a cross-currency allocation: the source side and the open item side.</summary>
/// <remarks>
/// <c>RoundingDifference</c> is set only when a foreign source closes a TRY item under the closing rule (SINAN-CEVAP Issue
/// #1189); <c>SettledTry</c> is then the TRY the foreign amount is worth and <c>ItemAmount</c> the item remainder closed.
/// </remarks>
internal sealed record FinanceCrossCurrencyPlan(
    Guid ItemCurrencyId,
    string SourceAmount,
    string ItemAmount,
    string ExchangeRate,
    DateOnly RateDay,
    string? SettledTry = null,
    string? RoundingDifference = null);

/// <summary>
/// FX-D (FNS-D159, FNS-D160, FNS-D164, DEC-FIN-010): a TRY receipt or payment (P2-f1d, SINAN-CEVAP 7578572430 item 1: or an
/// endorsed customer instrument, at the endorsement day's rate) may settle a foreign open item and a
/// foreign one a TRY item, without an exchange record first. The caller names the foreign side's amount; the TRY side is
/// that amount at the source day's TCMB forex selling rate (the Settings rate record of that day; DEC-FIN-010 rate day)
/// rounded to kuruş, half away from zero, the same rule as every TL figure (FNS-D164). No foreign amount is ever rounded.
/// <list type="bullet">
/// <item>A missing rate refuses the allocation: the TRY side cannot be known without it.</item>
/// <item>Two foreign currencies (for example a USD item and a EUR receipt) are outside FNS-D159 and refused.</item>
/// <item>A TRY side that would need more decimal places than its stored balance refuses (FNS-D16 scale rule).</item>
/// <item>A foreign source closes a TRY item whose remainder after it is below one hundredth of the foreign currency at
/// the rate; the remainder is a rounding difference (SINAN-CEVAP Issue #1189, <see cref="CrossCurrencySettlementCalculatorV1"/>).</item>
/// </list>
/// </summary>
internal static class FinanceCrossCurrencyAllocation
{
    internal const string UnsupportedCode = "finance_allocation_cross_currency_unsupported";
    internal const string AmountCurrencyCode = "finance_allocation_amount_currency_invalid";
    internal const string RateUnavailableCode = "finance_allocation_rate_unavailable";

    /// <summary>A TRY figure as canonical exact text without trailing zeros, so a whole amount keeps scale 0.</summary>
    private static string Text(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A TRY figure of a realized exchange difference row: two decimals, like every TL figure there.</summary>
    private static string RealizedExchangeText(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Null for a same-currency allocation (whose amount currency, when named, must be that currency).</summary>
    public static async Task<FinanceCrossCurrencyPlan?> PlanAsync(IFinanceTryRateSourceV1? rates, Guid sourceCurrencyId,
        Guid itemCurrencyId, Guid? amountCurrencyId, string amount, DateOnly rateDay, string itemAvailable,
        CancellationToken cancellationToken)
    {
        if (sourceCurrencyId == itemCurrencyId)
        {
            if (amountCurrencyId is { } named && named != sourceCurrencyId)
            {
                throw new FinanceAllocationPolicyException("amountCurrencyId", AmountCurrencyCode);
            }

            return null;
        }

        if (rates is null)
        {
            throw new FinanceAllocationPolicyException("amountCurrencyId", RateUnavailableCode);
        }

        var tryCurrencyId = rates.TryCurrencyId;
        if (sourceCurrencyId != tryCurrencyId && itemCurrencyId != tryCurrencyId)
        {
            throw new FinanceAllocationPolicyException("openItemId", UnsupportedCode);
        }

        var foreignCurrencyId = sourceCurrencyId == tryCurrencyId ? itemCurrencyId : sourceCurrencyId;
        if (amountCurrencyId != foreignCurrencyId)
        {
            throw new FinanceAllocationPolicyException("amountCurrencyId", AmountCurrencyCode);
        }

        if (!FinanceExactDecimalText.TryParsePositive(amount, out _)
            || !decimal.TryParse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var foreign))
        {
            throw new FinanceAllocationPolicyException("amount", "finance_allocation_amount_invalid");
        }

        if (await FinanceRealizedExchangeDifferences.RateAsync(rates, rateDay, foreignCurrencyId, cancellationToken)
            is not { } rate)
        {
            throw new FinanceAllocationPolicyException("amountCurrencyId", RateUnavailableCode);
        }

        var sourceIsTry = sourceCurrencyId == tryCurrencyId;
        var rateText = rate.ToString(CultureInfo.InvariantCulture);
        if (sourceIsTry)
        {
            var tryAmount = CrossCurrencySettlementCalculatorV1.TryAmount(foreign, rate)
                ?? throw new FinanceAllocationPolicyException("amount", "finance_allocation_amount_invalid");
            return new FinanceCrossCurrencyPlan(itemCurrencyId, Text(tryAmount), amount, rateText, rateDay);
        }

        if (!decimal.TryParse(itemAvailable, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var available)
            || CrossCurrencySettlementCalculatorV1.SettleTryItem(foreign, rate, available) is not { } figures)
        {
            throw new FinanceAllocationPolicyException("amount", "finance_allocation_amount_invalid");
        }

        // The closed remainder is the item's own text, so its scale never grows (FNS-D16).
        return figures.RoundingDifference > 0m
            ? new FinanceCrossCurrencyPlan(itemCurrencyId, amount, itemAvailable, rateText, rateDay,
                RealizedExchangeText(figures.TryAmount), RealizedExchangeText(figures.RoundingDifference))
            : new FinanceCrossCurrencyPlan(itemCurrencyId, amount, Text(figures.TryAmount), rateText, rateDay);
    }
}

/// <summary>The open item side of an allocation row: its own fields for a cross-currency row, else the source side.</summary>
internal static class FinanceAllocationSides
{
    public static Guid ItemCurrency(FinanceAllocationRow row) => row.ItemCurrencyId ?? row.CurrencyId;

    public static string ItemAmount(FinanceAllocationRow row) => row.ItemAmountText ?? row.AmountText;

    public static Guid ItemCurrency(FinancePaymentAllocationRow row) => row.ItemCurrencyId ?? row.CurrencyId;

    public static string ItemAmount(FinancePaymentAllocationRow row) => row.ItemAmountText ?? row.AmountText;

    public static Guid ItemCurrency(CustomerInstrumentAllocationRow row) => row.ItemCurrencyId ?? row.CurrencyId;

    public static string ItemAmount(CustomerInstrumentAllocationRow row) => row.ItemAmountText ?? row.AmountText;
}
