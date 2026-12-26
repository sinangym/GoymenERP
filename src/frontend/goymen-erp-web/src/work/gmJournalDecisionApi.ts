/**
 * WRK-03 slice 3 transport for the two General Manager journal kinds in Onaylarım: the rows (the Work inbox items of the
 * kind), one row's preview and the row's decision. `X-Company-Id` is the committed shell company.
 *
 * The decision sends `Idempotency-Key`; an unknown outcome keeps the same key in the shared pending store
 * (`useScopedCommandAttempt`), so a resend can only replay the first attempt. A 200 is trusted only when the replay headers
 * agree with the body.
 */

import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, devHeaders } from '../finance/http'
import { replayHeadersAgree } from '../finance/wireShape'
import { readJson, type CommandOutcome } from '../settings/discountLimitApi'
import { fetchWorkInbox } from './workInboxApi'
import {
  decodeGmJournalDecisionResult,
  decodeGmJournalPreview,
  isGmJournalDecisionRequest,
  projectGmJournalPage,
  type GmJournalDecisionRequest,
  type GmJournalDecisionResult,
  type GmJournalKind,
  type GmJournalPreview,
} from './gmJournalDecisionContract'

const decisionPath = (kind: GmJournalKind, id: string) => `/work/decisions/${encodeURIComponent(kind)}/${encodeURIComponent(id)}`

/**
 * The rows of one kind, as the Onaylarım page wire (`{ companyId, items, nextCursor }`) for the page decoder to judge.
 * An unavailable source is the 503 state: no row is shown as current.
 */
export async function fetchGmJournalPageWire(kind: GmJournalKind, companyId: string, signal?: AbortSignal): Promise<ViewOutcome<unknown>> {
  const inbox = await fetchWorkInbox(companyId, signal)
  if (inbox.type !== 'ok-single') return inbox
  const page = projectGmJournalPage(inbox.data, kind)
  return page === 'unavailable' ? { type: 'http', status: 503, body: null } : { type: 'ok-single', data: page }
}

export function fetchGmJournalPreview(companyId: string, kind: GmJournalKind, id: string,
  signal?: AbortSignal): Promise<ViewOutcome<GmJournalPreview>> {
  return readJson(decisionPath(kind, id), companyId, (body) => decodeGmJournalPreview(body, companyId, kind, id), signal)
}

const problemCode = (body: unknown): string | null =>
  typeof body === 'object' && body !== null && !Array.isArray(body) && typeof (body as { code?: unknown }).code === 'string'
    ? (body as { code: string }).code : null

/** The owner's own reason behind a Work refusal (422); null when the server named none. */
const ownerCode = (body: unknown): string | null =>
  typeof body === 'object' && body !== null && !Array.isArray(body) && typeof (body as { ownerCode?: unknown }).ownerCode === 'string'
    ? (body as { ownerCode: string }).ownerCode : null

/** The decision. Refusals keep the server's status and problem code; anything else is an unknown outcome. */
export async function sendGmJournalDecision(companyId: string, kind: GmJournalKind, id: string, request: GmJournalDecisionRequest,
  key: string): Promise<CommandOutcome<GmJournalDecisionResult>> {
  if (!isGmJournalDecisionRequest(request)) return { type: 'unknown', reason: 'unexpected' }
  if (!navigator.onLine) return { type: 'unknown', reason: 'offline' }
  let response: Response
  try {
    response = await fetch(`${API_BASE}${decisionPath(kind, id)}`, {
      method: 'POST',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, 'Content-Type': 'application/json', 'Idempotency-Key': key },
      body: JSON.stringify(request),
    })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  const body: unknown = await response.json().catch(() => null)
  if (response.status === 200) {
    const result = decodeGmJournalDecisionResult(body, companyId, kind, id, request.approve)
    return result !== null && replayHeadersAgree(response.headers, result.replayed, result.originalCorrelationId)
      ? { type: 'applied', data: result, replayed: result.replayed }
      : { type: 'unknown', reason: 'unexpected' }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status)) {
    return { type: 'refused', status: response.status, code: ownerCode(body) ?? problemCode(body), companyId: null, groupCode: null,
      replayed: response.headers.get('Idempotency-Replayed') === 'true' }
  }
  return { type: 'unknown', reason: 'server' }
}
