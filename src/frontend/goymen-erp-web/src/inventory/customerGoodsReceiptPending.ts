import { isReferenceId, isVersionString } from '../sales/wirePrimitives'
import { isCustomerArrivalRequest, isCustomerReceiptRequest, type CustomerArrivalRequest, type CustomerReceiptRequest } from './customerGoodsReceiptContract'
import type { ReverseReceiptLineRequest } from './customerGoodsReceiptApi'

/**
 * AG-042: an attempt whose answer was lost keeps its Idempotency-Key and exact payload in this tab, so the resend repeats
 * the same command. The key carries session, actor and company (and the line for an undo): another context never finds it.
 */
export interface PendingAttempt<T> {
  readonly idempotencyKey: string
  readonly payload: T
}

export function receiptPendingKey(sessionEpoch: number, actorId: string, companyId: string): string {
  return `goymen.inventory.customer-receipt.record.v1:${sessionEpoch}:${actorId}:${companyId}`
}

export function arrivalPendingKey(sessionEpoch: number, actorId: string, companyId: string): string {
  return `goymen.inventory.customer-arrival.record.v1:${sessionEpoch}:${actorId}:${companyId}`
}

export function undoPendingKey(sessionEpoch: number, actorId: string, companyId: string, lineId: string): string {
  return `goymen.inventory.customer-receipt.reverse.v1:${sessionEpoch}:${actorId}:${companyId}:${lineId}`
}

function isReverseRequest(value: unknown): value is ReverseReceiptLineRequest {
  if (typeof value !== 'object' || value === null || Object.keys(value).length !== 2) return false
  const source = value as Partial<ReverseReceiptLineRequest>
  return isVersionString(source.expectedLabelVersion) && typeof source.reason === 'string' && source.reason.length > 0
}

function recall<T>(key: string, valid: (value: unknown) => value is T): PendingAttempt<T> | null {
  try {
    const raw: unknown = JSON.parse(sessionStorage.getItem(key) ?? 'null')
    if (typeof raw !== 'object' || raw === null || Object.keys(raw).length !== 2) return null
    const attempt = raw as Partial<PendingAttempt<unknown>>
    return isReferenceId(attempt.idempotencyKey) && valid(attempt.payload)
      ? { idempotencyKey: attempt.idempotencyKey, payload: attempt.payload } : null
  } catch {
    return null
  }
}

export const recallReceipt = (key: string): PendingAttempt<CustomerReceiptRequest> | null => recall(key, isCustomerReceiptRequest)
export const recallArrival = (key: string): PendingAttempt<CustomerArrivalRequest> | null => recall(key, isCustomerArrivalRequest)
export const recallUndo = (key: string): PendingAttempt<ReverseReceiptLineRequest> | null => recall(key, isReverseRequest)

export function keepAttempt(key: string, attempt: PendingAttempt<unknown>): void {
  try { sessionStorage.setItem(key, JSON.stringify(attempt)) } catch { /* the mounted screen still holds the attempt */ }
}

export function dropAttempt(key: string): void {
  try { sessionStorage.removeItem(key) } catch { /* a definite answer needs no resend */ }
}
