using System.Globalization;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// The foreign amount and rate behind one TL line of the opening draft, as its preparer read them from the opening records. The line's own
/// amount is its TL; it is never computed from these two here.
/// </summary>
public sealed record NormalJournalDraftForeignRequestV1(Guid CurrencyId, string Amount, string ExchangeRate);

/// <summary>What the opening line says about its foreign amount.</summary>
public static class AccountingOpeningForeignLinesV1
{
    /// <summary>
    /// ASSUMPTION-ACL3-1: every invoice keeps its own rate, and the opening records state that rate without its day. The day written on the
    /// line is the opening's own accounting day and this type says so.
    /// </summary>
    public const string RateType = "opening-record";

    private const int AmountScale = 4;
    private const int RateScale = 8;
    private const decimal AmountLimit = 1_000_000_000_000_000m;
    private const decimal RateLimit = 100_000_000_000m;

    /// <summary>False when the amount or the rate cannot be stored exactly, or the currency is TL or missing.</summary>
    public static bool TryRead(NormalJournalDraftForeignRequestV1 request, DateOnly accountingDate, out AccountingForeignAmountV1? foreign)
    {
        ArgumentNullException.ThrowIfNull(request);
        foreign = null;
        if (request.CurrencyId == Guid.Empty || request.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            || !TryPositive(request.Amount, AmountScale, AmountLimit, out var amount)
            || !TryPositive(request.ExchangeRate, RateScale, RateLimit, out var rate))
        {
            return false;
        }

        foreign = new AccountingForeignAmountV1(request.CurrencyId, amount, rate, accountingDate, RateType,
            Contracts.AccountingFinanceRateV1.SourceDocument);
        return true;
    }

    /// <summary>The draft's lines for the comparison with the owners: a line with a foreign amount stands in that currency, any other in TL.</summary>
    internal static IEnumerable<TrialBalanceReadRowV1> InLineCurrency(NormalJournalDraftRecordV1 draft) =>
        draft.Request.Lines.Select((line, index) =>
        {
            var part = draft.Foreign?[index];
            var amount = part?.Amount ?? line.Amount!.Value;
            return new TrialBalanceReadRowV1(line.Account!.Value.AccountId, part?.CurrencyId ?? draft.Request.CurrencyId,
                line.Side == PostingSide.Debit ? amount : 0m, line.Side == PostingSide.Credit ? amount : 0m);
        });

    private static bool TryPositive(string? text, int scale, decimal limit, out decimal value)
    {
        value = 0m;
        return text is { Length: > 0 } && text.All(character => char.IsAsciiDigit(character) || character == '.')
            && text[0] != '.' && text[^1] != '.'
            && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
            && value > 0m && value < limit && decimal.Round(value, scale) == value;
    }
}

public enum AccountingOpeningForeignItemsStatusV1
{
    Read = 1,
    Unavailable = 2,
}

/// <summary>
/// The open items of one currency, rate and side as Finance states them. <paramref name="LocalAmount"/> is the sum of each item's own TL
/// (2 digits), so it can differ from amount × rate by at most half a kuruş for each of the <paramref name="Count"/> items; it is used as given.
/// </summary>
public sealed record AccountingOpeningForeignItemsV1(PostingSide Side, Guid CurrencyId, decimal Rate, decimal Amount, decimal LocalAmount, int Count);

/// <param name="ItemsWithoutRate">Foreign open items without a rate of their own: the opening waits until each has one.</param>
/// <param name="InstrumentsWithoutRule">Foreign cheques and notes whose place in the opening is not decided; the opening waits for the rule.</param>
public sealed record AccountingOpeningForeignItemsAnswerV1(AccountingOpeningForeignItemsStatusV1 Status,
    IReadOnlyList<AccountingOpeningForeignItemsV1> Items, int ItemsWithoutRate, int InstrumentsWithoutRule = 0)
{
    /// <summary>Every open item of the day in TL, receivable and payable apart; null while one of them has no TL amount. Only for the warning.</summary>
    public AccountingOpeningPartySidesV1? PartySides { get; init; }

    public static AccountingOpeningForeignItemsAnswerV1 Unavailable() => new(AccountingOpeningForeignItemsStatusV1.Unavailable, [], 0);
}

/// <summary>What the parties owe the company and what it owes them, in TL and never netted.</summary>
public sealed record AccountingOpeningPartySidesV1(decimal Receivable, decimal Payable);

/// <summary>
/// The two sides of the party accounts, shown only when one of them differs. The approval compares those accounts as one net group (kural, 19
/// December), so equal mistakes on both sides pass it: this names them to the approver and stops nothing.
/// </summary>
public sealed record AccountingOpeningPartySideWarningV1(string Receivable, string DraftReceivable, string ReceivableDifference,
    string Payable, string DraftPayable, string PayableDifference)
{
    public static AccountingOpeningPartySideWarningV1? Of(AccountingOpeningPartySidesV1? stated, NormalJournalDraftRecordV1 draft,
        IReadOnlySet<Guid> partyAccounts)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(partyAccounts);
        if (stated is null)
        {
            return null;
        }

        decimal Side(PostingSide side) => draft.Request.Lines.Where(line => line.Side == side && partyAccounts.Contains(line.Account!.Value.AccountId))
            .Sum(line => line.Amount!.Value);
        var (receivable, payable) = (Side(PostingSide.Debit), Side(PostingSide.Credit));
        return (receivable, payable) == (stated.Receivable, stated.Payable) ? null
            : new(Text(stated.Receivable), Text(receivable), Text(receivable - stated.Receivable),
                Text(stated.Payable), Text(payable), Text(payable - stated.Payable));
    }

    private static string Text(decimal value) => AccountingSubledgerReconciliationServiceV1.AmountText(value);
}

