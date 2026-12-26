/**
 * Q-04 B (YOL-D51, YOL-D55, YOL-D61, YOL-D83, YOL-D93, FNS-D23, FNS-D84, FNS-D85): strict decoders of the cash / bank opening
 * batch routes (`/api/v1/finance/treasury-opening-batches`, the `cash-bank-opening` template). Every decoder checks the exact
 * key set of `contracts/openapi/goymen-erp-v1.json` and fails closed (null) on any unexpected, missing or malformed field.
 * Amounts and totals are the server's exact decimal texts; nothing is recomputed here. The responses carry no company id:
 * the company is the `X-Company-Id` the request named, and every batch-bound read is cross-checked against the batch id asked.
 */

import { isDateOnly } from './dateOnly'

export type TreasuryOpeningBatchStatus = 'Submitted' | 'Approved' | 'Rejected'
export type TreasuryOpeningLineState = 'Pending' | 'Applied' | 'Excluded' | 'Released'
export type TreasuryOpeningTargetKind = 'Cash' | 'Bank'

export interface TreasuryOpeningIssue {
  readonly lineNumber: number
  readonly field: string
  readonly code: string
}

/** The server's lines and exact amount total per target kind and currency (the batch's reconciliation figures). */
export interface TreasuryOpeningTotal {
  readonly targetKind: TreasuryOpeningTargetKind
  readonly currencyCode: string
  readonly lines: number
  readonly totalAmount: string
}

/** A line of the previewed file as the server resolved it: the account's name, currency and the last 4 characters of its id. */
export interface TreasuryOpeningResolvedLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly targetKind: TreasuryOpeningTargetKind
  readonly accountCodeAsWritten: string
  readonly accountName: string
  readonly accountIdSuffix: string
  readonly currencyCode: string
  readonly amount: string
  readonly asOfDate: string
}

export interface TreasuryOpeningPreview {
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly totals: readonly TreasuryOpeningTotal[]
  readonly lines: readonly TreasuryOpeningResolvedLine[]
  readonly issues: readonly TreasuryOpeningIssue[]
}

export interface TreasuryOpeningBatchView {
  readonly batchId: string
  readonly status: TreasuryOpeningBatchStatus
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly totals: readonly TreasuryOpeningTotal[]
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
export function isTreasuryOpeningIncomplete(batch: TreasuryOpeningBatchView): boolean {
  return batch.status === 'Approved' && batch.appliedLines + batch.excludedLines < batch.lineCount
}

export interface TreasuryOpeningLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly targetKind: TreasuryOpeningTargetKind
  readonly accountCodeAsWritten: string
  readonly accountId: string
  readonly accountName: string
  readonly accountIdSuffix: string
  readonly currencyCode: string
  readonly amount: string
  readonly asOfDate: string
  readonly openingBalanceId: string
  readonly state: TreasuryOpeningLineState
}

export interface TreasuryOpeningLines {
  readonly batchId: string
  readonly version: number
  readonly total: number
  readonly offset: number
  readonly items: readonly TreasuryOpeningLine[]
}

export interface TreasuryOpeningQueue {
  readonly items: readonly TreasuryOpeningBatchView[]
}

export interface TreasuryOpeningDecisionResult {
  readonly batch: TreasuryOpeningBatchView
  readonly appliedLines: number
  readonly totalLines: number
}

export interface TreasuryOpeningBlock {
  readonly field: string
  readonly code: string
}

export interface TreasuryOpeningPendingLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly targetKind: TreasuryOpeningTargetKind
  readonly accountCodeAsWritten: string
  readonly accountName: string
  readonly currencyCode: string
  readonly amount: string
  readonly blocks: readonly TreasuryOpeningBlock[]
}

