/**
 * FNS-D310: strict decoders of the late ledger day routes (`/api/v1/finance/opening-late-ledger-days`).
 * Every decoder checks the exact key set and fails closed (null). Amounts are the server's exact decimal texts.
 */

import { isDateOnly } from './dateOnly'

export type OpeningLateLedgerBatchKind = 'openItems' | 'instruments'
export type OpeningLateLedgerStatus = 'Proposed' | 'Approved' | 'Rejected'
export type OpeningLateLedgerDeadlineState = 'Open' | 'Passed' | 'NotConfigured' | 'Unavailable'

/** `FinanceOpeningLateLedgerFormatV1.MaximumLines`: the most waiting lines of one read. */
export const OPENING_LATE_LEDGER_MAXIMUM_LINES = 1000

export interface OpeningLateLedgerDecision {
  readonly id: string
  readonly batchKind: OpeningLateLedgerBatchKind
  readonly batchId: string
  readonly sequence: number
  readonly ledgerOn: string
  readonly reason: string
  readonly notInOpening: true
  readonly status: OpeningLateLedgerStatus
  readonly proposedBy: string
  readonly proposedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly version: number
  /** The last day for late documents as it stood at the proposal. */
  readonly appliedLastDay: string
  readonly appliedLastDayVersion: number
  /** The only line the decision covers. */
  readonly lineNumber: number
  readonly contentSha256: string
  readonly batchVersion: number
}

export interface OpeningLateLedgerWaitingLine {
  readonly lineNumber: number
  readonly documentNumber: string
  readonly partyCode: string
  readonly partyName: string
  readonly amount: string
  readonly currencyCode: string
  readonly reasonCode: string
}

export interface OpeningLateLedgerView {
  readonly batchKind: OpeningLateLedgerBatchKind
  readonly batchId: string
  readonly batchVersion: number
  readonly contentSha256: string
  /** Every decision of the batch, by line number, oldest first. */
  readonly items: readonly OpeningLateLedgerDecision[]
  readonly deadlineState: OpeningLateLedgerDeadlineState
  readonly lastDay: string | null
  readonly waitingLines: readonly OpeningLateLedgerWaitingLine[]
  readonly waitingTotal: number
}

/** An approved batch of which at least one line waits for a ledger day (`FinanceOpeningLateLedgerQueueItemV1`). */
export interface OpeningLateLedgerBatch {
  readonly batchKind: OpeningLateLedgerBatchKind
  readonly batchId: string
  readonly fileName: string
  readonly lineCount: number
  readonly waitingLines: number
  readonly openProposals: number
  readonly submittedBy: string
  readonly submittedAtUtc: string
  readonly approvedAtUtc: string
}

export interface OpeningLateLedgerQueue {
  /** The latest approved first, at most `OPENING_LATE_LEDGER_MAXIMUM_BATCHES`. */
  readonly items: readonly OpeningLateLedgerBatch[]
  readonly total: number
}

/** `FinanceOpeningLateLedgerQueueV1.MaximumItems`. */
export const OPENING_LATE_LEDGER_MAXIMUM_BATCHES = 50

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const DECIMAL = /^\d+(\.\d+)?$/
const KINDS: readonly OpeningLateLedgerBatchKind[] = ['openItems', 'instruments']
const STATUSES: readonly OpeningLateLedgerStatus[] = ['Proposed', 'Approved', 'Rejected']
const DEADLINES: readonly OpeningLateLedgerDeadlineState[] = ['Open', 'Passed', 'NotConfigured', 'Unavailable']

