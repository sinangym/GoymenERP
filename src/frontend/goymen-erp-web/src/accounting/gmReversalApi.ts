/**
 * S26b transport: the reversal proposals awaiting the General Manager and the two decisions on one of them.
 *
 * The decisions follow the Accounting write pattern (ADR-011): the caller freezes ONE snapshot (decision, proposal,
 * expected version, reason, `Idempotency-Key`); this module never mints, rotates or retries a key.
 *  - `applied` — exactly 200 with a decodable view of THIS proposal showing THIS decision;
 *  - `failed`  — a definite refusal the contract describes (the decision took no effect);
 *  - `unknown` — no answer, a 5xx, an undescribed code or an undecodable success: it MAY have applied, so the
 *                screen keeps the snapshot and offers only "send the same again".
 *
 * sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor.
 */

import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders, read } from './api'
import { decodeGmDecision, decodeGmReversalList, type GmDecision, type GmReversalList } from './gmReversalContract'
import type { JournalReversalProposal } from './journalReversalContract'

export const GM_REVERSAL_PROPOSALS = `${ACCOUNTING_BASE}/journal-reversal-proposals`
export const GM_AWAITING_URL = `${GM_REVERSAL_PROPOSALS}/awaiting-general-manager`

export const gmDecisionUrl = (proposalId: string, decision: GmDecision) =>
  `${GM_REVERSAL_PROPOSALS}/${encodeURIComponent(proposalId)}/${decision === 'approve' ? 'general-manager-approval' : 'general-manager-rejection'}`

export interface GmDecisionSnapshot {
  readonly decision: GmDecision
  readonly proposalId: string
  readonly expectedVersion: number
  /** The rejection reason as sent (trimmed); null for an approval. */
  readonly reason: string | null
  /** Whether the proposal answers a Finance rejection (decides the words after a rejection). */
  readonly financeRejection: boolean
  readonly idempotencyKey: string
}

export type GmDecisionFailure =
  | { readonly kind: 'validation'; readonly field: string | null }
  | { readonly kind: 'unauthenticated' }
  /** 403 — a command refusal (four-eyes rule or no grant); the list read stays open. */
  | { readonly kind: 'forbidden' }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'version-conflict' }
  | { readonly kind: 'not-awaiting' }
  | { readonly kind: 'awaiting' }
  | { readonly kind: 'concurrent-change' }
  | { readonly kind: 'idempotency-conflict' }
  | { readonly kind: 'rule'; readonly code: string }
  | { readonly kind: 'unsupported-media' }

export type GmDecisionUnknownReason = 'offline' | 'network' | 'service' | 'malformed' | 'unexpected-success'

export type GmDecisionOutcome =
  | { readonly type: 'applied'; readonly proposal: JournalReversalProposal; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly failure: GmDecisionFailure }
  | { readonly type: 'unknown'; readonly reason: GmDecisionUnknownReason }

/** `GET …/awaiting-general-manager` — exact 200, decoded for the bound company. */
export function fetchGmReversals(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<GmReversalList>> {
  return read(GM_AWAITING_URL, companyId, (body) => decodeGmReversalList(body, companyId), signal)
}

function field(body: unknown, key: string): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const value = (body as Record<string, unknown>)[key]
  return typeof value === 'string' && value.length > 0 ? value : null
}

const CONFLICTS: Readonly<Record<string, GmDecisionFailure>> = {
  accounting_version_conflict: { kind: 'version-conflict' },
  accounting_journal_reversal_version_conflict: { kind: 'version-conflict' },
  accounting_journal_reversal_not_awaiting_general_manager: { kind: 'not-awaiting' },
  accounting_journal_reversal_awaiting_general_manager: { kind: 'awaiting' },
  accounting_concurrent_change: { kind: 'concurrent-change' },
  idempotency_conflict: { kind: 'idempotency-conflict' },
}

const VALIDATION_CODES: ReadonlySet<string> = new Set(['accounting_request_invalid', 'request_invalid'])

