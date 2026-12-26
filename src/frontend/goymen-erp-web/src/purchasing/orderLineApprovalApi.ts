import type { ViewOutcome } from '../shell/uiState'
import { PURCHASING_ORDERS_BASE, purchasingHeaders } from './api'
import { decodePurchaseOrderCommandResponse, type PurchaseOrderCommandResponse } from './contract'
import { decodeOrderLineApprovals, type OrderLineApprovals } from './orderLineApprovalContract'
import type { OrderLineApprovalCommand, PendingOrderLineApproval } from './pendingLineApprovalStore'

/** AG-031: what each line of the order waits for, under the order read. */
export async function fetchOrderLineApprovals(companyId: string, orderId: string, signal?: AbortSignal): Promise<ViewOutcome<OrderLineApprovals>> {
  try {
    const response = await fetch(`${PURCHASING_ORDERS_BASE}/${encodeURIComponent(orderId)}/line-approvals`, {
      headers: purchasingHeaders(companyId), signal,
    })
    let body: unknown = null
    try { body = await response.json() } catch { body = null }
    if (signal?.aborted) return { type: 'fence-stale' }
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const view = decodeOrderLineApprovals(body)
    return view === null || view.companyId !== companyId || view.orderId !== orderId ? { type: 'malformed' } : { type: 'ok-single', data: view }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

export type OrderLineApprovalOutcome =
  | { readonly type: 'applied'; readonly response: PurchaseOrderCommandResponse; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status' }

function codeOf(body: unknown): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const code = (body as Record<string, unknown>).code
  return typeof code === 'string' && code.length > 0 ? code : null
}

function request(command: OrderLineApprovalCommand, expectedVersion: string): { readonly path: string; readonly body: object } {
  return command.type === 'classify'
    ? { path: 'approval-kind', body: { expectedVersion, kind: command.kind, departmentId: command.departmentId } }
    : { path: 'decision', body: { expectedVersion, kind: command.kind, step: command.step, approved: command.approved, reason: command.reason } }
}

/**
 * Sends one attempt exactly as it was recorded: the preparer's choice of a line's kind, or one approval step of one line. `applied` is
 * a 200 of this order whose replay headers agree with its body; a definite refusal is `failed`; anything else is `unknown` and the
 * caller resends the same attempt (same Idempotency-Key, version and body).
 */
export async function sendOrderLineApproval(attempt: PendingOrderLineApproval): Promise<OrderLineApprovalOutcome> {
  const { path, body: payload } = request(attempt.command, attempt.expectedVersion)
  let response: Response
  try {
    response = await fetch(`${PURCHASING_ORDERS_BASE}/${encodeURIComponent(attempt.orderId)}/lines/${encodeURIComponent(attempt.lineId)}/${path}`, {
      method: 'POST',
      headers: { ...purchasingHeaders(attempt.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': attempt.idempotencyKey },
      body: JSON.stringify(payload),
    })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  let body: unknown = null
  try { body = await response.json() } catch { body = null }
  if (response.status === 200) {
    const decoded = decodePurchaseOrderCommandResponse(body)
    const replayHeader = response.headers.get('Idempotency-Replayed')
    const originalHeader = response.headers.get('Idempotency-Original-Correlation-Id')
    const replayHeadersMatch = decoded !== null && (decoded.isReplay
      ? replayHeader?.trim().toLowerCase() === 'true' && originalHeader === decoded.originalCorrelationId
      : replayHeader === null && originalHeader === null)
    return decoded === null || decoded.detail.order.companyId !== attempt.companyId || decoded.detail.order.id !== attempt.orderId || !replayHeadersMatch
      ? { type: 'unknown', reason: 'undecodable' }
      : { type: 'applied', response: decoded, replayed: decoded.isReplay }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status)) return { type: 'failed', status: response.status, code: codeOf(body) }
  return { type: 'unknown', reason: response.status >= 500 ? 'service-unavailable' : 'unexpected-status' }
}
