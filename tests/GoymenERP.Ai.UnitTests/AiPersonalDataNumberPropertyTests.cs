using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Ai.UnitTests;

/// <summary>
/// AI-D78 property test for the hard invariant of number runs: a contact or identity number, cut into two to five groups
/// with any separator and written next to a date, an amount, a unit, a currency or a label, is always masked or caught by
/// the residual check. Synthetic values only (SENTETIK); every composition is generated, none is hand-picked.
/// The one exception is Sinan's decision (Issue #1189, 7731948908, P2-1 option A): three or more formatted amounts
/// followed by a unit or currency word go whatever their length; so do a calendar date and formatted amounts below ten
/// digits followed by a unit or currency word (the README's residual risk). Those combinations are counted, not asserted;
/// for every other one no seven-digit stretch of the number may survive masking.
/// </summary>
public sealed class AiPersonalDataNumberPropertyTests
{
    private static readonly string[] Numbers =
    [
        "5321234567", // mobile
        "05321234567", // mobile with trunk zero
        "2125551234", // landline
        "02125551234", // landline with trunk zero
        "12345678950", // national-id length
        "905321234567", // country code
        "1234567890", // tax-number length
    ];

    private static readonly string[] Separators =
    [
        " ", ".", ",", "/", "-", ", ", " - ",
        // Every other punctuation separator, with and without spaces around it.
        ":", ";", "|", "*", "+", "~", "#", "\\", "=", "'", "\"", "!", "?", "&", "%", " : ", " | ",
        // Any other Unicode punctuation or symbol, currency signs and single square brackets included.
        "@", "^", "`", "<", ">", "{", "}", "×", "°", "§", "¦", "•", "$", "€", "₺", "[", "]",
        // A square bracket pair that is not an issued token is raw text: the digits around it still count.
        "[[", "]]", " [[ ", "][",
    ];

    private static readonly (string Prefix, string Suffix)[] Contexts =
    [
        ("", ""), ("", " adet"), ("", " TL"), (DateSample + " ", ""), (DateSample + " ", " TL"), ("", " " + DateSample + " TL"), ("1.250,00 ", ""), ("Tel: ", ""),
    ];

    private const int ContactWindowDigits = 7;
    private const string DateSample = "15.01.2027";

