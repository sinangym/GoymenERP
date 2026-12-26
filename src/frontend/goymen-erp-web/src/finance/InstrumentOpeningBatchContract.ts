/**
 * W5-MIGRASYON/CUTOVER P2-f2 (YOL-D51, YOL-D53, YOL-D55, FNS-D23): strict decoders of the cheque / note opening batch routes
 * (`/api/v1/finance/instrument-opening-batches`, the `Cek_Senet` sheet of template v2). Every decoder checks the exact key
 * set and fails closed (null) on any unexpected, missing or malformed field. Amounts and totals are the server's exact
 * decimal texts; nothing is recomputed here.
 */

import { isDateOnly } from './dateOnly'
import { decodeOpeningLineExclusion, type OpeningLineExclusion } from './openingLineExclusion'

/** kural + YOL-D264: `AwaitingPeriodDecision` is a late batch approved while the opening journal's period is closed. */
export type InstrumentOpeningBatchStatus = 'Submitted' | 'Approved' | 'Rejected' | 'AwaitingPeriodDecision'
export type InstrumentOpeningLineState = 'Pending' | 'Applied' | 'Excluded' | 'Released' | 'Reversed' | 'AwaitingPeriodDecision'
export type InstrumentOpeningDirection = 'Received' | 'Given'
export type InstrumentOpeningKind = 'Cheque' | 'Note'
export type InstrumentOpeningStatus = 'InPortfolio' | 'AtBank' | 'Endorsed' | 'Bounced' | 'Protested' | 'Issued'

export interface InstrumentOpeningIssue {
  readonly lineNumber: number
  readonly field: string
  readonly code: string
}

/** The server's lines and exact amount total per direction, status and currency (the batch's reconciliation figures). */
export interface InstrumentOpeningTotal {
  readonly direction: InstrumentOpeningDirection
  readonly status: InstrumentOpeningStatus
  readonly currencyCode: string
  readonly lines: number
  readonly totalAmount: string
}

export interface InstrumentOpeningPreview {
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly totals: readonly InstrumentOpeningTotal[]
  readonly issues: readonly InstrumentOpeningIssue[]
  readonly warnings: readonly InstrumentOpeningIssue[]
}

export interface InstrumentOpeningBatchView {
  readonly batchId: string
  readonly status: InstrumentOpeningBatchStatus
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly warningCount: number
  readonly totals: readonly InstrumentOpeningTotal[]
  readonly submittedBy: string
  readonly submittedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly version: number
  readonly appliedLines: number
  readonly excludedLines: number
  readonly reversedLines: number
  readonly applyFailureCode: string | null
}

/** An approved batch whose application has not recorded every line it still holds; an approver continues or excludes. */
export function isInstrumentOpeningIncomplete(batch: InstrumentOpeningBatchView): boolean {
  return batch.status === 'Approved' && batch.appliedLines + batch.excludedLines + batch.reversedLines < batch.lineCount
}

export interface InstrumentOpeningLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly direction: InstrumentOpeningDirection
  readonly instrumentKind: InstrumentOpeningKind
  readonly status: InstrumentOpeningStatus
  readonly serialNumber: string
  readonly drawer: string | null
  readonly bankName: string | null
  readonly branchName: string | null
  readonly partyCodeAsWritten: string
  readonly partyCode: string
  readonly legalName: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly issuedOrReceivedOn: string
  readonly asOfDate: string
  readonly dueOn: string
  readonly currencyCode: string
  readonly amount: string
  /** YOL-D103: a foreign-currency instrument's rate from the file; null for a TL one. */
  readonly exchangeRate: string | null
  /** YOL-D105, FNS-D164: the TL value the server computed; the screen never computes it. */
  readonly functionalAmount: string | null
  /** YOL-D105: Mikro's TL value from the file, for comparison only. */
  readonly mikroFunctionalAmount: string | null
  readonly bankAccountName: string | null
  readonly bankAccountId: string | null
  readonly endorseePartyCode: string | null
  readonly endorseeLegalName: string | null
  readonly instrumentId: string
  readonly state: InstrumentOpeningLineState
  readonly warnings: readonly string[]
  /** Set on a line the approver took out with a reason. */
  readonly exclusion: OpeningLineExclusion | null
}

