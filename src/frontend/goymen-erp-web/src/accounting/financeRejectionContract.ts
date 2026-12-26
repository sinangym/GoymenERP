/**
 * S9a (FNS-D224/D235/D236/D237) — Finance rejections received by Accounting, decoded STRICTLY.
 *
 *  - `GET /accounting/finance-rejections` → `AccountingFinanceRejectionListV1 { companyId, items[] }`;
 *  - `POST /accounting/finance-rejections/{eventId}/reversal-proposals` → 201 `AccountingFinanceRejectionViewV1`.
 *
 * Contract: #1441 UX summary of 1c5e51b1 (sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor).
 * Exact keys, the bound company, real GUIDs, dates and instants. Two deliberate tolerances: `status` and
 * `proposalStatus` are any non-empty string; known values are mapped, anything else is `Unknown` and the screen offers
 * no action for it. Only the consistency rules the contract states are judged: a `Proposed` rejection names its
 * proposal; `reviewReason` appears only on WaitingReview and ReversalRejected rows; `parentEventId` only on a
 * `cash-exchange-book-value` part row. Rows with an unknown status are not judged.
 *
 * #1441 update 802305bf adds two keys (exact keys require them):
 *  - `reviewReasonSource` ("recorded" | "derived" | null): null exactly when `reviewReason` is null (the only rule
 *    judged); a "derived" reason is shown with "güncel kayıtlara göre";
 *  - `rejectedByStep` ("manager" | "general-manager" | null): which approval step rejected the proposal; not judged.
 * Like `proposalStatus`, any other non-empty text of these two decodes as `Unknown` (kept as sent) instead of failing the
 * whole list; the screen shows it as unrecognised.
 */

import { isDateOnly } from '../finance/dateOnly'
import { isNonNegativeDecimalText } from '../finance/decimalText'
import { exactKeys } from './exactKeys'
import { JOURNAL_REVERSAL_REASON_MAX, isReversalGuid, sameGuid } from './journalReversalContract'

/** The server's `AccountingFinanceRejectionReversalStatusV1` names plus the screen's fail-safe bucket. */
export const KNOWN_FINANCE_REJECTION_STATUSES = [
  'WaitingOriginal',
  'WaitingPeriod',
  'Proposed',
  'WaitingReview',
  'ReversalRejected',
  'NoOriginalJournal',
] as const
export type KnownFinanceRejectionStatus = (typeof KNOWN_FINANCE_REJECTION_STATUSES)[number]
export type FinanceRejectionStatus = KnownFinanceRejectionStatus | 'Unknown'

/** The linked reversal proposal's own status (nullable on the wire). */
export const KNOWN_FINANCE_REJECTION_PROPOSAL_STATUSES = ['Pending', 'AwaitingGeneralManager', 'Approved', 'Rejected', 'ClosedBySystem'] as const
export type KnownFinanceRejectionProposalStatus = (typeof KNOWN_FINANCE_REJECTION_PROPOSAL_STATUSES)[number]
export type FinanceRejectionProposalStatus = KnownFinanceRejectionProposalStatus | 'Unknown'

/** Where the review reason comes from: the stored decision text, or derived from the current Accounting records. */
export const KNOWN_REVIEW_REASON_SOURCES = ['recorded', 'derived'] as const
export type KnownReviewReasonSource = (typeof KNOWN_REVIEW_REASON_SOURCES)[number]
export type ReviewReasonSource = KnownReviewReasonSource | 'Unknown'

/** The approval step that rejected the linked proposal. */
export const KNOWN_REJECTED_BY_STEPS = ['manager', 'general-manager'] as const
export type KnownRejectedByStep = (typeof KNOWN_REJECTED_BY_STEPS)[number]
export type RejectedByStep = KnownRejectedByStep | 'Unknown'

/** The source kind of a book-value PART row; only such a row names its parent rejection. */
export const BOOK_VALUE_SOURCE_KIND = 'cash-exchange-book-value'

/** The statuses whose row may carry a `reviewReason`. */
const REVIEW_REASON_STATUSES: readonly FinanceRejectionStatus[] = ['WaitingReview', 'ReversalRejected']

