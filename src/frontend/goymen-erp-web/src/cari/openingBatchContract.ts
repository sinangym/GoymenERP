/**
 * W5-MIGRASYON/CUTOVER P2-c (YOL-D51, YOL-D54, KIM-D60/D62/D65): strict decoders of the Cari opening batch routes
 * (`/api/v1/counterparties/opening-batches`). Every decoder checks the exact key set and fails closed (null) on any
 * unexpected, missing or malformed field. Counts and actions are the server's plan; nothing is recomputed here.
 */

export type CariOpeningBatchStatus = 'Submitted' | 'Approved' | 'Rejected'
export type CariOpeningBatchAction = 'Create' | 'Link' | 'Map'
export type CariOpeningBatchLineState = 'Pending' | 'Applied' | 'Excluded'
export type CariOpeningPartyKind = 'Company' | 'Person'
export type CariOpeningRole = 'Customer' | 'Supplier' | 'Tolling'

export interface CariOpeningBatchIssue {
  readonly lineNumber: number
  readonly field: string
  readonly code: string
}

/** A warning never blocks; a link or map names the visible party it points at (null when not visible). */
export interface CariOpeningBatchWarning extends CariOpeningBatchIssue {
  readonly partyCode: string | null
}

export interface CariOpeningBatchPreview {
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly groupCount: number
  readonly createCount: number
  readonly linkCount: number
  readonly mapCount: number
  readonly issues: readonly CariOpeningBatchIssue[]
  readonly warnings: readonly CariOpeningBatchWarning[]
}

export interface CariOpeningBatchView {
  readonly batchId: string
  readonly status: CariOpeningBatchStatus
  readonly fileName: string
  readonly contentSha256: string
  readonly lineCount: number
  readonly groupCount: number
  readonly createCount: number
  readonly linkCount: number
  readonly mapCount: number
  readonly warningCount: number
  readonly submittedBy: string
  readonly submittedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly version: number
  /** Lines whose source record is mapped to a Cari (derived on the server). */
  readonly appliedLines: number
  /** YOL-D55: lines an approver excluded from an approved batch with a reason (0 otherwise). */
  readonly excludedLines: number
  readonly applyFailureCode: string | null
}

/** An approved batch whose application has not mapped every line it still holds; an approver continues or excludes. */
export function isCariApplicationIncomplete(batch: CariOpeningBatchView): boolean {
  return batch.status === 'Approved' && batch.appliedLines + batch.excludedLines < batch.lineCount
}

export interface CariOpeningBatchLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly integrationCode: string | null
  readonly partyKind: CariOpeningPartyKind
  readonly legalName: string
  readonly taxIdentityNumber: string | null
  readonly foreignCountryCode: string | null
  readonly roles: readonly CariOpeningRole[]
  readonly action: CariOpeningBatchAction
  /** The Cari this line opens, links or maps to; null while it does not exist or is not visible to the reader. */
  readonly partyCode: string | null
  readonly state: CariOpeningBatchLineState
  readonly warnings: readonly string[]
}

export interface CariOpeningBatchLines {
  readonly batchId: string
  readonly version: number
  readonly total: number
  readonly offset: number
  readonly items: readonly CariOpeningBatchLine[]
}

export interface CariOpeningBatchQueue {
  readonly items: readonly CariOpeningBatchView[]
}

export interface CariOpeningBatchDecisionResult {
  readonly batch: CariOpeningBatchView
  readonly appliedLines: number
  readonly totalLines: number
}

/**
 * YOL-D55: what blocks a pending line now. The conflicting card (its id and code, both or neither) is named only for a code
 * that meets another card and only when the reader may see that card.
 */
export interface CariOpeningBatchLineBlock {
  readonly field: string
  readonly code: string
  readonly conflictPartyId: string | null
  readonly conflictPartyCode: string | null
}

export interface CariOpeningBatchPendingLine {
  readonly lineNumber: number
  readonly sourceSystem: string
  readonly sourceId: string
  readonly legalName: string
  readonly taxIdentityNumber: string | null
  readonly action: CariOpeningBatchAction
  readonly blocks: readonly CariOpeningBatchLineBlock[]
}

