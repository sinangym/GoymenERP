using System.Text;
using System.Text.RegularExpressions;

namespace GoymenERP.BuildingBlocks.Ai;

/// <summary>
/// AI-D78 / S10 / S12 and Sinan's answer to P2-a (Issue #1189, "Tanınanı maskele, gerisi gitsin"): when the
/// administrator closes a content type, its values are masked wherever they can be recognized in text — an amount with
/// a currency sign, code or word (before or after it), a ratio with a percent sign, a number written next to the type's
/// own word (before or after it), a unit word, a product code, a date — and the rest of the text still leaves. Personal
/// data masking is unchanged and runs independently. A value written without any recognizable sign is not caught; that
/// residual risk stays with the company (S10/S12). Every pattern runs on FOLDED text (lower case, Turkish letters to
/// ASCII) with issued tokens and declared structural terms hidden, so neither a token's digits nor a tool identifier is
/// ever taken for a value.
/// </summary>
public static partial class AiClosedContentRecognizersV1
{
    private const string Number = @"[-+]?[0-9](?:[0-9.,  ]*[0-9])?";

    /// <summary>A number with an optional ".-" ending and an optional magnitude word ("5 bin").</summary>
    private const string Amount = Number + @"(?:\s?(?:k|bin|milyon|milyar|mn)(?![\p{L}])(?:\s?" + Number + @")?)?(?:[.,]-)?(?:['\u2019]\p{L}{1,4})?";

    /// <summary>Case and derivational endings a currency word or code takes, with or without an apostrophe ("TL'lik", "liraya").</summary>
    internal const string CurrencySuffix =
        @"(?:['\u2019]?(?:lari|leri|larla|lerle|lar|ler|ligi|lugu|liga|luga|ligin|lugun|lik|luk|yse|ysa|ken|cik|cuk|yla|yle|la|le|nin|nun|sini|sunu|sina|suna|sinda|sunda|sindan|sundan|siyla|suyla|si|su|yi|yu|ya|ye|dan|den|tan|ten|da|de|ta|te|ydi|ydu|ymis|ymus|dir|dur|tir|tur|di|du|ti|tu|mis|mus|in|un|i|u|e|a)){0,3}";

    /// <remarks>
    /// A short code takes only the listed endings (so "tl" never swallows another word); a currency name takes any ending
    /// ("liramız", "liralığına", "Türk Lirasıdır"), since it is only matched right next to a number.
    /// </remarks>
    internal const string CurrencyWord =
        @"(?:(?:y?tl|try|usd|eur|gbp)" + CurrencySuffix + @"|(?:turk\s+)?(?:lira|dolar|euro|avro|sterlin)\p{L}*)(?![\p{L}])";

    private const string Currency = @"(?:[₺$€£]|(?<![\p{L}])" + CurrencyWord + ")";

    /// <summary>Common Turkish suffixes a type word may carry ("tutarında", "bakiyesi"); anything else is another word.</summary>
    private const string Suffix =
        "(?:i|u|in|un|ini|unu|inin|unun|a|e|ya|ye|da|de|ta|te|dan|den|tan|ten|inda|unda|indan|undan|ina|una|lar|ler|lari|leri|si|su|sinin|sunun|sina|suna|sinda|sunda|yla|yle|la|le|li|lu|lik|luk)?";

    /// <summary>Unit words (folded). Shared with the number-run classifier, which reads a unit after a list of quantities.</summary>
    internal const string UnitWords = @"adet|ad\.|kg|kilo(?:gram)?|gr|gram|ton|mt|metre|m2|m3|cm|mm|lt|litre|paket|koli|palet|parti|boy|rulo|plaka|takim|set";

