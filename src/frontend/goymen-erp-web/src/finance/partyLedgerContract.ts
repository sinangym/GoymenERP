/**
 * The first-release party ledger (cari hesap ekstresi) — `GET /finance/party-ledger` (PartyLedgerV1.cs), decoded
 * strictly: exact keys, the context company, one currency per block, every amount as the server disclosed it.
 *
 * What the ledger is: one party account's RECORDED Finance facts in an inclusive date range — admitted open items,
 * recorded receipts, their reversals (their own rows), cheque / note collections, recorded payments and invoice
 * cancellations' open-item reversals (F2b, their own rows) — per currency,
 * with an explicitly proven FNS-D42 opening balance when a real period carry applies; otherwise a zero start. Currencies are
 * never converted or added (OPEN-012). The client computes nothing: sides, balances and totals are the server's.
 *
 * Two refusals are not "not found" and not a transport failure, so the HTTP adapter hands them to this decoder as
 * markers instead of a ledger: `Invalid` (400 — a malformed range) and `TooManyEntries` (422
 * `finance_party_ledger_too_many_entries` — narrow the range; a cut ledger would show a wrong balance).
 */

import { isBoundUuid, isInstant, type AmountView, type Decoded } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'

export const PARTY_LEDGER_ENTRY_KINDS = [
  'OpenItem',
  'ManualReceipt',
  'ManualReceiptReversal',
  'CustomerInstrumentCollection',
  'ManualBankPayment',
  'PayableOpenItem',
  'OpenItemCancellation',
  'PayableOpenItemCancellation',
  'ManualBankPaymentReversal',
  'OpeningBalanceDebit',
  'OpeningBalanceCredit',
  'OpeningBalanceDebitReversal',
  'OpeningBalanceCreditReversal',
  'BalanceTransferDebit',
  'BalanceTransferCredit',
  'GivenInstrumentIssue',
  'GivenInstrumentReversal',
  'CurrencyConversionDebit',
  'CurrencyConversionCredit',
  'CurrencyConversionReversalDebit',
  'CurrencyConversionReversalCredit',
  'CustomerInstrumentEndorsement',
  'EndorsedInstrumentToSupplier',
  'CustomerInstrumentEndorsementReversal',
  'EndorsedInstrumentToSupplierReversal',
  'OpeningInstrumentReceivable',
  'OpeningInstrumentClosure',
  'OpeningInstrumentReopened',
  'OpeningGivenInstrumentDebt',
  'ExpensePaymentReceivable',
  'CompanyCardPayment',
  'CompanyCardPaymentCancellation',
] as const
export type PartyLedgerEntryKind = (typeof PARTY_LEDGER_ENTRY_KINDS)[number]
export type PartyLedgerSide = 'Debit' | 'Credit'
export type PartyLedgerBalanceSide = 'Zero' | 'Debit' | 'Credit'

/** A balance: its side only with a visible amount (the side is derived from the amounts). */
export type PartyLedgerBalance =
  | { readonly side: PartyLedgerBalanceSide; readonly amount: AmountView & { readonly disclosure: 'Visible' } }
  | { readonly side: null; readonly amount: AmountView & { readonly disclosure: 'Redacted' | 'Unavailable' } }

export interface PartyLedgerEntry {
  readonly kind: PartyLedgerEntryKind
  readonly entryId: string
  readonly occurredOn: string
  readonly recordedAtUtc: string
  readonly side: PartyLedgerSide
  readonly amount: AmountView
  readonly runningBalance: PartyLedgerBalance
  readonly sourceId: string
  readonly reversesSourceId: string | null
  readonly instrumentId: string | null
  readonly documentId: string | null
  readonly dueOn: string | null
  /** AG-029: the row's informational TL equivalent; present exactly when its block's TL state is `Calculated`. */
  readonly tryAmount?: string
}

/** AG-029: a balance's informational TL equivalent (side and non-negative TL amount). */
export interface PartyLedgerTryBalance {
  readonly side: PartyLedgerBalanceSide
  readonly amount: string
}