export function classifyGmDecisionFailure(status: number, body: unknown): GmDecisionFailure | null {
  if (status === 400) return { kind: 'validation', field: field(body, 'field') }
  if (status === 401) return { kind: 'unauthenticated' }
  if (status === 403) return { kind: 'forbidden' }
  if (status === 404) return { kind: 'not-found' }
  if (status === 415) return { kind: 'unsupported-media' }
  const code = field(body, 'code')
  if (status === 422) {
    // A field-bound 422 is the request's own shape (e.g. the reason); any other coded 422 is a rule the server named.
    const named = field(body, 'field')
    if (named !== null || (code !== null && VALIDATION_CODES.has(code))) return { kind: 'validation', field: named }
    return code === null ? null : { kind: 'rule', code }
  }
  if (code === null) return null
  if (status === 409) return CONFLICTS[code] ?? null
  return null
}

export async function sendGmDecision(companyId: string, snapshot: GmDecisionSnapshot): Promise<GmDecisionOutcome> {
  const body =
    snapshot.decision === 'approve'
      ? { expectedVersion: snapshot.expectedVersion }
      : { expectedVersion: snapshot.expectedVersion, reason: snapshot.reason }
  let response: Response
  try {
    response = await fetch(gmDecisionUrl(snapshot.proposalId, snapshot.decision), {
      method: 'POST',
      headers: {
        ...devHeaders(),
        'Content-Type': 'application/json',
        'X-Company-Id': companyId,
        'Idempotency-Key': snapshot.idempotencyKey,
      },
      body: JSON.stringify(body),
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
  if (response.status === 200) {
    const proposal = decodeGmDecision(parsed, companyId, snapshot)
    if (proposal === null) return { type: 'unknown', reason: 'malformed' }
    const replayed = (response.headers.get('Idempotency-Replayed') ?? '').trim().toLowerCase() === 'true'
    // A replay names the request it repeats; a replay flag without that name is not a trustworthy answer.
    if (replayed && (response.headers.get('Idempotency-Original-Correlation-Id') ?? '').trim() === '') {
      return { type: 'unknown', reason: 'malformed' }
    }
    return { type: 'applied', proposal, replayed }
  }
  if (response.status >= 200 && response.status < 300) return { type: 'unknown', reason: 'unexpected-success' }
  // 503: the General Manager rule was unreadable; not recorded, so the same snapshot is the safe retry.
  if (response.status >= 500) return { type: 'unknown', reason: 'service' }
  const refused = classifyGmDecisionFailure(response.status, parsed)
  return refused === null ? { type: 'unknown', reason: 'malformed' } : { type: 'failed', failure: refused }
}

// ---------------------------------------------------------------------------------
// The one outstanding decision of the screen (the S9a / `pendingPeriodCommands` pattern)
// ---------------------------------------------------------------------------------

/**
 * An unknown outcome may have been stored; its frozen snapshot is the only safe way to find out. It lives here,
 * outside the component, keyed by session epoch, actor and company, until the server settles it: a remount offers
 * the same snapshot again and never a fresh key. Memory only; a reload ends it (the list then shows the outcome).
 */
const pending = new Map<string, GmDecisionSnapshot>()

export function pendingGmDecisionKey(sessionEpoch: number, userId: string | null, companyId: string | null): string | null {
  return userId === null || companyId === null ? null : JSON.stringify([sessionEpoch, userId, companyId, 'gm-reversal-decision'])
}

export function recallPendingGmDecision(key: string | null): GmDecisionSnapshot | null {
  return key === null ? null : (pending.get(key) ?? null)
}

/** Reserved BEFORE the request leaves, so an unmount mid-flight cannot lose it. */
export function reservePendingGmDecision(key: string | null, snapshot: GmDecisionSnapshot): void {
  if (key !== null) pending.set(key, snapshot)
}

/** Releases exactly this snapshot, never a newer one holding the slot. */
export function releasePendingGmDecision(key: string | null, idempotencyKey: string): void {
  if (key !== null && pending.get(key)?.idempotencyKey === idempotencyKey) pending.delete(key)
}

/** Test isolation only. */
export function clearPendingGmDecisions(): void {
  pending.clear()
}
