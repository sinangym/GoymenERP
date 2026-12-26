import { isPurchasingGuid, isPurchasingVersion } from './contract'
import type { OrderLineApprovalKind, OrderLineApprovalStep } from './orderLineApprovalContract'

export type OrderLineApprovalCommand =
  | { readonly type: 'classify'; readonly kind: 'Department' | 'Investment'; readonly departmentId: string | null }
  | {
    readonly type: 'decide'
    readonly kind: OrderLineApprovalKind
    readonly step: OrderLineApprovalStep
    readonly approved: boolean
    readonly reason: string | null
  }

/**
 * AG-031: the unresolved attempt on one order's lines, kept for an explicit resend of the same request (same Idempotency-Key, version
 * and body). One at a time per order: every command moves the order's version, so a second one could not succeed beside it.
 */
export interface PendingOrderLineApproval {
  readonly actorId: string
  readonly companyId: string
  readonly orderId: string
  readonly lineId: string
  readonly expectedVersion: string
  readonly idempotencyKey: string
  readonly command: OrderLineApprovalCommand
}

export const MAXIMUM_LINE_REASON_LENGTH = 4000

export function pendingOrderLineApprovalKey(sessionEpoch: number, actorId: string | null, companyId: string | null, orderId: string): string | null {
  return actorId === null || companyId === null || !isPurchasingGuid(orderId)
    ? null
    : `goymen.purchasing.order-line-approval.v1:${sessionEpoch}:${actorId}:${companyId}:${orderId}`
}

function command(value: unknown): value is OrderLineApprovalCommand {
  if (typeof value !== 'object' || value === null) return false
  const source = value as Record<string, unknown>
  if (source.type === 'classify') {
    return source.kind === 'Department' ? isPurchasingGuid(source.departmentId) : source.kind === 'Investment' && source.departmentId === null
  }
  return source.type === 'decide' && ['Stock', 'Department', 'Investment'].includes(source.kind as string) &&
    ['Owner', 'GeneralManager', 'SecondManager'].includes(source.step as string) &&
    (source.approved === true
      ? source.reason === null
      : source.approved === false && typeof source.reason === 'string' && source.reason.trim().length > 0 &&
        source.reason.length <= MAXIMUM_LINE_REASON_LENGTH)
}

function decode(value: unknown): PendingOrderLineApproval | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const candidate = value as Partial<PendingOrderLineApproval>
  return typeof candidate.actorId === 'string' && candidate.actorId.length > 0 && isPurchasingGuid(candidate.companyId) &&
    isPurchasingGuid(candidate.orderId) && isPurchasingGuid(candidate.lineId) && isPurchasingVersion(candidate.expectedVersion) &&
    isPurchasingGuid(candidate.idempotencyKey) && command(candidate.command)
    ? candidate as PendingOrderLineApproval
    : null
}

export function recallPendingOrderLineApproval(key: string | null): PendingOrderLineApproval | null {
  if (key === null) return null
  try {
    const raw = sessionStorage.getItem(key)
    return raw === null ? null : decode(JSON.parse(raw))
  } catch { return null }
}

export function reservePendingOrderLineApproval(key: string | null, attempt: PendingOrderLineApproval): void {
  if (key === null) return
  try { sessionStorage.setItem(key, JSON.stringify(attempt)) } catch { /* the attempt stays in component state */ }
}

export function releasePendingOrderLineApproval(key: string | null, idempotencyKey: string): void {
  if (key === null || recallPendingOrderLineApproval(key)?.idempotencyKey !== idempotencyKey) return
  try { sessionStorage.removeItem(key) } catch { /* no-op */ }
}