export interface TreasuryOpeningPendingLines {
  readonly batchId: string
  readonly version: number
  readonly items: readonly TreasuryOpeningPendingLine[]
}

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const DECIMAL = /^\d+(\.\d+)?$/
/** `FinanceTreasuryOpeningBatchFormatV1.AccountIdSuffixLength` characters of the id's `N` form (lowercase hex). */
const ACCOUNT_SUFFIX = /^[0-9a-f]{4}$/
/** `FinanceTreasuryOpeningBatchQueueV1.MaximumItems`. */
const QUEUE_MAXIMUM_ITEMS = 50
const STATUSES: readonly TreasuryOpeningBatchStatus[] = ['Submitted', 'Approved', 'Rejected']
const STATES: readonly TreasuryOpeningLineState[] = ['Pending', 'Applied', 'Excluded', 'Released']
const KINDS: readonly TreasuryOpeningTargetKind[] = ['Cash', 'Bank']

const ISSUE_FIELDS = ['lineNumber', 'field', 'code'] as const
const TOTAL_FIELDS = ['targetKind', 'currencyCode', 'lines', 'totalAmount'] as const
const PREVIEW_FIELDS = ['fileName', 'contentSha256', 'lineCount', 'totals', 'lines', 'issues'] as const
const RESOLVED_LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'targetKind', 'accountCodeAsWritten', 'accountName', 'accountIdSuffix',
  'currencyCode', 'amount', 'asOfDate',
] as const
const VIEW_FIELDS = [
  'batchId', 'status', 'fileName', 'contentSha256', 'lineCount', 'totals', 'submittedBy', 'submittedAtUtc', 'decidedBy',
  'decidedAtUtc', 'decisionReason', 'version', 'appliedLines', 'excludedLines', 'applyFailureCode',
] as const
const LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'targetKind', 'accountCodeAsWritten', 'accountId', 'accountName',
  'accountIdSuffix', 'currencyCode', 'amount', 'asOfDate', 'openingBalanceId', 'state',
] as const
const LINES_FIELDS = ['batchId', 'version', 'total', 'offset', 'items'] as const
const PENDING_LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'targetKind', 'accountCodeAsWritten', 'accountName', 'currencyCode', 'amount',
  'blocks',
] as const
const PENDING_LINES_FIELDS = ['batchId', 'version', 'items'] as const
const DECISION_FIELDS = ['batch', 'appliedLines', 'totalLines'] as const
const BLOCK_FIELDS = ['field', 'code'] as const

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

/** A line amount: the single-amount rule (FNS-D23) — an exact decimal text greater than zero. */
function positiveDecimal(value: unknown): value is string {
  return decimal(value) && /[1-9]/.test(value)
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

function issue(value: unknown): TreasuryOpeningIssue | null {
  const source = record(value)
  if (source === null || !exact(source, ISSUE_FIELDS) || !count(source.lineNumber, 1) || !text(source.field) ||
    !text(source.code)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code }
}

function total(value: unknown): TreasuryOpeningTotal | null {
  const source = record(value)
  if (source === null || !exact(source, TOTAL_FIELDS) || !oneOf(source.targetKind, KINDS) || !text(source.currencyCode) ||
    !count(source.lines, 1) || !decimal(source.totalAmount)) return null
  return { targetKind: source.targetKind, currencyCode: source.currencyCode, lines: source.lines, totalAmount: source.totalAmount }
}

/** One total per (target kind, currency); a repeated pair is not the server's answer. */
function totals(value: unknown): TreasuryOpeningTotal[] | null {
  const items = list(value, total)
  return items !== null && new Set(items.map((item) => `${item.targetKind}|${item.currencyCode}`)).size === items.length
    ? items : null
}

/** The issues of a refused file, approval or exclusion, from a 409/422 problem body; absent is empty, malformed is null. */
export function decodeTreasuryOpeningProblemIssues(body: unknown): readonly TreasuryOpeningIssue[] | null {
  const source = record(body)
  if (source === null || !Object.prototype.hasOwnProperty.call(source, 'issues')) return []
  return list(source.issues, issue)
}

function resolvedLine(value: unknown): TreasuryOpeningResolvedLine | null {
  const source = record(value)
  if (source === null || !exact(source, RESOLVED_LINE_FIELDS) || !count(source.lineNumber, 2) || !text(source.sourceSystem) ||
    !text(source.sourceId) || !oneOf(source.targetKind, KINDS) || !text(source.accountCodeAsWritten) ||
    !text(source.accountName) || typeof source.accountIdSuffix !== 'string' || !ACCOUNT_SUFFIX.test(source.accountIdSuffix) ||
    !text(source.currencyCode) || !positiveDecimal(source.amount) || !date(source.asOfDate)) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, targetKind: source.targetKind,
    accountCodeAsWritten: source.accountCodeAsWritten, accountName: source.accountName, accountIdSuffix: source.accountIdSuffix,
    currencyCode: source.currencyCode, amount: source.amount, asOfDate: source.asOfDate,
  }
}

