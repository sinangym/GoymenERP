/**
 * W5-MIGRASYON/CUTOVER P2-e (YOL-D51, YOL-D52, YOL-D55, YOL-D81, FNS-D23): strict decoders of the open receivables and
 * payables opening batch routes (`/api/v1/finance/open-item-opening-batches`). Every decoder checks the exact key set and
 * fails closed (null) on any unexpected, missing or malformed field. Amounts and totals are the server's exact decimal
 * texts; nothing is recomputed here.
 */

import { isDateOnly } from './dateOnly'
import { decodeOpeningLineExclusion, type OpeningLineExclusion } from './openingLineExclusion'

export type OpenItemOpeningTemplateKind = 'receivables' | 'payables'
/** kural + YOL-D264: `AwaitingPeriodDecision` is a late batch approved while the opening journal's period is closed. */
export type OpenItemOpeningBatchStatus = 'Submitted' | 'Approved' | 'Rejected' | 'AwaitingPeriodDecision'
export type OpenItemOpeningLineState = 'Pending' | 'Applied' | 'Excluded' | 'Released' | 'AwaitingPeriodDecision'
export type OpenItemOpeningItemKind = 'Fatura' | 'Avans' | 'FazlaOdeme' | 'KarsiliksizEvrak'

export const OPEN_ITEM_OPENING_TEMPLATE_KINDS: readonly OpenItemOpeningTemplateKind[] = ['receivables', 'payables']

export interface OpenItemOpeningIssue {
  readonly lineNumber: number
  readonly field: string
  readonly code: string
  /** The other line that holds the same document (in this file, or in the earlier one) and its Cari; null for other issues. */
  readonly otherLineNumber: number | null
  readonly otherParty: string | null
}

/** The server's lines and exact outstanding total per item kind and currency (the batch's reconciliation figures). */
export interface OpenItemOpeningTotal {
  readonly itemKind: OpenItemOpeningItemKind
  readonly currencyCode: string
  readonly lines: number
  readonly totalOutstanding: string
}

export interface OpenItemOpeningPreview {
  readonly templateKind: OpenItemOpeningTemplateKind
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly totals: readonly OpenItemOpeningTotal[]
  readonly issues: readonly OpenItemOpeningIssue[]
  readonly warnings: readonly OpenItemOpeningIssue[]
  /** kural: the server's figures of each late completion line (exact texts; the screen only formats them). */
  readonly completions: readonly OpenItemOpeningCompletion[]
}

/**
 * kural: a late line completing a
 * document already in the opening — the completed opening line, the document amount, the declared amount PAID before the
 * cutoff and its evidence, the opening open amount, the amount to add, the resulting total (opening + to add), the paid amount
 * the opening record implies (document − opening) and what the completed opening item still has open today.
 */
export interface OpenItemOpeningCompletion {
  readonly lineNumber: number
  readonly documentNumber: string
  readonly currencyCode: string
  readonly completedBatchId: string
  readonly completedLineNumber: number
  readonly documentAmount: string
  readonly paidBeforeCutoff: string
  readonly openingOpenAmount: string
  readonly amountToAdd: string
  readonly resultingTotal: string
  readonly impliedPaidAtOpening: string
  readonly openingOpenToday: string | null
  readonly paidEvidence: string
}

export interface OpenItemOpeningCompletions {
  readonly batchId: string
  readonly version: number
  readonly items: readonly OpenItemOpeningCompletion[]
}