/**
 * AG-029 (FNS-D163/D164/D189/D205): the server's informational TL summary of one currency block at one rate day. Only
 * `Calculated` carries figures; `Unavailable` is "kur yok" and `Withheld` follows hidden amounts. Never a balance.
 */
export interface PartyLedgerCurrencyTry {
  readonly state: 'Calculated' | 'Unavailable' | 'Withheld'
  readonly rateDay: string | null
  readonly rate: string | null
  readonly debitTotal: string | null
  readonly creditTotal: string | null
  readonly openingBalance: PartyLedgerTryBalance | null
  readonly closingBalance: PartyLedgerTryBalance | null
}

export interface PartyLedgerCurrency {
  readonly currencyId: string
  readonly entries: readonly PartyLedgerEntry[]
  readonly debitTotal: AmountView
  readonly creditTotal: AmountView
  readonly closingBalance: PartyLedgerBalance
  readonly openingBalance?: PartyLedgerBalance
  readonly tryEquivalent?: PartyLedgerCurrencyTry
}

export interface PartyLedgerPeriodCarry {
  readonly voucherId: string
  readonly sourcePeriodId: string
  readonly sourceEndsOn: string
  readonly targetPeriodId: string
  readonly targetStartsOn: string
  readonly sourceHash: string
}

export interface PartyLedgerView {
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly from: string
  readonly to: string
  readonly carryForward: 'NoneOpen018' | 'PeriodClosureVoucher'
  readonly currencies: readonly PartyLedgerCurrency[]
  readonly periodCarry?: PartyLedgerPeriodCarry
}

export type PartyLedgerAnswer =
  | { readonly kind: 'ledger'; readonly ledger: PartyLedgerView }
  | { readonly kind: 'refused'; readonly refusal: PartyLedgerRefusal }

export type PartyLedgerRefusal = 'Invalid' | 'TooManyEntries'

/** The adapter's marker for a refusal the server states by status (400 / 422), never a ledger. */
export interface PartyLedgerRefusalMarker {
  readonly partyLedgerRefusal: PartyLedgerRefusal
}

export interface PartyLedgerRequest {
  readonly partyId: string
  readonly companyAccountId: string
  readonly from: string
  readonly to: string
  /** AG-029: the rate day of the TL equivalents; absent, the server uses its business day. */
  readonly rateDay?: string
}

const FAIL = { ok: false } as const
function ok<T>(value: T): Decoded<T> {
  return { ok: true, value }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const actual = Object.keys(value)
  return actual.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

function isDate(value: unknown): value is string {
  return typeof value === 'string' && isDateOnly(value)
}

function isNullableUuid(value: unknown): value is string | null {
  return value === null || isBoundUuid(value)
}

/** A row's amount: positive when visible (a recorded fact is never zero). */
function decodeAmount(value: unknown, currencyId: string, allowZero: boolean): AmountView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['disclosure', 'money'])) return null
  if (value.disclosure === 'Visible') {
    const money = value.money
    if (!isRecord(money) || !hasExactKeys(money, ['amount', 'currencyId']) || money.currencyId !== currencyId) return null
    const valid = allowZero ? isNonNegativeDecimalText(money.amount) : isPositiveDecimalText(money.amount)
    return valid ? { disclosure: 'Visible', money: { amount: money.amount as string, currencyId } } : null
  }
  if ((value.disclosure === 'Redacted' || value.disclosure === 'Unavailable') && value.money === null) {
    return { disclosure: value.disclosure, money: null }
  }
  return null
}

function decodeBalance(value: unknown, currencyId: string): PartyLedgerBalance | null {
  if (!isRecord(value) || !hasExactKeys(value, ['side', 'amount'])) return null
  const amount = decodeAmount(value.amount, currencyId, true)
  if (amount === null) return null
  if (amount.disclosure !== 'Visible') {
    // A withheld amount withholds its side too.
    return value.side === null ? { side: null, amount } : null
  }
  const zero = !/[1-9]/.test(amount.money.amount)
  if (value.side === 'Zero' && zero) return { side: 'Zero', amount }
  if ((value.side === 'Debit' || value.side === 'Credit') && !zero) return { side: value.side, amount }
  return null
}