const DECISION_FIELDS = [
  'id', 'batchKind', 'batchId', 'sequence', 'ledgerOn', 'reason', 'notInOpening', 'status', 'proposedBy', 'proposedAtUtc',
  'decidedBy', 'decidedAtUtc', 'decisionReason', 'version', 'appliedLastDay', 'appliedLastDayVersion', 'lineNumber',
  'contentSha256', 'batchVersion',
] as const
const WAITING_FIELDS = ['lineNumber', 'documentNumber', 'partyCode', 'partyName', 'amount', 'currencyCode', 'reasonCode'] as const
const VIEW_FIELDS = [
  'batchKind', 'batchId', 'batchVersion', 'contentSha256', 'items', 'deadlineState', 'lastDay', 'waitingLines', 'waitingTotal',
] as const

const BATCH_FIELDS = [
  'batchKind', 'batchId', 'fileName', 'lineCount', 'waitingLines', 'openProposals', 'submittedBy', 'submittedAtUtc', 'approvedAtUtc',
] as const

function exactRecord(value: unknown, names: readonly string[]): JsonObject | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const actual = Object.keys(value)
  return actual.length === names.length && names.every((name) => Object.prototype.hasOwnProperty.call(value, name))
    ? value as JsonObject : null
}

const text = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0
const optionalText = (value: unknown): value is string | null => value === null || text(value)
const guid = (value: unknown): value is string => typeof value === 'string' && GUID.test(value) && value.toLowerCase() !== NIL_GUID
const count = (value: unknown, minimum: number): value is number =>
  typeof value === 'number' && Number.isSafeInteger(value) && value >= minimum
const instant = (value: unknown): value is string =>
  typeof value === 'string' && value.length <= 64 && INSTANT.test(value) && !Number.isNaN(Date.parse(value))
const date = (value: unknown): value is string => typeof value === 'string' && isDateOnly(value)
const sha = (value: unknown): value is string => typeof value === 'string' && SHA256.test(value)
const oneOf = <T extends string>(value: unknown, allowed: readonly T[]): value is T =>
  typeof value === 'string' && (allowed as readonly string[]).includes(value)

function list<T>(value: unknown, decode: (item: unknown) => T | null): T[] | null {
  if (!Array.isArray(value)) return null
  const items = value.map(decode)
  return items.some((item) => item === null) ? null : items as T[]
}

const ascending = (numbers: readonly number[]) => numbers.every((number, index) => index === 0 || number > numbers[index - 1])

export function decodeOpeningLateLedgerDecision(value: unknown): OpeningLateLedgerDecision | null {
  const source = exactRecord(value, DECISION_FIELDS)
  if (source === null) return null
  if (!guid(source.id) || !oneOf(source.batchKind, KINDS) || !guid(source.batchId) || !count(source.sequence, 1) ||
    !date(source.ledgerOn) || !text(source.reason) || source.notInOpening !== true || !oneOf(source.status, STATUSES) ||
    !text(source.proposedBy) || !instant(source.proposedAtUtc) || !optionalText(source.decidedBy) ||
    !(source.decidedAtUtc === null || instant(source.decidedAtUtc)) || !optionalText(source.decisionReason) ||
    !count(source.version, 1) || !date(source.appliedLastDay) || !count(source.appliedLastDayVersion, 0) ||
    !count(source.lineNumber, 1) || !sha(source.contentSha256) || !count(source.batchVersion, 1)) return null
  // Who decided and when are there exactly when it is decided, and a rejection has its reason.
  const open = source.status === 'Proposed'
  if ((source.decidedBy === null) !== open || (source.decidedAtUtc === null) !== open ||
    (open && source.decisionReason !== null) || (source.status === 'Rejected' && source.decisionReason === null)) return null
  return {
    id: source.id, batchKind: source.batchKind, batchId: source.batchId, sequence: source.sequence, ledgerOn: source.ledgerOn,
    reason: source.reason, notInOpening: true, status: source.status, proposedBy: source.proposedBy,
    proposedAtUtc: source.proposedAtUtc, decidedBy: source.decidedBy, decidedAtUtc: source.decidedAtUtc,
    decisionReason: source.decisionReason, version: source.version, appliedLastDay: source.appliedLastDay,
    appliedLastDayVersion: source.appliedLastDayVersion, lineNumber: source.lineNumber, contentSha256: source.contentSha256,
    batchVersion: source.batchVersion,
  }
}