export function decodeTreasuryOpeningPreview(value: unknown): TreasuryOpeningPreview | null {
  const source = record(value)
  if (source === null || !exact(source, PREVIEW_FIELDS) || !text(source.fileName) || !sha(source.contentSha256) ||
    !count(source.lineCount, 1)) return null
  const sums = totals(source.totals)
  const lines = list(source.lines, resolvedLine)
  const issues = list(source.issues, issue)
  if (sums === null || lines === null || issues === null || !ascending(lines)) return null
  // Every resolved line is a line of the file; a file without issues resolves every line it has.
  const lineCount = source.lineCount
  if (lines.length > lineCount || lines.some((line) => line.lineNumber > lineCount + 1)) return null
  if (issues.length === 0 && lines.length !== lineCount) return null
  return { fileName: source.fileName, contentSha256: source.contentSha256, lineCount, totals: sums, lines, issues }
}

export function decodeTreasuryOpeningBatchView(value: unknown): TreasuryOpeningBatchView | null {
  const source = record(value)
  if (source === null || !exact(source, VIEW_FIELDS)) return null
  if (!guid(source.batchId) || !oneOf(source.status, STATUSES) || !text(source.fileName) || !sha(source.contentSha256) ||
    !count(source.lineCount, 1) || !text(source.submittedBy) || !instant(source.submittedAtUtc) || !count(source.version, 1)) return null
  const sums = totals(source.totals)
  if (sums === null) return null
  const status = source.status
  const decided = status !== 'Submitted'
  // A decided batch names its decider and time; a waiting one names neither. Only a rejection must carry a reason.
  if (decided ? !text(source.decidedBy) || !instant(source.decidedAtUtc) : source.decidedBy !== null || source.decidedAtUtc !== null) return null
  if (status === 'Rejected' ? !text(source.decisionReason) : !optionalText(source.decisionReason)) return null
  // YOL-D51: the preparer never decides their own file.
  if (decided && source.decidedBy === source.submittedBy) return null
  const lineCount = source.lineCount
  if (!count(source.appliedLines, 0) || !count(source.excludedLines, 0) ||
    source.appliedLines + source.excludedLines > lineCount) return null
  if (status !== 'Approved' && (source.excludedLines !== 0 || source.appliedLines !== 0)) return null
  if (source.applyFailureCode !== null && (status !== 'Approved' || !text(source.applyFailureCode))) return null
  return {
    batchId: source.batchId, status, fileName: source.fileName, contentSha256: source.contentSha256, lineCount, totals: sums,
    submittedBy: source.submittedBy, submittedAtUtc: source.submittedAtUtc, decidedBy: source.decidedBy as string | null,
    decidedAtUtc: source.decidedAtUtc as string | null, decisionReason: source.decisionReason as string | null,
    version: source.version, appliedLines: source.appliedLines, excludedLines: source.excludedLines,
    applyFailureCode: source.applyFailureCode as string | null,
  }
}

function line(value: unknown): TreasuryOpeningLine | null {
  const source = record(value)
  if (source === null || !exact(source, LINE_FIELDS)) return null
  if (!count(source.lineNumber, 2) || !text(source.sourceSystem) || !text(source.sourceId) || !oneOf(source.targetKind, KINDS) ||
    !text(source.accountCodeAsWritten) || !guid(source.accountId) || !text(source.accountName) ||
    typeof source.accountIdSuffix !== 'string' || !ACCOUNT_SUFFIX.test(source.accountIdSuffix) || !text(source.currencyCode) ||
    !positiveDecimal(source.amount) || !date(source.asOfDate) || !guid(source.openingBalanceId) ||
    !oneOf(source.state, STATES)) return null
  // The suffix is the account id's own tail; another tail names another account.
  if (!source.accountId.replaceAll('-', '').toLowerCase().endsWith(source.accountIdSuffix)) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, targetKind: source.targetKind,
    accountCodeAsWritten: source.accountCodeAsWritten, accountId: source.accountId, accountName: source.accountName,
    accountIdSuffix: source.accountIdSuffix, currencyCode: source.currencyCode, amount: source.amount, asOfDate: source.asOfDate,
    openingBalanceId: source.openingBalanceId, state: source.state,
  }
}