export interface CariOpeningBatchPendingLines {
  readonly batchId: string
  readonly version: number
  readonly items: readonly CariOpeningBatchPendingLine[]
}

type JsonObject = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const SHA256 = /^[0-9a-f]{64}$/
const UTC_INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|\+00:00)$/
const TAX_IDENTITY = /^\d{10,11}$/
const COUNTRY = /^[A-Z]{2}$/
const STATUSES: readonly CariOpeningBatchStatus[] = ['Submitted', 'Approved', 'Rejected']
const ACTIONS: readonly CariOpeningBatchAction[] = ['Create', 'Link', 'Map']
const STATES: readonly CariOpeningBatchLineState[] = ['Pending', 'Applied', 'Excluded']
/** The block codes that meet another card (the card is named when visible). */
const CONFLICT_CODES: readonly string[] = ['source_already_loaded', 'integration_code_taken', 'tax_identity_registered', 'account_exists']
const KINDS: readonly CariOpeningPartyKind[] = ['Company', 'Person']
// KIM-D114: the server never names Service any more; a line that did is a malformed answer.
const ROLES: readonly CariOpeningRole[] = ['Customer', 'Supplier', 'Tolling']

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
  return typeof value === 'string' && UTC_INSTANT.test(value) && !Number.isNaN(Date.parse(value))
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

function issue(value: unknown): CariOpeningBatchIssue | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'field', 'code']) || !count(source.lineNumber, 1) ||
    !text(source.field) || !text(source.code)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code }
}

function warning(value: unknown): CariOpeningBatchWarning | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'field', 'code', 'partyCode']) || !count(source.lineNumber, 1) ||
    !text(source.field) || !text(source.code) || !optionalText(source.partyCode)) return null
  return { lineNumber: source.lineNumber, field: source.field, code: source.code, partyCode: source.partyCode }
}

/** The plan's group counts: every group is exactly one of create, link or map, and a group holds at least one line. */
function planCounts(source: JsonObject, minimumLines: number): boolean {
  return count(source.lineCount, minimumLines) && count(source.groupCount, 0) && count(source.createCount, 0) &&
    count(source.linkCount, 0) && count(source.mapCount, 0) && source.groupCount <= source.lineCount &&
    source.createCount + source.linkCount + source.mapCount === source.groupCount
}

/** The issues of a refused file or approval, from a 409/422 problem body; an absent list is empty, a malformed one is null. */
export function decodeCariOpeningBatchProblemIssues(body: unknown): readonly CariOpeningBatchIssue[] | null {
  const source = record(body)
  if (source === null || !Object.prototype.hasOwnProperty.call(source, 'issues')) return []
  return list(source.issues, issue)
}

export function decodeCariOpeningBatchPreview(value: unknown): CariOpeningBatchPreview | null {
  const source = record(value)
  if (source === null || !exact(source, ['fileName', 'contentSha256', 'lineCount', 'groupCount', 'createCount', 'linkCount',
    'mapCount', 'issues', 'warnings']) || !text(source.fileName) || !sha(source.contentSha256) || !planCounts(source, 0)) return null
  const issues = list(source.issues, issue)
  const warnings = list(source.warnings, warning)
  if (issues === null || warnings === null) return null
  return {
    fileName: source.fileName, contentSha256: source.contentSha256, lineCount: source.lineCount as number,
    groupCount: source.groupCount as number, createCount: source.createCount as number, linkCount: source.linkCount as number,
    mapCount: source.mapCount as number, issues, warnings,
  }
}

