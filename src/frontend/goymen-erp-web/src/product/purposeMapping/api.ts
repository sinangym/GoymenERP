import type { ViewOutcome } from '../../shell/uiState'
import { PURPOSE_API_BASE } from '../purposeProfile/api'
import { MAPPING_PAGE_SIZE, decodeMappingPage, type MappingPage } from './contract'

const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const DEV_IDENTITY_ENABLED = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'

export async function fetchMappingPage(companyId: string, after: string | null, signal?: AbortSignal): Promise<ViewOutcome<MappingPage>> {
  const query = new URLSearchParams()
  if (after !== null) query.set('after', after)
  query.set('limit', String(MAPPING_PAGE_SIZE))
  let response: Response
  try {
    response = await fetch(`${PURPOSE_API_BASE}/product-purpose-profiles?${query.toString()}`, {
      headers: { ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}), 'X-Company-Id': companyId }, signal })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return { type: typeof navigator !== 'undefined' && !navigator.onLine ? 'offline' : 'network-error' }
  }
  if (response.status !== 200) {
    let body: unknown = null
    try { body = await response.json() } catch { /* No data envelope is released. */ }
    return { type: 'http', status: response.status, body }
  }
  try {
    const data = decodeMappingPage(await response.json(), companyId, after)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return { type: 'malformed' } }
}
