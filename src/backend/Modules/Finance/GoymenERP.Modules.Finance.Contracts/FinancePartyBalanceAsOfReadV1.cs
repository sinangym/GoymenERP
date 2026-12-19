namespace GoymenERP.Modules.Finance.Contracts;

// İP-08 / M1 (SINAN-CEVAP #1189 7873792060, item 1: the party control accounts are reconciled as ONE "cari" group): the
// company's party balance through a date, per currency. It is the party ledger's own closing balance through that date
// (the same facts and the same rule the period carry snapshot reads, FNS-D42 boundary read) for every party account that
// has a recorded fact, added per currency and never converted (FNS-D6). No new formula: the side of each account's
// closing balance (debit: the party owes, credit: the company owes) is kept as the ledger states it.

/// <summary>
/// One currency of the company's party balance: <see cref="Balance"/> is the net of every party account's closing balance
/// through the date (debit balances minus credit balances), its side and amount withheld without the ledger amount grant.
/// </summary>
public sealed record FinancePartyBalanceAsOfCurrencyV1(Guid CurrencyId, PartyLedgerBalanceView Balance);

/// <summary>The context company's party balance through <see cref="ThroughDate"/> (inclusive).</summary>
public sealed record FinancePartyBalanceAsOfViewV1(
    Guid CompanyId,
    DateOnly ThroughDate,
    int PartyAccountCount,
    IReadOnlyList<FinancePartyBalanceAsOfCurrencyV1> Currencies);

public static class FinancePartyBalanceAsOfRules
{
    /// <summary>
    /// ASSUMPTION-FIN-PARTY-BALANCE-ASOF-CAP (technical, reversible; the same shape as
    /// <see cref="PartyAccountReadRules.MaximumOpenItems"/>): the read reads at most this many party accounts. Beyond it the
    /// read is Unavailable, never cut, because a cut total would be a wrong balance. Not a business policy.
    /// </summary>
    public const int MaximumPartyAccounts = 20000;
}

/// <summary>
/// The dated company-wide party balance. Behind the party ledger's authorities: <c>ReadPartyLedger</c> measured before
/// and after the reads (Denied without it), every amount only with <c>ReadPartyLedgerAmount</c> (otherwise each currency's
/// balance is <c>Redacted</c>). A party account the ledger cannot tell (an unknown fact, more facts than
/// <see cref="PartyBalanceRules.MaximumFacts"/>) makes the whole answer Unavailable, never a partial total.
/// </summary>
public interface IFinancePartyBalanceAsOfReadV1
{
    Task<ReadResult<FinancePartyBalanceAsOfViewV1>> ReadAuthorizedAsync(FinanceContext context, DateOnly throughDate,
        CancellationToken cancellationToken);
}
