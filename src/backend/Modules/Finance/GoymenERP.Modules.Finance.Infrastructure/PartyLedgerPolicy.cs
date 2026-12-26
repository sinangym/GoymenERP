using System.Numerics;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// One recorded Finance fact of a party account as the ledger reads it; a projection — no amount leaves unless
/// disclosed. The amount is the stored exact text of the fact (a POS receipt's gross, DEC-FIN-014).
/// </summary>
internal sealed record PartyLedgerFact(
    PartyLedgerEntryKind Kind,
    Guid EntryId,
    DateOnly OccurredOn,
    DateTimeOffset RecordedAtUtc,
    Guid CurrencyId,
    string AmountText,
    Guid SourceId,
    Guid? ReversesSourceId,
    Guid? InstrumentId,
    Guid? DocumentId,
    DateOnly? DueOn);

/// <summary>Exact balance carried into a date range; never represented as a new economic fact.</summary>
internal sealed record PartyLedgerOpeningBalance(Guid CurrencyId, PartyLedgerBalanceSide Side, string AmountText);

/// <summary>
/// The first-release party ledger, pure: each currency's facts in date order (then the recording instant, the kind and
/// the id, so the order never depends on the database), a running balance starting at the verified FNS-D42 carry
/// when present, and range-only debit / credit totals and closing balance. Exact decimal text only — no
/// floating point, no rounding, no local digit limit; currencies are never converted or added (OPEN-012). Every
/// amount of a currency, a zero included, is written at the widest scale that currency's facts carry.
/// <para>
/// The side of a row follows its kind, from the company's view of the party's account: a receivable open item (the
/// party's sales invoice installment) and a payment to the party are debit (borç); a receipt, a cheque / note collection
/// and a payable open item (the party's purchase invoice installment, MOD-15) are credit (alacak); a reversal is the
/// reverse side of the receipt it reverses (debit), as its own row — the original row stays as it was recorded. An
/// given instrument (P2-f1b) is debit when given and credit, as its own row, when it is returned or cancelled. A customer
/// instrument endorsed to a supplier (P2-f1a) is credit on the customer's account and debit on the supplier's, and its
/// dishonour after the endorsement the reverse of both, each as its own row. P2-f2: an opening cheque / note writes its
/// opening receivable (debit) and its closure by the instrument (credit) on the opening date, a dishonour or return of it
/// the re-opened receivable (debit); an opening given instrument the supplier's opening debt (credit) beside its issue. An
/// invoice cancellation (F2b, SAT-D96) is likewise its own row on the reverse side of the open item it reverses, and so
/// is an approved payment reversal (API-23: credit, the reverse of the payment's debit). An approved party opening
/// balance (FIN-S9, FNS-D84) is its own "opening" row on its direction's side, and its approved reversal (FNS-D85) its own
/// row on the reverse side.
/// </para>
/// </summary>
internal static class PartyLedgerPolicy
{
    public static PartyLedgerSide SideOf(PartyLedgerEntryKind kind) => kind switch
    {
        PartyLedgerEntryKind.OpenItem => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.ManualReceipt => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.ManualReceiptReversal => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.CustomerInstrumentCollection => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.ManualBankPayment => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.PayableOpenItem => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.OpenItemCancellation => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.PayableOpenItemCancellation => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.ManualBankPaymentReversal => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.OpeningBalanceDebit => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.OpeningBalanceCredit => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.OpeningBalanceDebitReversal => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.OpeningBalanceCreditReversal => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.BalanceTransferDebit => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.BalanceTransferCredit => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.GivenInstrumentIssue => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.GivenInstrumentReversal => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.CurrencyConversionDebit => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.CurrencyConversionCredit => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.CurrencyConversionReversalDebit => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.CurrencyConversionReversalCredit => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.CustomerInstrumentEndorsement => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.EndorsedInstrumentToSupplier => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.EndorsedInstrumentToSupplierReversal => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.OpeningInstrumentReceivable => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.OpeningInstrumentClosure => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.OpeningInstrumentReopened => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.OpeningGivenInstrumentDebt => PartyLedgerSide.Credit,
        PartyLedgerEntryKind.ExpensePaymentReceivable => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.CompanyCardPayment => PartyLedgerSide.Debit,
        PartyLedgerEntryKind.CompanyCardPaymentCancellation => PartyLedgerSide.Credit,
        _ => throw new InvalidOperationException("Cari ekstre satır türü tanınmadı; ekstre hesaplanmaz."),
    };

