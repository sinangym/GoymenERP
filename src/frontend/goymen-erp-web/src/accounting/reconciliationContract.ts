/**
 * İP-08 / M2 — strict decoders of the ledger ↔ sub-ledger reconciliation and its control-account rows.
 *
 * OpenAPI: AccountingSubledgerReconciliationReportV1 / LineV1 / SummaryV1 / ReceiptV1, AccountingStockValueDetailV1 /
 * ValuationV1 / PartV1, AccountingSubledgerControlAccountViewV1 / ListV1. Every key set is exact; a missing, extra or
 * mistyped field, a foreign company or another date is `null` (malformed). Amounts stay the server's decimal TEXT; the
 * screen never adds, subtracts, rounds or converts them — mizan, alt defter and fark are the server's figures.
 */

import { isDateOnly } from '../finance/dateOnly'
import { exactKeys } from './exactKeys'

export type SubledgerKind = 'Party' | 'Bank' | 'Cash' | 'Stock'
export type ReconciliationStatus = 'Equal' | 'Difference' | 'Unavailable'
export type ValuationBasis = 'AsOf' | 'Current'
export type StockPart = 'OnHand' | 'HeldElsewhere' | 'InTransit'
export type StockValueStatus = 'Value' | 'Unavailable'

export interface StockValuePart {
  readonly part: StockPart
  readonly status: StockValueStatus
  readonly amount: string | null
  readonly unavailableCode: string | null
  readonly unavailableLocationId: string | null
  readonly unavailableProductId: string | null
}

export interface StockValuation {
  readonly currencyId: string
  readonly status: StockValueStatus
  readonly exactTotal: string | null
  readonly unavailableCode: string | null
  readonly unavailableLocationId: string | null
  readonly unavailableProductId: string | null
  readonly parts: readonly StockValuePart[]
}

export interface StockValueDetail {
  readonly compared: StockValuation
  readonly roundedTotal: string | null
  readonly scale: number | null
  readonly parallelValuations: readonly StockValuation[]
}

/** M1c: the party line's explanation of a difference (invoices accepted after asOf); it never changes a figure. */
export interface LateAcceptanceNote {
  readonly code: 'party_late_acceptance'
  readonly itemCount: number
  readonly amount: string
}

export interface ReconciliationLine {
  readonly subledgerKind: SubledgerKind
  readonly scopeId: string | null
  readonly currencyId: string | null
  readonly accountIds: readonly string[]
  readonly accountCodes: readonly string[]
  readonly trialBalance: string | null
  readonly subledger: string | null
  readonly difference: string | null
  readonly status: ReconciliationStatus
  readonly unavailableReason: string | null
  readonly valuationBasis: ValuationBasis
  readonly subledgerReadAtUtc: string | null
  readonly stockDetail: StockValueDetail | null
  readonly lateAcceptance: LateAcceptanceNote | null
}

export interface ReconciliationReport {
  readonly asOf: string
  readonly lines: readonly ReconciliationLine[]
  readonly summary: { readonly equalCount: number; readonly differenceCount: number; readonly unavailableCount: number }
  readonly receipt: {
    readonly sourceId: string
    readonly sourceVersion: string
    readonly companyId: string
    readonly actorId: string
    readonly serverAsOfUtc: string
  }
}

export interface ControlAccount {
  readonly id: string
  readonly accountId: string
  readonly accountCode: string
  readonly subledgerKind: SubledgerKind
  readonly scopeId: string | null
  readonly currencyId: string | null
  readonly isActive: boolean
  readonly version: string
  readonly createdByUserId: string
  readonly createdAtUtc: string
  readonly updatedByUserId: string
  readonly updatedAtUtc: string
  readonly pendingIsActive: boolean | null
  readonly requestedByUserId: string | null
  readonly requestedAtUtc: string | null
  readonly approvedByUserId: string | null
  readonly approvedAtUtc: string | null
  readonly approvedRequestedByUserId: string | null
}

export const RECONCILIATION_SOURCE_ID = 'accounting.subledger-reconciliation.v1'
export const SUBLEDGER_KINDS: readonly SubledgerKind[] = ['Party', 'Bank', 'Cash', 'Stock']

