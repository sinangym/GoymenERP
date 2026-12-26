/**
 * WRK-03 slice 3 (KLN-D129, KLN-D136) — the two General Manager journal kinds decided row by row in Onaylarım.
 *
 *  - The rows come from the Work inbox (`GET /api/v1/work/inbox?view=awaiting-my-decision`): the inbox items of the kind,
 *    projected onto one Onaylarım item each (`projectGmJournalPage`) and then judged by `decodeGmJournalItem` exactly like
 *    every other Onaylarım item. The row link must be the owner's own path for that kind, nothing else.
 *  - Each row reads its own preview (`GET /api/v1/work/decisions/{kind}/{id}`): the owner's General Manager list item of the
 *    certified cycle (`generalManagerJournal`), present only while the cycle waits. Every amount, date, person and
 *    `canDecide` is the server's; nothing is recomputed here.
 *  - The decision (`POST` the same path, `Idempotency-Key`): `{ expectedVersion, approve, reason }`; approve sends no reason,
 *    reject a non-blank reason of at most 500 characters.
 *
 * Strict decoders: exact key sets, typed scalars, fail-closed null. An answer of another company, kind or record is not an
 * answer.
 */

import { isNonNegativeDecimalText } from '../finance/decimalText'
import type { WorkInbox } from './workInboxContract'

export const GM_JOURNAL_REVERSAL_KIND = 'accounting.journal-reversal-general-manager.v1'
export const GM_NORMAL_JOURNAL_DRAFT_KIND = 'accounting.normal-journal-draft-general-manager.v1'
export type GmJournalKind = typeof GM_JOURNAL_REVERSAL_KIND | typeof GM_NORMAL_JOURNAL_DRAFT_KIND
export const GM_JOURNAL_KINDS: readonly GmJournalKind[] = [GM_JOURNAL_REVERSAL_KIND, GM_NORMAL_JOURNAL_DRAFT_KIND]
export const isGmJournalKind = (value: unknown): value is GmJournalKind =>
  value === GM_JOURNAL_REVERSAL_KIND || value === GM_NORMAL_JOURNAL_DRAFT_KIND

/** The owner's rejection reason bound (KLN-D136): required, non-blank, at most 500 characters. */
export const GM_JOURNAL_REASON_MAX = 500

/** The General Manager reversal approvals screen (shell route M-04-REVERSAL-GM); it reads no query. */
export const GM_REVERSALS_SCREEN_PATH = '/muhasebe/genel-mudur-ters-kayit-onaylari'
/** The row's own link, as the owner publishes it: the GM screen for a reversal, the draft's detail for a normal draft. */
export const gmJournalRowLink = (kind: GmJournalKind, id: string): string =>
  kind === GM_JOURNAL_REVERSAL_KIND ? GM_REVERSALS_SCREEN_PATH : `/muhasebe/normal-fisler/${encodeURIComponent(id)}`

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const EMPTY_GUID = '00000000-0000-0000-0000-000000000000'
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/
const VERSION = /^[1-9][0-9]*$/
const INT32_MAX = 2147483647

type Obj = Record<string, unknown>
const isObject = (value: unknown): value is Obj => typeof value === 'object' && value !== null && !Array.isArray(value)
function exact(value: Obj, required: readonly string[], optional: readonly string[] = []): boolean {
  const own = Object.keys(value)
  return required.every((key) => Object.hasOwn(value, key)) && own.every((key) => required.includes(key) || optional.includes(key))
}
const isId = (value: unknown): value is string => typeof value === 'string' && GUID.test(value) && value !== EMPTY_GUID
const sameId = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()
const isInstant = (value: unknown): value is string =>
  typeof value === 'string' && value.length <= 64 && INSTANT.test(value) && !Number.isNaN(Date.parse(value))
const isText = (value: unknown, max: number): value is string =>
  typeof value === 'string' && value.trim().length > 0 && value.length <= max
function isDateOnly(value: unknown): value is string {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false
  const parsed = new Date(`${value}T00:00:00Z`)
  return !Number.isNaN(parsed.getTime()) && parsed.toISOString().slice(0, 10) === value
}

// ---------------------------------------------------------------------------------------------------------------------
// The Onaylarım item (one Work inbox item of the kind)
// ---------------------------------------------------------------------------------------------------------------------

