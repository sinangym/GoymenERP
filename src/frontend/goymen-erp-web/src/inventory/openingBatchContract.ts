/**
 * W5-MIGRASYON/CUTOVER P2-b (YOL-D51, YOL-D54): strict decoders of the inventory opening batch routes
 * (`/api/v1/inventory/opening-batches`). Every decoder checks the exact key set and fails closed (null) on any
 * unexpected, missing or malformed field. Amounts stay canonical decimal strings; nothing is recomputed here.
 */

export type OpeningBatchStatus = 'Submitted' | 'Approved' | 'Rejected'

export interface OpeningBatchIssue {
  readonly lineNumber: number
  readonly field: string
  readonly code: string
}

export interface OpeningBatchLocationTotal {
  readonly locationCode: string
  readonly pieces: number
  readonly totalKg: string
}

export interface OpeningBatchPreview {
  readonly fileName: string
  readonly contentSha256: string
  readonly countedOn: string
  readonly lineCount: number
  readonly totalKg: string
  readonly locations: readonly OpeningBatchLocationTotal[]
  readonly issues: readonly OpeningBatchIssue[]
}

export interface OpeningBatchView {
  readonly batchId: string
  readonly status: OpeningBatchStatus
  readonly fileName: string
  readonly contentSha256: string
  readonly countedOn: string
  readonly lineCount: number
  readonly totalKg: string
  readonly submittedBy: string
  readonly submittedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly version: number
  /** Lines whose opening count is recorded (derived on the server from the recorded counts). */
  readonly appliedPieces: number
  /** YOL-D55: lines an approver excluded from an approved batch with a reason (0 otherwise); never recorded. */
  readonly excludedPieces: number
  /** The opening-count core's refusal code when applying an approved batch stopped; only an approved batch carries it. */
  readonly applyFailureCode: string | null
}

/**
 * An approved batch whose application has not recorded every line it still holds (the excluded ones never are); any
 * approver but the submitter continues it or excludes blocked lines.
 */
export function isApplicationIncomplete(batch: OpeningBatchView): boolean {
  return batch.status === 'Approved' && batch.appliedPieces + batch.excludedPieces < batch.lineCount
}

/** What blocks a pending line now; a taken label code names the label that holds it. */
export interface OpeningBatchLineBlock {
  readonly field: string
  readonly code: string
  readonly conflictLabelId: string | null
}

/** A pending line of an approved batch (not recorded, not excluded) and what blocks it now. */
export interface OpeningBatchPendingLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly locationId: string
  readonly labelCode: string
  readonly productId: string
  readonly quantityKg: string
  readonly blocks: readonly OpeningBatchLineBlock[]
}

export interface OpeningBatchPendingLines {
  readonly batchId: string
  readonly version: number
  readonly items: readonly OpeningBatchPendingLine[]
}

export interface OpeningBatchQueue {
  readonly items: readonly OpeningBatchView[]
}

export interface OpeningBatchDecisionResult {
  readonly batch: OpeningBatchView
  readonly recordedPieces: number
  readonly totalPieces: number
}

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const KILOGRAMS = /^(0|[1-9]\d*)(\.\d{1,3})?$/
const UTC_INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|\+00:00)$/
const STATUSES: readonly OpeningBatchStatus[] = ['Submitted', 'Approved', 'Rejected']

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

function guid(value: unknown): value is string {
  return typeof value === 'string' && GUID.test(value) && value.toLowerCase() !== NIL_GUID
}

function count(value: unknown, minimum: number): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= minimum
}

function kilograms(value: unknown): value is string {
  return typeof value === 'string' && KILOGRAMS.test(value)
}

function instant(value: unknown): value is string {
  return typeof value === 'string' && UTC_INSTANT.test(value) && !Number.isNaN(Date.parse(value))
}

export function isDateOnly(value: unknown): value is string {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false
  const [year, month, day] = value.split('-').map(Number)
  if (year < 1 || month < 1 || month > 12 || day < 1) return false
  const leap = year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0)
  const days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]
  return day <= days[month - 1]
}