/// <summary>
/// Consumer-declared (Accounting) read answered over Finance's opening records of the cutoff day. It joins the caller's transaction, or opens
/// a serializable read of its own when the caller only reports (difference report, preparation) and has none. It writes nothing, carries no authority and never answers "none" when it cannot tell.
/// </summary>
public interface IAccountingOpeningForeignItemsReadPortV1
{
    Task<AccountingOpeningForeignItemsAnswerV1> ReadAsync(Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default);
}

/// <summary>The open items of one currency, rate and side, for the preparer to write as opening lines.</summary>
public sealed record AccountingOpeningForeignItemViewV1(string Side, Guid CurrencyId, string ExchangeRate, string Amount, string LocalAmount);

/// <summary>What the preparer sees of the foreign open items: Read with every item, or why there is none.</summary>
public sealed record AccountingOpeningForeignItemsViewV1(string Status, IReadOnlyList<AccountingOpeningForeignItemViewV1> Items, int ItemsWithoutRate)
{
    public const string Read = "Read";

    /// <summary>The caller has no reconciliation read; the figures are the report's.</summary>
    public const string Denied = "Denied";

    /// <summary>Finance or the approved cutoff date could not tell; never "none".</summary>
    public const string Unavailable = "Unavailable";

    public static AccountingOpeningForeignItemsViewV1 Without(string status) => new(status, [], 0);

    public static AccountingOpeningForeignItemsViewV1 Of(AccountingOpeningForeignItemsAnswerV1? answer) =>
        answer is not { Status: AccountingOpeningForeignItemsStatusV1.Read } ? Without(Unavailable) : new(Read,
        [
            .. answer.Items.OrderBy(item => item.CurrencyId).ThenBy(item => item.Rate).ThenBy(item => item.Side)
                .Select(item => new AccountingOpeningForeignItemViewV1(item.Side.ToString(), item.CurrencyId,
                    AccountingSubledgerReconciliationServiceV1.AmountText(item.Rate), AccountingSubledgerReconciliationServiceV1.AmountText(item.Amount),
                    AccountingSubledgerReconciliationServiceV1.AmountText(item.LocalAmount))),
        ], answer.ItemsWithoutRate);
}

/// <summary>One currency × rate × side: what the opening records say and what the draft's lines say, in the currency and in TL.</summary>
public sealed record AccountingOpeningForeignItemCheckV1(
    Guid CurrencyId, string ExchangeRate, string Side, string Amount, string DraftAmount, string LocalAmount, string DraftLocalAmount,
    [property: JsonIgnore] bool Equal);

public static class AccountingOpeningForeignItemComparisonV1
{
    /// <summary>
    /// Tolerance 0 in both amounts. A rate or side that only one of the two knows is a difference, so an average rate over several invoices
    /// does not pass. A line's own TL must be its amount × rate within the items' rounding: equal totals never
    /// hide TL moved from one account to another.
    /// </summary>
    public static IReadOnlyList<AccountingOpeningForeignItemCheckV1> Compare(NormalJournalDraftRecordV1 draft,
        IReadOnlyList<AccountingOpeningForeignItemsV1> items)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(items);
        var stated = items.GroupBy(item => (item.CurrencyId, item.Rate, item.Side))
            .ToDictionary(group => group.Key, group => (Amount: group.Sum(item => item.Amount), Lira: group.Sum(item => item.LocalAmount), Count: group.Sum(item => item.Count)));
        var drafted = draft.Request.Lines.Select((line, index) => (line, part: draft.Foreign?[index])).Where(entry => entry.part is not null)
            .GroupBy(entry => (entry.part!.CurrencyId, entry.part.Rate, entry.line.Side))
            .ToDictionary(group => group.Key,
                group => (Amount: group.Sum(entry => entry.part!.Amount), Lira: group.Sum(entry => entry.line.Amount!.Value),
                    Given: group.All(entry => entry.part!.Gives(entry.line.Amount!.Value, stated.GetValueOrDefault(group.Key).Count))));
        return
        [
            .. stated.Keys.Union(drafted.Keys).OrderBy(key => key.CurrencyId).ThenBy(key => key.Rate).ThenBy(key => key.Side).Select(key =>
            {
                var (expected, written) = (stated.GetValueOrDefault(key), drafted.GetValueOrDefault(key));
                return new AccountingOpeningForeignItemCheckV1(key.CurrencyId, Text(key.Rate), key.Side.ToString(), Text(expected.Amount),
                    Text(written.Amount), Text(expected.Lira), Text(written.Lira),
                    (expected.Amount, expected.Lira, true) == (written.Amount, written.Lira, written.Given));
            }),
        ];
    }

    private static string Text(decimal value) => AccountingSubledgerReconciliationServiceV1.AmountText(value);
}