export interface InstrumentOpeningLines {
  readonly batchId: string
  readonly version: number
  readonly total: number
  readonly offset: number
  readonly items: readonly InstrumentOpeningLine[]
}

export interface InstrumentOpeningQueue {
  readonly items: readonly InstrumentOpeningBatchView[]
}

export interface InstrumentOpeningDecisionResult {
  readonly batch: InstrumentOpeningBatchView
  readonly appliedLines: number
  readonly totalLines: number
}

export interface InstrumentOpeningBlock {
  readonly field: string
  readonly code: string
}

export interface InstrumentOpeningPendingLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly direction: InstrumentOpeningDirection
  readonly status: InstrumentOpeningStatus
  readonly serialNumber: string
  readonly partyCode: string
  readonly legalName: string
  readonly currencyCode: string
  readonly amount: string
  readonly blocks: readonly InstrumentOpeningBlock[]
}

export interface InstrumentOpeningPendingLines {
  readonly batchId: string
  readonly version: number
  readonly items: readonly InstrumentOpeningPendingLine[]
}

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const DECIMAL = /^\d+(\.\d+)?$/
/** `FinanceInstrumentOpeningQueueV1.MaximumItems`. */
const QUEUE_MAXIMUM_ITEMS = 50
const STATUSES: readonly InstrumentOpeningBatchStatus[] = ['Submitted', 'Approved', 'Rejected', 'AwaitingPeriodDecision']
const STATES: readonly InstrumentOpeningLineState[] = ['Pending', 'Applied', 'Excluded', 'Released', 'Reversed', 'AwaitingPeriodDecision']
const DIRECTIONS: readonly InstrumentOpeningDirection[] = ['Received', 'Given']
const KINDS: readonly InstrumentOpeningKind[] = ['Cheque', 'Note']
const RECEIVED_STATUSES: readonly InstrumentOpeningStatus[] = ['InPortfolio', 'AtBank', 'Endorsed', 'Bounced', 'Protested']
const GIVEN_STATUSES: readonly InstrumentOpeningStatus[] = ['Issued']

const PREVIEW_FIELDS = ['fileName', 'contentSha256', 'lineCount', 'totals', 'issues', 'warnings'] as const
const VIEW_FIELDS = [
  'batchId', 'status', 'fileName', 'contentSha256', 'lineCount', 'warningCount', 'totals', 'submittedBy', 'submittedAtUtc',
  'decidedBy', 'decidedAtUtc', 'decisionReason', 'version', 'appliedLines', 'excludedLines', 'reversedLines',
  'applyFailureCode',
] as const
const LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'direction', 'instrumentKind', 'status', 'serialNumber', 'drawer', 'bankName',
  'branchName', 'partyCodeAsWritten', 'partyCode', 'legalName', 'partyId', 'companyAccountId', 'issuedOrReceivedOn',
  'asOfDate', 'dueOn', 'currencyCode', 'amount', 'exchangeRate', 'functionalAmount', 'mikroFunctionalAmount',
  'bankAccountName', 'bankAccountId', 'endorseePartyCode', 'endorseeLegalName', 'instrumentId', 'state', 'warnings', 'exclusion',
] as const
const PENDING_LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'direction', 'status', 'serialNumber', 'partyCode', 'legalName', 'currencyCode',
  'amount', 'blocks',
] as const

function record(value: unknown): JsonObject | null {
  return typeof value === 'object' && value !== null && !Array.isArray(value) ? value as JsonObject : null
}

function exact(value: JsonObject, names: readonly string[]): boolean {
  const actual = Object.keys(value).sort()
  const expected = [...names].sort()
  return actual.length === expected.length && actual.every((name, index) => name === expected[index])
}

function text(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function optionalText(value: unknown): value is string | null {
  return value === null || text(value)
}

function guid(value: unknown): value is string {
  return typeof value === 'string' && GUID.test(value) && value.toLowerCase() !== NIL_GUID
}

function count(value: unknown, minimum: number): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= minimum
}

function instant(value: unknown): value is string {
  return typeof value === 'string' && value.length <= 64 && INSTANT.test(value) && !Number.isNaN(Date.parse(value))
}

function decimal(value: unknown): value is string {
  return typeof value === 'string' && value.length <= 64 && DECIMAL.test(value)
}

