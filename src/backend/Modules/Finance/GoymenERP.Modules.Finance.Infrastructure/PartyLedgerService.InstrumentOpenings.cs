using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// P2-f2 (SINAN-CEVAP 7545199574 item 1, 7555933914 items 4-6): the party rows of the opening instruments, each amount once.
/// <list type="bullet">
/// <item>An opening received cheque / note in the portfolio or at the bank (opening status 1 or 2): the customer's opening
/// receivable (debit) and its closure by the instrument (credit), both on the opening date — the balance equals Mikro's.
/// Its later collection writes no money event, so it credits nothing; an endorsement after the opening writes only the
/// supplier's row (the customer's credit happened at the opening, see <see cref="EndorsementFactsOf"/>).</item>
/// <item>When such an instrument is dishonoured or returned from the portfolio / bank, the receivable re-opens (debit) on
/// the step's date; after an endorsement the endorsed dishonour's own reversal rows re-open it instead. The same step
/// writes one open item for it (aging, collections, risk); this ledger never reads that open item.</item>
/// <item>An opening own given cheque / note: the supplier's opening debt (credit) on the opening date beside the issue's
/// debit row (the balance does not move); its payment is a bank outflow only.</item>
/// <item>An opening endorsed or bounced / protested instrument writes no opening row (its balances stay as Mikro's: the
/// receivables and payables opening files carry them).</item>
/// <item>An opening reversal (<c>OpeningReversed</c>) writes nothing: the rows above cancel out and stay as recorded.</item>
/// </list>
/// </summary>
public sealed partial class PartyLedgerService
{
    private const int OpeningInPortfolio = (int)CustomerInstrumentStatus.InPortfolio;

    /// <summary>
    /// SINAN-CEVAP 7591553851 item 2: the open item a re-opening step writes beside its ledger row. The ledger's fact is the
    /// movement's own row (<see cref="PartyLedgerEntryKind.OpeningInstrumentReopened"/>, or the endorsed dishonour's
    /// reversal), so the open item reads are not turned into a second debit.
    /// </summary>
    private const string ReopenedOpeningReceivableKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
    private const int OpeningAtBank = (int)CustomerInstrumentStatus.AtBankForCollection;

    /// <summary>
    /// The account's opening instrument rows dated within [<paramref name="from"/>, <paramref name="to"/>] (no range: all),
    /// at most <paramref name="take"/> of each query, in a stable order.
    /// </summary>
    private async Task<IReadOnlyList<PartyLedgerFact>> InstrumentOpeningFactsAsync(Guid partyId, Guid accountId, DateOnly? from,
        DateOnly? to, int take, CancellationToken cancellationToken)
    {
        var lower = from ?? DateOnly.MinValue;
        var upper = to ?? DateOnly.MaxValue;
        var received = await dbContext.CustomerInstruments.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId && row.OpeningOn != null
                && (row.OpeningStatus == OpeningInPortfolio || row.OpeningStatus == OpeningAtBank)
                && row.OpeningOn >= lower && row.OpeningOn <= upper)
            .OrderBy(row => row.OpeningOn).ThenBy(row => row.Id)
            .Take(take)
            .Select(row => new { row.Id, row.CurrencyId, row.AmountText, OpeningOn = row.OpeningOn!.Value, row.ReceivedAtUtc })
            .ToListAsync(cancellationToken);
        var reopened = await (
                from movement in dbContext.CustomerInstrumentMovements.AsNoTracking()
                join instrument in dbContext.CustomerInstruments.AsNoTracking() on movement.InstrumentId equals instrument.Id
                where instrument.PartyId == partyId && instrument.CompanyAccountId == accountId
                    && (instrument.OpeningStatus == OpeningInPortfolio || instrument.OpeningStatus == OpeningAtBank)
                    && (movement.FromStatus == OpeningInPortfolio || movement.FromStatus == OpeningAtBank)
                    && (movement.ToStatus == (int)CustomerInstrumentStatus.Bounced
                        || movement.ToStatus == (int)CustomerInstrumentStatus.Protested
                        || movement.ToStatus == (int)CustomerInstrumentStatus.ReturnedToCustomer)
                    && movement.OccurredOn >= lower && movement.OccurredOn <= upper
                orderby movement.OccurredOn, movement.Id
                select new { movement.Id, movement.InstrumentId, instrument.CurrencyId, instrument.AmountText, movement.OccurredOn, movement.RecordedAtUtc })
            .Take(take)
            .ToListAsync(cancellationToken);
        var given = await dbContext.GivenInstruments.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId && row.OpeningOn != null
                && row.OpeningOn >= lower && row.OpeningOn <= upper)
            .OrderBy(row => row.OpeningOn).ThenBy(row => row.Id)
            .Take(take)
            .Select(row => new { row.Id, row.CurrencyId, row.AmountText, OpeningOn = row.OpeningOn!.Value, row.IssuedAtUtc })
            .ToListAsync(cancellationToken);

        var facts = new List<PartyLedgerFact>(received.Count * 2 + reopened.Count + given.Count);
        foreach (var row in received)
        {
            facts.Add(new PartyLedgerFact(PartyLedgerEntryKind.OpeningInstrumentReceivable,
                FinanceInstrumentOpeningBatchService.Derive(row.Id, "ledger-receivable", 1), row.OpeningOn, row.ReceivedAtUtc,
                row.CurrencyId, row.AmountText, row.Id, null, row.Id, null, null));
            facts.Add(new PartyLedgerFact(PartyLedgerEntryKind.OpeningInstrumentClosure,
                FinanceInstrumentOpeningBatchService.Derive(row.Id, "ledger-closure", 1), row.OpeningOn, row.ReceivedAtUtc,
                row.CurrencyId, row.AmountText, row.Id, null, row.Id, null, null));
        }

        facts.AddRange(reopened.Select(row => new PartyLedgerFact(PartyLedgerEntryKind.OpeningInstrumentReopened, row.Id,
            row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.InstrumentId, row.InstrumentId,
            row.InstrumentId, null, null)));
        facts.AddRange(given.Select(row => new PartyLedgerFact(PartyLedgerEntryKind.OpeningGivenInstrumentDebt,
            FinanceInstrumentOpeningBatchService.Derive(row.Id, "ledger-opening-debt", 1), row.OpeningOn, row.IssuedAtUtc,
            row.CurrencyId, row.AmountText, row.Id, null, row.Id, null, null)));
        return facts;
    }
}
