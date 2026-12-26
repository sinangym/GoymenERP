import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

export interface ProductionCostOrder {
  readonly orderId: string; readonly lastDay: string; readonly issuedKg: string; readonly customerKg: string
  readonly material: string; readonly closed: string; readonly leftInProgress: string; readonly roundingDifference: string
  readonly reasons: readonly string[]
}
export interface ProductionCostOverview {
  readonly companyId: string; readonly workInProgress: string; readonly leftInOrders: string; readonly semiFinished: string
  readonly hasUnknownCost: boolean; readonly orders: readonly ProductionCostOrder[]; readonly hasMoreOrders: boolean
}

const rec = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const guid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
const money = (value: unknown) => typeof value === 'string' && /^-?(0|[1-9][0-9]*)\.[0-9]{2}$/.test(value)
const kilos = (value: unknown) => typeof value === 'string' && /^-?(0|[1-9][0-9]*)(\.[0-9]{1,3})?$/.test(value)
// OpenAPI: AccountingProductionCostOverviewV1, AccountingProductionCostOrderV1.
const KEYS = ['companyId', 'workInProgress', 'leftInOrders', 'semiFinished', 'hasUnknownCost', 'orders', 'hasMoreOrders'] as const
const ORDER_KEYS = ['orderId', 'lastDay', 'issuedKg', 'customerKg', 'material', 'closed', 'leftInProgress', 'roundingDifference', 'reasons'] as const

const isOrder = (value: unknown) => rec(value) && exactKeys(value, ORDER_KEYS) && guid(value.orderId) && typeof value.lastDay === 'string' && isDateOnly(value.lastDay)
  && kilos(value.issuedKg) && kilos(value.customerKg) && [value.material, value.closed, value.leftInProgress, value.roundingDifference].every(money)
  && Array.isArray(value.reasons) && value.reasons.every(reason => typeof reason === 'string' && reason !== '') && new Set(value.reasons).size === value.reasons.length

export function decodeProductionCosts(body: unknown, company: string): ProductionCostOverview | null {
  if (!rec(body) || !exactKeys(body, KEYS) || typeof body.companyId !== 'string' || body.companyId.toLowerCase() !== company.toLowerCase()
    || ![body.workInProgress, body.leftInOrders, body.semiFinished].every(money) || typeof body.hasUnknownCost !== 'boolean' || typeof body.hasMoreOrders !== 'boolean'
    || !Array.isArray(body.orders) || !body.orders.every(isOrder)) return null
  const overview = body as unknown as ProductionCostOverview
  return new Set(overview.orders.map(order => order.orderId.toLowerCase())).size === overview.orders.length ? overview : null
}

export async function fetchProductionCosts(company: string, signal?: AbortSignal): Promise<ViewOutcome<ProductionCostOverview>> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}/production-costs`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeProductionCosts(body, company)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
