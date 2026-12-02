import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, inventoryHeaders } from './api'
import {
  decodeAllocationChangeView,
  decodeLabelAllocation,
  decodeLabelAllocations,
  describesChange,
  describesRelease,
  type AllocationChangeRequest,
  type AllocationChangeView,
  type AllocationReleaseRequest,
  type LabelAllocation,
  type LabelAllocations,
} from './allocationChangeContract'

export function inventoryLabelAllocationsPath(labelId: string): string {
  return `${API_BASE}/inventory/labels/${encodeURIComponent(labelId)}/physical-allocations`
}

export function inventoryAllocationChangePath(allocationId: string): string {
  return `${API_BASE}/inventory/physical-allocations/${encodeURIComponent(allocationId)}/change`
}

export function inventoryAllocationReleasePath(allocationId: string): string {
  return `${API_BASE}/inventory/physical-allocations/${encodeURIComponent(allocationId)}/release`
}

export type AllocationCommandOutcome<T> =
  | { readonly type: 'applied'; readonly response: T; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status' }
export type AllocationChangeOutcome = AllocationCommandOutcome<AllocationChangeView>

async function bodyOf(response: Response): Promise<unknown> {
  try { return await response.json() } catch { return null }
}

function problemCode(body: unknown): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const code = (body as Record<string, unknown>).code
  return typeof code === 'string' && code.length > 0 ? code : null
}

/**
 * One change attempt. 200 is the change (the first answer carries no replay headers; the same key and content again
 * carries `Idempotency-Replayed: true` + the original correlation). An answer that does not describe exactly this
 * change, any 5xx and any transport failure is UNKNOWN: the caller resends with the same key and payload — never a
 * new key — or abandons and re-reads the label.
 */
export async function sendAllocationCommand<T>(
  path: string, request: unknown, context: { readonly companyId: string; readonly idempotencyKey: string },
  decode: (body: unknown) => T | null, describes: (view: T) => boolean, freshStatus = 200,
): Promise<AllocationCommandOutcome<T>> {
  let response: Response
  try {
    response = await fetch(path, {
      method: 'POST',
      headers: {
        ...inventoryHeaders(context.companyId),
        'Content-Type': 'application/json',
        'Idempotency-Key': context.idempotencyKey,
      },
      body: JSON.stringify(request),
    })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  const body = await bodyOf(response)
  if (response.status === 200 || response.status === freshStatus) {
    const decoded = decode(body)
    const replayHeader = response.headers.get('Idempotency-Replayed')
    const originalHeader = response.headers.get('Idempotency-Original-Correlation-Id')
    const replayed = replayHeader?.trim().toLowerCase() === 'true'
    const headersMatch = replayed
      ? response.status === 200 && typeof originalHeader === 'string' && originalHeader.length > 0
      : response.status === freshStatus && replayHeader === null && originalHeader === null
    return decoded === null || !headersMatch || !describes(decoded)
      ? { type: 'unknown', reason: 'undecodable' }
      : { type: 'applied', response: decoded, replayed }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status)) {
    return { type: 'failed', status: response.status, code: problemCode(body) }
  }
  return response.status >= 500
    ? { type: 'unknown', reason: 'service-unavailable' }
    : { type: 'unknown', reason: 'unexpected-status' }
}

export function changeAllocation(allocationId: string, request: AllocationChangeRequest,
  context: { readonly companyId: string; readonly idempotencyKey: string }): Promise<AllocationChangeOutcome> {
  return sendAllocationCommand(inventoryAllocationChangePath(allocationId), request, context, decodeAllocationChangeView,
    view => describesChange(view, allocationId, request, context.companyId))
}

export type AllocationReleaseOutcome = AllocationCommandOutcome<LabelAllocation>

/**
 * One release attempt on the EXISTING Inventory command. 200 is the released allocation (the same key and content
 * again answers the recorded release with `Idempotency-Replayed: true` + the original correlation). An answer that
 * is not this allocation Released, any 5xx and any transport failure is UNKNOWN: resend with the same key and body.
 */
export function releaseAllocation(allocationId: string, request: AllocationReleaseRequest,
  context: { readonly companyId: string; readonly idempotencyKey: string }): Promise<AllocationReleaseOutcome> {
  return sendAllocationCommand(inventoryAllocationReleasePath(allocationId), request, context, decodeLabelAllocation,
    view => describesRelease(view, allocationId, context.companyId))
}

export async function fetchLabelAllocations(
  companyId: string,
  labelId: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<LabelAllocations>> {
  try {
    const response = await fetch(inventoryLabelAllocationsPath(labelId), {
      headers: inventoryHeaders(companyId), cache: 'no-store', signal,
    })
    const body = await bodyOf(response)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const decoded = decodeLabelAllocations(body)
    return decoded === null || decoded.labelId.toLowerCase() !== labelId.toLowerCase() ||
      decoded.items.some((item) => item.allocation.companyId.toLowerCase() !== companyId.toLowerCase())
      ? { type: 'malformed' }
      : { type: 'ok-single', data: decoded }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}