function issue(value: unknown): OpeningBatchIssue | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'field', 'code']) || !count(source.lineNumber, 1) ||
    !text(source.field) || !text(source.code)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code }
}

function locationTotal(value: unknown): OpeningBatchLocationTotal | null {
  const source = record(value)
  if (source === null || !exact(source, ['locationCode', 'pieces', 'totalKg']) || !text(source.locationCode) ||
    !count(source.pieces, 1) || !kilograms(source.totalKg)) return null
  return { locationCode: source.locationCode, pieces: source.pieces, totalKg: source.totalKg }
}

function list<T>(value: unknown, decode: (item: unknown) => T | null): T[] | null {
  if (!Array.isArray(value)) return null
  const items = value.map(decode)
  return items.some((item) => item === null) ? null : items as T[]
}

/** The issues of a refused file or approval, from a 409/422 problem body; an absent list is empty, a malformed one is null. */
export function decodeOpeningBatchProblemIssues(body: unknown): readonly OpeningBatchIssue[] | null {
  const source = record(body)
  if (source === null || !Object.prototype.hasOwnProperty.call(source, 'issues')) return []
  return list(source.issues, issue)
}

export function decodeOpeningBatchPreview(value: unknown): OpeningBatchPreview | null {
  const source = record(value)
  if (source === null || !exact(source, ['fileName', 'contentSha256', 'countedOn', 'lineCount', 'totalKg', 'locations', 'issues']) ||
    !text(source.fileName) || typeof source.contentSha256 !== 'string' || !SHA256.test(source.contentSha256) ||
    !isDateOnly(source.countedOn) || !count(source.lineCount, 0) || !kilograms(source.totalKg)) return null
  const locations = list(source.locations, locationTotal)
  const issues = list(source.issues, issue)
  if (locations === null || issues === null) return null
  if (new Set(locations.map((item) => item.locationCode.toLowerCase())).size !== locations.length) return null
  return {
    fileName: source.fileName, contentSha256: source.contentSha256, countedOn: source.countedOn,
    lineCount: source.lineCount, totalKg: source.totalKg, locations, issues,
  }
}

export function decodeOpeningBatchView(value: unknown): OpeningBatchView | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'batchId', 'status', 'fileName', 'contentSha256', 'countedOn', 'lineCount', 'totalKg', 'submittedBy',
    'submittedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionReason', 'version', 'appliedPieces', 'excludedPieces',
    'applyFailureCode',
  ])) return null
  if (!guid(source.batchId) || !STATUSES.includes(source.status as OpeningBatchStatus) || !text(source.fileName) ||
    typeof source.contentSha256 !== 'string' || !SHA256.test(source.contentSha256) || !isDateOnly(source.countedOn) ||
    !count(source.lineCount, 1) || !kilograms(source.totalKg) || !text(source.submittedBy) ||
    !instant(source.submittedAtUtc) || !count(source.version, 1)) return null
  const status = source.status as OpeningBatchStatus
  const decided = status !== 'Submitted'
  // A decided batch names its decider and time; a waiting one names neither. Only a rejection carries a reason.
  if (decided ? !text(source.decidedBy) || !instant(source.decidedAtUtc) : source.decidedBy !== null || source.decidedAtUtc !== null) return null
  if (status === 'Rejected' ? !text(source.decisionReason) : source.decisionReason !== null && !text(source.decisionReason)) return null
  if (decided && source.decidedBy === source.submittedBy) return null
  // Only an approved batch records pieces or carries an apply failure; never more pieces than lines.
  if (!count(source.appliedPieces, 0) || source.appliedPieces > source.lineCount) return null
  if (status !== 'Approved' && source.appliedPieces !== 0) return null
  // Only an approved batch excludes lines; applied and excluded lines together never exceed the file's lines.
  if (!count(source.excludedPieces, 0) || (status !== 'Approved' && source.excludedPieces !== 0)
    || source.appliedPieces + source.excludedPieces > source.lineCount) return null
  if (source.applyFailureCode !== null && (status !== 'Approved' || !text(source.applyFailureCode))) return null
  return {
    batchId: source.batchId, status, fileName: source.fileName, contentSha256: source.contentSha256,
    countedOn: source.countedOn, lineCount: source.lineCount, totalKg: source.totalKg, submittedBy: source.submittedBy,
    submittedAtUtc: source.submittedAtUtc, decidedBy: (source.decidedBy as string | null), decidedAtUtc: (source.decidedAtUtc as string | null),
    decisionReason: (source.decisionReason as string | null), version: source.version, appliedPieces: source.appliedPieces,
    excludedPieces: source.excludedPieces, applyFailureCode: (source.applyFailureCode as string | null),
  }
}