const ENTRY_KEYS = [
  'kind', 'entryId', 'occurredOn', 'recordedAtUtc', 'side', 'amount', 'runningBalance', 'sourceId', 'reversesSourceId',
  'instrumentId', 'documentId', 'dueOn',
] as const

/** The column each kind is written in — the server's rule, checked so a crossed row cannot be shown. */
const SIDE_OF: Readonly<Record<PartyLedgerEntryKind, PartyLedgerSide>> = {
  OpenItem: 'Debit',
  ManualReceipt: 'Credit',
  ManualReceiptReversal: 'Debit',
  CustomerInstrumentCollection: 'Credit',
  ManualBankPayment: 'Debit',
  PayableOpenItem: 'Credit',
  OpenItemCancellation: 'Credit',
  PayableOpenItemCancellation: 'Debit',
  ManualBankPaymentReversal: 'Credit',
  OpeningBalanceDebit: 'Debit',
  OpeningBalanceCredit: 'Credit',
  OpeningBalanceDebitReversal: 'Credit',
  OpeningBalanceCreditReversal: 'Debit',
  BalanceTransferDebit: 'Debit',
  BalanceTransferCredit: 'Credit',
  // P2-f1b: the supplier's debt closes when the own cheque / note is given (debit); a return / cancel reverses it.
  GivenInstrumentIssue: 'Debit',
  GivenInstrumentReversal: 'Credit',
  // FX-D (FNS-D159): the two sides of a cross-currency allocation and, after a release, their reversing pair.
  CurrencyConversionDebit: 'Debit',
  CurrencyConversionCredit: 'Credit',
  CurrencyConversionReversalDebit: 'Debit',
  CurrencyConversionReversalCredit: 'Credit',
  // P2-f1a: an endorsement closes the customer's receivable (credit) and the supplier's debt (debit); its dishonour
  // re-opens both, each its own row on the reverse side.
  CustomerInstrumentEndorsement: 'Credit',
  EndorsedInstrumentToSupplier: 'Debit',
  CustomerInstrumentEndorsementReversal: 'Debit',
  EndorsedInstrumentToSupplierReversal: 'Credit',
  // P2-f2: an opening cheque / note writes its opening receivable (debit) and its closure by the instrument (credit);
  // a dishonour or return re-opens the receivable (debit); an opening given instrument writes the supplier's opening
  // debt (credit) beside its issue.
  OpeningInstrumentReceivable: 'Debit',
  OpeningInstrumentClosure: 'Credit',
  OpeningInstrumentReopened: 'Debit',
  OpeningGivenInstrumentDebt: 'Credit',
  // FNS-D249 (2a): a direct expense payment to the party rejected after its record — the party owes the amount (debit).
  ExpensePaymentReceivable: 'Debit',
  // KK-1b: a supplier invoice paid by the company card closes the supplier's debt (debit); its cancellation returns it.
  CompanyCardPayment: 'Debit',
  CompanyCardPaymentCancellation: 'Credit',
}

/** A receivable or a payable open item (MOD-15): the two kinds that carry the invoice document and due date. */
const isOpenItemKind = (kind: PartyLedgerEntryKind) => kind === 'OpenItem' || kind === 'PayableOpenItem'

/** F2b: an invoice cancellation's reversal of one open item — the item is its entry, source and reversed id. */
const isCancellationKind = (kind: PartyLedgerEntryKind) =>
  kind === 'OpenItemCancellation' || kind === 'PayableOpenItemCancellation'

/** FIN-S9 (FNS-D85): an approved opening's reversal — its source and reversed id are both the opening. */
const isOpeningReversalKind = (kind: PartyLedgerEntryKind) =>
  kind === 'OpeningBalanceDebitReversal' || kind === 'OpeningBalanceCreditReversal'

/** P2-f1b: a given instrument's issue or its reversal — the instrument is the source and the instrument link. */
const isGivenInstrumentKind = (kind: PartyLedgerEntryKind) =>
  kind === 'GivenInstrumentIssue' || kind === 'GivenInstrumentReversal'