export interface OpenItemOpeningBatchView {
  readonly batchId: string
  readonly templateKind: OpenItemOpeningTemplateKind
  readonly status: OpenItemOpeningBatchStatus
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly warningCount: number
  readonly totals: readonly OpenItemOpeningTotal[]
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
export function isOpenItemOpeningIncomplete(batch: OpenItemOpeningBatchView): boolean {
  return batch.status === 'Approved' && batch.appliedLines + batch.excludedLines < batch.lineCount
}

export interface OpenItemOpeningLine {
  readonly completion: OpenItemOpeningCompletion | null
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly partyCodeAsWritten: string
  readonly partyCode: string
  readonly legalName: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly itemKind: OpenItemOpeningItemKind
  readonly documentNumber: string
  readonly documentDate: string
  readonly dueOn: string | null
  readonly currencyCode: string
  readonly originalAmount: string
  readonly outstandingAmount: string
  /** YOL-D103: the item's own invoice rate; null for a TL item. */
  readonly exchangeRate: string | null
  /** YOL-D105, FNS-D164: the TL value the server computed; the screen never computes it. */
  readonly functionalAmount: string | null
  /** YOL-D105: Mikro's TL value from the file, for comparison only. */
  readonly mikroFunctionalAmount: string | null
  readonly openItemId: string
  readonly state: OpenItemOpeningLineState
  readonly warnings: readonly string[]
  /** Set on a line the approver took out with a reason. */
  readonly exclusion: OpeningLineExclusion | null
}

export interface OpenItemOpeningLines {
  readonly batchId: string
  readonly version: number
  readonly total: number
  readonly offset: number
  readonly items: readonly OpenItemOpeningLine[]
}

export interface OpenItemOpeningQueue {
  readonly items: readonly OpenItemOpeningBatchView[]
}

export interface OpenItemOpeningDecisionResult {
  readonly batch: OpenItemOpeningBatchView
  readonly appliedLines: number
  readonly totalLines: number
}

export interface OpenItemOpeningBlock {
  readonly field: string
  readonly code: string
}

export interface OpenItemOpeningPendingLine {
  readonly completion: OpenItemOpeningCompletion | null
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly partyCode: string
  readonly legalName: string
  readonly itemKind: OpenItemOpeningItemKind
  readonly documentNumber: string
  readonly currencyCode: string
  readonly outstandingAmount: string
  readonly blocks: readonly OpenItemOpeningBlock[]
}

export interface OpenItemOpeningPendingLines {
  readonly batchId: string
  readonly version: number
  readonly items: readonly OpenItemOpeningPendingLine[]
}

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const DECIMAL = /^\d+(\.\d+)?$/
/** `FinanceOpenItemOpeningQueueV1.MaximumItems`. */
const QUEUE_MAXIMUM_ITEMS = 50
const STATUSES: readonly OpenItemOpeningBatchStatus[] = ['Submitted', 'Approved', 'Rejected', 'AwaitingPeriodDecision']
const STATES: readonly OpenItemOpeningLineState[] = ['Pending', 'Applied', 'Excluded', 'Released', 'AwaitingPeriodDecision']
const ITEM_KINDS: readonly OpenItemOpeningItemKind[] = ['Fatura', 'Avans', 'FazlaOdeme', 'KarsiliksizEvrak']

const PREVIEW_FIELDS = ['templateKind', 'fileName', 'contentSha256', 'lineCount', 'totals', 'issues', 'warnings', 'completions'] as const
const COMPLETION_FIELDS = [
  'lineNumber', 'documentNumber', 'currencyCode', 'completedBatchId', 'completedLineNumber', 'documentAmount', 'paidBeforeCutoff',
  'openingOpenAmount', 'amountToAdd', 'resultingTotal', 'impliedPaidAtOpening', 'openingOpenToday', 'paidEvidence',
] as const
const VIEW_FIELDS = [
  'batchId', 'templateKind', 'status', 'fileName', 'contentSha256', 'lineCount', 'warningCount', 'totals', 'submittedBy',
  'submittedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionReason', 'version', 'appliedLines', 'excludedLines',
  'applyFailureCode',
] as const
const LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'partyCodeAsWritten', 'partyCode', 'legalName', 'partyId', 'companyAccountId',
  'itemKind', 'documentNumber', 'documentDate', 'dueOn', 'currencyCode', 'originalAmount', 'outstandingAmount', 'exchangeRate',
  'functionalAmount', 'mikroFunctionalAmount', 'openItemId', 'state', 'warnings', 'exclusion', 'completion',
] as const
const PENDING_LINE_FIELDS = [
  'lineNumber', 'sourceSystem', 'sourceId', 'partyCode', 'legalName', 'itemKind', 'documentNumber', 'currencyCode',
  'outstandingAmount', 'blocks', 'completion',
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

const ISSUE_FIELDS = ['lineNumber', 'field', 'code'] as const
const ISSUE_OTHER_FIELDS = ['otherLineNumber', 'otherParty'] as const

function issue(value: unknown): OpenItemOpeningIssue | null {
  const source = record(value)
  if (source === null) return null
  // The other line is named only for a document written twice; an absent field and null say the same.
  const others = ISSUE_OTHER_FIELDS.filter((name) => Object.prototype.hasOwnProperty.call(source, name))
  const { otherLineNumber = null, otherParty = null } = source
  if (!exact(source, [...ISSUE_FIELDS, ...others]) || !count(source.lineNumber, 1) || !text(source.field) || !text(source.code) ||
    (otherLineNumber !== null && !count(otherLineNumber, 1)) || (otherParty !== null && !text(otherParty)) ||
    (otherLineNumber === null) !== (otherParty === null)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code, otherLineNumber, otherParty }
}

function total(value: unknown): OpenItemOpeningTotal | null {
  const source = record(value)
  if (source === null || !exact(source, ['itemKind', 'currencyCode', 'lines', 'totalOutstanding']) ||
    !oneOf(source.itemKind, ITEM_KINDS) || !text(source.currencyCode) || !count(source.lines, 1) ||
    !decimal(source.totalOutstanding)) return null
  return { itemKind: source.itemKind, currencyCode: source.currencyCode, lines: source.lines, totalOutstanding: source.totalOutstanding }
}

/** One total per (item kind, currency); a repeated pair is not the server's answer. */
function totals(value: unknown): OpenItemOpeningTotal[] | null {
  const items = list(value, total)
  return items !== null && new Set(items.map((item) => `${item.itemKind}|${item.currencyCode}`)).size === items.length ? items : null
}

/** P2-e3: a dishonoured instrument (`KarsiliksizEvrak`) is a receivables item only; a payables total of it is not the server's answer. */
const kindsFitTemplate = (templateKind: OpenItemOpeningTemplateKind, sums: readonly OpenItemOpeningTotal[]) =>
  templateKind === 'receivables' || sums.every((item) => item.itemKind !== 'KarsiliksizEvrak')

/** The issues of a refused file, approval or exclusion, from a 409/422 problem body; absent is empty, malformed is null. */
export function decodeOpenItemOpeningProblemIssues(body: unknown): readonly OpenItemOpeningIssue[] | null {
  const source = record(body)
  if (source === null || !Object.prototype.hasOwnProperty.call(source, 'issues')) return []
  return list(source.issues, issue)
}

export function decodeOpenItemOpeningPreview(value: unknown): OpenItemOpeningPreview | null {
  const source = record(value)
  if (source === null || !exact(source, PREVIEW_FIELDS) || !oneOf(source.templateKind, OPEN_ITEM_OPENING_TEMPLATE_KINDS) ||
    !text(source.fileName) || !sha(source.contentSha256) || !count(source.lineCount, 0)) return null
  const sums = totals(source.totals)
  const issues = list(source.issues, issue)
  const warnings = list(source.warnings, issue)
  const completions = list(source.completions, completion)
  if (sums === null || issues === null || warnings === null || completions === null ||
    !kindsFitTemplate(source.templateKind, sums)) return null
  return {
    templateKind: source.templateKind, fileName: source.fileName, contentSha256: source.contentSha256,
    lineCount: source.lineCount, totals: sums, issues, warnings, completions,
  }
}

function completion(value: unknown): OpenItemOpeningCompletion | null {
  const source = record(value)
  // The paid declaration may be zero; the document, opening, to-add, total and implied-paid amounts are the server's texts.
  if (source === null || !exact(source, COMPLETION_FIELDS) || !count(source.lineNumber, 2) || !text(source.documentNumber) ||
    !text(source.currencyCode) || !guid(source.completedBatchId) || !count(source.completedLineNumber, 2) ||
    !decimal(source.documentAmount) || !decimal(source.paidBeforeCutoff) || !decimal(source.openingOpenAmount) ||
    !decimal(source.amountToAdd) || !/[1-9]/.test(source.amountToAdd) || !decimal(source.resultingTotal) ||
    !decimal(source.impliedPaidAtOpening) || (source.openingOpenToday !== null && !decimal(source.openingOpenToday)) ||
    !text(source.paidEvidence)) return null
  return {
    lineNumber: source.lineNumber, documentNumber: source.documentNumber, currencyCode: source.currencyCode,
    completedBatchId: source.completedBatchId, completedLineNumber: source.completedLineNumber,
    documentAmount: source.documentAmount, paidBeforeCutoff: source.paidBeforeCutoff,
    openingOpenAmount: source.openingOpenAmount, amountToAdd: source.amountToAdd, resultingTotal: source.resultingTotal,
    impliedPaidAtOpening: source.impliedPaidAtOpening, openingOpenToday: source.openingOpenToday as string | null,
    paidEvidence: source.paidEvidence,
  }
}

/** A nullable completion: null stays null, anything else must decode (else the whole answer is malformed). */
function optionalCompletion(value: unknown): { readonly ok: boolean; readonly value: OpenItemOpeningCompletion | null } {
  if (value === null) return { ok: true, value: null }
  const decoded = completion(value)
  return { ok: decoded !== null, value: decoded }
}

/** kural: the batch's completion lines with the server's figures (the approver acknowledges each one). */
export function decodeOpenItemOpeningCompletions(value: unknown): OpenItemOpeningCompletions | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'items']) || !guid(source.batchId) || !count(source.version, 1)) return null
  const items = list(source.items, completion)
  if (items === null || !ascending(items)) return null
  return { batchId: source.batchId, version: source.version, items }
}