    public static IReadOnlyList<PartyLedgerCurrency> Build(IEnumerable<PartyLedgerFact> facts, AmountDisclosure disclosure,
        IReadOnlyList<PartyLedgerOpeningBalance>? opening = null)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var byCurrency = facts.ToLookup(x => x.CurrencyId);
        var openings = (opening ?? []).ToLookup(x => x.CurrencyId);
        return byCurrency.Select(x => x.Key).Union(openings.Select(x => x.Key)).OrderBy(x => x)
            .Select(id => Currency(id, byCurrency[id], disclosure, opening is null ? null : openings[id])).ToArray();
    }

    private static PartyLedgerCurrency Currency(Guid currencyId, IEnumerable<PartyLedgerFact> facts,
        AmountDisclosure disclosure, IEnumerable<PartyLedgerOpeningBalance>? opening)
    {
        var ordered = facts
            .OrderBy(fact => fact.OccurredOn)
            .ThenBy(fact => fact.RecordedAtUtc)
            .ThenBy(fact => fact.Kind)
            .ThenBy(fact => fact.EntryId)
            .Select(fact => (Fact: fact, Amount: Parse(fact.AmountText)))
            .ToList();
        var starts = (opening ?? []).Select(value =>
        {
            if (value.CurrencyId == Guid.Empty || !FinanceExactDecimalText.TryParseNonNegative(value.AmountText, out var amount)
                || (amount.IsZero ? value.Side != PartyLedgerBalanceSide.Zero
                    : value.Side is not (PartyLedgerBalanceSide.Debit or PartyLedgerBalanceSide.Credit)))
                throw new InvalidOperationException("Cari devir başlangıç bakiyesi doğrulanamadı.");
            return (value.Side, Amount: amount);
        }).ToArray();
        var scale = Math.Max(ordered.Count == 0 ? 0 : ordered.Max(item => item.Amount.Scale),
            starts.Length == 0 ? 0 : starts.Max(item => item.Amount.Scale));

        var entries = new List<PartyLedgerEntry>(ordered.Count);
        var balance = starts.Aggregate(BigInteger.Zero, (sum, value) => sum
            + (value.Side == PartyLedgerBalanceSide.Credit ? -1 : 1)
            * value.Amount.Unscaled * BigInteger.Pow(10, scale - value.Amount.Scale));
        var openingBalance = opening is null ? null : Balance(balance, scale, currencyId, disclosure);
        var debit = BigInteger.Zero;
        var credit = BigInteger.Zero;
        foreach (var (fact, amount) in ordered)
        {
            var side = SideOf(fact.Kind);
            var value = amount.Unscaled * BigInteger.Pow(10, scale - amount.Scale);
            if (side == PartyLedgerSide.Debit)
            {
                debit += value;
                balance += value;
            }
            else
            {
                credit += value;
                balance -= value;
            }

            entries.Add(new PartyLedgerEntry(fact.Kind, fact.EntryId, fact.OccurredOn, fact.RecordedAtUtc, side,
                Amount(value, scale, currencyId, disclosure), Balance(balance, scale, currencyId, disclosure),
                fact.SourceId, fact.ReversesSourceId, fact.InstrumentId, fact.DocumentId, fact.DueOn));
        }

        return new PartyLedgerCurrency(currencyId, entries, Amount(debit, scale, currencyId, disclosure),
            Amount(credit, scale, currencyId, disclosure), Balance(balance, scale, currencyId, disclosure), openingBalance);
    }

    private static FinanceExactDecimalText Parse(string amountText) =>
        // A stored fact passed its profile's exact scale; anything else is a broken invariant, never a 0.
        FinanceExactDecimalText.TryParsePositive(amountText, out var amount)
            ? amount
            : throw new InvalidOperationException("Cari ekstre tutarı okunamadı; ekstre hesaplanmaz.");

    private static AmountView Amount(BigInteger value, int scale, Guid currencyId, AmountDisclosure disclosure) =>
        disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible,
                new MoneyText(new FinanceExactDecimalText(BigInteger.Abs(value), scale).Text, currencyId))
            : new AmountView(disclosure, null);

    /// <summary>The balance's side is derived from the amounts, so it is withheld together with them.</summary>
    private static PartyLedgerBalanceView Balance(BigInteger value, int scale, Guid currencyId, AmountDisclosure disclosure) =>
        disclosure == AmountDisclosure.Visible
            ? new PartyLedgerBalanceView(
                value.Sign switch
                {
                    > 0 => PartyLedgerBalanceSide.Debit,
                    < 0 => PartyLedgerBalanceSide.Credit,
                    _ => PartyLedgerBalanceSide.Zero,
                },
                Amount(value, scale, currencyId, disclosure))
            : new PartyLedgerBalanceView(null, new AmountView(disclosure, null));
}
