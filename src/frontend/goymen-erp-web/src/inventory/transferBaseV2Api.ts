import { API_BASE, inventoryHeaders } from './api'
import type { ViewOutcome } from '../shell/uiState'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { decodeBaseTransfer, decodeBasePlanCandidates, isBasePlanRequest, type BaseTransfer, type BasePlanRequest } from './transferBaseV2Contract'
const base = /\/api\/v1\/?$/.test(API_BASE) ? API_BASE.replace(/\/api\/v1\/?$/, '/api/v2') : null
export async function readBaseTransferSource<T>(path: string, company: string, decode: (raw: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  if (base === null) return { type: 'malformed' }
  try {
    const response = await fetch(`${base}${path}`, { headers: inventoryHeaders(company), cache: 'no-store', signal })
    let raw: unknown = null; try { raw = await response.json() } catch { /* malformed response stays closed */ }
    if (signal?.aborted) return { type: 'fence-stale' }
    if (response.status !== 200) return { type: 'http', status: response.status, body: raw }
    const data = decode(raw); return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
export const fetchBaseTransfer = (company: string, id: string, signal?: AbortSignal) => readBaseTransferSource(`/inventory/transfers/${encodeURIComponent(id)}`, company, raw => decodeBaseTransfer(raw, company, id), signal)
export function fetchBasePlanCandidates(company: string, query: string | null, signal?: AbortSignal) {
  const parameters = new URLSearchParams({ limit: '25' }); if (query !== null) parameters.set('q', query)
  return readBaseTransferSource(`/inventory/transfer-plan-candidates?${parameters}`, company, raw => decodeBasePlanCandidates(raw, company, query), signal)
}
export async function sendBasePlan(company: string, payload: BasePlanRequest, key: string): Promise<CommandOutcome<BaseTransfer>> {
  if (base === null || !isBasePlanRequest(payload)) return { type: 'unknown', reason: 'unexpected' }
  try {
    const response = await fetch(`${base}/inventory/transfers`, { method: 'POST', headers: { ...inventoryHeaders(company), 'Content-Type': 'application/json', 'Idempotency-Key': key }, body: JSON.stringify(payload) })
    let raw: unknown = null; try { raw = await response.json() } catch { /* no fabricated success */ }
    const replayed = response.headers.get('Idempotency-Replayed') === 'true'
    if (response.status === 201 && !replayed || response.status === 200 && replayed && Boolean(response.headers.get('Idempotency-Original-Correlation-Id'))) {
      const data = decodeBaseTransfer(raw, company, payload.transferId)
      return data === null ? { type: 'unknown', reason: 'unexpected' } : { type: 'applied', data, replayed }
    }
    if (response.status >= 500) return { type: 'unknown', reason: 'server' }
    if (response.status < 400) return { type: 'unknown', reason: 'unexpected' }
    const code = typeof raw === 'object' && raw !== null && 'code' in raw && typeof raw.code === 'string' ? raw.code : null
    return { type: 'refused', status: response.status, code, companyId: null, groupCode: null, replayed }
  } catch { return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' } }
}