    private static readonly System.Text.RegularExpressions.Regex IssuedTokenPattern =
        new(@"\[\[[a-z-]+:[0-9]{1,6}\]\]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    [Fact]
    public void Every_grouping_of_a_number_in_every_context_is_masked_or_caught()
    {
        var escaped = new List<string>();
        var checkedCount = 0;
        var exemptCount = 0;
        foreach (var number in Numbers)
        {
            foreach (var groups in Compositions(number.Length))
            {
                var parts = Cut(number, groups);
                foreach (var written in Writings(parts))
                {
                    foreach (var (prefix, suffix) in Contexts)
                    {
                        var text = "SENTETIK " + prefix + written + suffix;
                        var dated = prefix.Contains(DateSample, StringComparison.Ordinal) || suffix.Contains(DateSample, StringComparison.Ordinal);
                        var measured = suffix.EndsWith(" adet", StringComparison.Ordinal) || suffix.EndsWith(" TL", StringComparison.Ordinal);
                        if (measured && ((!dated && IsAcceptedAmountList(written)) || (dated && IsAcceptedDatedAmounts(written))))
                        {
                            exemptCount++;
                            continue;
                        }

                        checkedCount++;
                        using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
                            AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY"));
                        var caught = !session.Inspect(text).IsClean;
                        var masked = session.MaskFreeText(text);
                        // The digits of a token masking issued ("[[telefon:1]]") are not the number's digits; token-shaped
                        // text that was already in the input is not taken out.
                        var hidden = masked is null || !Windows(number).Any(window =>
                            Digits(IssuedTokenPattern.Replace(masked, match => text.Contains(match.Value, StringComparison.Ordinal)
                                ? match.Value : " ")).Contains(window, StringComparison.Ordinal));
                        if (!caught || !hidden) escaped.Add(text);
                    }
                }
            }
        }

        Assert.True(checkedCount > 10_000, $"only {checkedCount} combinations");
        Assert.True(exemptCount > 0, "the accepted list form was never generated");
        Assert.True(escaped.Count == 0,
            $"{escaped.Count} of {checkedCount} escaped ({exemptCount} accepted lists not asserted), e.g. {string.Join(" | ", escaped.Take(5))}");
    }

    private static readonly string[] LargeAmounts = ["1.250.000", "1.250.000,00", "12.500.000", "2.500.000,50"];

    private static readonly string[] AmountPrefixes = ["Toplam ", "Tutar \"", "Toplam: ₺", "Ödeme ", "Bakiye: ", "Tutar ₺"];

    private static readonly string[] AmountSuffixes =
    [
        "", " €", "€", " ₺", " $", " £", " (KDV dahil)", " - KDV dahil", "!", "\"", " % değil", " °C", ".",
        " TL", " TL (KDV dahil)", " € (KDV dahil)", " $ (yaklaşık)", " ₺ (onaylı)", " £ (güncel)", " € - (KDV hariç)",
        " % (yıllık)",
    ];

    private static readonly string[] PriceJoiners = [" ", " - ", " + ", ", ", " / "];

    private static readonly string[] CurrencySigns = ["€", "₺", "$", "£"];

    /// <summary>
    /// The other side of the invariant (AI-D78, AI-D96, "AI durmaz"): an ordinary amount written with a currency sign,
    /// a bracket, a dash or a closing mark is never refused, and goes unchanged.
    /// </summary>
    [Fact]
    public void An_ordinary_amount_with_a_sign_after_it_is_never_refused()
    {
        var refused = new List<string>();
        var checkedCount = 0;
        foreach (var amount in LargeAmounts)
        foreach (var prefix in AmountPrefixes)
        foreach (var suffix in AmountSuffixes)
            Check("SENTETIK " + prefix + amount + suffix);
        foreach (var sign in CurrencySigns)
        foreach (var joiner in PriceJoiners)
        {
            Check($"SENTETIK Fiyat 12,50 {sign}{joiner}13,40 {sign}");
            Check($"SENTETIK Fiyat 1.250 {sign}{joiner}2.500 {sign}");
            Check($"SENTETIK Fiyat {sign}12,50{joiner}{sign}13,40");
        }

        Assert.True(checkedCount > 400, $"only {checkedCount} texts");
        Assert.True(refused.Count == 0, $"{refused.Count} of {checkedCount} refused or changed, e.g. {string.Join(" | ", refused.Take(5))}");

        void Check(string text)
        {
            checkedCount++;
            using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
                AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY"));
            if (session.MaskFreeText(text) != text || !session.Inspect(text).IsClean) refused.Add(text);
        }
    }

    private static readonly string[] Counts = ["1", "3", "24", "40", "100", "500", "1.000", "1.250", "2.500", "12.500"];

    private static readonly string[] CountUnits = ["adet", "kg", "palet"];

    private static readonly string[] LineAmounts = ["12,50", "1.250,00", "25.000", "1.250.000", "2.500.000,50"];

    /// <summary>
    /// "Tanınanı maskele, gerisi gitsin" with the unit (and the amount) closed: a count, its unit and an amount, or two
    /// counts with their units, is never refused, neither in one call nor when the masked line is written back.
    /// </summary>
    [Fact]
    public void An_order_line_with_the_unit_closed_is_never_refused_in_one_call_or_written_back()
    {
        var refused = new List<string>();
        var checkedCount = 0;
        foreach (var closed in new[] { new[] { AiEgressContentTypeV1.Unit }, new[] { AiEgressContentTypeV1.Unit, AiEgressContentTypeV1.Amount } })
        foreach (var count in Counts)
        foreach (var unit in CountUnits)
        {
            foreach (var amount in LineAmounts) Check($"SENTETIK {count} {unit} {amount} TL", closed);
            foreach (var other in Counts) Check($"SENTETIK {count} {unit}, {other} {unit}", closed);
        }

        Assert.True(checkedCount > 400, $"only {checkedCount} texts");
        Assert.True(refused.Count == 0, $"{refused.Count} of {checkedCount} refused or changed, e.g. {string.Join(" | ", refused.Take(5))}");

        void Check(string text, AiEgressContentTypeV1[] closed)
        {
            checkedCount++;
            using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
                new AiEgressContentSwitchesV1(closed, "SENTETIK-POLICY"));
            // Never refused, and the written-back line goes unchanged (only the unit stays masked).
            var masked = session.MaskFreeText(text);
            if (masked is null || !session.Inspect(masked).IsClean || session.MaskFreeText(masked) != masked) refused.Add(text);
        }
    }

    private static readonly string[] ScheduleDates = ["15.01.2027", "1.2.2027", "31/12/2026", "2027-01-15", "5 Mart 2027", "28 subat", "3 Nisan", "28 Şubat 2027"];

    private static readonly string[] ScheduleClocks = ["08.30", "8.30", "14:45", "00.00", "23:59", "12.05", "09:15"];

    private static readonly string[] ScheduleJoiners = [" ", " - ", "-", " \u2013 "];