export interface FinanceRejection {
  readonly eventId: string
  readonly companyId: string
  readonly sourceKind: string
  readonly sourceId: string
  readonly rejectedBy: string
  readonly recordedBy: string
  readonly rejectedAtUtc: string
  readonly reversalOn: string
  readonly reason: string
  readonly status: FinanceRejectionStatus
  /** The server's status text exactly as sent (differs from `status` only when that is `Unknown`). */
  readonly statusText: string
  readonly proposalId: string | null
  readonly receivedAtUtc: string
  /** The parent rejection of a book-value part row; null otherwise. */
  readonly parentEventId: string | null
  readonly proposalStatus: FinanceRejectionProposalStatus | null
  /** The server's proposal status text exactly as sent (null when there is none). */
  readonly proposalStatusText: string | null
  /** The server's review wording, shown verbatim (its text will change; never matched or rewritten here). */
  readonly reviewReason: string | null
  readonly reviewReasonSource: ReviewReasonSource | null
  /** The server's review reason source text exactly as sent (null when there is none). */
  readonly reviewReasonSourceText: string | null
  readonly rejectedByStep: RejectedByStep | null
  /** The server's rejecting step text exactly as sent (null when there is none). */
  readonly rejectedByStepText: string | null
}

export interface FinanceRejectionList {
  readonly companyId: string
  readonly items: readonly FinanceRejection[]
}

/** The server returns at most this many rows (waiting first). */
export const FINANCE_REJECTION_LIST_MAX = 100

/**
 * `ProposeAccountingFinanceRejectionReversalV1`. `journalId` is required by the server when the source has more than
 * one posted journal; `null` otherwise.
 */
export interface ProposeFinanceRejectionReversalRequest {
  readonly proposalId: string
  readonly periodId: string
  readonly transactionDate: string
  readonly accountingDate: string
  readonly valueDate: string | null
  readonly reason: string
  readonly journalId: string | null
}

const ITEM_KEYS = [
  'eventId',
  'companyId',
  'sourceKind',
  'sourceId',
  'rejectedBy',
  'recordedBy',
  'rejectedAtUtc',
  'reversalOn',
  'reason',
  'status',
  'proposalId',
  'receivedAtUtc',
  'parentEventId',
  'proposalStatus',
  'reviewReason',
  'reviewReasonSource',
  'rejectedByStep',
] as const

const INSTANT_RE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as Record<string, unknown>) : null
const instant = (value: unknown): value is string =>
  typeof value === 'string' && value.length <= 64 && INSTANT_RE.test(value) && !Number.isNaN(Date.parse(value))