    [GeneratedRegex(@"(?:" + Currency + @"[ \t\u00A0]*" + Amount + @")|(?:" + Amount + @"[ \t\u00A0]*-?" + Currency + ")", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyAmount();

    [GeneratedRegex(@"\\(?:u[0-9A-Fa-f]{4}|[nrtbf""\\/])", RegexOptions.CultureInvariant)]
    private static partial Regex JsonEscapePattern();

    [GeneratedRegex(@"(?:%\s?" + Number + @")|(?:" + Number + @"\s?%)", RegexOptions.CultureInvariant)]
    private static partial Regex Percent();

    /// <summary>
    /// A clock time written right after a date ("08.30", "14:45"): hour 00–23, minutes 00–59, not glued to more digits or
    /// separators, and not followed by a currency or unit word (then it is an amount or a quantity, not a time).
    /// </summary>
    private const string ClockAfterDate =
        @"(?<![0-9])(?:[01]?[0-9]|2[0-3])[.:][0-5][0-9](?![0-9]|[.,:][0-9])(?!\s*(?:" + Currency + "|(?:" + UnitWords + @")(?![\p{L}])))";

    /// <summary>
    /// A calendar date, with the clock time or time range that belongs to it ("15.01.2027 08.30 14.45"): with the date
    /// closed the times of that day go with it, so a time left beside a masked date never reads as part of a number.
    /// The year after a month name is taken only when no clock follows it, so "28 şubat 08.30" is a date and a time, and
    /// only as two digits or 19xx/20xx not followed by a currency or unit word, so a count or an amount after a month
    /// name stays outside the date ("5 Mart 1250 adet", "1 Ocak 2000 TL").
    /// </summary>
    [GeneratedRegex(@"(?:(?<![0-9])(?:[0-9]{1,2}[./\-][0-9]{1,2}[./\-][0-9]{2,4}|[0-9]{4}-[0-9]{2}-[0-9]{2})(?![0-9])|(?<![0-9])[0-9]{1,2}\s+(?:ocak|subat|mart|nisan|mayis|haziran|temmuz|agustos|eylul|ekim|kasim|aralik)(?:\s+(?:19|20)?[0-9]{2}(?![0-9]|[.:][0-9])(?!\s*(?:" + Currency + "|(?:" + UnitWords + @")(?![\p{L}]))))?)(?:[ \t\u00A0]+" + ClockAfterDate + @"(?:(?:[ \t\u00A0]*[-\u2013][ \t\u00A0]*|[ \t\u00A0]+)" + ClockAfterDate + ")?)?", RegexOptions.CultureInvariant)]
    private static partial Regex DateValue();

    [GeneratedRegex(@"(?<![\p{L}])(?:" + UnitWords + @")(?![\p{L}])", RegexOptions.CultureInvariant)]
    private static partial Regex UnitWord();

    [GeneratedRegex(@"(?<v>" + Number + @")\s?(?=(?:" + UnitWords + @")(?![\p{L}]))", RegexOptions.CultureInvariant)]
    private static partial Regex QuantityBeforeUnit();

    /// <summary>A code token holding letters and digits (product code, dimension code).</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?=[\p{L}\p{N}\-_/.]*\p{L})(?=[\p{L}\p{N}\-_/.]*\p{N})[\p{L}\p{N}](?:[\p{L}\p{N}\-_/.]*[\p{L}\p{N}])?(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex ProductCode();

    /// <summary>The fixed order: a quantity is read before its unit word is masked, amounts before codes.</summary>
    private static readonly AiEgressContentTypeV1[] Order =
    [
        AiEgressContentTypeV1.Quantity, AiEgressContentTypeV1.Amount, AiEgressContentTypeV1.Balance,
        AiEgressContentTypeV1.ContractPrice, AiEgressContentTypeV1.Margin, AiEgressContentTypeV1.Ratio,
        AiEgressContentTypeV1.Date, AiEgressContentTypeV1.Product, AiEgressContentTypeV1.Unit,
    ];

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

    private static readonly Dictionary<AiEgressContentTypeV1, Regex[]> KeywordValues = Keywords.ToDictionary(
        pair => pair.Key,
        pair => KeywordPatterns(pair.Key, "(?<![\\p{L}])(?:" + pair.Value + ")" + Suffix + "(?![\\p{L}])"));

    private static Regex[] KeywordPatterns(AiEgressContentTypeV1 type, string word)
    {
        const RegexOptions options = RegexOptions.CultureInvariant | RegexOptions.Compiled;
        if (type is AiEgressContentTypeV1.Product or AiEgressContentTypeV1.Unit)
        {
            // A free word after "ürün"/"birim" is a value only when it is set off ("ürün: X") or reads as a code.
            return
            [
                new Regex(word + @"\s*[:=]\s*(?<v>[^\s,;#]+)", options),
                new Regex(word + @"\s+(?<v>(?=[^\s,;#]*[0-9])[^\s,;#]+)", options),
            ];
        }

        var value = "(?<v>" + Amount + @"(?:\s?(?:%|" + Currency + "))?)";
        return
        [
            // The nearest number after the word (up to two words between), or the number right before it.
            new Regex(word + @"(?:\s*[:=]\s*|\s+(?:\p{L}+\s+){0,2}?)" + value, options),
            new Regex("(?<v>" + Amount + @")(?:\s?(?:%|" + Currency + @"))?\s+" + word, options),
        ];
    }

    /// <summary>Masks every recognizable value of every closed type; the rest of the text is returned unchanged.</summary>
    /// <remarks>Declared structural terms never reach masking; they only exempt catalog strings in the residual check.</remarks>
    public static string Mask(string text, AiEgressContentSwitchesV1 switches, Func<string, string> token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(switches);
        ArgumentNullException.ThrowIfNull(token);
        var result = text;
        foreach (var type in Order.Where(switches.Closed.Contains))
        {
            foreach (var (pattern, group) in Recognizers(type))
                result = Replace(result, pattern, group, token, null);
        }

        return result;
    }

    /// <summary>True when a recognizable value of a closed type is still present (the gate's residual check).</summary>
    public static bool ContainsClosedValue(string text, AiEgressContentSwitchesV1 switches,
        IReadOnlyCollection<string>? structuralTerms = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(switches);
        var folded = Hidden(text, structuralTerms, blankJsonEscapes: true);
        return Order.Where(switches.Closed.Contains)
            .Any(type => Recognizers(type).Any(recognizer => recognizer.Pattern.IsMatch(folded)));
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

        if (KeywordValues.TryGetValue(type, out var keywords))
        {
            foreach (var keyword in keywords) yield return (keyword, "v");
        }
    }

    /// <summary>
    /// Folded copy with issued tokens and declared structural terms (tool identifiers, versions, field names the server
    /// itself writes) replaced by opaque placeholders of the same length. A structural term is hidden only where it stands
    /// as a whole JSON string (between quotes, or as the entire inspected string), never inside running text, and only
    /// when it holds a letter: a short
    /// number such as a version never hides a value the user wrote.
    /// </summary>
    private static string Hidden(string text, IReadOnlyCollection<string>? structuralTerms, bool blankJsonEscapes = false)
    {
        var hidden = AiPersonalDataPatternsV1.TokenPattern().Replace(text, match => new string('#', match.Length));
        // In the residual check only: JSON escape sequences (an emoji, a line break) are encoding, not content; the gate
        // inspects every decoded string separately, so there they blank out (same length) instead of reading as a code.
        // Masking works on decoded text, where a backslash the user typed stays content.
        if (blankJsonEscapes) hidden = JsonEscapePattern().Replace(hidden, match => new string(' ', match.Length));
        var folded = AiTurkishTextV1.Fold(hidden);
        if (structuralTerms is not { Count: > 0 }) return folded;
        foreach (var term in structuralTerms.Where(term => !string.IsNullOrWhiteSpace(term) && term.Any(char.IsLetter))
                     .Select(AiTurkishTextV1.Fold).Distinct())
        {
            // Between quotes inside a JSON text, or the whole string (the gate also inspects each decoded JSON string).
            folded = Regex.Replace(folded, "(?<=\")" + Regex.Escape(term) + "(?=\")|\\A" + Regex.Escape(term) + "\\z",
                match => new string('#', match.Length), RegexOptions.CultureInvariant);
        }

        return folded;
    }

    private static string Replace(string text, Regex pattern, string? group, Func<string, string> token,
        IReadOnlyCollection<string>? structuralTerms)
    {
        var folded = Hidden(text, structuralTerms);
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