interface GmJournalApprovalItemOfKind<K extends GmJournalKind> {
  readonly kind: K
  readonly approvalId: string
  readonly companyId: string
  readonly documentLabel: string
  /** The owner's own row link, verified equal to `gmJournalRowLink(kind, approvalId)`. */
  readonly link: string
  /** When the Accounting Manager approved (the cycle has waited at the General Manager since). */
  readonly waitingSinceUtc: string
}
/** One item per kind (a distributive union, so each kind's item is its own member). */
export type GmJournalApprovalItem = GmJournalApprovalItemOfKind<typeof GM_JOURNAL_REVERSAL_KIND>
  | GmJournalApprovalItemOfKind<typeof GM_NORMAL_JOURNAL_DRAFT_KIND>
export type GmJournalApprovalItemOf<K extends GmJournalKind> = Extract<GmJournalApprovalItem, { readonly kind: K }>
export const GM_JOURNAL_ITEM_KEYS = ['kind', 'approvalId', 'companyId', 'documentLabel', 'link', 'waitingSinceUtc'] as const

export function decodeGmJournalItem(value: Obj): GmJournalApprovalItem | null {
  if (!exact(value, GM_JOURNAL_ITEM_KEYS)) return null
  const { kind, approvalId, companyId, documentLabel, link, waitingSinceUtc } = value
  if (!isGmJournalKind(kind) || !isId(approvalId) || !isId(companyId) || !isText(documentLabel, 256)
    || typeof link !== 'string' || link !== gmJournalRowLink(kind, approvalId) || !isInstant(waitingSinceUtc)) return null
  return { kind, approvalId, companyId, documentLabel, link, waitingSinceUtc } as GmJournalApprovalItem
}

/**
 * The Work inbox items of ONE kind as an Onaylarım page (`{ companyId, items, nextCursor: null }`), still to be judged by
 * the Onaylarım page decoder. A source of the kind that is not Ready is `unavailable` (the list says so and shows no row);
 * an inbox without the kind's source has nothing waiting for this actor.
 */
