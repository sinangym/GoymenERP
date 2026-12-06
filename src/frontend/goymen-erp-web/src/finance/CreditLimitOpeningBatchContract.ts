/**
 * W5-MIGRASYON/CUTOVER YOL-D76 (YOL-D51, YOL-D55, YOL-D78): strict decoders of the customer credit limit opening batch
 * routes (`/api/v1/finance/credit-limit-opening-batches`). Every decoder checks the exact key set and fails closed (null)
 * on any unexpected, missing or malformed field. Amounts and totals are the server's exact decimal texts; nothing is
 * recomputed here.
 */

export type CreditLimitOpeningBatchStatus = 'Submitted' | 'Approved' | 'Rejected'
export type CreditLimitOpeningLineState = 'Pending' | 'Applied' | 'Excluded' | 'Released' | 'NotRecorded'
export type CreditLimitOpeningWorkingTerms = 'Vadeli' | 'Pesin'

export interface CreditLimitOpeningIssue {
  readonly lineNumber: number
  readonly field: string
  readonly code: string
}

export interface CreditLimitOpeningTotal {
  readonly currencyCode: string
  readonly lines: number
  readonly totalLimit: string
}

export interface CreditLimitOpeningPreview {
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly zeroLines: number
  readonly totals: readonly CreditLimitOpeningTotal[]
  readonly issues: readonly CreditLimitOpeningIssue[]
  readonly warnings: readonly CreditLimitOpeningIssue[]
}

export interface CreditLimitOpeningBatchView {
  readonly batchId: string
  readonly status: CreditLimitOpeningBatchStatus
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  /** Sinan 6 Aralık 2026: 0 lines mean "limit not set"; they are kept for the record and never applied. */
  readonly zeroLines: number
  readonly warningCount: number
  readonly totals: readonly CreditLimitOpeningTotal[]
  readonly submittedBy: string
  readonly submittedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly version: number
  readonly appliedLines: number
  readonly excludedLines: number
  readonly applyFailureCode: string | null
}

/** An approved batch whose application has not recorded every line it still holds; an approver continues or excludes. */
export function isCreditLimitOpeningIncomplete(batch: CreditLimitOpeningBatchView): boolean {
  return batch.status === 'Approved' && batch.appliedLines + batch.excludedLines + batch.zeroLines < batch.lineCount
}

export interface CreditLimitOpeningLine {
  readonly lineNumber: number
  readonly partyCodeAsWritten: string
  readonly partyCode: string
  readonly legalName: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly workingTerms: CreditLimitOpeningWorkingTerms
  readonly currencyCode: string
  readonly limitAmount: string
  readonly previousCurrencyCode: string | null
  readonly previousLimitAmount: string | null
  readonly determinedBy: string | null
  readonly note: string | null
  readonly state: CreditLimitOpeningLineState
  readonly warnings: readonly string[]
}

export interface CreditLimitOpeningLines {
  readonly batchId: string
  readonly version: number
  readonly total: number
  readonly offset: number
  readonly items: readonly CreditLimitOpeningLine[]
}

export interface CreditLimitOpeningQueue {
  readonly items: readonly CreditLimitOpeningBatchView[]
}

export interface CreditLimitOpeningDecisionResult {
  readonly batch: CreditLimitOpeningBatchView
  readonly appliedLines: number
  readonly totalLines: number
}

export interface CreditLimitOpeningBlock {
  readonly field: string
  readonly code: string
}

export interface CreditLimitOpeningPendingLine {
  readonly lineNumber: number
  readonly partyCode: string
  readonly legalName: string
  readonly currencyCode: string
  readonly limitAmount: string
  readonly blocks: readonly CreditLimitOpeningBlock[]
}

export interface CreditLimitOpeningPendingLines {
  readonly batchId: string
  readonly version: number
  readonly items: readonly CreditLimitOpeningPendingLine[]
}

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const DECIMAL = /^\d+(\.\d+)?$/
const STATUSES: readonly CreditLimitOpeningBatchStatus[] = ['Submitted', 'Approved', 'Rejected']
const STATES: readonly CreditLimitOpeningLineState[] = ['Pending', 'Applied', 'Excluded', 'Released', 'NotRecorded']
const TERMS: readonly CreditLimitOpeningWorkingTerms[] = ['Vadeli', 'Pesin']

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

function oneOf<T extends string>(value: unknown, allowed: readonly T[]): value is T {
  return typeof value === 'string' && (allowed as readonly string[]).includes(value)
}

function list<T>(value: unknown, decode: (item: unknown) => T | null): T[] | null {
  if (!Array.isArray(value)) return null
  const items = value.map(decode)
  return items.some((item) => item === null) ? null : items as T[]
}

