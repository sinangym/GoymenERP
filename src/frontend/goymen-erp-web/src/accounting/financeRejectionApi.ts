/**
 * S9a transport: the Finance rejection list and the accountant's open-period reversal proposal.
 *
 * The command follows the Accounting write pattern (ADR-011): the caller freezes ONE snapshot (event, client
 * proposal id, `Idempotency-Key`, body); this module never mints, rotates or retries a key.
 *  - `applied` — exactly 201 with a decodable view of THIS rejection, now `Proposed` with THIS proposal id;
 *  - `failed`  — a definite refusal the contract describes (the command took no effect);
 *  - `unknown` — no answer, a 5xx, an undescribed code or an undecodable success: it MAY have applied, so the
 *                screen keeps the snapshot and offers only "send the same again".
 */

import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders, read } from './api'
import {
  decodeFinanceRejection,
  decodeFinanceRejectionCandidates,
  decodeFinanceRejectionList,
  type FinanceRejection,
  type FinanceRejectionCandidates,
  type FinanceRejectionList,
  type ProposeFinanceRejectionReversalRequest,
} from './financeRejectionContract'
import { sameGuid } from './journalReversalContract'

export const FINANCE_REJECTIONS = `${ACCOUNTING_BASE}/finance-rejections`

export const financeRejectionProposalUrl = (eventId: string) =>
  `${FINANCE_REJECTIONS}/${encodeURIComponent(eventId)}/reversal-proposals`

export interface FinanceRejectionSnapshot {
  readonly eventId: string
  readonly idempotencyKey: string
  readonly request: ProposeFinanceRejectionReversalRequest
}

export type FinanceRejectionFailure =
  | { readonly kind: 'validation'; readonly field: string | null }
  | { readonly kind: 'unauthenticated' }
  | { readonly kind: 'forbidden' }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'not-waiting' }
  | { readonly kind: 'original-unavailable' }
  | { readonly kind: 'correction-linked' }
  | { readonly kind: 'concurrent-change' }
  | { readonly kind: 'content-conflict' }
  | { readonly kind: 'idempotency-conflict' }
  | { readonly kind: 'period-not-open' }
  | { readonly kind: 'rule'; readonly code: string }
  | { readonly kind: 'unsupported-media' }

export type FinanceRejectionUnknownReason = 'offline' | 'network' | 'service' | 'malformed' | 'unexpected-success'

export type FinanceRejectionOutcome =
  | { readonly type: 'applied'; readonly rejection: FinanceRejection; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly failure: FinanceRejectionFailure }
  | { readonly type: 'unknown'; readonly reason: FinanceRejectionUnknownReason }

