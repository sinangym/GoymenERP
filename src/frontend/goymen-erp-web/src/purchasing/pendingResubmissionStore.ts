/**
 * KLN-D130: the unresolved resubmission attempt of one rejected order, kept for an explicit same-payload resend (the same
 * Idempotency-Key and expected version). Bound to the session epoch, actor, company and order; a snapshot that does not
 * decode is ignored (fail-closed: a fresh attempt starts with a fresh key).
 */
export interface PendingOrderResubmission {
  readonly actorId: string
  readonly companyId: string
  readonly orderId: string
  readonly expectedVersion: string
  readonly idempotencyKey: string
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const VERSION = /^[1-9]\d*$/

export function pendingOrderResubmissionKey(
  sessionEpoch: number,
  actorId: string | null,
  companyId: string | null,
  orderId: string,
): string | null {
  return actorId === null || companyId === null || !UUID.test(orderId)
    ? null
    : `goymen.purchasing.order-resubmission.v1:${sessionEpoch}:${actorId}:${companyId}:${orderId}`
}

function decode(value: unknown): PendingOrderResubmission | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const candidate = value as Partial<PendingOrderResubmission>
  return typeof candidate.actorId === 'string' && candidate.actorId.length > 0 &&
    typeof candidate.companyId === 'string' && UUID.test(candidate.companyId) &&
    typeof candidate.orderId === 'string' && UUID.test(candidate.orderId) &&
    typeof candidate.expectedVersion === 'string' && VERSION.test(candidate.expectedVersion) &&
    typeof candidate.idempotencyKey === 'string' && UUID.test(candidate.idempotencyKey)
    ? candidate as PendingOrderResubmission
    : null
}

export function recallPendingOrderResubmission(key: string | null): PendingOrderResubmission | null {
  if (key === null) return null
  let raw: string | null
  try { raw = sessionStorage.getItem(key) } catch { return null }
  if (raw === null) return null
  try { return decode(JSON.parse(raw)) } catch { return null }
}

export function reservePendingOrderResubmission(key: string | null, snapshot: PendingOrderResubmission): void {
  if (key === null) return
  try { sessionStorage.setItem(key, JSON.stringify(snapshot)) } catch { /* fail closed in component state */ }
}

export function releasePendingOrderResubmission(key: string | null, idempotencyKey: string): void {
  if (key === null) return
  if (recallPendingOrderResubmission(key)?.idempotencyKey !== idempotencyKey) return
  try { sessionStorage.removeItem(key) } catch { /* no-op */ }
}