/** P2-f2: an opening customer instrument's rows — the instrument is the source and the link. */
export const isOpeningInstrumentKind = (kind: PartyLedgerEntryKind) =>
  kind === 'OpeningInstrumentReceivable' || kind === 'OpeningInstrumentClosure' || kind === 'OpeningInstrumentReopened'

/** P2-f1a: an endorsement step of a customer instrument, either side — the instrument is the source and the link. */
export const isEndorsementKind = (kind: PartyLedgerEntryKind) =>
  kind === 'CustomerInstrumentEndorsement' || kind === 'EndorsedInstrumentToSupplier'
  || kind === 'CustomerInstrumentEndorsementReversal' || kind === 'EndorsedInstrumentToSupplierReversal'

const isEndorsementReversalKind = (kind: PartyLedgerEntryKind) =>
  kind === 'CustomerInstrumentEndorsementReversal' || kind === 'EndorsedInstrumentToSupplierReversal'

const isReversalKind = (kind: PartyLedgerEntryKind) =>
  kind === 'ManualReceiptReversal' || kind === 'ManualBankPaymentReversal' || isCancellationKind(kind) ||
  isOpeningReversalKind(kind) || kind === 'GivenInstrumentReversal' ||
  kind === 'CurrencyConversionReversalDebit' || kind === 'CurrencyConversionReversalCredit' ||
  isEndorsementReversalKind(kind) || kind === 'OpeningInstrumentReopened' || kind === 'CompanyCardPaymentCancellation'

function decodeEntry(value: unknown, currencyId: string, from: string, to: string): PartyLedgerEntry | null {
  if (!isRecord(value)) return null
  const hasTry = Object.hasOwn(value, 'tryAmount')
  if (!hasExactKeys(value, hasTry ? [...ENTRY_KEYS, 'tryAmount'] : ENTRY_KEYS)) return null
  if (hasTry && !isNonNegativeDecimalText(value.tryAmount)) return null
  const kind = PARTY_LEDGER_ENTRY_KINDS.find((candidate) => candidate === value.kind)
  if (kind === undefined || value.side !== SIDE_OF[kind]) return null
  if (!isBoundUuid(value.entryId) || !isDate(value.occurredOn) || value.occurredOn < from || value.occurredOn > to
    || !isInstant(value.recordedAtUtc) || !isBoundUuid(value.sourceId) || !isNullableUuid(value.reversesSourceId)
    || !isNullableUuid(value.instrumentId) || !isNullableUuid(value.documentId)
    || !(value.dueOn === null || isDate(value.dueOn))) {
    return null
  }
  // Each link belongs to its kind only.
  if ((value.reversesSourceId === null) === isReversalKind(kind)) return null
  const instrumentKind = isGivenInstrumentKind(kind) || isEndorsementKind(kind) || isOpeningInstrumentKind(kind)
    || kind === 'OpeningGivenInstrumentDebt'
  if (value.instrumentId !== null && kind !== 'CustomerInstrumentCollection' && !instrumentKind) return null
  if (instrumentKind && value.instrumentId !== value.sourceId) return null
  if ((kind === 'GivenInstrumentReversal' || isEndorsementReversalKind(kind) || kind === 'OpeningInstrumentReopened'
    || kind === 'CompanyCardPaymentCancellation') && value.reversesSourceId !== value.sourceId) {
    return null
  }
  if (!isOpenItemKind(kind) && value.dueOn !== null) return null
  if (!isOpenItemKind(kind) && !isCancellationKind(kind) && value.documentId !== null) return null
  if ((isOpenItemKind(kind) || isCancellationKind(kind)) && value.documentId === null) return null
  if (isCancellationKind(kind) && (value.sourceId !== value.entryId || value.reversesSourceId !== value.entryId)) return null
  if (isOpeningReversalKind(kind) && value.reversesSourceId !== value.sourceId) return null
  const amount = decodeAmount(value.amount, currencyId, false)
  const runningBalance = decodeBalance(value.runningBalance, currencyId)
  if (amount === null || runningBalance === null || amount.disclosure !== runningBalance.amount.disclosure) return null
  return {
    kind,
    entryId: value.entryId,
    occurredOn: value.occurredOn,
    recordedAtUtc: value.recordedAtUtc,
    side: SIDE_OF[kind],
    amount,
    runningBalance,
    sourceId: value.sourceId,
    reversesSourceId: value.reversesSourceId,
    instrumentId: value.instrumentId,
    documentId: value.documentId,
    dueOn: value.dueOn,
    ...(hasTry ? { tryAmount: value.tryAmount as string } : {}),
  }
}

