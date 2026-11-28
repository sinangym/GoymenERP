import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, inventoryHeaders } from './api'
import { decodeInventoryLabelPhysicalV2, type InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'

export async function fetchInventoryLabelPhysicalV2(companyId: string, labelId: string, signal?: AbortSignal): Promise<ViewOutcome<InventoryLabelPhysicalV2>> {
  if (!/\/api\/v1\/?$/.test(API_BASE)) return { type: 'malformed' }
  const base = API_BASE.replace(/\/api\/v1\/?$/, '/api/v2')
  try {
    const response = await fetch(`${base}/inventory/labels/${encodeURIComponent(labelId)}/physical`, { headers: inventoryHeaders(companyId), cache: 'no-store', signal })
    let body: unknown
    try { body = await response.json() } catch { body = null }
    if (signal?.aborted) return { type: 'fence-stale' }
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const result = decodeInventoryLabelPhysicalV2(body, companyId, labelId)
    return result === null ? { type: 'malformed' } : { type: 'ok-single', data: result }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}