const date = (value: unknown): value is string => typeof value === 'string' && isDateOnly(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0
const nullableText = (value: unknown): value is string | null => value === null || text(value)

export function financeRejectionStatus(value: string): FinanceRejectionStatus {
  return (KNOWN_FINANCE_REJECTION_STATUSES as readonly string[]).includes(value)
    ? (value as KnownFinanceRejectionStatus)
    : 'Unknown'
}

export function financeRejectionProposalStatus(value: string): FinanceRejectionProposalStatus {
  return (KNOWN_FINANCE_REJECTION_PROPOSAL_STATUSES as readonly string[]).includes(value)
    ? (value as KnownFinanceRejectionProposalStatus)
    : 'Unknown'
}

export function reviewReasonSource(value: string): ReviewReasonSource {
  return (KNOWN_REVIEW_REASON_SOURCES as readonly string[]).includes(value) ? (value as KnownReviewReasonSource) : 'Unknown'
}

export function rejectedByStep(value: string): RejectedByStep {
  return (KNOWN_REJECTED_BY_STEPS as readonly string[]).includes(value) ? (value as KnownRejectedByStep) : 'Unknown'
}

export function decodeFinanceRejection(value: unknown, companyId: string): FinanceRejection | null {
  const v = record(value)
  if (v === null || !exactKeys(v, ITEM_KEYS)) return null
  if (!isReversalGuid(v.eventId) || !isReversalGuid(v.companyId) || !sameGuid(v.companyId, companyId)) return null
  if (!text(v.sourceKind) || !isReversalGuid(v.sourceId)) return null
  if (!isReversalGuid(v.rejectedBy) || !isReversalGuid(v.recordedBy)) return null
  if (!instant(v.rejectedAtUtc) || !date(v.reversalOn) || !instant(v.receivedAtUtc)) return null
  if (!text(v.reason) || !text(v.status)) return null
  if (!(v.proposalId === null || isReversalGuid(v.proposalId))) return null
  if (!(v.parentEventId === null || isReversalGuid(v.parentEventId))) return null
  if (!nullableText(v.proposalStatus) || !nullableText(v.reviewReason)) return null
  if (!nullableText(v.reviewReasonSource) || !nullableText(v.rejectedByStep)) return null
  // A source names where a reason came from: there is one exactly when there is a reason.
  if ((v.reviewReason === null) !== (v.reviewReasonSource === null)) return null

  const status = financeRejectionStatus(v.status)
  if (status !== 'Unknown') {
    if (status === 'Proposed' && v.proposalId === null) return null
    if (v.reviewReason !== null && !REVIEW_REASON_STATUSES.includes(status)) return null
  }
  if (v.parentEventId !== null && v.sourceKind !== BOOK_VALUE_SOURCE_KIND) return null

  return {
    eventId: v.eventId,
    companyId: v.companyId,
    sourceKind: v.sourceKind,
    sourceId: v.sourceId,
    rejectedBy: v.rejectedBy,
    recordedBy: v.recordedBy,
    rejectedAtUtc: v.rejectedAtUtc,
    reversalOn: v.reversalOn,
    reason: v.reason,
    status,
    statusText: v.status,
    proposalId: v.proposalId,
    receivedAtUtc: v.receivedAtUtc,
    parentEventId: v.parentEventId,
    proposalStatus: v.proposalStatus === null ? null : financeRejectionProposalStatus(v.proposalStatus),
    proposalStatusText: v.proposalStatus,
    reviewReason: v.reviewReason,
    reviewReasonSource: v.reviewReasonSource === null ? null : reviewReasonSource(v.reviewReasonSource),
    reviewReasonSourceText: v.reviewReasonSource,
    rejectedByStep: v.rejectedByStep === null ? null : rejectedByStep(v.rejectedByStep),
    rejectedByStepText: v.rejectedByStep,
  }
}

export function decodeFinanceRejectionList(value: unknown, companyId: string): FinanceRejectionList | null {
  const v = record(value)
  if (v === null || !exactKeys(v, ['companyId', 'items']) || !Array.isArray(v.items)) return null
  if (!isReversalGuid(v.companyId) || !sameGuid(v.companyId, companyId)) return null
  const items: FinanceRejection[] = []
  for (const item of v.items) {
    const decoded = decodeFinanceRejection(item, companyId)
    if (decoded === null) return null
    items.push(decoded)
  }
  if (new Set(items.map((item) => item.eventId.toLowerCase())).size !== items.length) return null
  return { companyId: v.companyId, items }
}

// ---------------------------------------------------------------------------------
// Reversal candidates of a rejection: `GET /accounting/finance-rejections/{eventId}/reversal-candidates`
// (sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor). An empty `items` means the
// rejection has no posted journal yet. A 503 means the currency settings were unreadable.
// ---------------------------------------------------------------------------------

export interface FinanceRejectionCandidate {
  readonly journalId: string
  /** The journal kind as the server names it ("Original", "Correction", …); any non-empty text is kept as sent. */
  readonly kind: string
  readonly periodId: string
  readonly transactionDate: string
  readonly accountingDate: string
  readonly currencyId: string
  /** The server's lossless decimal text in the journal currency; shown, never parsed or summed. */
  readonly totalDebit: string
  readonly postingPurpose: string
  /** The journal already has a reversal or a standing proposal: shown, never selectable (the command would 409). */
  readonly alreadyReversedOrProposed: boolean
  /** A label only (the identity stays `currencyId`); null when the code is not in the settings list. */
  readonly currencyCode: string | null
}

export interface FinanceRejectionCandidates {
  readonly companyId: string
  readonly eventId: string
  readonly items: readonly FinanceRejectionCandidate[]
}

const CANDIDATE_KEYS = [
  'journalId',
  'kind',
  'periodId',
  'transactionDate',
  'accountingDate',
  'currencyId',
  'totalDebit',
  'postingPurpose',
  'alreadyReversedOrProposed',
  'currencyCode',
] as const

export function decodeFinanceRejectionCandidate(value: unknown): FinanceRejectionCandidate | null {
  const v = record(value)
  if (v === null || !exactKeys(v, CANDIDATE_KEYS)) return null
  if (!isReversalGuid(v.journalId) || !text(v.kind) || !isReversalGuid(v.periodId) || !isReversalGuid(v.currencyId)) return null
  if (!date(v.transactionDate) || !date(v.accountingDate)) return null
  if (!isNonNegativeDecimalText(v.totalDebit) || !text(v.postingPurpose)) return null
  if (typeof v.alreadyReversedOrProposed !== 'boolean' || !nullableText(v.currencyCode)) return null
  return {
    journalId: v.journalId,
    kind: v.kind,
    periodId: v.periodId,
    transactionDate: v.transactionDate,
    accountingDate: v.accountingDate,
    currencyId: v.currencyId,
    totalDebit: v.totalDebit,
    postingPurpose: v.postingPurpose,
    alreadyReversedOrProposed: v.alreadyReversedOrProposed,
    currencyCode: v.currencyCode,
  }
}

export function decodeFinanceRejectionCandidates(value: unknown, companyId: string, eventId: string): FinanceRejectionCandidates | null {
  const v = record(value)
  if (v === null || !exactKeys(v, ['companyId', 'eventId', 'items']) || !Array.isArray(v.items)) return null
  if (!isReversalGuid(v.companyId) || !sameGuid(v.companyId, companyId)) return null
  if (!isReversalGuid(v.eventId) || !sameGuid(v.eventId, eventId)) return null
  const items: FinanceRejectionCandidate[] = []
  for (const item of v.items) {
    const decoded = decodeFinanceRejectionCandidate(item)
    if (decoded === null) return null
    items.push(decoded)
  }
  if (new Set(items.map((item) => item.journalId.toLowerCase())).size !== items.length) return null
  return { companyId: v.companyId, eventId: v.eventId, items }
}

// ---------------------------------------------------------------------------------
// Form (help only: the server decides whether the period is open and the date inside it)
// ---------------------------------------------------------------------------------

export interface FinanceRejectionForm {
  /** '' while none is chosen; required (and only sent) when the source has more than one posted journal. */
  readonly journalId: string
  readonly periodId: string
  readonly transactionDate: string
  readonly accountingDate: string
  readonly valueDate: string
  readonly reason: string
}

export type FinanceRejectionFormIssue = keyof FinanceRejectionForm

export interface SelectablePeriod {
  readonly periodId: string
  readonly startsOn: string
  readonly endsOn: string
}

const inside = (day: string, period: SelectablePeriod) => isDateOnly(day) && day >= period.startsOn && day <= period.endsOn

/**
 * `selectableJournals` is null when no journal is chosen (WaitingPeriod, or a source with at most one posted journal)
 * and the selectable candidates' ids otherwise, where a choice among them is required.
 */
export function validateFinanceRejectionForm(
  form: FinanceRejectionForm,
  openPeriods: readonly SelectablePeriod[],
  selectableJournals: readonly string[] | null = null,
): FinanceRejectionFormIssue | null {
  if (selectableJournals !== null && !selectableJournals.some((id) => sameGuid(id, form.journalId))) return 'journalId'
  const period = openPeriods.find((item) => item.periodId === form.periodId)
  if (period === undefined) return 'periodId'
  if (!inside(form.transactionDate, period)) return 'transactionDate'
  if (!inside(form.accountingDate, period)) return 'accountingDate'
  if (form.valueDate !== '' && !isDateOnly(form.valueDate)) return 'valueDate'
  const reason = form.reason.trim()
  if (reason.length === 0 || reason.length > JOURNAL_REVERSAL_REASON_MAX) return 'reason'
  return null
}

export function financeRejectionRequest(
  proposalId: string,
  form: FinanceRejectionForm,
  withJournal: boolean,
): ProposeFinanceRejectionReversalRequest {
  return {
    proposalId,
    periodId: form.periodId,
    transactionDate: form.transactionDate,
    accountingDate: form.accountingDate,
    valueDate: form.valueDate === '' ? null : form.valueDate,
    reason: form.reason.trim(),
    journalId: withJournal ? form.journalId : null,
  }
}
