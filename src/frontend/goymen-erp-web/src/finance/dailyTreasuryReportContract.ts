/**
 * H-3 (FNS-D204) — the daily cash and bank report, decoded strictly against the OpenAPI schema
 * `FinanceDailyTreasuryReportV1` (`GET /finance/daily-treasury-report?businessDate=`).
 *
 * The answer must be the one asked for: the verified shell company and, when a day was asked, that day. Every amount is the
 * server's exact decimal TEXT in the account's own currency — balances may carry a leading `-`, totals and movement amounts
 * never do. Nothing here parses an amount into a number, adds, subtracts, converts or rounds it (FNS-D6): opening, the day's
 * two sides, closing and every total are the server's. An answer that does not decode is never shown.
 */

import { decodePartyDisplay, type PartyDisplay } from './CreditLimitContract'
import { isBoundUuid, type Decoded } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import {
  isSignedDecimalText,
  TREASURY_ACCOUNT_KINDS_WIRE,
  type TreasuryAccountKind,
  type TreasuryAccountKindWire,
} from './treasuryBalanceContract'

/** The schema `FinanceDailyTreasuryMovementSourceV1`. */
export type DailyTreasuryMovementSource =
  | 'OpeningBalance'
  | 'OpeningBalanceReversal'
  | 'CreditDrawdown'
  | 'CreditRepayment'
  | 'Receipt'
  | 'ReceiptReversal'
  | 'CustomerInstrumentCollection'
  | 'Payment'
  | 'PaymentReversal'
  | 'GivenInstrumentPayment'
  | 'ExpensePayment'
  | 'TransferOut'
  | 'TransferIn'

/** The schema `FinanceDailyTreasuryMovementDirectionV1`. */
export type DailyTreasuryMovementDirection = 'Incoming' | 'Outgoing'

export const DAILY_TREASURY_MOVEMENT_SOURCES: readonly DailyTreasuryMovementSource[] = [
  'OpeningBalance', 'OpeningBalanceReversal', 'CreditDrawdown', 'CreditRepayment', 'Receipt', 'ReceiptReversal',
  'CustomerInstrumentCollection', 'Payment', 'PaymentReversal', 'GivenInstrumentPayment', 'ExpensePayment', 'TransferOut',
  'TransferIn',
]
export const DAILY_TREASURY_MOVEMENT_DIRECTIONS: readonly DailyTreasuryMovementDirection[] = ['Incoming', 'Outgoing']

export const DAILY_TREASURY_REPORT_KEYS = ['companyId', 'businessDate', 'accounts', 'kindTotals', 'companyTotals'] as const
export const DAILY_TREASURY_ACCOUNT_KEYS = ['kind', 'accountId', 'displayName', 'currencyId', 'openingBalance',
  'incomingTotal', 'outgoingTotal', 'closingBalance', 'movements'] as const
export const DAILY_TREASURY_MOVEMENT_KEYS = ['source', 'sourceId', 'direction', 'amount', 'documentNumber', 'partyId',
  'partyDisplay', 'description'] as const
export const DAILY_TREASURY_TOTAL_KEYS = ['kind', 'currencyId', 'accountCount', 'openingBalance', 'incomingTotal',
  'outgoingTotal', 'closingBalance'] as const

export interface DailyTreasuryMovement {
  readonly source: DailyTreasuryMovementSource
  readonly sourceId: string
  readonly direction: DailyTreasuryMovementDirection
  /** Exact positive decimal text; display only. */
  readonly amount: string
  readonly documentNumber: string | null
  readonly partyId: string | null
  readonly partyDisplay: PartyDisplay | null
  readonly description: string | null
}

export interface DailyTreasuryAccount {
  readonly kind: TreasuryAccountKind
  readonly accountId: string
  readonly displayName: string
  readonly currencyId: string
  readonly openingBalance: string
  readonly incomingTotal: string
  readonly outgoingTotal: string
  readonly closingBalance: string
  readonly movements: readonly DailyTreasuryMovement[]
}

export interface DailyTreasuryTotal {
  /** null for a company total (every account of the currency). */
  readonly kind: TreasuryAccountKind | null
  readonly currencyId: string
  readonly accountCount: number
  readonly openingBalance: string
  readonly incomingTotal: string
  readonly outgoingTotal: string
  readonly closingBalance: string
}

export interface DailyTreasuryReport {
  readonly companyId: string
  readonly businessDate: string
  readonly accounts: readonly DailyTreasuryAccount[]
  readonly kindTotals: readonly DailyTreasuryTotal[]
  readonly companyTotals: readonly DailyTreasuryTotal[]
}

const FAIL = { ok: false } as const
const KIND: Readonly<Record<TreasuryAccountKindWire, TreasuryAccountKind>> = { Bank: 'bank', Cash: 'cash' }

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

function isWireKind(value: unknown): value is TreasuryAccountKindWire {
  return typeof value === 'string' && (TREASURY_ACCOUNT_KINDS_WIRE as readonly string[]).includes(value)
}

function isNullableText(value: unknown): value is string | null {
  return value === null || (typeof value === 'string' && value.trim() !== '')
}