export function decodeOpenItemOpeningBatchView(value: unknown): OpenItemOpeningBatchView | null {
  const source = record(value)
  if (source === null || !exact(source, VIEW_FIELDS)) return null
  if (!guid(source.batchId) || !oneOf(source.templateKind, OPEN_ITEM_OPENING_TEMPLATE_KINDS) || !oneOf(source.status, STATUSES) ||
    !text(source.fileName) || !sha(source.contentSha256) || !count(source.lineCount, 1) || !count(source.warningCount, 0) ||
    !text(source.submittedBy) || !instant(source.submittedAtUtc) || !count(source.version, 1)) return null
  const sums = totals(source.totals)
  if (sums === null || !kindsFitTemplate(source.templateKind, sums)) return null
  const status = source.status
  const decided = status !== 'Submitted'
  // A decided batch names its decider and time; a waiting one names neither. A rejection and a batch waiting for a period
  // decision must carry a reason.
  if (decided ? !text(source.decidedBy) || !instant(source.decidedAtUtc) : source.decidedBy !== null || source.decidedAtUtc !== null) return null
  if (status === 'Rejected' || status === 'AwaitingPeriodDecision' ? !text(source.decisionReason) : !optionalText(source.decisionReason)) return null
  if (decided && source.decidedBy === source.submittedBy) return null
  const lineCount = source.lineCount
  if (!count(source.appliedLines, 0) || !count(source.excludedLines, 0) ||
    source.appliedLines + source.excludedLines > lineCount) return null
  if (status !== 'Approved' && (source.appliedLines !== 0 || source.excludedLines !== 0)) return null
  if (source.applyFailureCode !== null && (status !== 'Approved' || !text(source.applyFailureCode))) return null
  return {
    batchId: source.batchId, templateKind: source.templateKind, status, fileName: source.fileName,
    contentSha256: source.contentSha256, lineCount, warningCount: source.warningCount, totals: sums,
    submittedBy: source.submittedBy, submittedAtUtc: source.submittedAtUtc, decidedBy: source.decidedBy as string | null,
    decidedAtUtc: source.decidedAtUtc as string | null, decisionReason: source.decisionReason as string | null,
    version: source.version, appliedLines: source.appliedLines, excludedLines: source.excludedLines,
    applyFailureCode: source.applyFailureCode as string | null,
  }
}

