/**
 * FNS-D310 transport — the late ledger day of opening lines (`/api/v1/finance/opening-late-ledger-days`).
 *
 * | Call | Route | Permission |
 * |---|---|---|
 * | `fetchOpeningLateLedger` | `GET …/{batchKind}/{batchId}` (`/review` for an approver) | propose (approve) |
 * | `fetchOpeningLateLedgerQueue` | `GET …/waiting-batches` | `finance.opening-balances.propose` |
 * | `proposeOpeningLateLedger` | `POST …` with `Idempotency-Key` (200) | `finance.opening-balances.propose` |
 * | `decideOpeningLateLedger` | `POST …/{decisionId}/decision` with `Idempotency-Key` (200) | `finance.opening-balances.approve` |
 *
 * An unknown command outcome keeps its key: it is reserved with `claimOpenItemOpeningKey` before the request leaves.
 */

import type { ViewOutcome } from '../shell/uiState'
import {
  decodeOpeningLateLedgerDecision,
  decodeOpeningLateLedgerQueue,
  decodeOpeningLateLedgerView,
  type OpeningLateLedgerBatchKind,
  type OpeningLateLedgerDecision,
  type OpeningLateLedgerQueue,
  type OpeningLateLedgerView,
} from './OpeningLateLedgerContract'
import type { OpenItemOpeningKeyBinding } from './OpenItemOpeningBatchHttp'
import { API_BASE, devHeaders } from './http'

export const OPENING_LATE_LEDGER_PATH = `${API_BASE}/finance/opening-late-ledger-days`

export interface OpeningLateLedgerProposal {
  readonly batchKind: OpeningLateLedgerBatchKind
  readonly batchId: string
  readonly expectedBatchVersion: number
  readonly contentSha256: string
  readonly lineNumber: number
  readonly ledgerOn: string
  readonly reason: string
  readonly notInOpening: boolean
}

export interface OpeningLateLedgerAnswer {
  readonly approve: boolean
  readonly expectedVersion: number
  readonly reason: string | null
}

export type OpeningLateLedgerUnknownReason = 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type OpeningLateLedgerOutcome =
  | { readonly type: 'applied'; readonly decision: OpeningLateLedgerDecision; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: OpeningLateLedgerUnknownReason }

/** `null` while the server gave no session binding: the key then lives in the component's state only. */
export function openingLateLedgerKeyStoreKey(binding: OpenItemOpeningKeyBinding, action: 'propose' | 'decide', id: string): string | null {
  return binding.sessionBinding === null || binding.sessionBinding.length === 0 ? null
    : `goymen.finance.opening-late-ledger.${action}.v1:${binding.sessionBinding}:${binding.actorId}:${binding.companyId}:${id.toLowerCase()}`
}

function headers(companyId: string, idempotencyKey?: string): Record<string, string> {
  return {
    ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json',
    ...(idempotencyKey === undefined ? {} : { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey }),
  }
}

async function bodyOf(response: Response): Promise<unknown> {
  try { return await response.json() } catch { return null }
}

function problemCode(body: unknown): string | null {
  const code = typeof body === 'object' && body !== null ? (body as Record<string, unknown>).code : null
  return typeof code === 'string' && code.length > 0 ? code : null
}

async function command(url: string, companyId: string, key: string, payload: unknown,
  accepts: (decision: OpeningLateLedgerDecision) => boolean): Promise<OpeningLateLedgerOutcome> {
  if (!navigator.onLine) return { type: 'unknown', reason: 'offline' }
  let response: Response
  try {
    response = await fetch(url, { method: 'POST', cache: 'no-store', headers: headers(companyId, key), body: JSON.stringify(payload) })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  const body = await bodyOf(response)
  if (response.status === 200) {
    const decision = decodeOpeningLateLedgerDecision(body)
    const replay = response.headers.get('Idempotency-Replayed')
    const original = response.headers.get('Idempotency-Original-Correlation-Id')
    const replayed = replay?.trim().toLowerCase() === 'true'
    // Both replay headers, or neither.
    const headersMatch = replayed ? original !== null && original.trim().length > 0 : replay === null && original === null
    return decision === null || !headersMatch || !accepts(decision)
      ? { type: 'unknown', reason: 'undecodable' } : { type: 'applied', decision, replayed }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status))
    return { type: 'failed', status: response.status, code: problemCode(body) }
  return { type: 'unknown', reason: response.status >= 500 ? 'service-unavailable' : 'unexpected-status' }
}

export function proposeOpeningLateLedger(companyId: string, proposal: OpeningLateLedgerProposal, key: string):
  Promise<OpeningLateLedgerOutcome> {
  // A replay answers the proposal as it stands now, possibly already decided.
  return command(OPENING_LATE_LEDGER_PATH, companyId, key, proposal, (decision) =>
    decision.batchKind === proposal.batchKind && decision.batchId.toLowerCase() === proposal.batchId.toLowerCase() &&
    decision.ledgerOn === proposal.ledgerOn && decision.contentSha256 === proposal.contentSha256 &&
    decision.lineNumber === proposal.lineNumber)
}

export function decideOpeningLateLedger(companyId: string, decisionId: string, answer: OpeningLateLedgerAnswer, key: string):
  Promise<OpeningLateLedgerOutcome> {
  return command(`${OPENING_LATE_LEDGER_PATH}/${encodeURIComponent(decisionId)}/decision`, companyId, key, answer, (decision) =>
    decision.id.toLowerCase() === decisionId.toLowerCase() && decision.status === (answer.approve ? 'Approved' : 'Rejected'))
}

/** The batch's decisions, waiting lines and last day; an approver without the propose permission reads the review route. */
export async function fetchOpeningLateLedger(companyId: string, batchKind: OpeningLateLedgerBatchKind, batchId: string,
  forDecision: boolean, signal?: AbortSignal): Promise<ViewOutcome<OpeningLateLedgerView>> {
  return read(`${OPENING_LATE_LEDGER_PATH}/${batchKind}/${encodeURIComponent(batchId)}${forDecision ? '/review' : ''}`, companyId, (body) => {
    const view = decodeOpeningLateLedgerView(body)
    return view === null || view.batchKind !== batchKind || view.batchId.toLowerCase() !== batchId.toLowerCase() ? null : view
  }, signal)
}

/** The approved batches of both kinds with a waiting line, whoever prepared them. */
export async function fetchOpeningLateLedgerQueue(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningLateLedgerQueue>> {
  return read(`${OPENING_LATE_LEDGER_PATH}/waiting-batches`, companyId, decodeOpeningLateLedgerQueue, signal)
}

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  if (!navigator.onLine) return { type: 'offline' }
  try {
    const response = await fetch(url, { headers: headers(companyId), cache: 'no-store', signal })
    const body = await bodyOf(response)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decode(body)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}
