using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// First-release customer / party ledger ("cari hesap ekstresi"). A READ over Finance's own recorded facts only — the
// money events of recorded receipts, their reversals and cheque / note collections, the outgoing money events of
// recorded payments, and the admitted open items — never a draft, never a second copy of a fact. DEC-FIN-006: an F-03
// allocation is not a ledger movement (it only applies an existing source to an open item), so it is not a row and
// never moves the balance. FNS-D42: a real, unreversed period carry can supply the range opening balance; it is a
// boundary proof, not another movement. Without that proof the legacy zero start remains explicit. OPEN-012: currencies are never converted or added — every
// currency has its own rows, totals and balance.

/// <summary>What recorded Finance fact a ledger row is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyLedgerEntryKind>))]
public enum PartyLedgerEntryKind
{
    /// <summary>
    /// An admitted RECEIVABLE open item (an approved sales invoice installment, DEC-FIN-005): the party's debt — debit.
    /// </summary>
    OpenItem = 1,

    /// <summary>A recorded manual bank / POS receipt's money event: the party's credit (POS: the gross, DEC-FIN-014).</summary>
    ManualReceipt = 2,

    /// <summary>The counter-event of an approved FIN-T06 reversal: its own row, the reverse side of the original.</summary>
    ManualReceiptReversal = 3,

    /// <summary>A customer cheque / note collection's money event (DEC-FIN-016): the party's credit at face value.</summary>
    CustomerInstrumentCollection = 4,

    /// <summary>A recorded manual outgoing bank payment's money event (R47): the payment to the party.</summary>
    ManualBankPayment = 5,

    /// <summary>
    /// An admitted PAYABLE open item (a supplier invoice installment, MOD-15): the company's debt to the party — credit.
    /// </summary>
    PayableOpenItem = 6,

    /// <summary>
    /// F2b (SAT-D96): the reversal of a RECEIVABLE open item whose sales invoice was cancelled — its own row on the
    /// cancellation's business day (Europe/Istanbul), the original amount on the reverse side (credit); the open item's row stays as recorded.
    /// </summary>
    OpenItemCancellation = 7,

    /// <summary>F2b: the reversal of a PAYABLE open item whose purchase invoice was cancelled — debit.</summary>
    PayableOpenItemCancellation = 8,

    /// <summary>
    /// API-23: the counter-event of an approved payment reversal — its own row, the reverse side of the original
    /// payment (credit); the payment's row stays as recorded.
    /// </summary>
    ManualBankPaymentReversal = 9,

    /// <summary>
    /// FIN-S9 (FNS-D84): an approved party opening balance whose direction is Debit (the party owes the company) — its
    /// "opening" (Açılış) row on the opening's AsOfDate, debit.
    /// </summary>
    OpeningBalanceDebit = 10,

    /// <summary>FIN-S9 (FNS-D84): an approved party opening balance whose direction is Credit — credit.</summary>
    OpeningBalanceCredit = 11,

    /// <summary>
    /// FIN-S9 (FNS-D85): the reversal of a Debit opening — its own row on the opening's AsOfDate, credit; the opening's row
    /// stays as recorded.
    /// </summary>
    OpeningBalanceDebitReversal = 12,

    /// <summary>FIN-S9 (FNS-D85): the reversal of a Credit opening — debit.</summary>
    OpeningBalanceCreditReversal = 13,
    /// <summary>KLN-D71: one side of the explicit full party-balance transfer; no bank or money event is copied.</summary>
    BalanceTransferDebit = 14,
    BalanceTransferCredit = 15,

    /// <summary>
    /// P2-f1b (SINAN-CEVAP 7555933914 item 3): an own cheque / note given to the supplier — the supplier's debt closes when
    /// it is given, so it is a debit like a payment to the party. Its own row; the bank payment at maturity is not a
    /// party row.
    /// </summary>
    GivenInstrumentIssue = 16,

    /// <summary>P2-f1b: a given instrument returned or cancelled — its own row on the reverse side (credit).</summary>
    GivenInstrumentReversal = 17,

    /// <summary>
    /// FX-D (FNS-D159, FNS-D6): one side of a cross-currency allocation, derived from the allocation (no money event).
    /// A receipt applied to a foreign item is a debit in the receipt's currency and a credit in the item's; a payment is
    /// the reverse. Each currency's balance then matches its open items. <c>EntryId</c> is the allocation.
    /// </summary>
    CurrencyConversionDebit = 18,

    /// <summary>FX-D: the other side of a cross-currency allocation (see <see cref="CurrencyConversionDebit"/>) — credit.</summary>
    CurrencyConversionCredit = 19,

    /// <summary>FX-D: a released cross-currency allocation — its own row on the reverse side of a conversion credit (debit).</summary>
    CurrencyConversionReversalDebit = 20,

    /// <summary>FX-D: a released cross-currency allocation — its own row on the reverse side of a conversion debit (credit).</summary>
    CurrencyConversionReversalCredit = 21,

    /// <summary>
    /// P2-f1a (SINAN-CEVAP 7555933914 item 1): the CUSTOMER's row of a cheque / note endorsed to a supplier — the
    /// receivable closes as if collected (credit). Read from the one endorsement movement; no money event exists.
    /// </summary>
    CustomerInstrumentEndorsement = 22,