function date(value: unknown): value is string {
  return typeof value === 'string' && isDateOnly(value)
}

function sha(value: unknown): value is string {
  return typeof value === 'string' && SHA256.test(value)
}

function oneOf<T extends string>(value: unknown, allowed: readonly T[]): value is T {
  return typeof value === 'string' && (allowed as readonly string[]).includes(value)
}

function list<T>(value: unknown, decode: (item: unknown) => T | null): T[] | null {
  if (!Array.isArray(value)) return null
  const items = value.map(decode)
  return items.some((item) => item === null) ? null : items as T[]
}

function ascending(items: readonly { readonly lineNumber: number }[]): boolean {
  return items.every((item, index) => index === 0 || item.lineNumber > items[index - 1].lineNumber)
}

/** The status a direction allows: received in the portfolio, at the bank, endorsed, bounced or protested; given only issued. */
function statusFits(direction: InstrumentOpeningDirection, status: InstrumentOpeningStatus): boolean {
  return (direction === 'Received' ? RECEIVED_STATUSES : GIVEN_STATUSES).includes(status)
}

function issue(value: unknown): InstrumentOpeningIssue | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'field', 'code']) || !count(source.lineNumber, 1) ||
    !text(source.field) || !text(source.code)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code }
}

function total(value: unknown): InstrumentOpeningTotal | null {
  const source = record(value)
  if (source === null || !exact(source, ['direction', 'status', 'currencyCode', 'lines', 'totalAmount']) ||
    !oneOf(source.direction, DIRECTIONS) || !oneOf(source.status, [...RECEIVED_STATUSES, ...GIVEN_STATUSES]) ||
    !statusFits(source.direction, source.status) || !text(source.currencyCode) || !count(source.lines, 1) ||
    !decimal(source.totalAmount)) return null
  return {
    direction: source.direction, status: source.status, currencyCode: source.currencyCode, lines: source.lines,
    totalAmount: source.totalAmount,
  }
}

/** One total per (direction, status, currency); a repeated triple is not the server's answer. */
function totals(value: unknown): InstrumentOpeningTotal[] | null {
  const items = list(value, total)
  return items !== null && new Set(items.map((item) => `${item.direction}|${item.status}|${item.currencyCode}`)).size === items.length
    ? items : null
}

/** The issues of a refused file, approval, exclusion or reversal, from a 409/422 problem body; absent is empty, malformed is null. */
export function decodeInstrumentOpeningProblemIssues(body: unknown): readonly InstrumentOpeningIssue[] | null {
  const source = record(body)
  if (source === null || !Object.prototype.hasOwnProperty.call(source, 'issues')) return []
  return list(source.issues, issue)
}

export function decodeInstrumentOpeningPreview(value: unknown): InstrumentOpeningPreview | null {
  const source = record(value)
  if (source === null || !exact(source, PREVIEW_FIELDS) || !text(source.fileName) || !sha(source.contentSha256) ||
    !count(source.lineCount, 0)) return null
  const sums = totals(source.totals)
  const issues = list(source.issues, issue)
  const warnings = list(source.warnings, issue)
  if (sums === null || issues === null || warnings === null) return null
  return { fileName: source.fileName, contentSha256: source.contentSha256, lineCount: source.lineCount, totals: sums, issues, warnings }
}

