using System.Globalization;

namespace GoymenERP.BuildingBlocks.Quantities;

/// <summary>
/// YOL-D268 (ASSUMPTION-YOLD268-1): the one rule for a quantity, amount or cost TEXT that an opening path receives.
/// <list type="bullet">
/// <item>A text of the shape <c>^[0-9]{1,3}(\.[0-9]{3})+$</c> ("12.500", "1.000", "1.250.000") is ambiguous: a Turkish
/// reader means twelve thousand five hundred, the system's dot reads twelve and a half. It is never converted silently
/// (neither 12.5 nor 12500); the owning module refuses it with its own code and points at <see cref="AmbiguousHint"/>.</item>
/// <item>A machine that writes a number (the opening converter's numeric Excel cell, a screen that parsed what a person
/// typed) never produces that shape: it appends one "0" (843.996 → 843.9960, the same value; <see cref="ToSystemText"/>).</item>
/// <item>A decimal scale limit is measured on the VALUE, after trailing zeros: 843.9960 kg has 3 decimals
/// (<see cref="ValueScale"/>, <see cref="WithinScale"/>).</item>
/// </list>
/// Exchange rates, codes and serial/lot/heat/label/document numbers are not quantities and never pass through this rule.
/// </summary>
public static class DecimalEntryText
{
    /// <summary>The one direction sentence (the converter and the screens carry the same text; a test pins them).</summary>
    public const string AmbiguousHint = "On iki bin beş yüz için 12500, on iki buçuk için 12,5 yazın.";

    /// <summary>
    /// A direct command takes the canonical text only: a comma is refused with this reason, not with
    /// <see cref="AmbiguousHint"/> (which tells a person to type a comma on a screen).
    /// </summary>
    public const string CommandCommaHint = "Komutta ondalık ayırıcı nokta olmalı: 12.5";

    /// <summary>True for "12.500", "1.000", "999.999", "1.250.000"; false for "12500", "12.5", "12.50", "12.3450".</summary>
    public static bool IsAmbiguous(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var firstDot = text.IndexOf('.');
        if (firstDot is < 1 or > 3 || (text.Length - firstDot) % 4 != 0)
        {
            return false;
        }

        for (var index = 0; index < text.Length; index++)
        {
            var isDotPosition = index >= firstDot && (index - firstDot) % 4 == 0;
            if (isDotPosition ? text[index] != '.' : !char.IsAsciiDigit(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A comma written as the decimal separator of a command value ("12,5").</summary>
    public static bool HasDecimalComma(string? text) =>
        !string.IsNullOrEmpty(text) && text.Contains(',', StringComparison.Ordinal)
        && text.All(character => char.IsAsciiDigit(character) || character is ',' or '.');

    /// <summary>
    /// <see cref="AmbiguousHint"/> and, for a single-dot text, the reading of the digits as a fraction:
    /// "843.996" → "… 843 virgül 996 için 843,996 yazın."
    /// </summary>
    public static string AmbiguousHintFor(string text)
    {
        if (!IsAmbiguous(text) || text.IndexOf('.') != text.LastIndexOf('.'))
        {
            return AmbiguousHint;
        }

        var dot = text.IndexOf('.');
        var integer = text[..dot];
        var fraction = text[(dot + 1)..];
        return string.Create(CultureInfo.InvariantCulture,
            $"{AmbiguousHint} {integer} virgül {fraction} için {integer},{fraction} yazın.");
    }

    /// <summary>The system form of a canonical decimal text: the ambiguous shape gets one trailing "0".</summary>
    public static string ToSystemText(string canonical) => IsAmbiguous(canonical) ? canonical + "0" : canonical;

    /// <summary>Fraction digits of the VALUE: "843.9960" → 3, "12.500" → 1, "100.00" → 0, "7" → 0.</summary>
    public static int ValueScale(string text)
    {
        var dot = text.IndexOf('.');
        if (dot < 0)
        {
            return 0;
        }

        var end = text.Length;
        while (end > dot + 1 && text[end - 1] == '0')
        {
            end--;
        }

        return end - dot - 1;
    }

    /// <summary>
    /// The text with trailing fraction zeros removed only as far as needed to fit <paramref name="maximumScale"/>
    /// ("1250.500" at 2 → "1250.50"; "100.00" at 2 stays "100.00"); null when the value itself needs more decimals.
    /// A text already within the scale is returned unchanged, so what was accepted before is stored as before.
    /// </summary>
    public static string? WithinScale(string text, int maximumScale)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumScale);
        var dot = text.IndexOf('.');
        if (dot < 0 || text.Length - dot - 1 <= maximumScale)
        {
            return text;
        }

        if (ValueScale(text) > maximumScale)
        {
            return null;
        }

        return maximumScale == 0 ? text[..dot] : text[..(dot + 1 + maximumScale)];
    }
}