export function decodeCariOpeningBatchView(value: unknown): CariOpeningBatchView | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'batchId', 'status', 'fileName', 'contentSha256', 'lineCount', 'groupCount', 'createCount', 'linkCount', 'mapCount',
    'warningCount', 'submittedBy', 'submittedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionReason', 'version',
    'appliedLines', 'excludedLines', 'applyFailureCode',
  ])) return null
  if (!guid(source.batchId) || !oneOf(source.status, STATUSES) || !text(source.fileName) || !sha(source.contentSha256) ||
    !planCounts(source, 1) || (source.groupCount as number) < 1 || !count(source.warningCount, 0) || !text(source.submittedBy) ||
    !instant(source.submittedAtUtc) || !count(source.version, 1)) return null
  const status = source.status
  const decided = status !== 'Submitted'
  // A decided batch names its decider and time; a waiting one names neither. Only a rejection must carry a reason.
  if (decided ? !text(source.decidedBy) || !instant(source.decidedAtUtc) : source.decidedBy !== null || source.decidedAtUtc !== null) return null
  if (status === 'Rejected' ? !text(source.decisionReason) : !optionalText(source.decisionReason)) return null
  if (decided && source.decidedBy === source.submittedBy) return null
  // Only an approved batch maps or excludes lines or carries an apply failure; together never more than the file's lines.
  const lineCount = source.lineCount as number
  if (!count(source.appliedLines, 0) || !count(source.excludedLines, 0) ||
    source.appliedLines + source.excludedLines > lineCount) return null
  if (status !== 'Approved' && (source.appliedLines !== 0 || source.excludedLines !== 0)) return null
  if (source.applyFailureCode !== null && (status !== 'Approved' || !text(source.applyFailureCode))) return null
  return {
    batchId: source.batchId, status, fileName: source.fileName, contentSha256: source.contentSha256, lineCount,
    groupCount: source.groupCount as number, createCount: source.createCount as number, linkCount: source.linkCount as number,
    mapCount: source.mapCount as number, warningCount: source.warningCount, submittedBy: source.submittedBy,
    submittedAtUtc: source.submittedAtUtc, decidedBy: source.decidedBy as string | null,
    decidedAtUtc: source.decidedAtUtc as string | null, decisionReason: source.decisionReason as string | null,
    version: source.version, appliedLines: source.appliedLines, excludedLines: source.excludedLines,
    applyFailureCode: source.applyFailureCode as string | null,
  }
}

function line(value: unknown): CariOpeningBatchLine | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'sourceSystem', 'sourceId', 'integrationCode', 'partyKind', 'legalName',
    'taxIdentityNumber', 'foreignCountryCode', 'roles', 'action', 'partyCode', 'state', 'warnings'])) return null
  if (!count(source.lineNumber, 2) || !text(source.sourceSystem) || !text(source.sourceId) || !optionalText(source.integrationCode) ||
    !oneOf(source.partyKind, KINDS) || !text(source.legalName) ||
    (source.taxIdentityNumber !== null && (typeof source.taxIdentityNumber !== 'string' || !TAX_IDENTITY.test(source.taxIdentityNumber))) ||
    (source.foreignCountryCode !== null && (typeof source.foreignCountryCode !== 'string' || !COUNTRY.test(source.foreignCountryCode))) ||
    !oneOf(source.action, ACTIONS) || !optionalText(source.partyCode) || !oneOf(source.state, STATES)) return null
  const roles = list(source.roles, (role) => oneOf(role, ROLES) ? role : null)
  const warnings = list(source.warnings, (code) => text(code) ? code : null)
  if (roles === null || warnings === null || new Set(roles).size !== roles.length) return null
  // An applied line's Cari exists, so a visible one has a code; a link or map always points at an existing Cari.
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId,
    integrationCode: source.integrationCode, partyKind: source.partyKind, legalName: source.legalName,
    taxIdentityNumber: source.taxIdentityNumber as string | null, foreignCountryCode: source.foreignCountryCode as string | null,
    roles, action: source.action, partyCode: source.partyCode, state: source.state, warnings,
  }
}