export function decodeInstrumentOpeningBatchView(value: unknown): InstrumentOpeningBatchView | null {
  const source = record(value)
  if (source === null || !exact(source, VIEW_FIELDS)) return null
  if (!guid(source.batchId) || !oneOf(source.status, STATUSES) || !text(source.fileName) || !sha(source.contentSha256) ||
    !count(source.lineCount, 1) || !count(source.warningCount, 0) || !text(source.submittedBy) ||
    !instant(source.submittedAtUtc) || !count(source.version, 1)) return null
  const sums = totals(source.totals)
  if (sums === null) return null
  const status = source.status
  const decided = status !== 'Submitted'
  // A decided batch names its decider and time; a waiting one names neither. Only a rejection must carry a reason.
  if (decided ? !text(source.decidedBy) || !instant(source.decidedAtUtc) : source.decidedBy !== null || source.decidedAtUtc !== null) return null
  // kural: a batch waiting for a period decision is a late one, its reason is mandatory.
  if (status === 'Rejected' || status === 'AwaitingPeriodDecision' ? !text(source.decisionReason) : !optionalText(source.decisionReason)) return null
  if (decided && source.decidedBy === source.submittedBy) return null
  const lineCount = source.lineCount
  if (!count(source.appliedLines, 0) || !count(source.excludedLines, 0) || !count(source.reversedLines, 0) ||
    source.appliedLines + source.excludedLines + source.reversedLines > lineCount) return null
  if (status !== 'Approved' && (source.excludedLines !== 0 || source.reversedLines !== 0 || source.appliedLines !== 0)) return null
  if (source.applyFailureCode !== null && (status !== 'Approved' || !text(source.applyFailureCode))) return null
  return {
    batchId: source.batchId, status, fileName: source.fileName, contentSha256: source.contentSha256, lineCount,
    warningCount: source.warningCount, totals: sums, submittedBy: source.submittedBy, submittedAtUtc: source.submittedAtUtc,
    decidedBy: source.decidedBy as string | null, decidedAtUtc: source.decidedAtUtc as string | null,
    decisionReason: source.decisionReason as string | null, version: source.version, appliedLines: source.appliedLines,
    excludedLines: source.excludedLines, reversedLines: source.reversedLines,
    applyFailureCode: source.applyFailureCode as string | null,
  }
}

function line(value: unknown): InstrumentOpeningLine | null {
  const source = record(value)
  if (source === null || !exact(source, LINE_FIELDS)) return null
  if (!count(source.lineNumber, 2) || !text(source.sourceSystem) || !text(source.sourceId) ||
    !oneOf(source.direction, DIRECTIONS) || !oneOf(source.instrumentKind, KINDS) ||
    !oneOf(source.status, [...RECEIVED_STATUSES, ...GIVEN_STATUSES]) || !statusFits(source.direction, source.status) ||
    !text(source.serialNumber) || !optionalText(source.drawer) || !optionalText(source.bankName) ||
    !optionalText(source.branchName) || !text(source.partyCodeAsWritten) || !text(source.partyCode) ||
    !text(source.legalName) || !guid(source.partyId) || !guid(source.companyAccountId) || !date(source.issuedOrReceivedOn) ||
    !date(source.asOfDate) || !date(source.dueOn) || !text(source.currencyCode) || !decimal(source.amount) ||
    !optionalText(source.bankAccountName) || !(source.bankAccountId === null || guid(source.bankAccountId)) ||
    !optionalText(source.endorseePartyCode) || !optionalText(source.endorseeLegalName) || !guid(source.instrumentId) ||
    !oneOf(source.state, STATES)) return null
  // The receipt / issue date is never after the opening date.
  if (source.issuedOrReceivedOn > source.asOfDate) return null
  // The three exchange facts come together (a foreign-currency instrument) or not at all (a TL one).
  const exchange = [source.exchangeRate, source.functionalAmount, source.mikroFunctionalAmount]
  if (!(exchange.every((item) => item === null) || exchange.every(decimal))) return null
  // A received instrument names its drawer and, endorsed, its endorsee; at the bank its bank account. A given one names
  // its own bank account and neither a drawer nor an endorsee. Name and id come together.
  const received = source.direction === 'Received'
  if (received !== (source.drawer !== null)) return null
  const endorsed = source.status === 'Endorsed'
  if ((source.endorseePartyCode !== null) !== endorsed || (source.endorseeLegalName !== null) !== endorsed) return null
  const banked = source.status === 'AtBank' || !received
  if ((source.bankAccountId !== null) !== banked || (source.bankAccountName !== null) !== banked) return null
  const warnings = list(source.warnings, (code) => text(code) ? code : null)
  const exclusion = decodeOpeningLineExclusion(source.exclusion, source.state)
  if (warnings === null || exclusion === undefined) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, direction: source.direction,
    instrumentKind: source.instrumentKind, status: source.status, serialNumber: source.serialNumber,
    drawer: source.drawer as string | null, bankName: source.bankName as string | null,
    branchName: source.branchName as string | null, partyCodeAsWritten: source.partyCodeAsWritten,
    partyCode: source.partyCode, legalName: source.legalName, partyId: source.partyId,
    companyAccountId: source.companyAccountId, issuedOrReceivedOn: source.issuedOrReceivedOn, asOfDate: source.asOfDate,
    dueOn: source.dueOn, currencyCode: source.currencyCode, amount: source.amount,
    exchangeRate: source.exchangeRate as string | null, functionalAmount: source.functionalAmount as string | null,
    mikroFunctionalAmount: source.mikroFunctionalAmount as string | null,
    bankAccountName: source.bankAccountName as string | null, bankAccountId: source.bankAccountId as string | null,
    endorseePartyCode: source.endorseePartyCode as string | null, endorseeLegalName: source.endorseeLegalName as string | null,
    instrumentId: source.instrumentId, state: source.state, warnings, exclusion,
  }
}

