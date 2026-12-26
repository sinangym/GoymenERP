/**
 * FX-E (FNS-D158, FNS-D162): the realized exchange difference report as the server sends it
 * (`GET /api/v1/finance/realized-exchange-differences`). Strict: exact keys, known enums, two-decimal TL text, the
 * company the shell verified. Anything else fails closed (null). The figures are the backend's; the screen never adds,
 * nets or rounds them.
 */

import { isBoundUuid, type Decoded } from './contract'
import { isDateOnly as isDateText } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'

export type RealizedExchangeStatus = 'Calculated' | 'Pending' | 'BaseUnknown' | 'Rounding'
export type RealizedExchangeSource = 'Receipt' | 'Payment' | 'OffsetReceivable' | 'OffsetPayable' | 'Endorsement' | 'CompanyCardPayable'
export type RealizedExchangeEffect = 'Zero' | 'Gain' | 'Loss'

export interface RealizedExchangeLine {
  readonly allocationId: string
  readonly source: RealizedExchangeSource
  readonly openItemId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly amount: string
  readonly status: RealizedExchangeStatus
  readonly settlementDay: string
  readonly invoiceRate: string | null
  readonly settlementRate: string | null
  readonly baseTry: string | null
  readonly settledTry: string | null
  readonly effect: RealizedExchangeEffect | null
  readonly difference: string | null
  readonly completed: boolean
  readonly reversedOn: string | null
}

export interface RealizedExchangeCandidate {
  readonly partyId: string
  readonly companyAccountId: string
  readonly source: RealizedExchangeSource
  readonly gainTry: string
  readonly lossTry: string
  readonly netEffect: RealizedExchangeEffect
  readonly netTry: string
  readonly lines: number
}

export interface RealizedExchangeReport {
  readonly from: string
  readonly to: string
  readonly lines: readonly RealizedExchangeLine[]
  readonly pending: readonly RealizedExchangeLine[]
  readonly reversed: readonly RealizedExchangeLine[]
  readonly candidates: readonly RealizedExchangeCandidate[]
  readonly gainTry: string
  readonly lossTry: string
}

/** The two refusals the read states itself (422), handed to the decoder as markers. */
export type RealizedExchangeRefusal = 'RangeInvalid' | 'TooManyFacts'
export type RealizedExchangeAnswer =
  | { readonly kind: 'report'; readonly report: RealizedExchangeReport }
  | { readonly kind: 'refused'; readonly refusal: RealizedExchangeRefusal }

const REPORT_KEYS = ['companyId', 'from', 'to', 'lines', 'pending', 'reversed', 'candidates', 'gainTry', 'lossTry']
const LINE_KEYS = ['allocationId', 'source', 'openItemId', 'partyId', 'companyAccountId', 'currencyId', 'amount', 'status',
  'settlementDay', 'invoiceRate', 'settlementRate', 'baseTry', 'settledTry', 'effect', 'difference', 'completed']
const CANDIDATE_KEYS = ['partyId', 'companyAccountId', 'source', 'gainTry', 'lossTry', 'netEffect', 'netTry', 'lines']
const STATUSES: readonly RealizedExchangeStatus[] = ['Calculated', 'Pending', 'BaseUnknown', 'Rounding']
const SOURCES: readonly RealizedExchangeSource[] = ['Receipt', 'Payment', 'OffsetReceivable', 'OffsetPayable', 'Endorsement', 'CompanyCardPayable']
const EFFECTS: readonly RealizedExchangeEffect[] = ['Zero', 'Gain', 'Loss']

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, required: readonly string[], optional: readonly string[] = []): boolean {
  const keys = Object.keys(value)
  return required.every((key) => keys.includes(key)) && keys.every((key) => required.includes(key) || optional.includes(key))
}

/** A TL figure is two-decimal text (every TL figure of the report is written that way). */
const isTry = (value: unknown): value is string => isNonNegativeDecimalText(value) && /^\d+\.\d{2}$/.test(value)
const isNullable = <T>(value: unknown, check: (item: unknown) => item is T): value is T | null => value === null || check(value)
const isDateOnly = (value: unknown): value is string => typeof value === 'string' && isDateText(value)
const pick = <T extends string>(value: unknown, allowed: readonly T[]): T | undefined => allowed.find((item) => item === value)