function line(value: unknown): OpenItemOpeningLine | null {
  const source = record(value)
  if (source === null || !exact(source, LINE_FIELDS)) return null
  if (!count(source.lineNumber, 2) || !text(source.sourceSystem) || !text(source.sourceId) ||
    !text(source.partyCodeAsWritten) || !text(source.partyCode) || !text(source.legalName) || !guid(source.partyId) ||
    !guid(source.companyAccountId) || !oneOf(source.itemKind, ITEM_KINDS) || !text(source.documentNumber) ||
    !date(source.documentDate) || (source.dueOn !== null && !date(source.dueOn)) || !text(source.currencyCode) ||
    !decimal(source.originalAmount) || !decimal(source.outstandingAmount) || !guid(source.openItemId) ||
    !oneOf(source.state, STATES)) return null
  // The three exchange facts come together (a foreign-currency item) or not at all (a TL item).
  const exchange = [source.exchangeRate, source.functionalAmount, source.mikroFunctionalAmount]
  if (!(exchange.every((value) => value === null) || exchange.every(decimal))) return null
  const warnings = list(source.warnings, (code) => text(code) ? code : null)
  const exclusion = decodeOpeningLineExclusion(source.exclusion, source.state)
  const lineCompletion = optionalCompletion(source.completion)
  if (warnings === null || exclusion === undefined || !lineCompletion.ok) return null
  return {
    completion: lineCompletion.value,
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId,
    partyCodeAsWritten: source.partyCodeAsWritten, partyCode: source.partyCode, legalName: source.legalName,
    partyId: source.partyId, companyAccountId: source.companyAccountId, itemKind: source.itemKind,
    documentNumber: source.documentNumber, documentDate: source.documentDate, dueOn: source.dueOn as string | null,
    currencyCode: source.currencyCode, originalAmount: source.originalAmount, outstandingAmount: source.outstandingAmount,
    exchangeRate: source.exchangeRate as string | null, functionalAmount: source.functionalAmount as string | null,
    mikroFunctionalAmount: source.mikroFunctionalAmount as string | null,
    openItemId: source.openItemId, state: source.state, warnings, exclusion,
  }
}