function decodeMovement(value: unknown): DailyTreasuryMovement | null {
  if (!isRecord(value) || !hasExactKeys(value, DAILY_TREASURY_MOVEMENT_KEYS)) return null
  const { source, sourceId, direction, amount, documentNumber, partyId, partyDisplay, description } = value
  if (
    typeof source !== 'string' || !(DAILY_TREASURY_MOVEMENT_SOURCES as readonly string[]).includes(source) ||
    !isBoundUuid(sourceId) ||
    typeof direction !== 'string' || !(DAILY_TREASURY_MOVEMENT_DIRECTIONS as readonly string[]).includes(direction) ||
    !isPositiveDecimalText(amount) ||
    !isNullableText(documentNumber) ||
    !(partyId === null || isBoundUuid(partyId)) ||
    !isNullableText(description)
  ) {
    return null
  }
  // A party's presentation is Cari's answer about the movement's party; without a party there is none to present.
  const display = partyDisplay === null ? null : decodePartyDisplay(partyDisplay)
  if (display === undefined || (display !== null && partyId === null)) return null
  return {
    source: source as DailyTreasuryMovementSource,
    sourceId,
    direction: direction as DailyTreasuryMovementDirection,
    amount,
    documentNumber,
    partyId,
    partyDisplay: display,
    description,
  }
}

function decodeAccount(value: unknown): DailyTreasuryAccount | null {
  if (!isRecord(value) || !hasExactKeys(value, DAILY_TREASURY_ACCOUNT_KEYS)) return null
  const { kind, accountId, displayName, currencyId, openingBalance, incomingTotal, outgoingTotal, closingBalance, movements } =
    value
  if (
    !isWireKind(kind) ||
    !isBoundUuid(accountId) ||
    typeof displayName !== 'string' || displayName.trim() === '' ||
    !isBoundUuid(currencyId) ||
    !isSignedDecimalText(openingBalance) ||
    !isNonNegativeDecimalText(incomingTotal) ||
    !isNonNegativeDecimalText(outgoingTotal) ||
    !isSignedDecimalText(closingBalance) ||
    !Array.isArray(movements)
  ) {
    return null
  }
  const decoded: DailyTreasuryMovement[] = []
  for (const raw of movements) {
    const movement = decodeMovement(raw)
    if (movement === null) return null
    decoded.push(movement)
  }
  return {
    kind: KIND[kind], accountId, displayName, currencyId, openingBalance, incomingTotal, outgoingTotal, closingBalance,
    movements: decoded,
  }
}

function decodeTotal(value: unknown, company: boolean): DailyTreasuryTotal | null {
  if (!isRecord(value) || !hasExactKeys(value, DAILY_TREASURY_TOTAL_KEYS)) return null
  const { kind, currencyId, accountCount, openingBalance, incomingTotal, outgoingTotal, closingBalance } = value
  if (
    (company ? kind !== null : !isWireKind(kind)) ||
    !isBoundUuid(currencyId) ||
    typeof accountCount !== 'number' || !Number.isSafeInteger(accountCount) || accountCount < 1 ||
    !isSignedDecimalText(openingBalance) ||
    !isNonNegativeDecimalText(incomingTotal) ||
    !isNonNegativeDecimalText(outgoingTotal) ||
    !isSignedDecimalText(closingBalance)
  ) {
    return null
  }
  return {
    kind: kind === null ? null : KIND[kind as TreasuryAccountKindWire], currencyId, accountCount, openingBalance,
    incomingTotal, outgoingTotal, closingBalance,
  }
}

/**
 * `requestedDate` is the day asked for, or null when the server's business day was asked. A report of another company or
 * another day, a duplicated account or total, or a total naming a currency no reported account has, is malformed.
 */
export function decodeDailyTreasuryReport(value: unknown, companyId: string,
  requestedDate: string | null): Decoded<DailyTreasuryReport> {
  if (!isRecord(value) || !hasExactKeys(value, DAILY_TREASURY_REPORT_KEYS)) return FAIL
  const { businessDate, accounts, kindTotals, companyTotals } = value
  if (
    !isBoundUuid(companyId) || value.companyId !== companyId ||
    typeof businessDate !== 'string' || !isDateOnly(businessDate) ||
    (requestedDate !== null && businessDate !== requestedDate) ||
    !Array.isArray(accounts) || !Array.isArray(kindTotals) || !Array.isArray(companyTotals)
  ) {
    return FAIL
  }
  const decodedAccounts: DailyTreasuryAccount[] = []
  const seenAccounts = new Set<string>()
  for (const raw of accounts) {
    const account = decodeAccount(raw)
    if (account === null) return FAIL
    const key = `${account.kind}:${account.accountId.toLowerCase()}`
    if (seenAccounts.has(key)) return FAIL
    seenAccounts.add(key)
    decodedAccounts.push(account)
  }
  const currencies = new Set(decodedAccounts.map((account) => account.currencyId.toLowerCase()))
  const kindCurrencies = new Set(decodedAccounts.map((account) => `${account.kind}:${account.currencyId.toLowerCase()}`))
  const decodedKindTotals: DailyTreasuryTotal[] = []
  const seenKindTotals = new Set<string>()
  for (const raw of kindTotals) {
    const total = decodeTotal(raw, false)
    if (total === null) return FAIL
    const key = `${total.kind ?? ''}:${total.currencyId.toLowerCase()}`
    if (seenKindTotals.has(key) || !kindCurrencies.has(key)) return FAIL
    seenKindTotals.add(key)
    decodedKindTotals.push(total)
  }
  const decodedCompanyTotals: DailyTreasuryTotal[] = []
  const seenCompanyTotals = new Set<string>()
  for (const raw of companyTotals) {
    const total = decodeTotal(raw, true)
    if (total === null) return FAIL
    const key = total.currencyId.toLowerCase()
    if (seenCompanyTotals.has(key) || !currencies.has(key)) return FAIL
    seenCompanyTotals.add(key)
    decodedCompanyTotals.push(total)
  }
  // Every reported kind-currency group and every currency has its total: a group without one would read as "no total".
  if (seenKindTotals.size !== kindCurrencies.size || seenCompanyTotals.size !== currencies.size) return FAIL
  return {
    ok: true,
    value: {
      companyId, businessDate, accounts: decodedAccounts, kindTotals: decodedKindTotals,
      companyTotals: decodedCompanyTotals,
    },
  }
}