function waitingLine(value: unknown): OpeningLateLedgerWaitingLine | null {
  const source = exactRecord(value, WAITING_FIELDS)
  return source === null || !count(source.lineNumber, 1) || !text(source.documentNumber) || !text(source.partyCode) ||
    !text(source.partyName) || typeof source.amount !== 'string' || source.amount.length > 64 || !DECIMAL.test(source.amount) ||
    !text(source.currencyCode) || !text(source.reasonCode)
    ? null
    : { lineNumber: source.lineNumber, documentNumber: source.documentNumber, partyCode: source.partyCode,
      partyName: source.partyName, amount: source.amount, currencyCode: source.currencyCode, reasonCode: source.reasonCode }
}

export function decodeOpeningLateLedgerView(value: unknown): OpeningLateLedgerView | null {
  const source = exactRecord(value, VIEW_FIELDS)
  if (source === null) return null
  const { batchKind, batchId, deadlineState, lastDay } = source
  const items = list(source.items, decodeOpeningLateLedgerDecision)
  const waitingLines = list(source.waitingLines, waitingLine)
  if (!oneOf(batchKind, KINDS) || !guid(batchId) || !count(source.batchVersion, 1) || !sha(source.contentSha256) ||
    items === null || !oneOf(deadlineState, DEADLINES) || !(lastDay === null || date(lastDay)) || waitingLines === null ||
    !count(source.waitingTotal, 0)) return null
  if (items.some((item) => item.batchKind !== batchKind || item.batchId.toLowerCase() !== batchId.toLowerCase()) ||
    items.some((item, index) => index > 0 && (item.lineNumber < items[index - 1].lineNumber ||
      (item.lineNumber === items[index - 1].lineNumber && item.sequence <= items[index - 1].sequence))) ||
    new Set(items.filter((item) => item.status === 'Proposed').map((item) => item.lineNumber)).size !==
      items.filter((item) => item.status === 'Proposed').length || !ascending(waitingLines.map((line) => line.lineNumber)) ||
    waitingLines.length !== Math.min(source.waitingTotal, OPENING_LATE_LEDGER_MAXIMUM_LINES) ||
    // The day is known exactly when the setting could be read and is configured.
    (lastDay !== null) !== (deadlineState === 'Open' || deadlineState === 'Passed')) return null
  return { batchKind, batchId, batchVersion: source.batchVersion, contentSha256: source.contentSha256, items, deadlineState,
    lastDay, waitingLines, waitingTotal: source.waitingTotal }
}

function batch(value: unknown): OpeningLateLedgerBatch | null {
  const source = exactRecord(value, BATCH_FIELDS)
  return source === null || !oneOf(source.batchKind, KINDS) || !guid(source.batchId) || !text(source.fileName) ||
    !count(source.lineCount, 1) || !count(source.waitingLines, 1) || !count(source.openProposals, 0) || !text(source.submittedBy) ||
    !instant(source.submittedAtUtc) || !instant(source.approvedAtUtc) || source.waitingLines > source.lineCount ||
    source.openProposals > source.waitingLines
    ? null
    : { batchKind: source.batchKind, batchId: source.batchId, fileName: source.fileName, lineCount: source.lineCount,
      waitingLines: source.waitingLines, openProposals: source.openProposals, submittedBy: source.submittedBy,
      submittedAtUtc: source.submittedAtUtc, approvedAtUtc: source.approvedAtUtc }
}

export function decodeOpeningLateLedgerQueue(value: unknown): OpeningLateLedgerQueue | null {
  const source = exactRecord(value, ['items', 'total'])
  if (source === null || !count(source.total, 0)) return null
  const items = list(source.items, batch)
  return items === null || items.length !== Math.min(source.total, OPENING_LATE_LEDGER_MAXIMUM_BATCHES) ||
    new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length ? null : { items, total: source.total }
}