const TRY_KEYS = ['state', 'rateDay', 'rate', 'debitTotal', 'creditTotal', 'openingBalance', 'closingBalance'] as const

function decodeTryBalance(value: unknown): PartyLedgerTryBalance | null | undefined {
  if (value === null) return null
  if (!isRecord(value) || !hasExactKeys(value, ['side', 'amount'])
    || !(value.side === 'Zero' || value.side === 'Debit' || value.side === 'Credit')
    || !isNonNegativeDecimalText(value.amount) || (value.side === 'Zero') !== !/[1-9]/.test(value.amount)) return undefined
  return { side: value.side, amount: value.amount }
}

/** AG-029: the block's TL summary; figures only when `Calculated`, and then every row carries its own. */
function decodeTry(value: unknown, entries: readonly PartyLedgerEntry[], opening: boolean, visible: boolean)
  : PartyLedgerCurrencyTry | null {
  if (!isRecord(value) || !hasExactKeys(value, TRY_KEYS)) return null
  if (!(value.state === 'Calculated' || value.state === 'Unavailable' || value.state === 'Withheld')) return null
  if (!(value.rateDay === null || isDate(value.rateDay))) return null
  if (!(value.rate === null || isPositiveDecimalText(value.rate))) return null
  const closing = decodeTryBalance(value.closingBalance)
  const openingBalance = decodeTryBalance(value.openingBalance)
  if (closing === undefined || openingBalance === undefined) return null
  if (value.state === 'Withheld' && visible) return null
  if (value.state !== 'Withheld' && !visible) return null
  if (value.state === 'Calculated') {
    if (!isNonNegativeDecimalText(value.debitTotal) || !isNonNegativeDecimalText(value.creditTotal) || closing === null
      || (openingBalance === null) === opening || entries.some((entry) => entry.tryAmount === undefined)) return null
  } else if (value.debitTotal !== null || value.creditTotal !== null || closing !== null || openingBalance !== null
    || entries.some((entry) => entry.tryAmount !== undefined)) {
    return null
  }
  return {
    state: value.state, rateDay: value.rateDay, rate: value.rate,
    debitTotal: value.debitTotal as string | null, creditTotal: value.creditTotal as string | null,
    openingBalance, closingBalance: closing,
  }
}

function decodeCurrency(value: unknown, from: string, to: string, carried: boolean): PartyLedgerCurrency | null {
  const baseKeys = ['currencyId', 'entries', 'debitTotal', 'creditTotal', 'closingBalance', ...(carried ? ['openingBalance'] : [])]
  const keys = isRecord(value) && Object.hasOwn(value, 'tryEquivalent') ? [...baseKeys, 'tryEquivalent'] : baseKeys
  if (!isRecord(value) || !hasExactKeys(value, keys)) {
    return null
  }
  if (!isBoundUuid(value.currencyId) || !Array.isArray(value.entries) || (!carried && value.entries.length === 0)) return null
  const currencyId = value.currencyId
  const entries: PartyLedgerEntry[] = []
  for (const raw of value.entries) {
    const entry = decodeEntry(raw, currencyId, from, to)
    if (entry === null) return null
    // The server's order is by date first; a row out of date order is not a ledger.
    if (entries.length > 0 && entry.occurredOn < entries[entries.length - 1].occurredOn) return null
    entries.push(entry)
  }
  const debitTotal = decodeAmount(value.debitTotal, currencyId, true)
  const creditTotal = decodeAmount(value.creditTotal, currencyId, true)
  const closingBalance = decodeBalance(value.closingBalance, currencyId)
  if (debitTotal === null || creditTotal === null || closingBalance === null) return null
  const openingBalance = carried ? decodeBalance(value.openingBalance, currencyId) : undefined
  if (openingBalance === null) return null
  const disclosure = closingBalance.amount.disclosure
  if (debitTotal.disclosure !== disclosure || creditTotal.disclosure !== disclosure
    || (openingBalance && openingBalance.amount.disclosure !== disclosure)
    || entries.some(entry => entry.amount.disclosure !== disclosure)) return null
  // The server's last running balance, or the untouched opening when there are no movements.
  const last = entries.at(-1)?.runningBalance ?? openingBalance
  if (!last || last.side !== closingBalance.side || last.amount.money?.amount !== closingBalance.amount.money?.amount) return null
  if (entries.length === 0 && [debitTotal, creditTotal].some(amount =>
    amount.disclosure === 'Visible' && /[1-9]/.test(amount.money.amount))) return null
  const tryEquivalent = Object.hasOwn(value, 'tryEquivalent')
    ? decodeTry(value.tryEquivalent, entries, openingBalance !== undefined, disclosure === 'Visible')
    : undefined
  if (tryEquivalent === null || (tryEquivalent === undefined && entries.some((entry) => entry.tryAmount !== undefined))) return null
  return {
    currencyId, entries, debitTotal, creditTotal, closingBalance,
    ...(openingBalance ? { openingBalance } : {}),
    ...(tryEquivalent ? { tryEquivalent } : {}),
  }
}