function issue(value: unknown): CreditLimitOpeningIssue | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'field', 'code']) || !count(source.lineNumber, 1) ||
    !text(source.field) || !text(source.code)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code }
}

function total(value: unknown): CreditLimitOpeningTotal | null {
  const source = record(value)
  if (source === null || !exact(source, ['currencyCode', 'lines', 'totalLimit']) || !text(source.currencyCode) ||
    !count(source.lines, 1) || !decimal(source.totalLimit)) return null
  return { currencyCode: source.currencyCode, lines: source.lines, totalLimit: source.totalLimit }
}

function totals(value: unknown): CreditLimitOpeningTotal[] | null {
  const items = list(value, total)
  return items !== null && new Set(items.map((item) => item.currencyCode)).size === items.length ? items : null
}

/** The issues of a refused file, approval or exclusion, from a 409/422 problem body; absent is empty, malformed is null. */
export function decodeCreditLimitOpeningProblemIssues(body: unknown): readonly CreditLimitOpeningIssue[] | null {
  const source = record(body)
  if (source === null || !Object.prototype.hasOwnProperty.call(source, 'issues')) return []
  return list(source.issues, issue)
}

export function decodeCreditLimitOpeningPreview(value: unknown): CreditLimitOpeningPreview | null {
  const source = record(value)
  if (source === null || !exact(source, ['fileName', 'contentSha256', 'lineCount', 'zeroLines', 'totals', 'issues', 'warnings']) ||
    !text(source.fileName) || !SHA256.test(String(source.contentSha256)) || !count(source.lineCount, 0) ||
    !count(source.zeroLines, 0) || source.zeroLines > source.lineCount) return null
  const sums = totals(source.totals)
  const issues = list(source.issues, issue)
  const warnings = list(source.warnings, issue)
  if (sums === null || issues === null || warnings === null) return null
  return {
    fileName: source.fileName, contentSha256: source.contentSha256 as string, lineCount: source.lineCount,
    zeroLines: source.zeroLines, totals: sums, issues, warnings,
  }
}

export function decodeCreditLimitOpeningBatchView(value: unknown): CreditLimitOpeningBatchView | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'batchId', 'status', 'fileName', 'contentSha256', 'lineCount', 'zeroLines', 'warningCount', 'totals', 'submittedBy',
    'submittedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionReason', 'version', 'appliedLines', 'excludedLines',
    'applyFailureCode',
  ])) return null
  if (!guid(source.batchId) || !oneOf(source.status, STATUSES) || !text(source.fileName) ||
    !SHA256.test(String(source.contentSha256)) || !count(source.lineCount, 1) || !count(source.zeroLines, 0) ||
    !count(source.warningCount, 0) || !text(source.submittedBy) || !instant(source.submittedAtUtc) ||
    !count(source.version, 1)) return null
  const sums = totals(source.totals)
  if (sums === null) return null
  const status = source.status
  const decided = status !== 'Submitted'
  // A decided batch names its decider and time; a waiting one names neither. Only a rejection must carry a reason.
  if (decided ? !text(source.decidedBy) || !instant(source.decidedAtUtc) : source.decidedBy !== null || source.decidedAtUtc !== null) return null
  if (status === 'Rejected' ? !text(source.decisionReason) : !optionalText(source.decisionReason)) return null
  if (decided && source.decidedBy === source.submittedBy) return null
  const lineCount = source.lineCount
  if (!count(source.appliedLines, 0) || !count(source.excludedLines, 0) ||
    source.appliedLines + source.excludedLines + source.zeroLines > lineCount) return null
  if (status !== 'Approved' && (source.appliedLines !== 0 || source.excludedLines !== 0)) return null
  if (source.applyFailureCode !== null && (status !== 'Approved' || !text(source.applyFailureCode))) return null
  return {
    batchId: source.batchId, status, fileName: source.fileName, contentSha256: source.contentSha256 as string, lineCount,
    zeroLines: source.zeroLines, warningCount: source.warningCount, totals: sums, submittedBy: source.submittedBy,
    submittedAtUtc: source.submittedAtUtc, decidedBy: source.decidedBy as string | null,
    decidedAtUtc: source.decidedAtUtc as string | null, decisionReason: source.decisionReason as string | null,
    version: source.version, appliedLines: source.appliedLines, excludedLines: source.excludedLines,
    applyFailureCode: source.applyFailureCode as string | null,
  }
}

