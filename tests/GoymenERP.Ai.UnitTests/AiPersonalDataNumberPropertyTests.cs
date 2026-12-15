using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Ai.UnitTests;

/// <summary>
/// AI-D78 property test for the hard invariant of number runs: a contact or identity number, cut into two to five groups
/// with any separator and written next to a date, an amount, a unit, a currency or a label, is always masked or caught by
/// the residual check. Synthetic values only (SENTETIK); every composition is generated, none is hand-picked.
/// The one exception is Sinan's decision (Issue #1189, 7731948908, P2-1 option A): three or more formatted amounts
/// followed by a unit or currency word go whatever their length. Those combinations are counted, not asserted.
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

    private static readonly string[] Separators = [" ", ".", ",", "/", "-", ", "];

    private static readonly (string Prefix, string Suffix)[] Contexts =
    [
        ("", ""), ("", " adet"), ("", " TL"), ("15.01.2027 ", ""), ("1.250,00 ", ""), ("Tel: ", ""),
    ];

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
                        if (suffix is " adet" or " TL" && IsAcceptedAmountList(written))
                        {
                            exemptCount++;
                            continue;
                        }

                        checkedCount++;
                        using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
                            AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY"));
                        var caught = !session.Inspect(text).IsClean;
                        var masked = session.MaskFreeText(text);
                        var hidden = masked is null || !Digits(masked).Contains(number, StringComparison.Ordinal);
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
    }

    /// <summary>Sinan's accepted form: three or more groups, each a formatted amount.</summary>
    private static bool IsAcceptedAmountList(string written)
    {
        var groups = written.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return groups.Length >= 3 && groups.All(group =>
            System.Text.RegularExpressions.Regex.IsMatch(group, @"\A[0-9]{1,3}(?:(?:\.[0-9]{3})+(?:,[0-9]{1,2})?|,[0-9]{1,2}|\.[0-9]{2})\z"));
    }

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
