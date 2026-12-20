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

/// <summary>
/// İP-08 / M1c (SINAN-CEVAP #1189 7884027915 item 5, option (a): the late-acceptance difference is shown with a note):
/// one currency of the official invoice open items that the party ledger has NOT yet counted through the date because
/// Finance admitted (accepted) them after it, although their recorded economic (document) date is on or before it.
/// <see cref="Amount"/> is the net of their recorded original amounts in the ledger's own sides (a receivable item is a
/// debit, a payable item a credit), withheld (<c>Redacted</c>) without the ledger amount grant. Information only: it is
/// not part of <see cref="FinancePartyBalanceAsOfCurrencyV1.Balance"/> and changes no balance.
/// </summary>
public sealed record FinancePartyLateAcceptanceV1(Guid CurrencyId, int OpenItemCount, PartyLedgerBalanceView Amount);

/// <summary>
/// The context company's party balance through <see cref="ThroughDate"/> (inclusive). <see cref="LateAcceptances"/> lists,
/// per currency, the invoice open items accepted after the date with a document date on or before it (empty when none).
/// </summary>
public sealed record FinancePartyBalanceAsOfViewV1(
    Guid CompanyId,
    DateOnly ThroughDate,
    int PartyAccountCount,
    IReadOnlyList<FinancePartyBalanceAsOfCurrencyV1> Currencies,
    IReadOnlyList<FinancePartyLateAcceptanceV1> LateAcceptances);

public static class FinancePartyBalanceAsOfRules
{
    /// <summary>
    /// ASSUMPTION-FIN-PARTY-BALANCE-ASOF-CAP (technical, reversible; the same shape as
    /// <see cref="PartyAccountReadRules.MaximumOpenItems"/>): the read reads at most this many party accounts. Beyond it the
    /// read is Unavailable, never cut, because a cut total would be a wrong balance. Not a business policy.
    /// </summary>
    public const int MaximumPartyAccounts = 20000;

    /// <summary>
    /// The official invoice open item kinds whose late acceptance is noted (M1c): the ledger dates them by their admission
    /// day, their accounting voucher by the invoice's document date. Opening and instrument items are not invoices.
    /// </summary>
    public static IReadOnlyList<string> LateAcceptanceSourceKinds { get; } =
    [
        FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
        FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
    ];
}

/// <summary>
/// The dated company-wide party balance. Behind the party ledger's authorities: <c>ReadPartyLedger</c> measured before
/// and after the reads (Denied without it), every amount only with <c>ReadPartyLedgerAmount</c> (otherwise each currency's
/// balance is <c>Redacted</c>). A party account the ledger cannot tell (an unknown fact, more facts than
/// <see cref="PartyBalanceRules.MaximumFacts"/>) makes the whole answer Unavailable, never a partial total. The same cap
/// bounds the late-acceptance note: more noted items than it make the answer Unavailable, never a cut note.
/// </summary>
public interface IFinancePartyBalanceAsOfReadV1
{
    Task<ReadResult<FinancePartyBalanceAsOfViewV1>> ReadAuthorizedAsync(FinanceContext context, DateOnly throughDate,
        CancellationToken cancellationToken);
}
