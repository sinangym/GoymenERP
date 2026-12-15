/**
 * H-2 (FNS-D204) — one treasury account's ledger balance as of a business date, decoded strictly against the OpenAPI
 * schema `FinanceTreasuryBalanceResponseV1` (`GET /finance/treasury-balances/{kind}/{accountId}?throughDate=`).
 *
 * The answer must be the one asked for: the verified shell company, the requested kind, account and date. The balance is
 * the server's exact decimal TEXT in the account's own currency (a leading `-` only when the ledger's outgoing exceeds
 * its incoming); it is never parsed into a number, rounded, converted or added to another account's balance (FNS-D6).
 * An answer that does not decode is never shown as a balance — and a balance the server could not tell is a 503, never
 * a zero.
 */

import { isBoundUuid, type Decoded } from './contract'
import { isDateOnly } from './dateOnly'
import { formatDecimalTextTr } from './decimalText'

/** The route segment. */
export type TreasuryAccountKind = 'bank' | 'cash'
/** The schema `FinanceTreasuryAccountKindV1`. */
export type TreasuryAccountKindWire = 'Bank' | 'Cash'

export interface TreasuryBalance {
  readonly companyId: string
  readonly kind: TreasuryAccountKind
  readonly accountId: string
  readonly currencyId: string
  /** The inclusive business date the balance was read through; null only when no date was asked. */
  readonly throughDate: string | null
  /** Exact decimal text, signed; display only. */
  readonly balance: string
}

export interface TreasuryBalanceRequest {
  readonly kind: TreasuryAccountKind
  readonly accountId: string
  readonly throughDate: string | null
}

export const TREASURY_BALANCE_KEYS = ['companyId', 'kind', 'accountId', 'currencyId', 'throughDate', 'balance'] as const
export const TREASURY_ACCOUNT_KINDS_WIRE: readonly TreasuryAccountKindWire[] = ['Bank', 'Cash']

const WIRE_KIND: Readonly<Record<TreasuryAccountKind, TreasuryAccountKindWire>> = { bank: 'Bank', cash: 'Cash' }

/** `-`? digits, at most one `.` between digits; a negative zero is not a value the server writes. */
const SIGNED_DECIMAL_RE = /^(-?)([0-9]+)(?:\.([0-9]+))?$/

export function isSignedDecimalText(value: unknown): value is string {
  if (typeof value !== 'string') return false
  const match = SIGNED_DECIMAL_RE.exec(value)
  if (match === null) return false
  return match[1] === '' || /[1-9]/.test(value)
}

const FAIL = { ok: false } as const

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

export function decodeTreasuryBalance(value: unknown, companyId: string,
  request: TreasuryBalanceRequest): Decoded<TreasuryBalance> {
  if (!isRecord(value) || !hasExactKeys(value, TREASURY_BALANCE_KEYS)) return FAIL
  const { kind, accountId, currencyId, throughDate, balance } = value
  if (
    !isBoundUuid(companyId) ||
    value.companyId !== companyId ||
    kind !== WIRE_KIND[request.kind] ||
    !isBoundUuid(accountId) ||
    accountId.toLowerCase() !== request.accountId.toLowerCase() ||
    !isBoundUuid(currencyId) ||
    !(throughDate === null || (typeof throughDate === 'string' && isDateOnly(throughDate))) ||
    throughDate !== request.throughDate ||
    !isSignedDecimalText(balance)
  ) {
    return FAIL
  }
  return {
    ok: true,
    value: { companyId, kind: request.kind, accountId, currencyId, throughDate, balance },
  }
}

/**
 * tr-TR display of the signed text: the digits regrouped (`.` thousands, `,` fraction), the sign kept. It pads, trims
 * and rounds nothing; anything outside the grammar is `null`, so it cannot be printed as an amount.
 */
export function formatSignedDecimalTr(wire: string): string | null {
  if (!isSignedDecimalText(wire)) return null
  const negative = wire.startsWith('-')
  const formatted = formatDecimalTextTr(negative ? wire.slice(1) : wire)
  return formatted === null ? null : negative ? `-${formatted}` : formatted
}
