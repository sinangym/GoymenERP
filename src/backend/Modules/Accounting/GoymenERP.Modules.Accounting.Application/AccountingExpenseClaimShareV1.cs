namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-078: one expense claim can be settled in parts (an advance offset and one or more payments). Each event books only its own part, so
/// the claim reaches the expense accounts once in total, never once per event.
/// </summary>
internal static class AccountingExpenseClaimShareV1
{
    /// <summary>
    /// The part of every claim line that belongs to <paramref name="part"/>. The parts are differences of rounded running totals: they are
    /// never negative and always add up to the settled amount exactly.
    /// </summary>
    internal static IReadOnlyList<decimal> Split(IReadOnlyList<decimal> lines, decimal part)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var total = lines.Sum();
        if (lines.Count == 0 || lines.Any(line => line <= 0m || decimal.Round(line, 2) != line)
            || part <= 0m || part > total || decimal.Round(part, 2) != part)
        {
            throw new ArgumentException("Kapatılan tutar, belge satırlarının toplamını aşamaz ve kuruş hassasiyetinde olmalıdır.", nameof(part));
        }

        var answer = new decimal[lines.Count];
        decimal running = 0m, booked = 0m;
        for (var index = 0; index < lines.Count; index++)
        {
            running += lines[index];
            var upTo = decimal.Round(running * part / total, 2, MidpointRounding.AwayFromZero);
            answer[index] = upTo - booked;
            booked = upTo;
        }

        return answer;
    }
}