export function decodeTreasuryOpeningLines(value: unknown): TreasuryOpeningLines | null {
  const source = record(value)
  if (source === null || !exact(source, LINES_FIELDS) || !guid(source.batchId) || !count(source.version, 1) ||
    !count(source.total, 1) || !count(source.offset, 0)) return null
  const items = list(source.items, line)
  if (items === null || source.offset + items.length > source.total || !ascending(items)) return null
  if (new Set(items.map((item) => item.openingBalanceId.toLowerCase())).size !== items.length) return null
  return { batchId: source.batchId, version: source.version, total: source.total, offset: source.offset, items }
}

/** The approver's queue: batches waiting for a decision and approved ones not complete, at most 50, distinct. */
export function decodeTreasuryOpeningQueue(value: unknown): TreasuryOpeningQueue | null {
  const source = record(value)
  if (source === null || !exact(source, ['items'])) return null
  const items = list(source.items, decodeTreasuryOpeningBatchView)
  if (items === null || items.length > QUEUE_MAXIMUM_ITEMS) return null
  if (items.some((item) => item.status !== 'Submitted' && !isTreasuryOpeningIncomplete(item))) return null
  if (new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length) return null
  return { items }
}

export function decodeTreasuryOpeningDecisionResult(value: unknown): TreasuryOpeningDecisionResult | null {
  const source = record(value)
  if (source === null || !exact(source, DECISION_FIELDS)) return null
  const batch = decodeTreasuryOpeningBatchView(source.batch)
  if (batch === null || batch.status === 'Submitted' || !count(source.appliedLines, 0) || !count(source.totalLines, 0)) return null
  // A rejection records nothing (0 of 0); an approval restates its recorded lines of the lines it still records.
  const rejected = batch.status === 'Rejected'
  if (source.appliedLines !== (rejected ? 0 : batch.appliedLines) ||
    source.totalLines !== (rejected ? 0 : batch.lineCount - batch.excludedLines)) return null
  return { batch, appliedLines: source.appliedLines, totalLines: source.totalLines }
}

function block(value: unknown): TreasuryOpeningBlock | null {
  const source = record(value)
  if (source === null || !exact(source, BLOCK_FIELDS) || !text(source.field) || !text(source.code)) return null
  return { field: source.field, code: source.code }
}

function pendingLine(value: unknown): TreasuryOpeningPendingLine | null {
  const source = record(value)
  if (source === null || !exact(source, PENDING_LINE_FIELDS) || !count(source.lineNumber, 2) || !text(source.sourceSystem) ||
    !text(source.sourceId) || !oneOf(source.targetKind, KINDS) || !text(source.accountCodeAsWritten) ||
    !text(source.accountName) || !text(source.currencyCode) || !positiveDecimal(source.amount)) return null
  const blocks = list(source.blocks, block)
  if (blocks === null) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, targetKind: source.targetKind,
    accountCodeAsWritten: source.accountCodeAsWritten, accountName: source.accountName, currencyCode: source.currencyCode,
    amount: source.amount, blocks,
  }
}

/** YOL-D55: the pending lines of an approved, incomplete batch, distinct and in line order. */
export function decodeTreasuryOpeningPendingLines(value: unknown): TreasuryOpeningPendingLines | null {
  const source = record(value)
  if (source === null || !exact(source, PENDING_LINES_FIELDS) || !guid(source.batchId) || !count(source.version, 2)) return null
  const items = list(source.items, pendingLine)
  if (items === null || !ascending(items)) return null
  return { batchId: source.batchId, version: source.version, items }
}