/** `GET /accounting/finance-rejections` — exact 200, decoded for the bound company. */
export function fetchFinanceRejections(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<FinanceRejectionList>> {
  return read(FINANCE_REJECTIONS, companyId, (body) => decodeFinanceRejectionList(body, companyId), signal)
}

export const financeRejectionCandidatesUrl = (eventId: string) =>
  `${FINANCE_REJECTIONS}/${encodeURIComponent(eventId)}/reversal-candidates`

/**
 * `GET /accounting/finance-rejections/{eventId}/reversal-candidates` — the journals a WaitingReview rejection may
 * reverse (sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor). Exact 200 for the bound
 * company and THIS event; 400/403/404 (no body)/409 are the status as sent; 503 = currency settings unreadable.
 */
export function fetchFinanceRejectionCandidates(
  companyId: string,
  eventId: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<FinanceRejectionCandidates>> {
  return read(financeRejectionCandidatesUrl(eventId), companyId, (body) => decodeFinanceRejectionCandidates(body, companyId, eventId), signal)
}

function field(body: unknown, key: string): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const value = (body as Record<string, unknown>)[key]
  return typeof value === 'string' && value.length > 0 ? value : null
}

const CONFLICTS: Readonly<Record<string, FinanceRejectionFailure>> = {
  finance_rejection_not_waiting_for_period: { kind: 'not-waiting' },
  finance_rejection_original_unavailable: { kind: 'original-unavailable' },
  // The proposal was closed by the system (a correction got linked to the original); the rejection is back in review.
  finance_rejection_correction_linked: { kind: 'correction-linked' },
  accounting_concurrent_change: { kind: 'concurrent-change' },
  accounting_version_conflict: { kind: 'concurrent-change' },
  accounting_journal_reversal_proposal_content_conflict: { kind: 'content-conflict' },
  idempotency_conflict: { kind: 'idempotency-conflict' },
}

export function classifyFinanceRejectionFailure(status: number, body: unknown): FinanceRejectionFailure | null {
  if (status === 400) return { kind: 'validation', field: field(body, 'field') }
  if (status === 401) return { kind: 'unauthenticated' }
  if (status === 403) return { kind: 'forbidden' }
  // The 404 is code-less on the wire (`finance_rejection_not_found` stays the store's internal code).
  if (status === 404) return { kind: 'not-found' }
  if (status === 415) return { kind: 'unsupported-media' }
  const code = field(body, 'code')
  if (code === null) return null
  if (status === 409) return CONFLICTS[code] ?? null
  if (status === 422) return code === 'finance_rejection_period_not_open' ? { kind: 'period-not-open' } : { kind: 'rule', code }
  return null
}

export async function sendFinanceRejectionProposal(
  companyId: string,
  snapshot: FinanceRejectionSnapshot,
): Promise<FinanceRejectionOutcome> {
  let response: Response
  try {
    response = await fetch(financeRejectionProposalUrl(snapshot.eventId), {
      method: 'POST',
      headers: {
        ...devHeaders(),
        'Content-Type': 'application/json',
        'X-Company-Id': companyId,
        'Idempotency-Key': snapshot.idempotencyKey,
      },
      body: JSON.stringify(snapshot.request),
    })
  } catch {
    // For a WRITE, no response is NOT "it did not happen": the caller keeps the snapshot.
    return { type: 'unknown', reason: navigator.onLine ? 'network' : 'offline' }
  }
  let parsed: unknown = null
  try {
    parsed = await response.json()
  } catch {
    parsed = null
  }
  if (response.status === 201) {
    const rejection = decodeFinanceRejection(parsed, companyId)
    if (
      rejection === null ||
      !sameGuid(rejection.eventId, snapshot.eventId) ||
      rejection.status !== 'Proposed' ||
      !sameGuid(rejection.proposalId, snapshot.request.proposalId) ||
      rejection.proposalStatus !== 'Pending' ||
      rejection.reviewReason !== null
    ) {
      return { type: 'unknown', reason: 'malformed' }
    }
    return {
      type: 'applied',
      rejection,
      replayed: (response.headers.get('Idempotency-Replayed') ?? '').trim().toLowerCase() === 'true',
    }
  }
  if (response.status >= 200 && response.status < 300) return { type: 'unknown', reason: 'unexpected-success' }
  if (response.status >= 500) return { type: 'unknown', reason: 'service' }
  const refused = classifyFinanceRejectionFailure(response.status, parsed)
  return refused === null ? { type: 'unknown', reason: 'malformed' } : { type: 'failed', failure: refused }
}

// ---------------------------------------------------------------------------------
// The one outstanding proposal of the screen (the `pendingPeriodCommands` pattern)
// ---------------------------------------------------------------------------------

/**
 * An unknown outcome may have been stored; its frozen snapshot (key AND proposal id) is the only safe way to find
 * out. It lives here, outside the component, keyed by session epoch, actor and company, until the server settles it:
 * a remount offers the same snapshot again and never a fresh key. Memory only; a reload ends it (the list then shows
 * whether the proposal took effect).
 */
const pending = new Map<string, FinanceRejectionSnapshot>()

export function pendingFinanceRejectionKey(sessionEpoch: number, userId: string | null, companyId: string | null): string | null {
  return userId === null || companyId === null ? null : JSON.stringify([sessionEpoch, userId, companyId, 'finance-rejection'])
}

export function recallPendingFinanceRejection(key: string | null): FinanceRejectionSnapshot | null {
  return key === null ? null : (pending.get(key) ?? null)
}

/** Reserved BEFORE the request leaves, so an unmount mid-flight cannot lose it. */
export function reservePendingFinanceRejection(key: string | null, snapshot: FinanceRejectionSnapshot): void {
  if (key !== null) pending.set(key, snapshot)
}

/** Releases exactly this snapshot, never a newer one holding the slot. */
export function releasePendingFinanceRejection(key: string | null, idempotencyKey: string): void {
  if (key !== null && pending.get(key)?.idempotencyKey === idempotencyKey) pending.delete(key)
}

/** Test isolation only. */
export function clearPendingFinanceRejections(): void {
  pending.clear()
}