const REPORT_KEYS = ['asOf', 'lines', 'summary', 'receipt'] as const
const LINE_KEYS = ['subledgerKind', 'scopeId', 'currencyId', 'accountIds', 'accountCodes', 'trialBalance', 'subledger',
  'difference', 'status', 'unavailableReason', 'valuationBasis', 'subledgerReadAtUtc', 'stockDetail', 'lateAcceptance'] as const
const LATE_ACCEPTANCE_KEYS = ['code', 'itemCount', 'amount'] as const
const SUMMARY_KEYS = ['equalCount', 'differenceCount', 'unavailableCount'] as const
const RECEIPT_KEYS = ['sourceId', 'sourceVersion', 'companyId', 'actorId', 'serverAsOfUtc'] as const
const DETAIL_KEYS = ['compared', 'roundedTotal', 'scale', 'parallelValuations'] as const
const VALUATION_KEYS = ['currencyId', 'status', 'exactTotal', 'unavailableCode', 'unavailableLocationId',
  'unavailableProductId', 'parts'] as const
const PART_KEYS = ['part', 'status', 'amount', 'unavailableCode', 'unavailableLocationId', 'unavailableProductId'] as const
const CONTROL_ACCOUNT_KEYS = ['id', 'accountId', 'accountCode', 'subledgerKind', 'scopeId', 'currencyId', 'isActive', 'version',
  'createdByUserId', 'createdAtUtc', 'updatedByUserId', 'updatedAtUtc', 'pendingIsActive', 'requestedByUserId',
  'requestedAtUtc', 'approvedByUserId', 'approvedAtUtc', 'approvedRequestedByUserId'] as const

type Json = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL = '00000000-0000-0000-0000-000000000000'
/** The server's exact decimal text (AccountingApiService.Text): optional minus, digits, optional fraction. */
const SIGNED_DECIMAL = /^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/
const ZERO = /^-?0(?:\.0+)?$/
const VERSION = /^[1-9][0-9]*$/
const HASH = /^sha256:[0-9A-F]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/

const record = (value: unknown): value is Json => typeof value === 'object' && value !== null && !Array.isArray(value)
export const isReconciliationGuid = (value: unknown): value is string =>
  typeof value === 'string' && GUID.test(value) && value !== NIL
const nullableGuid = (value: unknown) => value === null || isReconciliationGuid(value)
const decimal = (value: unknown): value is string => typeof value === 'string' && SIGNED_DECIMAL.test(value)
const nullableDecimal = (value: unknown) => value === null || decimal(value)
const nonEmpty = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const nullableText = (value: unknown) => value === null || nonEmpty(value)
const instant = (value: unknown): value is string =>
  typeof value === 'string' && value.length <= 64 && INSTANT.test(value) && Number.isFinite(Date.parse(value))
const nullableInstant = (value: unknown) => value === null || instant(value)
const count = (value: unknown): number | null => {
  if (typeof value === 'number' && Number.isSafeInteger(value) && value >= 0) return value
  if (typeof value === 'string' && /^(?:0|[1-9][0-9]{0,8})$/.test(value)) return Number(value)
  return null
}
const sameId = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()
const isKind = (value: unknown): value is SubledgerKind => SUBLEDGER_KINDS.includes(value as SubledgerKind)
const needsScope = (kind: SubledgerKind) => kind === 'Bank' || kind === 'Cash'

function decodePart(value: unknown): StockValuePart | null {
  if (!record(value) || !exactKeys(value, PART_KEYS)) return null
  if (!['OnHand', 'HeldElsewhere', 'InTransit'].includes(value.part as string)) return null
  if (!unavailableShape(value, value.amount)) return null
  return value as unknown as StockValuePart
}

/** A Value carries its amount and no gap; an Unavailable carries no amount and its owner code. */
function unavailableShape(value: Json, amount: unknown): boolean {
  if (!nullableGuid(value.unavailableLocationId) || !nullableGuid(value.unavailableProductId)) return false
  if (value.status === 'Value') {
    return decimal(amount) && value.unavailableCode === null && value.unavailableLocationId === null
      && value.unavailableProductId === null
  }
  return value.status === 'Unavailable' && amount === null && nonEmpty(value.unavailableCode)
}

