/**
 * AG-043 (FNS-D144/D157): reads and commands of the supplier advance workspace. A command answer is trusted only when its
 * replay headers agree with the body (`Idempotency-Replayed` ⇔ `replayed`, same original correlation) and the returned
 * resource is the one the command named; anything else is `unknown`, and the caller retries with the SAME key.
 */
import type { ViewOutcome } from '../shell/uiState'
import { decodeSupplierAdvanceCommandResult, decodeSupplierAdvancePendingPage, type SupplierAdvanceCommandResult,
  type SupplierAdvanceOffset } from './supplierAdvanceContract'
import { API_BASE, devHeaders } from './http'

const base = `${API_BASE}/finance/supplier-advances`

export type SupplierAdvanceAttempt =
  | { readonly operation: 'link'; readonly key: string
      readonly request: { readonly paymentId: string; readonly purchaseOrderId: string } }
  | { readonly operation: 'approve'; readonly key: string; readonly proposalId: string
      readonly request: { readonly expectedVersion: string; readonly amount: string | null } }
  | { readonly operation: 'reject'; readonly key: string; readonly proposalId: string
      readonly request: { readonly expectedVersion: string; readonly reason: string } }

export type SupplierAdvanceCommandOutcome =
  | { readonly type: 'applied'; readonly result: SupplierAdvanceCommandResult; readonly replay: boolean }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown' }

export async function fetchSupplierAdvancePending(company: string, signal?: AbortSignal): Promise<ViewOutcome<readonly SupplierAdvanceOffset[]>> {
  try {
    const response = await fetch(`${base}/offsets/pending`, { headers: { ...devHeaders(), 'X-Company-Id': company }, cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeSupplierAdvancePendingPage(body, company)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}

function route(attempt: SupplierAdvanceAttempt): string {
  switch (attempt.operation) {
    case 'link': return ''
    case 'approve': return `/offsets/${encodeURIComponent(attempt.proposalId)}/approval`
    case 'reject': return `/offsets/${encodeURIComponent(attempt.proposalId)}/rejection`
  }
}

/** Null fields are left out of the body, as the server's contract writes them. */
function body(attempt: SupplierAdvanceAttempt): Record<string, string> {
  return Object.fromEntries(Object.entries(attempt.request).filter(([, value]) => value !== null)) as Record<string, string>
}

const same = (left: string | undefined, right: string) => left !== undefined && left.toLowerCase() === right.toLowerCase()

/** The resource a success must carry, and that it is the one this attempt named. */
function names(attempt: SupplierAdvanceAttempt, result: SupplierAdvanceCommandResult): boolean {
  switch (attempt.operation) {
    case 'link': return result.offset === null && same(result.link?.paymentId, attempt.request.paymentId)
      && same(result.link?.purchaseOrderId, attempt.request.purchaseOrderId)
    case 'approve': return result.link === null && same(result.offset?.id, attempt.proposalId) && result.offset?.status === 'Approved'
    case 'reject': return result.link === null && same(result.offset?.id, attempt.proposalId) && result.offset?.status === 'Rejected'
  }
}

export async function sendSupplierAdvance(company: string, attempt: SupplierAdvanceAttempt): Promise<SupplierAdvanceCommandOutcome> {
  let response: Response
  try {
    response = await fetch(base + route(attempt), {
      method: 'POST', cache: 'no-store', body: JSON.stringify(body(attempt)),
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key },
    })
  } catch { return { type: 'unknown' } }
  const payload: unknown = await response.json().catch(() => null)
  if ([400, 401, 403, 404, 415].includes(response.status)) return { type: 'refused', status: response.status, code: null }
  if (response.status !== 200 && response.status !== 409 && response.status !== 422) return { type: 'unknown' }
  const result = decodeSupplierAdvanceCommandResult(payload, company)
  if (result === null) return { type: 'unknown' }
  const replayed = response.headers.get('Idempotency-Replayed') === 'true'
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (replayed !== result.replayed || replayed && original !== result.correlationId) return { type: 'unknown' }
  if (response.status === 200)
    return result.outcome === 'Succeeded' && names(attempt, result) ? { type: 'applied', result, replay: replayed } : { type: 'unknown' }
  const expected = response.status === 422 ? ['ValidationFailed'] : ['VersionConflict', 'IdempotencyConflict']
  return expected.includes(result.outcome) && (result.code !== null || result.outcome === 'IdempotencyConflict')
    ? { type: 'refused', status: response.status, code: result.code } : { type: 'unknown' }
}
