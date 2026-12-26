/**
 * S26b — the General Manager's step of a journal reversal proposal, decoded STRICTLY.
 *
 *  - `GET /accounting/journal-reversal-proposals/awaiting-general-manager` → `{ companyId, items[] }` (at most 100);
 *  - `POST …/{proposalId}/general-manager-approval`  `{ expectedVersion }`          → 200 proposal view;
 *  - `POST …/{proposalId}/general-manager-rejection` `{ expectedVersion, reason }`  → 200 proposal view.
 *
 * Contract: #1441's 1c5e51b1 summary §6 (sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor).
 * Exact keys, the bound company, real GUIDs, dates and instants, decimal TEXT for the amount (shown, never parsed or
 * summed). `kind` is any non-empty string: "FinanceRejectionReversal" today, normal journal kinds later (S26c), so an
 * unknown kind is kept as sent, never refused. `canDecide` is a hint for the screen; the server re-checks every decision.
 */

import { isDateOnly } from '../finance/dateOnly'
import { isNonNegativeDecimalText } from '../finance/decimalText'
import { exactKeys } from './exactKeys'
import {
  JOURNAL_REVERSAL_REASON_MAX,
  decodeJournalReversalProposal,
  isReversalGuid,
  sameGuid,
  type JournalReversalProposal,
} from './journalReversalContract'

/** The one kind the server sends today. */
export const FINANCE_REJECTION_REVERSAL_KIND = 'FinanceRejectionReversal'

/** The server returns at most this many proposals. */
export const GM_REVERSAL_LIST_MAX = 100

export interface GmReversalProposal {
  readonly kind: string
  readonly proposalId: string
  readonly version: number
  readonly accountingDate: string
  readonly transactionDate: string
  /** The server's lossless decimal text in the journal currency; shown, never parsed or summed. */
  readonly totalDebit: string
  readonly currencyId: string
  readonly reason: string
  readonly proposedBy: string
  /** The first (Accounting) approver; never the proposer. */
  readonly managerApprovedBy: string
  readonly managerApprovedAtUtc: string
  /** The Finance rejection this reversal answers, when there is one. */
  readonly financeRejectionEventId: string | null
  /** A hint only: false for the proposer, the first approver, the Finance rejecter and the recorder. */
  readonly canDecide: boolean
}

export interface GmReversalList {
  readonly companyId: string
  readonly items: readonly GmReversalProposal[]
}

const ITEM_KEYS = [
  'kind',
  'proposalId',
  'version',
  'accountingDate',
  'transactionDate',
  'totalDebit',
  'currencyId',
  'reason',
  'proposedBy',
  'managerApprovedBy',
  'managerApprovedAtUtc',
  'financeRejectionEventId',
  'canDecide',
] as const

const INSTANT_RE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as Record<string, unknown>) : null
const instant = (value: unknown): value is string =>
  typeof value === 'string' && value.length <= 64 && INSTANT_RE.test(value) && !Number.isNaN(Date.parse(value))
const date = (value: unknown): value is string => typeof value === 'string' && isDateOnly(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0
const version = (value: unknown): value is number => typeof value === 'number' && Number.isSafeInteger(value) && value >= 1

export function decodeGmReversalProposal(value: unknown): GmReversalProposal | null {
  const v = record(value)
  if (v === null || !exactKeys(v, ITEM_KEYS)) return null
  if (!text(v.kind) || !isReversalGuid(v.proposalId) || !version(v.version)) return null
  if (!date(v.accountingDate) || !date(v.transactionDate)) return null
  if (!isNonNegativeDecimalText(v.totalDebit) || !isReversalGuid(v.currencyId)) return null
  if (!text(v.reason) || v.reason.length > JOURNAL_REVERSAL_REASON_MAX) return null
  if (!isReversalGuid(v.proposedBy) || !isReversalGuid(v.managerApprovedBy) || !instant(v.managerApprovedAtUtc)) return null
  // The first approver is never the proposer (contract §8a).
  if (sameGuid(v.managerApprovedBy, v.proposedBy)) return null
  if (!(v.financeRejectionEventId === null || isReversalGuid(v.financeRejectionEventId))) return null
  if (typeof v.canDecide !== 'boolean') return null
  return {
    kind: v.kind,
    proposalId: v.proposalId,
    version: v.version,
    accountingDate: v.accountingDate,
    transactionDate: v.transactionDate,
    totalDebit: v.totalDebit,
    currencyId: v.currencyId,
    reason: v.reason,
    proposedBy: v.proposedBy,
    managerApprovedBy: v.managerApprovedBy,
    managerApprovedAtUtc: v.managerApprovedAtUtc,
    financeRejectionEventId: v.financeRejectionEventId,
    canDecide: v.canDecide,
  }
}

export function decodeGmReversalList(value: unknown, companyId: string): GmReversalList | null {
  const v = record(value)
  if (v === null || !exactKeys(v, ['companyId', 'items']) || !Array.isArray(v.items)) return null
  if (!isReversalGuid(v.companyId) || !sameGuid(v.companyId, companyId)) return null
  if (v.items.length > GM_REVERSAL_LIST_MAX) return null
  const items: GmReversalProposal[] = []
  for (const item of v.items) {
    const decoded = decodeGmReversalProposal(item)
    if (decoded === null) return null
    items.push(decoded)
  }
  if (new Set(items.map((item) => item.proposalId.toLowerCase())).size !== items.length) return null
  return { companyId: v.companyId, items }
}

export type GmDecision = 'approve' | 'reject'

/**
 * The 200 decision view, judged against the command that was sent: THIS proposal, in this company, a newer version,
 * and the shape of the decision — Approved names its reversal journal and no decision reason; Rejected names no
 * reversal journal and carries exactly the reason sent.
 */
export function decodeGmDecision(
  value: unknown,
  companyId: string,
  sent: { readonly decision: GmDecision; readonly proposalId: string; readonly expectedVersion: number; readonly reason: string | null },
): JournalReversalProposal | null {
  const proposal = decodeJournalReversalProposal(value, companyId)
  if (proposal === null || !sameGuid(proposal.proposalId, sent.proposalId) || proposal.version <= sent.expectedVersion) return null
  if (sent.decision === 'approve') {
    return proposal.status === 'Approved' && proposal.reversalJournalId !== null && proposal.decisionReason === null ? proposal : null
  }
  return proposal.status === 'Rejected' && proposal.reversalJournalId === null && proposal.decisionReason === sent.reason ? proposal : null
}

/** Help only: the server requires a non-blank reason within its bound and decides everything else. */
export function validateGmRejectionReason(reason: string): boolean {
  const trimmed = reason.trim()
  return trimmed.length > 0 && trimmed.length <= JOURNAL_REVERSAL_REASON_MAX
}