/** A page of the batch's lines in line order, inside the batch's line total. */
export function decodeCariOpeningBatchLines(value: unknown): CariOpeningBatchLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'total', 'offset', 'items']) || !guid(source.batchId) ||
    !count(source.version, 1) || !count(source.total, 1) || !count(source.offset, 0)) return null
  const items = list(source.items, line)
  if (items === null || source.offset + items.length > source.total) return null
  if (items.some((item, index) => index > 0 && item.lineNumber <= items[index - 1].lineNumber)) return null
  return { batchId: source.batchId, version: source.version, total: source.total, offset: source.offset, items }
}

export function decodeCariOpeningBatchQueue(value: unknown): CariOpeningBatchQueue | null {
  const source = record(value)
  if (source === null || !exact(source, ['items'])) return null
  const items = list(source.items, decodeCariOpeningBatchView)
  // The queue holds waiting batches and approved ones whose application has not completed.
  if (items === null || items.some((item) => item.status !== 'Submitted' && !isCariApplicationIncomplete(item))) return null
  if (new Set(items.map((item) => item.batchId.toLowerCase())).size !== items.length) return null
  return { items }
}

export function decodeCariOpeningBatchDecisionResult(value: unknown): CariOpeningBatchDecisionResult | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'appliedLines', 'totalLines'])) return null
  const batch = decodeCariOpeningBatchView(source.batch)
  if (batch === null || batch.status === 'Submitted' || !count(source.appliedLines, 0) || !count(source.totalLines, 0)) return null
  // The answer restates the batch: its mapped lines out of the lines it still holds (the file's less the excluded ones).
  // One apply maps a bounded number of groups, so an approval of a large file may answer before every line is mapped.
  if (source.appliedLines !== batch.appliedLines || source.totalLines !== batch.lineCount - batch.excludedLines) return null
  return { batch, appliedLines: source.appliedLines, totalLines: source.totalLines }
}

function lineBlock(value: unknown): CariOpeningBatchLineBlock | null {
  const source = record(value)
  if (source === null || !exact(source, ['field', 'code', 'conflictPartyId', 'conflictPartyCode']) || !text(source.field) ||
    !text(source.code)) return null
  const named = source.conflictPartyId !== null
  // The card is named whole (id and code) or not at all, and only for a code that meets another card.
  if (named !== (source.conflictPartyCode !== null)) return null
  if (named && (!guid(source.conflictPartyId) || !text(source.conflictPartyCode) || !CONFLICT_CODES.includes(source.code))) return null
  return {
    field: source.field, code: source.code, conflictPartyId: source.conflictPartyId as string | null,
    conflictPartyCode: source.conflictPartyCode as string | null,
  }
}

function pendingLine(value: unknown): CariOpeningBatchPendingLine | null {
  const source = record(value)
  if (source === null || !exact(source, ['lineNumber', 'sourceSystem', 'sourceId', 'legalName', 'taxIdentityNumber', 'action',
    'blocks']) || !count(source.lineNumber, 2) || !text(source.sourceSystem) || !text(source.sourceId) || !text(source.legalName) ||
    (source.taxIdentityNumber !== null && (typeof source.taxIdentityNumber !== 'string' || !TAX_IDENTITY.test(source.taxIdentityNumber))) ||
    !oneOf(source.action, ACTIONS)) return null
  const blocks = list(source.blocks, lineBlock)
  if (blocks === null) return null
  return {
    lineNumber: source.lineNumber, sourceSystem: source.sourceSystem, sourceId: source.sourceId, legalName: source.legalName,
    taxIdentityNumber: source.taxIdentityNumber as string | null, action: source.action, blocks,
  }
}

/** YOL-D55: the pending lines of an approved, incomplete batch, distinct and in line order. */
export function decodeCariOpeningBatchPendingLines(value: unknown): CariOpeningBatchPendingLines | null {
  const source = record(value)
  if (source === null || !exact(source, ['batchId', 'version', 'items']) || !guid(source.batchId) || !count(source.version, 2)) return null
  const items = list(source.items, pendingLine)
  if (items === null || items.length === 0) return null
  if (items.some((item, index) => index > 0 && item.lineNumber <= items[index - 1].lineNumber)) return null
  return { batchId: source.batchId, version: source.version, items }
}