export function decodePartyLedgerAnswer(value: unknown, companyId: string): Decoded<PartyLedgerAnswer> {
  if (isRecord(value) && hasExactKeys(value, ['partyLedgerRefusal'])) {
    return value.partyLedgerRefusal === 'Invalid' || value.partyLedgerRefusal === 'TooManyEntries'
      ? ok({ kind: 'refused', refusal: value.partyLedgerRefusal })
      : FAIL
  }
  if (!isRecord(value)) return FAIL
  const carried = value.carryForward === 'PeriodClosureVoucher'
  const keys = ['companyId', 'partyId', 'companyAccountId', 'from', 'to', 'carryForward', 'currencies', ...(carried ? ['periodCarry'] : [])]
  if (!hasExactKeys(value, keys)) return FAIL
  if (value.companyId !== companyId || !isBoundUuid(value.partyId) || !isBoundUuid(value.companyAccountId)
    || !isDate(value.from) || !isDate(value.to) || value.to < value.from || (!carried && value.carryForward !== 'NoneOpen018')
    || !Array.isArray(value.currencies)) {
    return FAIL
  }
  let periodCarry: PartyLedgerPeriodCarry | undefined
  if (carried) {
    const proof = value.periodCarry
    if (!isRecord(proof) || !hasExactKeys(proof, ['voucherId', 'sourcePeriodId', 'sourceEndsOn', 'targetPeriodId', 'targetStartsOn', 'sourceHash'])
      || !isBoundUuid(proof.voucherId) || !isBoundUuid(proof.sourcePeriodId) || !isBoundUuid(proof.targetPeriodId)
      || proof.sourcePeriodId === proof.targetPeriodId || !isDate(proof.sourceEndsOn) || !isDate(proof.targetStartsOn)
      || proof.sourceEndsOn >= proof.targetStartsOn || proof.targetStartsOn > value.from
      || typeof proof.sourceHash !== 'string' || !/^[a-f0-9]{64}$/i.test(proof.sourceHash)) return FAIL
    periodCarry = { voucherId: proof.voucherId, sourcePeriodId: proof.sourcePeriodId, sourceEndsOn: proof.sourceEndsOn,
      targetPeriodId: proof.targetPeriodId, targetStartsOn: proof.targetStartsOn, sourceHash: proof.sourceHash }
  }
  const currencies: PartyLedgerCurrency[] = []
  const seen = new Set<string>()
  for (const raw of value.currencies) {
    const currency = decodeCurrency(raw, value.from, value.to, carried)
    if (currency === null || seen.has(currency.currencyId)) return FAIL
    seen.add(currency.currencyId)
    currencies.push(currency)
  }
  return ok({
    kind: 'ledger',
    ledger: {
      companyId,
      partyId: value.partyId,
      companyAccountId: value.companyAccountId,
      from: value.from,
      to: value.to,
      carryForward: carried ? 'PeriodClosureVoucher' : 'NoneOpen018',
      currencies,
      ...(periodCarry ? { periodCarry } : {}),
    },
  })
}

