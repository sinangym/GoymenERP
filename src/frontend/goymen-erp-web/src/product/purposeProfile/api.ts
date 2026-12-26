import type { ViewOutcome } from '../../shell/uiState'
import { decodePurposeMutation, decodePurposeView, type DecideRequest, type PurposeMutation, type PurposeView, type ProposeRequest } from './contract'

export const PURPOSE_API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1'
const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const DEV_IDENTITY_ENABLED = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'
const path = (productId: string) => `${PURPOSE_API_BASE}/product-purpose-profiles/${encodeURIComponent(productId)}`
const headers = (companyId: string): Record<string, string> => ({
  ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}), 'X-Company-Id': companyId,
})

export async function fetchPurpose(companyId: string, productId: string, signal?: AbortSignal): Promise<ViewOutcome<PurposeView>> {
  let response: Response
  try { response = await fetch(path(productId), { headers: headers(companyId), signal }) }
  catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return { type: typeof navigator !== 'undefined' && !navigator.onLine ? 'offline' : 'network-error' }
  }
  if (response.status !== 200) {
    let body: unknown = null
    try { body = await response.json() } catch { /* No data envelope is released. */ }
    return { type: 'http', status: response.status, body }
  }
  try {
    const data = decodePurposeView(await response.json(), companyId, productId)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return { type: 'malformed' } }
}

export type PurposeCommandOutcome =
  | { readonly type: 'applied'; readonly data: PurposeMutation }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null; readonly terminalReplay: boolean }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'malformed-response' }

/** Refusals the server stores as terminal answers of the same key (a replay settles an earlier lost outcome). */
const TERMINAL_REFUSALS: Readonly<Record<number, readonly string[]>> = {
  404: ['product_purpose_profile_product_not_found', 'product_purpose_profile_proposal_not_found'],
  409: ['product_purpose_profile_version_conflict', 'product_purpose_profile_pending_exists', 'product_purpose_profile_already_decided',
    'product_purpose_profile_self_decision', 'product_purpose_profile_card_is_draft'],
  422: ['product_purpose_profile_role_derived', 'product_purpose_profile_work_centers_not_supported'],
}

async function send(url: string, success: number, companyId: string, productId: string, body: ProposeRequest | DecideRequest,
  key: string): Promise<PurposeCommandOutcome> {
  let response: Response
  try {
    response = await fetch(url, { method: 'POST', headers: { ...headers(companyId), 'Content-Type': 'application/json', 'Idempotency-Key': key },
      body: JSON.stringify(body) })
  } catch { return { type: 'unknown', reason: typeof navigator !== 'undefined' && !navigator.onLine ? 'offline' : 'network-error' } }
  if (response.status === success) {
    try {
      const data = decodePurposeMutation(await response.json(), companyId, productId)
      const replay = response.headers.get('Idempotency-Replayed')
      const original = response.headers.get('Idempotency-Original-Correlation-Id')
      return data === null || !(data.isReplay ? replay === 'true' && original === data.originalCorrelationId : replay === null && original === null)
        ? { type: 'unknown', reason: 'malformed-response' } : { type: 'applied', data }
    } catch { return { type: 'unknown', reason: 'malformed-response' } }
  }
  if (response.status >= 500 || response.status < 400) return { type: 'unknown', reason: response.status >= 500 ? 'service-unavailable' : 'malformed-response' }
  let problem: unknown = null
  try { problem = await response.json() } catch { /* A later plain refusal cannot settle an earlier lost outcome. */ }
  const code = typeof problem === 'object' && problem !== null && 'code' in problem && typeof problem.code === 'string' ? problem.code : null
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  const terminalReplay = code !== null && (TERMINAL_REFUSALS[response.status] ?? []).includes(code)
    && response.headers.get('Idempotency-Replayed') === 'true' && original !== null && original.trim() !== '' && original.length <= 128
  return { type: 'refused', status: response.status, code, terminalReplay }
}

/** These transports never mint or rotate a key. An undecodable success may have committed. */
export function proposePurpose(companyId: string, productId: string, request: ProposeRequest, key: string) {
  return send(`${path(productId)}/proposals`, 201, companyId, productId, request, key)
}
export function decidePurpose(companyId: string, productId: string, proposalId: string, request: DecideRequest, key: string) {
  return send(`${path(productId)}/proposals/${encodeURIComponent(proposalId)}/decision`, 200, companyId, productId, request, key)
}