export function projectGmJournalPage(inbox: WorkInbox, kind: GmJournalKind): Obj | 'unavailable' {
  const sources = inbox.sources.filter((source) => source.kind === kind)
  if (sources.some((source) => source.state !== 'Ready')) return 'unavailable'
  return {
    companyId: inbox.companyId,
    items: inbox.items.filter((item) => item.kind === kind).map((item) => ({
      kind: item.kind, approvalId: item.itemId, companyId: inbox.companyId, documentLabel: item.documentLabel, link: item.link,
      waitingSinceUtc: item.waitingSinceUtc,
    })),
    nextCursor: null,
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// The preview (WorkDecisionPreviewV1 with generalManagerJournal)
// ---------------------------------------------------------------------------------------------------------------------

export type GmJournalRecordKind = 'FinanceRejectionReversal' | 'GeneralReversal' | 'NormalJournalDraft' | 'CashTransferJournal'
const RECORD_KINDS: Readonly<Record<GmJournalKind, readonly GmJournalRecordKind[]>> = {
  [GM_JOURNAL_REVERSAL_KIND]: ['FinanceRejectionReversal', 'GeneralReversal'],
  [GM_NORMAL_JOURNAL_DRAFT_KIND]: ['NormalJournalDraft', 'CashTransferJournal'],
}

/** The owner's fixed four-eyes codes (`excluded_actor:<qualifier>`); any other code is a broken answer. */
export const GM_EXCLUDED_ACTOR_CODES = [
  'excluded_actor:rejecter', 'excluded_actor:recorder', 'excluded_actor:original_recorder', 'excluded_actor:original_preparer',
  'excluded_actor:reversal_preparer', 'excluded_actor:first_approver', 'excluded_actor:proposer',
] as const
export type GmExcludedActorCode = (typeof GM_EXCLUDED_ACTOR_CODES)[number]
export const GM_LOCKOUT_NO_ELIGIBLE_APPROVER = 'no_eligible_approver'

export interface GmJournalFacts {
  readonly recordKind: GmJournalRecordKind
  readonly recordId: string
  readonly version: number
  readonly accountingDate: string
  readonly transactionDate: string
  /** The step's recorded total debit, the server's invariant decimal text; formatted only. */
  readonly totalDebit: string
  readonly currencyId: string
  readonly currencyCode: string | null
  readonly reason: string | null
  readonly sourceDocumentId: string
  readonly proposedBy: string
  readonly firstApprovedBy: string
  readonly firstApprovedAtUtc: string
  readonly financeRejectionEventId: string | null
  readonly canDecide: boolean
  readonly cannotDecideReason: GmExcludedActorCode | null
  readonly lockoutReason: typeof GM_LOCKOUT_NO_ELIGIBLE_APPROVER | null
}
export const GM_JOURNAL_FACT_KEYS = [
  'recordKind', 'recordId', 'version', 'accountingDate', 'transactionDate', 'totalDebit', 'currencyId', 'currencyCode', 'reason',
  'sourceDocumentId', 'proposedBy', 'firstApprovedBy', 'firstApprovedAtUtc', 'financeRejectionEventId', 'canDecide',
  'cannotDecideReason', 'lockoutReason',
] as const

export interface GmJournalReference {
  readonly role: string
  readonly label: string
  readonly recordId: string | null
  readonly link: string | null
}

export interface GmJournalPreview {
  readonly companyId: string
  readonly kind: GmJournalKind
  readonly itemId: string
  readonly documentLabel: string
  readonly sourceVersion: string
  readonly pending: boolean
  readonly references: readonly GmJournalReference[]
  /** The waiting cycle's human facts; null once the cycle is decided (the row is no longer decidable). */
  readonly facts: GmJournalFacts | null
}
export const GM_JOURNAL_PREVIEW_KEYS = [
  'companyId', 'kind', 'itemId', 'documentLabel', 'sourceVersion', 'pending', 'approvalReasonRequired', 'references', 'rules',
  'rejectionSupported', 'approvalSupported',
] as const

function decodeReference(value: unknown): GmJournalReference | null {
  if (!isObject(value) || !exact(value, ['role', 'label', 'recordId', 'link'])) return null
  const { role, label, recordId, link } = value
  if (!isText(role, 64) || !isText(label, 256) || !(recordId === null || isId(recordId))
    || !(link === null || (typeof link === 'string' && link.startsWith('/') && !link.startsWith('//') && link.length <= 2048))) return null
  return { role, label, recordId, link }
}

function validRule(value: unknown): boolean {
  return isObject(value) && exact(value, ['ruleCode', 'threshold', 'actual', 'deviation', 'unit'])
    && isText(value.ruleCode, 128) && ['threshold', 'actual', 'deviation', 'unit'].every((key) => value[key] === null || typeof value[key] === 'string')
}

export function decodeGmJournalFacts(value: unknown, kind: GmJournalKind, itemId: string, sourceVersion: string): GmJournalFacts | null {
  if (!isObject(value) || !exact(value, GM_JOURNAL_FACT_KEYS)) return null
  const v = value
  if (typeof v.recordKind !== 'string' || !(RECORD_KINDS[kind] as readonly string[]).includes(v.recordKind)) return null
  if (!isId(v.recordId) || !sameId(v.recordId, itemId)) return null
  if (typeof v.version !== 'number' || !Number.isInteger(v.version) || v.version < 1 || v.version > INT32_MAX
    || String(v.version) !== sourceVersion) return null
  if (!isDateOnly(v.accountingDate) || !isDateOnly(v.transactionDate)) return null
  if (!isNonNegativeDecimalText(v.totalDebit) || v.totalDebit.length > 64) return null
  if (!isId(v.currencyId) || !(v.currencyCode === null || isText(v.currencyCode, 16))) return null
  // A reversal proposal always carries its reason; a normal draft has none.
  if (kind === GM_JOURNAL_REVERSAL_KIND ? !isText(v.reason, 4000) : v.reason !== null) return null
  if (!isId(v.sourceDocumentId) || !isId(v.proposedBy) || !isId(v.firstApprovedBy) || sameId(v.firstApprovedBy, v.proposedBy)) return null
  if (!isInstant(v.firstApprovedAtUtc)) return null
  // Exactly a Finance-rejection reversal names its Finance rejection event.
  if ((v.recordKind === 'FinanceRejectionReversal') !== isId(v.financeRejectionEventId)) return null
  if (!(v.financeRejectionEventId === null || isId(v.financeRejectionEventId))) return null
  if (typeof v.canDecide !== 'boolean') return null
  if (v.canDecide ? v.cannotDecideReason !== null
    : !(GM_EXCLUDED_ACTOR_CODES as readonly unknown[]).includes(v.cannotDecideReason)) return null
  if (!(v.lockoutReason === null || v.lockoutReason === GM_LOCKOUT_NO_ELIGIBLE_APPROVER)) return null
  return {
    recordKind: v.recordKind as GmJournalRecordKind, recordId: v.recordId, version: v.version,
    accountingDate: v.accountingDate, transactionDate: v.transactionDate, totalDebit: v.totalDebit,
    currencyId: v.currencyId, currencyCode: v.currencyCode as string | null, reason: v.reason as string | null,
    sourceDocumentId: v.sourceDocumentId, proposedBy: v.proposedBy, firstApprovedBy: v.firstApprovedBy,
    firstApprovedAtUtc: v.firstApprovedAtUtc, financeRejectionEventId: v.financeRejectionEventId as string | null,
    canDecide: v.canDecide, cannotDecideReason: v.cannotDecideReason as GmExcludedActorCode | null,
    lockoutReason: v.lockoutReason as typeof GM_LOCKOUT_NO_ELIGIBLE_APPROVER | null,
  }
}

/**
 * `companyId`, `kind`, `id`: the record that was asked for. A waiting cycle carries `generalManagerJournal`; a decided one
 * has none (absent, or JSON null) and is neither approvable nor rejectable.
 */
export function decodeGmJournalPreview(value: unknown, companyId: string, kind: GmJournalKind, id: string): GmJournalPreview | null {
  if (!isObject(value) || !exact(value, GM_JOURNAL_PREVIEW_KEYS, ['generalManagerJournal'])) return null
  const v = value
  if (!isId(v.companyId) || !sameId(v.companyId, companyId) || v.kind !== kind || !isId(v.itemId) || !sameId(v.itemId, id)) return null
  if (!isText(v.documentLabel, 256) || typeof v.sourceVersion !== 'string' || !VERSION.test(v.sourceVersion)) return null
  if (typeof v.pending !== 'boolean' || v.approvalReasonRequired !== false) return null
  if (v.rejectionSupported !== v.pending || v.approvalSupported !== v.pending) return null
  if (!Array.isArray(v.references) || !Array.isArray(v.rules) || !v.rules.every(validRule)) return null
  const references = v.references.map(decodeReference)
  if (references.some((reference) => reference === null)) return null
  let facts: GmJournalFacts | null = null
  if (v.pending) {
    facts = decodeGmJournalFacts(v.generalManagerJournal, kind, id, v.sourceVersion)
    if (facts === null) return null
  } else if (Object.hasOwn(v, 'generalManagerJournal') && v.generalManagerJournal !== null) return null
  return {
    companyId: v.companyId, kind, itemId: v.itemId, documentLabel: v.documentLabel, sourceVersion: v.sourceVersion,
    pending: v.pending, references: references as GmJournalReference[], facts,
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// The command (WorkDecisionRequestV1 → WorkDecisionResultV1)
// ---------------------------------------------------------------------------------------------------------------------

export interface GmJournalDecisionRequest {
  readonly expectedVersion: string
  readonly approve: boolean
  readonly reason: string | null
}

/** Help only: the server requires the same and decides everything else. */
export function validGmJournalRejectionReason(reason: string): boolean {
  const trimmed = reason.trim()
  return trimmed.length > 0 && trimmed.length <= GM_JOURNAL_REASON_MAX
}

/** The exact body a General Manager decision sends; also the shape a stored pending attempt must have. */
export function isGmJournalDecisionRequest(value: unknown): value is GmJournalDecisionRequest {
  if (!isObject(value) || !exact(value, ['expectedVersion', 'approve', 'reason'])) return false
  const { expectedVersion, approve, reason } = value
  if (typeof expectedVersion !== 'string' || !VERSION.test(expectedVersion) || expectedVersion.length > 10
    || Number(expectedVersion) > INT32_MAX || typeof approve !== 'boolean') return false
  return approve ? reason === null : typeof reason === 'string' && reason === reason.trim() && validGmJournalRejectionReason(reason)
}

export interface GmJournalDecisionResult {
  readonly companyId: string
  readonly kind: GmJournalKind
  readonly itemId: string
  readonly state: 'Approved' | 'Rejected'
  readonly replayed: boolean
  readonly originalCorrelationId: string
}

/** The 200 answer, judged against the command that was sent: this company, kind and record, and the decided state. */
export function decodeGmJournalDecisionResult(value: unknown, companyId: string, kind: GmJournalKind, id: string,
  approve: boolean): GmJournalDecisionResult | null {
  if (!isObject(value) || !exact(value, ['companyId', 'kind', 'itemId', 'state', 'replayed', 'originalCorrelationId'])) return null
  const v = value
  if (!isId(v.companyId) || !sameId(v.companyId, companyId) || v.kind !== kind || !isId(v.itemId) || !sameId(v.itemId, id)) return null
  if (v.state !== (approve ? 'Approved' : 'Rejected') || typeof v.replayed !== 'boolean' || !isText(v.originalCorrelationId, 128)) return null
  return { companyId: v.companyId, kind, itemId: v.itemId, state: v.state as 'Approved' | 'Rejected', replayed: v.replayed, originalCorrelationId: v.originalCorrelationId }
}