    /// <summary>
    /// With the date closed, a date with its clock time or time range ("Araç 15.01.2027 08.30 14.45 arası") is never
    /// refused, in one call or written back; the times go with the masked date and nothing of the date is left. The words
    /// around the date are not date keywords ("teslim", "vade"), so no other recognizer masks a left-over digit.
    /// </summary>
    [Fact]
    public void A_date_with_its_clock_times_is_never_refused_while_the_date_is_closed()
    {
        var refused = new List<string>();
        var checkedCount = 0;
        foreach (var date in ScheduleDates)
        foreach (var start in ScheduleClocks)
        {
            Check($"SENTETIK Arac {date} {start} yuklenir");
            foreach (var end in ScheduleClocks)
            foreach (var joiner in ScheduleJoiners)
                Check($"SENTETIK Arac {date} {start}{joiner}{end} arasi");
        }

        Assert.True(checkedCount > 1000, $"only {checkedCount} texts");
        Assert.True(refused.Count == 0, $"{refused.Count} of {checkedCount} refused or changed, e.g. {string.Join(" | ", refused.Take(5))}");

        void Check(string text)
        {
            checkedCount++;
            using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
                new AiEgressContentSwitchesV1([AiEgressContentTypeV1.Date], "SENTETIK-POLICY"));
            var masked = session.MaskFreeText(text);
            if (masked is null || !session.Inspect(masked).IsClean || session.MaskFreeText(masked) != masked
                || masked.Any(char.IsAsciiDigit) && masked.Count(char.IsAsciiDigit) != masked.Split("[[").Skip(1)
                    .Sum(token => token.TakeWhile(character => character != ']').Count(char.IsAsciiDigit)))
                refused.Add(text);
        }
    }

    /// <summary>
    /// The groups written with each separator, plus two formatted families separated by spaces: every group as a
    /// comma-decimal amount ("5,32") and every group as a thousands amount ("5.321"), where the group length allows it.
    /// </summary>
    private static IEnumerable<string> Writings(string[] parts)
    {
        foreach (var separator in Separators) yield return string.Join(separator, parts);
        if (parts.All(part => part.Length >= 3))
            yield return string.Join(" ", parts.Select(part => part[..^2] + "," + part[^2..]));
        if (parts.All(part => part.Length is >= 4 and <= 6))
            yield return string.Join(" ", parts.Select(part => part[..^3] + "." + part[^3..]));
        // The first two groups written as a clock time, the rest after a space or glued by a colon.
        if (parts.Length >= 3 && parts[0].Length == 2 && parts[1].Length == 2)
        {
            yield return parts[0] + ":" + parts[1] + " " + string.Join(" ", parts[2..]);
            yield return parts[0] + ":" + parts[1] + ":" + string.Join(":", parts[2..]);
        }
    }

    /// <summary>Sinan's accepted form: three or more groups, each a formatted amount.</summary>
    private static bool IsAcceptedAmountList(string written)
    {
        var groups = written.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return groups.Length >= 3 && groups.All(IsProperAmount);
    }

    /// <summary>
    /// The documented residual risk: a calendar date, then formatted amounts and a unit, below ten digits together or
    /// three or more of them (Sinan's list form). Two dated amounts reaching ten digits are asserted like any other run.
    /// </summary>
    private static bool IsAcceptedDatedAmounts(string written)
    {
        var groups = written.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return groups.All(IsProperAmount)
            && (groups.Sum(group => group.Count(char.IsAsciiDigit)) < 10 || groups.Length >= 3);
    }

    /// <summary>
    /// A properly written amount, decided here without the production pattern: a whole-number part of one to three digits
    /// not led by zero (a lone "0" only before a decimal part), then thousands groups of three after dots and an optional one- or two-digit comma decimal,
    /// or only a one- or two-digit comma decimal, or only a two-digit dot decimal.
    /// </summary>
    private static bool IsProperAmount(string group)
    {
        var comma = group.Split(',');
        if (comma.Length > 2) return false;
        if (comma.Length == 2 && !(comma[1].Length is 1 or 2 && comma[1].All(char.IsAsciiDigit))) return false;
        var chunks = comma[0].Split('.');
        var head = chunks[0];
        if (head.Length is < 1 or > 3 || !head.All(char.IsAsciiDigit) || (head.Length > 1 && head[0] == '0')) return false;
        if (chunks.Length == 1) return comma.Length == 2;
        if (head == "0" && !(comma.Length == 1 && chunks.Length == 2 && chunks[1].Length == 2)) return false;
        if (comma.Length == 1 && chunks.Length == 2 && chunks[1].Length == 2 && chunks[1].All(char.IsAsciiDigit)) return true;
        return chunks.Skip(1).All(chunk => chunk.Length == 3 && chunk.All(char.IsAsciiDigit));
    }

    /// <summary>Every seven-digit stretch of the number: none may survive masking, not only the whole number.</summary>
    private static IEnumerable<string> Windows(string number) =>
        Enumerable.Range(0, number.Length - ContactWindowDigits + 1).Select(start => number.Substring(start, ContactWindowDigits));

    /// <summary>Every way to cut a length into two to five non-empty groups.</summary>
    private static IEnumerable<int[]> Compositions(int length)
    {
        for (var count = 2; count <= 5; count++)
        {
            foreach (var composition in Compose(length, count)) yield return composition;
        }
    }

    private static IEnumerable<int[]> Compose(int remaining, int parts)
    {
        if (parts == 1)
        {
            yield return [remaining];
            yield break;
        }

        for (var first = 1; first <= remaining - parts + 1; first++)
        {
            foreach (var rest in Compose(remaining - first, parts - 1)) yield return [first, .. rest];
        }
    }

    private static string[] Cut(string number, int[] sizes)
    {
        var parts = new string[sizes.Length];
        var position = 0;
        for (var index = 0; index < sizes.Length; index++)
        {
            parts[index] = number.Substring(position, sizes[index]);
            position += sizes[index];
        }

        return parts;
    }

    private static string Digits(string text) => new(text.Where(char.IsAsciiDigit).ToArray());
}