function decodeLine(value: unknown, from: string, to: string, reversed: boolean): RealizedExchangeLine | null {
  if (!isRecord(value) || !hasExactKeys(value, LINE_KEYS, reversed ? ['reversedOn'] : [])) return null
  const source = pick(value.source, SOURCES)
  const status = pick(value.status, STATUSES)
  const effect = value.effect === null ? null : pick(value.effect, EFFECTS)
  if (source === undefined || status === undefined || effect === undefined
    || !isBoundUuid(value.allocationId) || !isBoundUuid(value.openItemId) || !isBoundUuid(value.partyId)
    || !isBoundUuid(value.companyAccountId) || !isBoundUuid(value.currencyId) || !isPositiveDecimalText(value.amount)
    || !isDateOnly(value.settlementDay) || value.settlementDay < from || value.settlementDay > to
    || !isNullable(value.invoiceRate, isPositiveDecimalText) || !isNullable(value.settlementRate, isPositiveDecimalText)
    || !isNullable(value.baseTry, isTry) || !isNullable(value.settledTry, isTry) || !isNullable(value.difference, isTry)
    || typeof value.completed !== 'boolean') {
    return null
  }
  // A measured line carries its TL figures; a pending or base-unknown one carries none.
  const measured = status === 'Calculated' || status === 'Rounding'
  if (measured !== (value.difference !== null && effect !== null && value.settledTry !== null && value.baseTry !== null)) return null
  const reversedOn = value.reversedOn
  if (reversed !== (reversedOn !== undefined) || (reversedOn !== undefined && !isDateOnly(reversedOn))) return null
  return {
    allocationId: value.allocationId, source, openItemId: value.openItemId, partyId: value.partyId,
    companyAccountId: value.companyAccountId, currencyId: value.currencyId, amount: value.amount, status,
    settlementDay: value.settlementDay, invoiceRate: value.invoiceRate, settlementRate: value.settlementRate,
    baseTry: value.baseTry, settledTry: value.settledTry, effect, difference: value.difference,
    completed: value.completed, reversedOn: typeof reversedOn === 'string' ? reversedOn : null,
  }
}

function decodeCandidate(value: unknown): RealizedExchangeCandidate | null {
  if (!isRecord(value) || !hasExactKeys(value, CANDIDATE_KEYS)) return null
  const source = pick(value.source, SOURCES)
  const netEffect = pick(value.netEffect, EFFECTS)
  if (source === undefined || netEffect === undefined || !isBoundUuid(value.partyId) || !isBoundUuid(value.companyAccountId)
    || !isTry(value.gainTry) || !isTry(value.lossTry) || !isTry(value.netTry)
    || typeof value.lines !== 'number' || !Number.isInteger(value.lines) || value.lines < 1) {
    return null
  }
  return {
    partyId: value.partyId, companyAccountId: value.companyAccountId, source, gainTry: value.gainTry,
    lossTry: value.lossTry, netEffect, netTry: value.netTry, lines: value.lines,
  }
}

function decodeList<T>(value: unknown, decode: (item: unknown) => T | null): T[] | null {
  if (!Array.isArray(value)) return null
  const items: T[] = []
  for (const item of value) {
    const decoded = decode(item)
    if (decoded === null) return null
    items.push(decoded)
  }
  return items
}

export function decodeRealizedExchangeReport(value: unknown, companyId: string, from: string,
  to: string): Decoded<RealizedExchangeReport> {
  if (!isRecord(value) || !hasExactKeys(value, REPORT_KEYS) || value.companyId !== companyId
    || value.from !== from || value.to !== to || !isTry(value.gainTry) || !isTry(value.lossTry)) {
    return { ok: false }
  }
  const lines = decodeList(value.lines, (item) => decodeLine(item, from, to, false))
  const pending = decodeList(value.pending, (item) => decodeLine(item, from, to, false))
  const reversed = decodeList(value.reversed, (item) => decodeLine(item, from, to, true))
  const candidates = decodeList(value.candidates, decodeCandidate)
  if (lines === null || pending === null || reversed === null || candidates === null
    || lines.some((line) => line.status === 'Pending' || line.status === 'BaseUnknown')
    || pending.some((line) => line.status === 'Calculated' || line.status === 'Rounding')) {
    return { ok: false }
  }
  return { ok: true, value: { from, to, lines, pending, reversed, candidates, gainTry: value.gainTry, lossTry: value.lossTry } }
}

export function decodeRealizedExchangeAnswer(value: unknown, companyId: string, from: string,
  to: string): Decoded<RealizedExchangeAnswer> {
  if (isRecord(value) && hasExactKeys(value, ['realizedExchangeRefusal'])) {
    const refusal = pick(value.realizedExchangeRefusal, ['RangeInvalid', 'TooManyFacts'] as const)
    return refusal === undefined ? { ok: false } : { ok: true, value: { kind: 'refused', refusal } }
  }
  const report = decodeRealizedExchangeReport(value, companyId, from, to)
  return report.ok ? { ok: true, value: { kind: 'report', report: report.value } } : { ok: false }
}
