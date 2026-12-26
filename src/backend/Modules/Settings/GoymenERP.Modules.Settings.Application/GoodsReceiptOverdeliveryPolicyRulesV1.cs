using System.Globalization;

namespace GoymenERP.Modules.Settings.Application;

/// <summary>Bounds of a publishable threshold pair only; no threshold value is chosen here.</summary>
public static class GoodsReceiptOverdeliveryPolicyRulesV1
{
    public const int MaximumReasonLength = 4000;
    public const decimal MaximumPercent = 100m;
    public const int PercentScale = 6; // SQL decimal(9,6).

    /// <summary>A canonical-form percent: ASCII digits with an optional point, 0..100, at most <see cref="PercentScale"/> decimals.</summary>
    public static bool TryPercent(string? text, out decimal percent) =>
        PurchaseInvoiceVariancePolicyRulesV1.TryValue(text, out percent) && IsPercent(percent);

    public static bool IsPercent(decimal percent) =>
        percent is >= 0m and <= MaximumPercent && decimal.Round(percent, PercentScale) == percent;

    /// <summary>The warning threshold never lies above the approval threshold.</summary>
    public static bool IsPair(decimal warningPercent, decimal approvalPercent) =>
        IsPercent(warningPercent) && IsPercent(approvalPercent) && warningPercent <= approvalPercent;

    public static bool TryVersion(string? text, out long version) => PurchaseInvoiceVariancePolicyRulesV1.TryVersion(text, out version);

    public static string Text(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    public static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
