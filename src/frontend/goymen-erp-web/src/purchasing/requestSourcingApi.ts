/** AG-010 transport: the request's own read headers; 200 + a decodable sourcing of THIS request, or the classified outcome. */

import type { ViewOutcome } from '../shell/uiState'
import { PURCHASING_REQUESTS_BASE, purchasingHeaders } from './api'
import { decodeRequestSourcing, type RequestSourcing } from './requestSourcingContract'

export async function fetchRequestSourcing(companyId: string, requestId: string, signal?: AbortSignal): Promise<ViewOutcome<RequestSourcing>> {
  try {
    const response = await fetch(`${PURCHASING_REQUESTS_BASE}/${encodeURIComponent(requestId)}/sourcing`, {
      headers: purchasingHeaders(companyId), signal,
    })
    let body: unknown = null
    try { body = await response.json() } catch { body = null }
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeRequestSourcing(body, requestId)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}
