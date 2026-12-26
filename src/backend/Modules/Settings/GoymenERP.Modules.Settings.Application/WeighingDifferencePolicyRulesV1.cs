using System.Globalization;

namespace GoymenERP.Modules.Settings.Application;

/// <summary>Bounds of a publishable rate only; no rate is chosen here (SAT-D344: never a code constant).</summary>
public static class WeighingDifferencePolicyRulesV1
{
    public const int MaximumReasonLength = 4000;
    public const decimal MaximumPercent = 100m;
    public const int PercentScale = 4; // SQL decimal(7,4); the most decimals the weighing record reads.

    /// <summary>A canonical-form percent: ASCII digits with an optional point, above 0, at most 100, at most <see cref="PercentScale"/> decimals.</summary>
    public static bool TryPercent(string? text, out decimal percent) =>
        PurchaseInvoiceVariancePolicyRulesV1.TryValue(text, out percent) && IsPercent(percent);

    public static bool IsPercent(decimal percent) =>
        percent is > 0m and <= MaximumPercent && decimal.Round(percent, PercentScale) == percent;

    public static bool TryVersion(string? text, out long version) => PurchaseInvoiceVariancePolicyRulesV1.TryVersion(text, out version);

    public static string Text(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
    public static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