function line(value: unknown): CreditLimitOpeningLine | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'partyCodeAsWritten', 'partyCode', 'legalName', 'partyId',
    'companyAccountId', 'workingTerms', 'currencyCode', 'limitAmount', 'previousCurrencyCode', 'previousLimitAmount',
    'determinedBy', 'note', 'state', 'warnings'])) return null
  if (!count(source.lineNumber, 2) || !text(source.partyCodeAsWritten) || !text(source.partyCode) || !text(source.legalName) ||
    !guid(source.partyId) || !guid(source.companyAccountId) || !oneOf(source.workingTerms, TERMS) ||
    !text(source.currencyCode) || !decimal(source.limitAmount) || !optionalText(source.previousCurrencyCode) ||
    (source.previousLimitAmount !== null && !decimal(source.previousLimitAmount)) ||
    (source.previousCurrencyCode === null) !== (source.previousLimitAmount === null) ||
    !optionalText(source.determinedBy) || !optionalText(source.note) || !oneOf(source.state, STATES)) return null
  const warnings = list(source.warnings, (code) => text(code) ? code : null)
  if (warnings === null) return null
  return {
    lineNumber: source.lineNumber, partyCodeAsWritten: source.partyCodeAsWritten, partyCode: source.partyCode,
    legalName: source.legalName, partyId: source.partyId, companyAccountId: source.companyAccountId,
    workingTerms: source.workingTerms, currencyCode: source.currencyCode, limitAmount: source.limitAmount,
    previousCurrencyCode: source.previousCurrencyCode as string | null, previousLimitAmount: source.previousLimitAmount as string | null,
    determinedBy: source.determinedBy as string | null, note: source.note as string | null, state: source.state, warnings,
  }
}

export function decodeCreditLimitOpeningLines(value: unknown): CreditLimitOpeningLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'total', 'offset', 'items']) || !guid(source.batchId) ||
    !count(source.version, 1) || !count(source.total, 1) || !count(source.offset, 0)) return null
  const items = list(source.items, line)
  if (items === null || source.offset + items.length > source.total) return null
  if (items.some((item, index) => index > 0 && item.lineNumber <= items[index - 1].lineNumber)) return null
  return { batchId: source.batchId, version: source.version, total: source.total, offset: source.offset, items }
}

export function decodeCreditLimitOpeningQueue(value: unknown): CreditLimitOpeningQueue | null {
  const source = record(value)
  if (source === null || !exact(source, ['items'])) return null
  const items = list(source.items, decodeCreditLimitOpeningBatchView)
  if (items === null || items.some((item) => item.status !== 'Submitted' && !isCreditLimitOpeningIncomplete(item))) return null
  if (new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length) return null
  return { items }
}

export function decodeCreditLimitOpeningDecisionResult(value: unknown): CreditLimitOpeningDecisionResult | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'appliedLines', 'totalLines'])) return null
  const batch = decodeCreditLimitOpeningBatchView(source.batch)
  if (batch === null || batch.status === 'Submitted' || !count(source.appliedLines, 0) || !count(source.totalLines, 0)) return null
  // A rejection records nothing (0 of 0); an approval restates its recorded lines of the lines it still records.
  const expectedTotal = batch.status === 'Rejected' ? 0 : batch.lineCount - batch.excludedLines - batch.zeroLines
  if (source.appliedLines !== (batch.status === 'Rejected' ? 0 : batch.appliedLines) || source.totalLines !== expectedTotal) return null
  return { batch, appliedLines: source.appliedLines, totalLines: source.totalLines }
}

function block(value: unknown): CreditLimitOpeningBlock | null {
  const source = record(value)
  if (source === null || !exact(source, ['field', 'code']) || !text(source.field) || !text(source.code)) return null
  return { field: source.field, code: source.code }
}

function pendingLine(value: unknown): CreditLimitOpeningPendingLine | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'partyCode', 'legalName', 'currencyCode', 'limitAmount', 'blocks']) ||
    !count(source.lineNumber, 2) || !text(source.partyCode) || !text(source.legalName) || !text(source.currencyCode) ||
    !decimal(source.limitAmount)) return null
  const blocks = list(source.blocks, block)
  if (blocks === null) return null
  return {
    lineNumber: source.lineNumber, partyCode: source.partyCode, legalName: source.legalName, currencyCode: source.currencyCode,
    limitAmount: source.limitAmount, blocks,
  }
}

/** YOL-D55: the pending lines of an approved, incomplete batch, distinct and in line order. */
export function decodeCreditLimitOpeningPendingLines(value: unknown): CreditLimitOpeningPendingLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'items']) || !guid(source.batchId) || !count(source.version, 2)) return null
  const items = list(source.items, pendingLine)
  if (items === null) return null
  if (items.some((item, index) => index > 0 && item.lineNumber <= items[index - 1].lineNumber)) return null
  return { batchId: source.batchId, version: source.version, items }
}