    /// <summary>P2-f1a: the SUPPLIER's row of the same endorsement — the debt closes like an own cheque given (debit).</summary>
    EndorsedInstrumentToSupplier = 23,

    /// <summary>
    /// P2-f1a: the endorsed instrument came back unpaid — the customer's receivable re-opens (debit), its own row.
    /// </summary>
    CustomerInstrumentEndorsementReversal = 24,

    /// <summary>P2-f1a: the same dishonour on the supplier's side — the debt re-opens (credit), its own row.</summary>
    EndorsedInstrumentToSupplierReversal = 25,

    /// <summary>
    /// P2-f2 (SINAN-CEVAP 7545199574 item 1): an opening received cheque / note in the portfolio or at the bank — the
    /// customer's opening receivable written at its face value on the opening date (debit), closed at once by
    /// <see cref="OpeningInstrumentClosure"/> (Mikro's way: the balance equals Mikro's).
    /// </summary>
    OpeningInstrumentReceivable = 26,

    /// <summary>P2-f2: the same instrument closing that opening receivable (credit); its later collection credits nothing.</summary>
    OpeningInstrumentClosure = 27,

    /// <summary>
    /// P2-f2 (7545199574 item 1 (4)): an instrument that closed its receivable at the opening was dishonoured or returned
    /// to the customer — the receivable re-opens (debit), its own row.
    /// </summary>
    OpeningInstrumentReopened = 28,

    /// <summary>
    /// P2-f2 (SINAN-CEVAP 7555933914 item 4): an opening own given cheque / note — the supplier's opening debt written on the
    /// opening date (credit), closed at once by the instrument's issue row (<see cref="GivenInstrumentIssue"/>).
    /// </summary>
    OpeningGivenInstrumentDebt = 29,

    /// <summary>
    /// FNS-D249 (2a): a direct expense payment made to this party and rejected after its record — the amount did not come back
    /// into the cash or bank account; the party owes it (debit), on the rejection day. The payment itself is not a party row.
    /// </summary>
    ExpensePaymentReceivable = 30,

    /// <summary>
    /// KK-1b (FNS-D201): the supplier's invoice paid by the company card — the
    /// supplier's debt closes and becomes card debt (no money moves) — debit, on the card payment's day.
    /// </summary>
    CompanyCardPayment = 31,

    /// <summary>KK-1b: a cancelled company card payment — the supplier's debt returns on the cancellation day — credit.</summary>
    CompanyCardPaymentCancellation = 32,
}

/// <summary>The column a row is written in, from the company's view of the party's account: borç / alacak.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyLedgerSide>))]
public enum PartyLedgerSide
{
    Debit = 1,
    Credit = 2,
}

/// <summary>The side of a balance: zero, a debit balance (the party owes) or a credit balance.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyLedgerBalanceSide>))]
public enum PartyLedgerBalanceSide
{
    Zero = 0,
    Debit = 1,
    Credit = 2,
}

/// <summary>
/// How the range's first balance is found. The legacy wire value remains when there is no applicable actual carry.
/// A real period carry and subsequent recorded facts before the requested range supply PeriodClosureVoucher.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<PartyLedgerCarryForward>))]
public enum PartyLedgerCarryForward
{
    NoneOpen018 = 1,
    PeriodClosureVoucher = 2,
}

/// <summary>
/// One party account of the context company and an inclusive business-date range. AG-029 (FNS-D163, FNS-D189, FNS-D205):
/// <paramref name="RateDay"/> is the day whose TCMB forex selling rate the informational TL equivalents use; null is the
/// company's business day of the read.
/// </summary>
public sealed record PartyLedgerRequest(Guid PartyId, Guid CompanyAccountId, DateOnly From, DateOnly To, DateOnly? RateDay = null);

/// <summary>
/// A balance: its side and its non-negative amount. Without the ledger amount grant both are withheld — the side of a
/// balance is derived from the amounts, so it is <c>null</c> whenever the amount is not <c>Visible</c>.
/// </summary>
public sealed record PartyLedgerBalanceView(PartyLedgerBalanceSide? Side, AmountView Amount);

