using System.Text;
using System.Text.RegularExpressions;

namespace GoymenERP.BuildingBlocks.Ai;

/// <summary>
/// AI-D78 / S10 / S12 and Sinan's answer to P2-a (Issue #1189, "Tanınanı maskele, gerisi gitsin"): when the
/// administrator closes a content type, its values are masked wherever they can be recognized in text — an amount with
/// a currency sign, a ratio with a percent sign, a number written next to the type's own word, a unit word, a product
/// code, a date — and the rest of the text still leaves. Personal-data masking is unchanged and runs independently. A
/// value written without any recognizable sign is not caught; that residual risk stays with the company (S10/S12).
/// Every pattern runs on FOLDED text (lower case, Turkish letters to ASCII) with issued tokens hidden, so a token's own
/// digits are never taken for a value.
/// </summary>
public static partial class AiClosedContentRecognizersV1
{
    private const string Number = @"[-+]?[0-9](?:[0-9.,  ]*[0-9])?";

    [GeneratedRegex(@"(?:[₺$€£]\s?" + Number + @")|(?:" + Number + @"\s?(?:[₺$€£]|(?<![a-z])(?:tl|try|usd|eur|gbp)(?![a-z])))", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyAmount();

    [GeneratedRegex(@"(?:%\s?" + Number + @")|(?:" + Number + @"\s?%)", RegexOptions.CultureInvariant)]
    private static partial Regex Percent();

    [GeneratedRegex(@"(?<![0-9])(?:[0-9]{1,2}[./\-][0-9]{1,2}[./\-][0-9]{2,4}|[0-9]{4}-[0-9]{2}-[0-9]{2})(?![0-9])|(?<![0-9])[0-9]{1,2}\s+(?:ocak|subat|mart|nisan|mayis|haziran|temmuz|agustos|eylul|ekim|kasim|aralik)(?:\s+[0-9]{2,4})?", RegexOptions.CultureInvariant)]
    private static partial Regex DateValue();

    private const string UnitWords = @"adet|ad\.|kg|kilo(?:gram)?|gr|gram|ton|mt|metre|m2|m3|cm|mm|lt|litre|paket|koli|boy|rulo|plaka|takim|set";

    [GeneratedRegex(@"(?<![\p{L}])(?:" + UnitWords + @")(?![\p{L}])", RegexOptions.CultureInvariant)]
    private static partial Regex UnitWord();

    [GeneratedRegex(@"(?<v>" + Number + @")\s?(?=(?:" + UnitWords + @")(?![\p{L}]))", RegexOptions.CultureInvariant)]
    private static partial Regex QuantityBeforeUnit();

    /// <summary>A code token holding letters and digits (product code, dimension code).</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?=[\p{L}\p{N}\-_/.x]*\p{L})(?=[\p{L}\p{N}\-_/.x]*\p{N})[\p{L}\p{N}](?:[\p{L}\p{N}\-_/.]*[\p{L}\p{N}])?(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex ProductCode();

    private static readonly Dictionary<AiEgressContentTypeV1, string> Keywords = new()
    {
        [AiEgressContentTypeV1.Amount] = "tutar|toplam|fiyat|bedel|ucret|odeme",
        [AiEgressContentTypeV1.Balance] = "bakiye|borc|alacak|risk",
        [AiEgressContentTypeV1.Margin] = "marj|kar|karlilik",
        [AiEgressContentTypeV1.ContractPrice] = "sozlesme|anlasma|kontrat",
        [AiEgressContentTypeV1.Ratio] = "oran|yuzde|iskonto",
        [AiEgressContentTypeV1.Quantity] = "miktar",
        [AiEgressContentTypeV1.Date] = "tarih|vade|teslim",
        [AiEgressContentTypeV1.Product] = "urun|malzeme|stok",
        [AiEgressContentTypeV1.Unit] = "birim",
    };

    private static readonly Dictionary<AiEgressContentTypeV1, Regex> KeywordValues = Keywords.ToDictionary(
        pair => pair.Key,
        pair => new Regex(
            @"(?<![\p{L}])(?:" + pair.Value + @")\p{L}*(?:\s*[:=]\s*|\s+(?:\p{L}+\s+){0,2})(?<v>"
            + (pair.Key is AiEgressContentTypeV1.Product or AiEgressContentTypeV1.Unit ? @"[^\s,;]+" : Number + @"(?:\s?(?:%|tl|try|usd|eur|gbp|[₺$€£]))?")
            + ")",
            RegexOptions.CultureInvariant | RegexOptions.Compiled));

    /// <summary>Masks every recognizable value of every closed type; the rest of the text is returned unchanged.</summary>
    public static string Mask(string text, AiEgressContentSwitchesV1 switches, Func<string, string> token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(switches);
        ArgumentNullException.ThrowIfNull(token);
        var result = text;
        foreach (var type in switches.Closed)
        {
            foreach (var (pattern, group) in Recognizers(type))
                result = Replace(result, pattern, group, token);
        }

        return result;
    }

    /// <summary>True when a recognizable value of a closed type is still present (the gate's residual check).</summary>
    public static bool ContainsClosedValue(string text, AiEgressContentSwitchesV1 switches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(switches);
        var folded = Hidden(text);
        return switches.Closed.Any(type => Recognizers(type).Any(recognizer => recognizer.Pattern.IsMatch(folded)));
    }

    private static IEnumerable<(Regex Pattern, string? Group)> Recognizers(AiEgressContentTypeV1 type)
    {
        switch (type)
        {
            case AiEgressContentTypeV1.Amount:
            case AiEgressContentTypeV1.Balance:
            case AiEgressContentTypeV1.ContractPrice:
                yield return (CurrencyAmount(), null);
                break;
            case AiEgressContentTypeV1.Margin:
            case AiEgressContentTypeV1.Ratio:
                yield return (Percent(), null);
                break;
            case AiEgressContentTypeV1.Date:
                yield return (DateValue(), null);
                break;
            case AiEgressContentTypeV1.Quantity:
                yield return (QuantityBeforeUnit(), "v");
                break;
            case AiEgressContentTypeV1.Unit:
                yield return (UnitWord(), null);
                break;
            case AiEgressContentTypeV1.Product:
                yield return (ProductCode(), null);
                break;
        }

        if (KeywordValues.TryGetValue(type, out var keyword)) yield return (keyword, "v");
    }

    /// <summary>Folded copy with issued tokens replaced by opaque placeholders of the same length.</summary>
    private static string Hidden(string text) =>
        AiTurkishTextV1.Fold(AiPersonalDataPatternsV1.TokenPattern().Replace(text, match => new string('#', match.Length)));

    private static string Replace(string text, Regex pattern, string? group, Func<string, string> token)
    {
        var folded = Hidden(text);
        var spans = pattern.Matches(folded)
            .Select(match => group is null ? (match.Index, match.Length) : (match.Groups[group].Index, match.Groups[group].Length))
            .Where(span => span.Item2 > 0)
            .ToArray();
        if (spans.Length == 0) return text;
        var builder = new StringBuilder();
        var position = 0;
        foreach (var (start, length) in spans)
        {
            if (start < position) continue;
            builder.Append(text, position, start - position);
            builder.Append(token(text.Substring(start, length)));
            position = start + length;
        }

        builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }
}