function decodeValuation(value: unknown): StockValuation | null {
  if (!record(value) || !exactKeys(value, VALUATION_KEYS) || !isReconciliationGuid(value.currencyId)
    || !unavailableShape(value, value.exactTotal) || !Array.isArray(value.parts)) return null
  const parts = value.parts.map(decodePart)
  if (parts.some((part) => part === null) || new Set(parts.map((part) => part!.part)).size !== parts.length) return null
  return { ...(value as unknown as StockValuation), parts: parts as StockValuePart[] }
}

function decodeDetail(value: unknown): StockValueDetail | null {
  if (!record(value) || !exactKeys(value, DETAIL_KEYS) || !nullableDecimal(value.roundedTotal)
    || !Array.isArray(value.parallelValuations)) return null
  const scale = value.scale === null ? null : count(value.scale)
  if (value.scale !== null && scale === null) return null
  // The rounded figure and its scale come together, and only for a known compared value.
  if ((value.roundedTotal === null) !== (scale === null)) return null
  const compared = decodeValuation(value.compared)
  if (compared === null || (value.roundedTotal !== null && compared.status !== 'Value')) return null
  const parallel = value.parallelValuations.map(decodeValuation)
  if (parallel.some((item) => item === null || sameId(item.currencyId, compared.currencyId))) return null
  return { compared, roundedTotal: value.roundedTotal as string | null, scale, parallelValuations: parallel as StockValuation[] }
}

function decodeLateAcceptance(value: unknown): LateAcceptanceNote | null {
  if (!record(value) || !exactKeys(value, LATE_ACCEPTANCE_KEYS) || value.code !== 'party_late_acceptance'
    || !decimal(value.amount)) return null
  const itemCount = count(value.itemCount)
  if (itemCount === null || itemCount < 1) return null
  return { code: 'party_late_acceptance', itemCount, amount: value.amount }
}

export function decodeReconciliationLine(value: unknown): ReconciliationLine | null {
  if (!record(value) || !exactKeys(value, LINE_KEYS) || !isKind(value.subledgerKind)) return null
  const kind = value.subledgerKind
  if (needsScope(kind) ? !isReconciliationGuid(value.scopeId) : value.scopeId !== null) return null
  if (!nullableGuid(value.currencyId) || !Array.isArray(value.accountIds) || !Array.isArray(value.accountCodes)
    || value.accountIds.length !== value.accountCodes.length
    || !value.accountIds.every(isReconciliationGuid) || !value.accountCodes.every(nonEmpty)
    || new Set(value.accountIds.map((id) => (id as string).toLowerCase())).size !== value.accountIds.length) return null
  if (!nullableDecimal(value.trialBalance) || !nullableDecimal(value.subledger) || !nullableDecimal(value.difference)
    || !nullableText(value.unavailableReason) || !nullableInstant(value.subledgerReadAtUtc)) return null
  // The basis is the owner's rule (stock: current value), never chosen by the screen.
  if (value.valuationBasis !== (kind === 'Stock' ? 'Current' : 'AsOf')) return null
  switch (value.status) {
    case 'Equal':
    case 'Difference':
      if (!decimal(value.trialBalance) || !decimal(value.subledger) || !decimal(value.difference)
        || value.unavailableReason !== null || ZERO.test(value.difference) !== (value.status === 'Equal')) return null
      break
    case 'Unavailable':
      if (value.subledger !== null || value.difference !== null || value.unavailableReason === null) return null
      break
    default:
      return null
  }
  // A current figure states its read moment; a dated one never does.
  if (kind !== 'Stock' && (value.subledgerReadAtUtc !== null || value.stockDetail !== null)) return null
  if (kind === 'Stock' && value.status !== 'Unavailable' && value.subledgerReadAtUtc === null) return null
  const stockDetail = value.stockDetail === null ? null : decodeDetail(value.stockDetail)
  if (value.stockDetail !== null && stockDetail === null) return null
  // Only a compared party line carries the note (the owner gave figures); it is never on another kind.
  const lateAcceptance = value.lateAcceptance === null ? null : decodeLateAcceptance(value.lateAcceptance)
  if (value.lateAcceptance !== null
    && (lateAcceptance === null || kind !== 'Party' || value.status === 'Unavailable')) return null
  return { ...(value as unknown as ReconciliationLine), stockDetail, lateAcceptance }
}