/// <summary>
/// One recorded fact. <paramref name="EntryId"/> is the fact's own id (the money event or the open item);
/// <paramref name="SourceId"/> is what the row opens: the receipt source (receipt, reversal, collection), the payment,
/// or the open item. <paramref name="ReversesSourceId"/> names the original of a reversal row; <paramref name="InstrumentId"/>
/// the collected cheque / note; <paramref name="DocumentId"/> and <paramref name="DueOn"/> the open item's official
/// document and installment due date. An open item's <paramref name="OccurredOn"/> is the business day Finance admitted it
/// (the source contract carries no document date yet — see the module README). F2b: a cancellation row's
/// <paramref name="EntryId"/>, <paramref name="SourceId"/> and <paramref name="ReversesSourceId"/> are the reversed open
/// item (one open item is reversed at most once, so kind and id name the row), its <paramref name="DocumentId"/> the
/// cancelled invoice, its <paramref name="DueOn"/> null, its <paramref name="OccurredOn"/> the business day of the cancellation.
/// </summary>
public sealed record PartyLedgerEntry(
    PartyLedgerEntryKind Kind,
    Guid EntryId,
    DateOnly OccurredOn,
    DateTimeOffset RecordedAtUtc,
    PartyLedgerSide Side,
    AmountView Amount,
    PartyLedgerBalanceView RunningBalance,
    Guid SourceId,
    Guid? ReversesSourceId,
    Guid? InstrumentId,
    Guid? DocumentId,
    DateOnly? DueOn,
    // AG-029: the row's informational TL equivalent (its own amount at the currency block's rate, rounded to kuruş half away
    // from zero, FNS-D164); present only when the block's TryEquivalent is Calculated. Never part of any balance.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TryAmount = null);

/// <summary>One currency's rows in date order, their debit and credit totals, and the range's closing balance.</summary>
public sealed record PartyLedgerCurrency(
    Guid CurrencyId,
    IReadOnlyList<PartyLedgerEntry> Entries,
    AmountView DebitTotal,
    AmountView CreditTotal,
    PartyLedgerBalanceView ClosingBalance,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyLedgerBalanceView? OpeningBalance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyLedgerCurrencyTryV1? TryEquivalent = null);

/// <summary>
/// AG-029 (FNS-D163, FNS-D189, FNS-D205): the informational TL summary of one currency block of the statement, at the TCMB
/// forex selling rate (FNS-D160) of <see cref="RateDay"/>. Balances stay in their currency and are never converted or added
/// across currencies (FNS-D6); these figures are only information. <see cref="DebitTotal"/> and <see cref="CreditTotal"/> are
/// the sums of the rows' rounded TL equivalents (FNS-D164: each item rounded on its own, then added); the opening and closing
/// balances are each one item converted and rounded. A TRY block is its own TL equivalent (<see cref="Rate"/> null).
/// <see cref="PartyTryEquivalentState.Unavailable"/> ("kur yok"): the day's rate was not found — no TL figure is given for the
/// block or its rows, and nothing is taken from another day. <see cref="PartyTryEquivalentState.Withheld"/>: the amounts are
/// not disclosed, so neither are their TL equivalents.
/// </summary>
public sealed record PartyLedgerCurrencyTryV1(
    PartyTryEquivalentState State,
    DateOnly? RateDay,
    string? Rate,
    string? DebitTotal,
    string? CreditTotal,
    PartyLedgerTryBalanceV1? OpeningBalance,
    PartyLedgerTryBalanceV1? ClosingBalance);

/// <summary>A balance's informational TL equivalent: its side and its non-negative TL amount.</summary>
public sealed record PartyLedgerTryBalanceV1(PartyLedgerBalanceSide Side, string Amount);

/// <summary>Immutable period boundary proof; no amounts or duplicated ledger movements are carried in this header.</summary>
public sealed record PartyLedgerPeriodCarryV1(Guid VoucherId, Guid SourcePeriodId, DateOnly SourceEndsOn,
    Guid TargetPeriodId, DateOnly TargetStartsOn, string SourceHash);

public sealed record PartyLedgerView(
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    DateOnly From,
    DateOnly To,
    PartyLedgerCarryForward CarryForward,
    IReadOnlyList<PartyLedgerCurrency> Currencies,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyLedgerPeriodCarryV1? PeriodCarry = null);

public enum PartyLedgerOutcome
{
    Unavailable,
    Denied,

    /// <summary>A malformed request: an empty id, or a range that ends before it starts.</summary>
    Invalid,

    /// <summary>More rows than one answer carries (<see cref="PartyLedgerRules.MaximumEntries"/>): narrow the range.</summary>
    TooManyEntries,
    Found,
}

public sealed record PartyLedgerResult(PartyLedgerOutcome Outcome, PartyLedgerView? Ledger);

public static class PartyLedgerRules
{
    /// <summary>
    /// ASSUMPTION-FIN-LEDGER-ROWS (technical, reversible): one answer carries at most this many rows; a range with more
    /// is refused with <see cref="TooManyEntriesCode"/> rather than cut, because a cut ledger would show a wrong balance.
    /// Not a business policy — a response-size guard until paging with a carried balance exists.
    /// </summary>
    public const int MaximumEntries = 1000;

    public const string TooManyEntriesCode = "finance_party_ledger_too_many_entries";
}

/// <summary>
/// The party ledger read (<c>ReadPartyLedger</c>; every amount, total and balance only with a fresh
/// <c>ReadPartyLedgerAmount</c>). Company-fenced: only the context company's facts are read.
/// </summary>
public interface IPartyLedgerService
{
    Task<PartyLedgerResult> ReadAuthorizedAsync(FinanceContext context, PartyLedgerRequest request,
        CancellationToken cancellationToken);

    /// <summary>F1b / API-04: the account's all-time balance summary per currency (<see cref="PartyBalanceView"/>).</summary>
    Task<PartyBalanceResult> SummarizeAuthorizedAsync(FinanceContext context, PartyBalanceRequest request,
        CancellationToken cancellationToken);
}
