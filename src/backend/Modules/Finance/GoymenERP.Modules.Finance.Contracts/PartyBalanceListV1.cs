namespace GoymenERP.Modules.Finance.Contracts;

// YOL-D143 (Sinan, Issue #1189 comment 7871425141; E-31, H-7/E-45): the report centre's "Cari bakiye listesi". Every party
// account the caller names gets, PER CURRENCY, the party ledger's own all-time totals (the API-04 summary rule, FNS-D6:
// Toplam borç / Toplam alacak / Bakiye) and the informational TL equivalent of that currency's balance (FX-A, FNS-D160 /
// FNS-D163 / FNS-D164 through PartyTryEquivalentCalculatorV1). Currencies are never converted into one another or added
// together (OPEN-012 / AT-011); the TL figure is information only, never the balance of record. Nothing is written.

/// <summary>One party account of the context company (the account list comes from the Counterparty owner).</summary>
public sealed record FinancePartyAccountKeyV1(Guid PartyId, Guid CompanyAccountId);

public enum FinancePartyBalanceListOutcomeV1
{
    /// <summary>Fail-closed: a malformed request, a broken stored invariant or an unresolved company. No row is answered.</summary>
    Unavailable = 0,
    Found = 1,

    /// <summary>More accounts were named than <see cref="PartyBalanceListRules.MaximumAccounts"/>; refused, never cut.</summary>
    TooManyAccounts = 2,
}

/// <summary>Whether one account's summary could be given.</summary>
public enum FinancePartyBalanceListAccountStateV1
{
    Calculated = 1,

    /// <summary>
    /// The account has more recorded facts than <see cref="PartyBalanceRules.MaximumFacts"/>: like the single-account summary it
    /// is refused rather than summed from a cut set. The account stays in the list, marked, never dropped silently.
    /// </summary>
    TooManyFacts = 2,
}

/// <summary>
/// One currency of one account: the ledger's exact non-negative totals and balance (invariant text, no rounding), the balance
/// side from the company's view, and that balance's informational TL equivalent (its own state and rate day: a missing rate is
/// <see cref="PartyTryEquivalentState.Unavailable"/>, never guessed or taken from another day).
/// </summary>
public sealed record FinancePartyBalanceListCurrencyV1(
    Guid CurrencyId,
    string DebitTotal,
    string CreditTotal,
    PartyLedgerBalanceSide BalanceSide,
    string Balance,
    PartyTryEquivalentV1 TryEquivalent);

/// <summary>
/// One account. <see cref="Currencies"/> is empty for an account with no recorded fact (the list shows it with zero) and for a
/// <see cref="FinancePartyBalanceListAccountStateV1.TooManyFacts"/> account (the list shows it as not calculated).
/// </summary>
public sealed record FinancePartyBalanceListAccountV1(
    Guid PartyId,
    Guid CompanyAccountId,
    FinancePartyBalanceListAccountStateV1 State,
    IReadOnlyList<FinancePartyBalanceListCurrencyV1> Currencies);

/// <param name="RateDay">The business day (Europe/Istanbul) whose TCMB forex selling rate converts every row; null only when
/// the business day itself could not be resolved (then every non-zero foreign-currency TL figure is unavailable).</param>
/// <param name="ZeroTryEquivalent">The TL figure of an account with no recorded fact (zero, calculated for the same day).</param>
public sealed record FinancePartyBalanceListAnswerV1(
    FinancePartyBalanceListOutcomeV1 Outcome,
    Guid CompanyId,
    DateOnly? RateDay,
    PartyTryEquivalentV1? ZeroTryEquivalent,
    IReadOnlyList<FinancePartyBalanceListAccountV1> Accounts);

public static class PartyBalanceListRules
{
    /// <summary>
    /// ASSUMPTION-FIN-BALANCE-LIST-ACCOUNTS (technical, reversible; YOL-D143): one party balance list run summarizes at most
    /// this many party accounts, each through the per-account all-time summary (a bounded number of reads per account). A
    /// company with more accounts is refused as a whole (<see cref="FinancePartyBalanceListOutcomeV1.TooManyAccounts"/>) rather
    /// than shown as a cut list. Not a business policy — a run-time guard until the totals are kept incrementally.
    /// </summary>
    public const int MaximumAccounts = 2000;
}

/// <summary>
/// YOL-D143: the Finance-owned read behind the report centre's party balance list. It carries NO authority (the report centre
/// measures the party ledger read and amount permissions company-wide before and after asking), reads only the server-resolved
/// context company's facts, creates nothing, and answers each named account with the single-account summary's own rule
/// (<see cref="IPartyLedgerService.SummarizeAuthorizedAsync"/>): there is no second formula.
/// </summary>
public interface IFinancePartyBalanceListReadPortV1
{
    /// <summary>Every named account (distinct, non-empty ids) in the order named; a broken invariant fails the whole answer.</summary>
    Task<FinancePartyBalanceListAnswerV1> SummarizeAsync(IReadOnlyList<FinancePartyAccountKeyV1> accounts,
        CancellationToken cancellationToken = default);
}