export function decodeOpenItemOpeningLines(value: unknown): OpenItemOpeningLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'total', 'offset', 'items']) || !guid(source.batchId) ||
    !count(source.version, 1) || !count(source.total, 1) || !count(source.offset, 0)) return null
  const items = list(source.items, line)
  if (items === null || source.offset + items.length > source.total || !ascending(items)) return null
  if (new Set(items.map((item) => item.openItemId.toLowerCase())).size !== items.length) return null
  return { batchId: source.batchId, version: source.version, total: source.total, offset: source.offset, items }
}

export function decodeOpenItemOpeningQueue(value: unknown): OpenItemOpeningQueue | null {
  const source = record(value)
  if (source === null || !exact(source, ['items'])) return null
  const items = list(source.items, decodeOpenItemOpeningBatchView)
  if (items === null || items.length > QUEUE_MAXIMUM_ITEMS ||
    items.some((item) => item.status !== 'Submitted' && item.status !== 'AwaitingPeriodDecision' && !isOpenItemOpeningIncomplete(item))) return null
  if (new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length) return null
  return { items }
}

export function decodeOpenItemOpeningDecisionResult(value: unknown): OpenItemOpeningDecisionResult | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'appliedLines', 'totalLines'])) return null
  const batch = decodeOpenItemOpeningBatchView(source.batch)
  if (batch === null || batch.status === 'Submitted' || !count(source.appliedLines, 0) || !count(source.totalLines, 0)) return null
  // A rejection or a wait for a period decision records nothing (0 of 0); an approval restates its recorded lines of the lines
  // it still records.
  const rejected = batch.status === 'Rejected' || batch.status === 'AwaitingPeriodDecision'
  if (source.appliedLines !== (rejected ? 0 : batch.appliedLines) ||
    source.totalLines !== (rejected ? 0 : batch.lineCount - batch.excludedLines)) return null
  return { batch, appliedLines: source.appliedLines, totalLines: source.totalLines }
}

function block(value: unknown): OpenItemOpeningBlock | null {
  const source = record(value)
  if (source === null || !exact(source, ['field', 'code']) || !text(source.field) || !text(source.code)) return null
  return { field: source.field, code: source.code }
}

function pendingLine(value: unknown): OpenItemOpeningPendingLine | null {
  const source = record(value)
  if (source === null || !exact(source, PENDING_LINE_FIELDS) || !count(source.lineNumber, 2) || !text(source.sourceSystem) ||
    !text(source.sourceId) || !text(source.partyCode) || !text(source.legalName) || !oneOf(source.itemKind, ITEM_KINDS) ||
    !text(source.documentNumber) || !text(source.currencyCode) || !decimal(source.outstandingAmount)) return null
  const blocks = list(source.blocks, block)
  const lineCompletion = optionalCompletion(source.completion)
  if (blocks === null || !lineCompletion.ok) return null
  return {
    completion: lineCompletion.value,
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, partyCode: source.partyCode,
    legalName: source.legalName, itemKind: source.itemKind, documentNumber: source.documentNumber,
    currencyCode: source.currencyCode, outstandingAmount: source.outstandingAmount, blocks,
  }
}

/** YOL-D55: the pending lines of an approved, incomplete batch, distinct and in line order. */
export function decodeOpenItemOpeningPendingLines(value: unknown): OpenItemOpeningPendingLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'items']) || !guid(source.batchId) || !count(source.version, 2)) return null
  const items = list(source.items, pendingLine)
  if (items === null || !ascending(items)) return null
  return { batchId: source.batchId, version: source.version, items }
}