/**
 * F1b / API-04 — `GET /finance/party-balance?partyId&companyAccountId` (PartyBalanceV1.cs): the account's ALL-TIME
 * balance summary per currency — debit / credit totals, the balance and the still-open receivable and payable. Decoded
 * strictly like the ledger: exact keys, the context company, one block per currency, every amount as disclosed.
 */
export interface PartyBalanceCurrency {
  readonly currencyId: string
  readonly debitTotal: AmountView
  readonly creditTotal: AmountView
  readonly balance: PartyLedgerBalance
  readonly openReceivable: AmountView
  readonly openPayable: AmountView
}

export interface PartyBalanceView {
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencies: readonly PartyBalanceCurrency[]
}

export interface PartyBalanceRequest {
  readonly partyId: string
  readonly companyAccountId: string
}

const BALANCE_CURRENCY_KEYS = ['currencyId', 'debitTotal', 'creditTotal', 'balance', 'openReceivable', 'openPayable']

function decodeBalanceCurrency(value: unknown): PartyBalanceCurrency | null {
  if (!isRecord(value) || !hasExactKeys(value, BALANCE_CURRENCY_KEYS) || !isBoundUuid(value.currencyId)) return null
  const currencyId = value.currencyId
  const debitTotal = decodeAmount(value.debitTotal, currencyId, true)
  const creditTotal = decodeAmount(value.creditTotal, currencyId, true)
  const balance = decodeBalance(value.balance, currencyId)
  const openReceivable = decodeAmount(value.openReceivable, currencyId, true)
  const openPayable = decodeAmount(value.openPayable, currencyId, true)
  if (debitTotal === null || creditTotal === null || balance === null || openReceivable === null || openPayable === null) {
    return null
  }
  // One authority discloses all five together; a mixed answer is not this contract's.
  const disclosures = new Set([debitTotal, creditTotal, balance.amount, openReceivable, openPayable].map((v) => v.disclosure))
  if (disclosures.size !== 1) return null
  return { currencyId, debitTotal, creditTotal, balance, openReceivable, openPayable }
}

/**
 * The summary answer: a balance, or the server's stated refusal 422 `finance_party_balance_too_many_facts` (more facts
 * than one all-time summary reads; a cut sum would be a wrong balance). The adapter passes the refusal as a marker.
 */
export type PartyBalanceAnswer =
  | { readonly kind: 'balance'; readonly balance: PartyBalanceView }
  | { readonly kind: 'refused'; readonly refusal: 'TooManyFacts' }

export function decodePartyBalanceAnswer(value: unknown, companyId: string): Decoded<PartyBalanceAnswer> {
  if (isRecord(value) && hasExactKeys(value, ['partyBalanceRefusal'])) {
    return value.partyBalanceRefusal === 'TooManyFacts' ? ok({ kind: 'refused', refusal: 'TooManyFacts' }) : FAIL
  }
  const balance = decodePartyBalance(value, companyId)
  return balance.ok ? ok({ kind: 'balance', balance: balance.value }) : FAIL
}

export function decodePartyBalance(value: unknown, companyId: string): Decoded<PartyBalanceView> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'partyId', 'companyAccountId', 'currencies'])) return FAIL
  if (value.companyId !== companyId || !isBoundUuid(value.partyId) || !isBoundUuid(value.companyAccountId)
    || !Array.isArray(value.currencies)) {
    return FAIL
  }
  const currencies: PartyBalanceCurrency[] = []
  const seen = new Set<string>()
  for (const raw of value.currencies) {
    const currency = decodeBalanceCurrency(raw)
    if (currency === null || seen.has(currency.currencyId)) return FAIL
    seen.add(currency.currencyId)
    currencies.push(currency)
  }
  return ok({ companyId, partyId: value.partyId, companyAccountId: value.companyAccountId, currencies })
}
