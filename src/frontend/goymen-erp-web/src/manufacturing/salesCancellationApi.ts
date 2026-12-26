import { MANUFACTURING_BASE, devHeaders } from './api'
import type { ViewOutcome } from '../shell/uiState'

/** URT-D113: the plans whose sales order was cancelled and whose planner has not decided yet, oldest first. */
export interface UndecidedSalesCancellation {
  readonly planId: string; readonly orderId: string | null; readonly productionStarted: boolean
  readonly salesOrderId: string; readonly salesOrderLineId: string; readonly cancelledAtUtc: string
}
export interface UndecidedSalesCancellations { readonly items: readonly UndecidedSalesCancellation[]; readonly hasMore: boolean }

const GUID = /^(?!00000000-0000-0000-0000-000000000000)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const guid = (value: unknown): value is string => typeof value === 'string' && GUID.test(value)
const exact = (value: unknown, keys: readonly string[]): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) && Object.keys(value).length === keys.length
    && keys.every((key) => Object.hasOwn(value, key)) ? value as Record<string, unknown> : null

export function decodeUndecidedSalesCancellations(value: unknown): UndecidedSalesCancellations | null {
  const body = exact(value, ['items', 'hasMore'])
  if (body === null || typeof body.hasMore !== 'boolean' || !Array.isArray(body.items)) return null
  const seen = new Set<string>()
  for (const item of body.items) {
    const row = exact(item, ['planId', 'orderId', 'productionStarted', 'salesOrderId', 'salesOrderLineId', 'cancelledAtUtc'])
    if (row === null || !guid(row.planId) || !(row.orderId === null || guid(row.orderId)) || typeof row.productionStarted !== 'boolean'
      || (row.productionStarted && row.orderId === null) || !guid(row.salesOrderId) || !guid(row.salesOrderLineId)
      || typeof row.cancelledAtUtc !== 'string' || Number.isNaN(Date.parse(row.cancelledAtUtc)) || seen.has(row.planId.toLowerCase())) return null
    seen.add(row.planId.toLowerCase())
  }
  return body as unknown as UndecidedSalesCancellations
}

/** `GET /manufacturing/sales-cancellations/undecided`, of the company or of one plan, under the plan read's grant. */
export async function fetchUndecidedSalesCancellations(companyId: string, planId: string | null,
  signal?: AbortSignal): Promise<ViewOutcome<UndecidedSalesCancellations>> {
  let response: Response
  try {
    response = await fetch(`${MANUFACTURING_BASE}/sales-cancellations/undecided${planId === null ? '' : `?${new URLSearchParams({ planId })}`}`,
      { headers: { ...devHeaders(), 'X-Company-Id': companyId }, cache: 'no-store', signal })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
  }
  if (response.status !== 200) return { type: 'http', status: response.status, body }
  const read = decodeUndecidedSalesCancellations(body)
  return read === null || (planId !== null && read.items.some((item) => item.planId.toLowerCase() !== planId.toLowerCase()))
    ? { type: 'malformed' } : { type: 'ok-single', data: read }
}