export function decodeReconciliationReport(value: unknown, asOf: string, companyId: string): ReconciliationReport | null {
  if (!record(value) || !exactKeys(value, REPORT_KEYS) || !isDateOnly(asOf) || value.asOf !== asOf
    || !Array.isArray(value.lines) || !record(value.summary) || !exactKeys(value.summary, SUMMARY_KEYS)
    || !record(value.receipt) || !exactKeys(value.receipt, RECEIPT_KEYS)) return null
  const receipt = value.receipt
  if (receipt.sourceId !== RECONCILIATION_SOURCE_ID || typeof receipt.sourceVersion !== 'string' || !HASH.test(receipt.sourceVersion)
    || !isReconciliationGuid(receipt.companyId) || !sameId(receipt.companyId, companyId) || !nonEmpty(receipt.actorId)
    || !instant(receipt.serverAsOfUtc)) return null
  const lines = value.lines.map(decodeReconciliationLine)
  if (lines.some((line) => line === null)) return null
  const decoded = lines as ReconciliationLine[]
  const summary = {
    equalCount: count(value.summary.equalCount),
    differenceCount: count(value.summary.differenceCount),
    unavailableCount: count(value.summary.unavailableCount),
  }
  // The summary is the server's count of its own lines; a disagreement is an unreadable answer, not a recount.
  if (summary.equalCount !== decoded.filter((line) => line.status === 'Equal').length
    || summary.differenceCount !== decoded.filter((line) => line.status === 'Difference').length
    || summary.unavailableCount !== decoded.filter((line) => line.status === 'Unavailable').length) return null
  return {
    asOf,
    lines: decoded,
    summary: summary as ReconciliationReport['summary'],
    receipt: receipt as unknown as ReconciliationReport['receipt'],
  }
}

export function decodeControlAccount(value: unknown): ControlAccount | null {
  if (!record(value) || !exactKeys(value, CONTROL_ACCOUNT_KEYS) || !isReconciliationGuid(value.id)
    || !isReconciliationGuid(value.accountId) || !nonEmpty(value.accountCode) || !isKind(value.subledgerKind)
    || (needsScope(value.subledgerKind) ? !isReconciliationGuid(value.scopeId) : value.scopeId !== null)
    || !nullableGuid(value.currencyId) || typeof value.isActive !== 'boolean'
    || typeof value.version !== 'string' || !VERSION.test(value.version) || value.version.length > 19
    || !isReconciliationGuid(value.createdByUserId) || !instant(value.createdAtUtc)
    || !isReconciliationGuid(value.updatedByUserId) || !instant(value.updatedAtUtc)) return null
  // A waiting change names its preparer and moment; no change names neither.
  const pending = value.pendingIsActive
  if (pending === null
    ? value.requestedByUserId !== null || value.requestedAtUtc !== null
    : typeof pending !== 'boolean' || pending === value.isActive || !isReconciliationGuid(value.requestedByUserId)
      || !instant(value.requestedAtUtc)) return null
  // The last approval names approver, moment and the change's preparer together, and they are two people.
  if (value.approvedByUserId === null
    ? value.approvedAtUtc !== null || value.approvedRequestedByUserId !== null
    : !isReconciliationGuid(value.approvedByUserId) || !instant(value.approvedAtUtc)
      || !isReconciliationGuid(value.approvedRequestedByUserId)
      || sameId(value.approvedByUserId, value.approvedRequestedByUserId)) return null
  // Only an approved row is active.
  if (value.isActive && value.approvedByUserId === null) return null
  return value as unknown as ControlAccount
}

export function decodeControlAccountList(value: unknown): readonly ControlAccount[] | null {
  if (!record(value) || !exactKeys(value, ['items']) || !Array.isArray(value.items)) return null
  const items = value.items.map(decodeControlAccount)
  if (items.some((item) => item === null)) return null
  if (new Set(items.map((item) => item!.id.toLowerCase())).size !== items.length) return null
  return items as ControlAccount[]
}

/** Display only: regroups the server's digits (tr-TR), keeps its sign and every digit; never rounds or pads. */
export function formatSignedDecimalTr(value: string): string {
  const match = /^(-?)([0-9]+)(?:\.([0-9]+))?$/.exec(value)
  if (match === null) return value
  const grouped = match[2].replace(/\B(?=(?:[0-9]{3})+$)/g, '.')
  return `${match[1]}${grouped}${match[3] === undefined ? '' : `,${match[3]}`}`
}