export function decodeOpeningBatchQueue(value: unknown): OpeningBatchQueue | null {
  const source = record(value)
  if (source === null || !exact(source, ['items'])) return null
  const items = list(source.items, decodeOpeningBatchView)
  // The queue holds waiting batches and approved ones whose application has not completed.
  if (items === null || items.some((item) => item.status !== 'Submitted' && !isApplicationIncomplete(item))) return null
  if (new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length) return null
  return { items }
}

export function decodeOpeningBatchDecisionResult(value: unknown): OpeningBatchDecisionResult | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'recordedPieces', 'totalPieces'])) return null
  const batch = decodeOpeningBatchView(source.batch)
  if (batch === null || batch.status === 'Submitted' || !count(source.recordedPieces, 0) || !count(source.totalPieces, 0)) return null
  // A completed approval has recorded every piece it still holds (the file's lines less the excluded ones); a rejection none.
  if (batch.status === 'Approved'
    ? source.recordedPieces !== source.totalPieces || source.totalPieces !== batch.lineCount - batch.excludedPieces
      || batch.appliedPieces !== source.totalPieces || batch.applyFailureCode !== null
    : source.recordedPieces !== 0 || source.totalPieces !== 0) return null
  return { batch, recordedPieces: source.recordedPieces, totalPieces: source.totalPieces }
}

function lineBlock(value: unknown): OpeningBatchLineBlock | null {
  const source = record(value)
  if (source === null || !exact(source, ['field', 'code', 'conflictLabelId']) || !text(source.field) || !text(source.code) ||
    (source.conflictLabelId !== null && !guid(source.conflictLabelId))) return null
  // Only a taken label code names the label holding it.
  if (source.conflictLabelId !== null && source.code !== 'label_code_taken') return null
  return { field: source.field, code: source.code, conflictLabelId: source.conflictLabelId as string | null }
}

function pendingLine(value: unknown): OpeningBatchPendingLine | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'sourceSystem', 'sourceId', 'locationId', 'labelCode', 'productId',
    'quantityKg', 'blocks']) || !count(source.lineNumber, 2) || !text(source.sourceSystem) || !text(source.sourceId) ||
    !guid(source.locationId) || !text(source.labelCode) || !guid(source.productId) || !kilograms(source.quantityKg)) return null
  const blocks = list(source.blocks, lineBlock)
  if (blocks === null) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, locationId: source.locationId,
    labelCode: source.labelCode, productId: source.productId, quantityKg: source.quantityKg, blocks,
  }
}

/** YOL-D55: the pending lines of an approved, incomplete batch, distinct and in line order. */
export function decodeOpeningBatchPendingLines(value: unknown): OpeningBatchPendingLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'items']) || !guid(source.batchId) || !count(source.version, 2)) return null
  const items = list(source.items, pendingLine)
  if (items === null || items.length === 0) return null
  if (items.some((item, index) => index > 0 && item.lineNumber <= items[index - 1].lineNumber)) return null
  return { batchId: source.batchId, version: source.version, items }
}
