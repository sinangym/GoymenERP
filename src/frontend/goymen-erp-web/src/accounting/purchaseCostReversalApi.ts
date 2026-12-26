import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

export interface PurchaseCostReversal {
  readonly eventId: string; readonly invoiceId: string; readonly cancellationId: string; readonly cancelledOn: string
  readonly reversedDifference: string; readonly salesAdjustment: string; readonly total: string; readonly soldParts: number
  readonly firstSaleDay: string | null; readonly lastSaleDay: string | null; readonly reasons: readonly string[]
}
export interface PurchaseCostReversalList { readonly companyId: string; readonly items: readonly PurchaseCostReversal[]; readonly hasMore: boolean }

const rec = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const guid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
const money = (value: unknown) => typeof value === 'string' && /^-?(0|[1-9][0-9]*)\.[0-9]{2}$/.test(value)
const day = (value: unknown) => typeof value === 'string' && isDateOnly(value)
// OpenAPI: AccountingPurchaseCostReversalListV1, AccountingPurchaseCostReversalViewV1.
const KEYS = ['companyId', 'items', 'hasMore'] as const
const ITEM_KEYS = ['eventId', 'invoiceId', 'cancellationId', 'cancelledOn', 'reversedDifference', 'salesAdjustment', 'total', 'soldParts', 'firstSaleDay', 'lastSaleDay', 'reasons'] as const

const isItem = (value: unknown) => rec(value) && exactKeys(value, ITEM_KEYS) && guid(value.eventId) && guid(value.invoiceId) && guid(value.cancellationId) && day(value.cancelledOn)
  && [value.reversedDifference, value.salesAdjustment, value.total].every(money) && typeof value.soldParts === 'number' && Number.isSafeInteger(value.soldParts) && value.soldParts >= 0
  && (value.soldParts === 0 ? value.firstSaleDay === null && value.lastSaleDay === null : day(value.firstSaleDay) && day(value.lastSaleDay))
  // Every record waits for something: one without a reason is not understood.
  && Array.isArray(value.reasons) && value.reasons.length > 0 && value.reasons.every(reason => typeof reason === 'string' && reason !== '') && new Set(value.reasons).size === value.reasons.length

export function decodePurchaseCostReversals(body: unknown, company: string): PurchaseCostReversalList | null {
  if (!rec(body) || !exactKeys(body, KEYS) || typeof body.companyId !== 'string' || body.companyId.toLowerCase() !== company.toLowerCase()
    || typeof body.hasMore !== 'boolean' || !Array.isArray(body.items) || !body.items.every(isItem)) return null
  const list = body as unknown as PurchaseCostReversalList
  return new Set(list.items.map(item => item.invoiceId.toLowerCase())).size === list.items.length ? list : null
}

export async function fetchPurchaseCostReversals(company: string, signal?: AbortSignal): Promise<ViewOutcome<PurchaseCostReversalList>> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}/purchase-cost-reversals`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodePurchaseCostReversals(body, company)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