export function decodeInstrumentOpeningLines(value: unknown): InstrumentOpeningLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'total', 'offset', 'items']) || !guid(source.batchId) ||
    !count(source.version, 1) || !count(source.total, 1) || !count(source.offset, 0)) return null
  const items = list(source.items, line)
  if (items === null || source.offset + items.length > source.total || !ascending(items)) return null
  if (new Set(items.map((item) => item.instrumentId.toLowerCase())).size !== items.length) return null
  return { batchId: source.batchId, version: source.version, total: source.total, offset: source.offset, items }
}

/** The approver's list: every batch that is not rejected (a reversal starts from an applied one), at most 50, distinct. */
export function decodeInstrumentOpeningQueue(value: unknown): InstrumentOpeningQueue | null {
  const source = record(value)
  if (source === null || !exact(source, ['items'])) return null
  const items = list(source.items, decodeInstrumentOpeningBatchView)
  if (items === null || items.length > QUEUE_MAXIMUM_ITEMS || items.some((item) => item.status === 'Rejected')) return null
  if (new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length) return null
  return { items }
}

export function decodeInstrumentOpeningDecisionResult(value: unknown): InstrumentOpeningDecisionResult | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'appliedLines', 'totalLines'])) return null
  const batch = decodeInstrumentOpeningBatchView(source.batch)
  if (batch === null || batch.status === 'Submitted' || !count(source.appliedLines, 0) || !count(source.totalLines, 0)) return null
  // A rejection records nothing (0 of 0); an approval restates its recorded lines of the lines it still records.
  const rejected = batch.status === 'Rejected' || batch.status === 'AwaitingPeriodDecision'
  if (source.appliedLines !== (rejected ? 0 : batch.appliedLines) ||
    source.totalLines !== (rejected ? 0 : batch.lineCount - batch.excludedLines)) return null
  return { batch, appliedLines: source.appliedLines, totalLines: source.totalLines }
}

function block(value: unknown): InstrumentOpeningBlock | null {
  const source = record(value)
  if (source === null || !exact(source, ['field', 'code']) || !text(source.field) || !text(source.code)) return null
  return { field: source.field, code: source.code }
}

function pendingLine(value: unknown): InstrumentOpeningPendingLine | null {
  const source = record(value)
  if (source === null || !exact(source, PENDING_LINE_FIELDS) || !count(source.lineNumber, 2) || !text(source.sourceSystem) ||
    !text(source.sourceId) || !oneOf(source.direction, DIRECTIONS) ||
    !oneOf(source.status, [...RECEIVED_STATUSES, ...GIVEN_STATUSES]) || !statusFits(source.direction, source.status) ||
    !text(source.serialNumber) || !text(source.partyCode) || !text(source.legalName) || !text(source.currencyCode) ||
    !decimal(source.amount)) return null
  const blocks = list(source.blocks, block)
  if (blocks === null) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, direction: source.direction,
    status: source.status, serialNumber: source.serialNumber, partyCode: source.partyCode, legalName: source.legalName,
    currencyCode: source.currencyCode, amount: source.amount, blocks,
  }
}

/** YOL-D55: the pending lines of an approved, incomplete batch, distinct and in line order. */
export function decodeInstrumentOpeningPendingLines(value: unknown): InstrumentOpeningPendingLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'items']) || !guid(source.batchId) || !count(source.version, 2)) return null
  const items = list(source.items, pendingLine)
  if (items === null || !ascending(items)) return null
  return { batchId: source.batchId, version: source.version, items }
}
