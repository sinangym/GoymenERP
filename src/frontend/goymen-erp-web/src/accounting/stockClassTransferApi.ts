import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

export interface StockClassTransfer {
  readonly eventId: string; readonly changeId: string; readonly kind: string; readonly productId: string; readonly locationId: string
  readonly fromClass: string; readonly toClass: string; readonly quantityKg: string; readonly changedOn: string
  readonly valueOut: string | null; readonly valueIn: string | null; readonly salesAdjustment: string | null; readonly roundingDifference: string | null
  readonly soldCostMoved: string | null; readonly soldParts: number; readonly firstSaleDay: string | null; readonly lastSaleDay: string | null
  readonly reasons: readonly string[]
}
export interface StockClassTransferList { readonly companyId: string; readonly items: readonly StockClassTransfer[]; readonly hasMore: boolean }

const rec = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const guid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
const money = (value: unknown) => value === null || typeof value === 'string' && /^-?(0|[1-9][0-9]*)\.[0-9]{2}$/.test(value)
const text = (value: unknown) => typeof value === 'string' && value !== ''
const day = (value: unknown) => typeof value === 'string' && isDateOnly(value)
// OpenAPI: AccountingStockClassTransferListV1, AccountingStockClassTransferViewV1.
const KEYS = ['companyId', 'items', 'hasMore'] as const
const ITEM_KEYS = ['eventId', 'changeId', 'kind', 'productId', 'locationId', 'fromClass', 'toClass', 'quantityKg', 'changedOn', 'valueOut', 'valueIn', 'salesAdjustment',
  'roundingDifference', 'soldCostMoved', 'soldParts', 'firstSaleDay', 'lastSaleDay', 'reasons'] as const

const isItem = (value: unknown) => rec(value) && exactKeys(value, ITEM_KEYS) && [value.eventId, value.changeId, value.productId, value.locationId].every(guid)
  && [value.kind, value.fromClass, value.toClass].every(text) && typeof value.quantityKg === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(value.quantityKg) && day(value.changedOn)
  && [value.valueOut, value.valueIn, value.salesAdjustment, value.roundingDifference, value.soldCostMoved].every(money)
  && typeof value.soldParts === 'number' && Number.isSafeInteger(value.soldParts) && value.soldParts >= 0
  && (value.soldParts === 0 ? value.firstSaleDay === null && value.lastSaleDay === null : day(value.firstSaleDay) && day(value.lastSaleDay))
  // No voucher is made from any of them, so one that does not say why is not understood.
  && Array.isArray(value.reasons) && value.reasons.length > 0 && value.reasons.every(text) && new Set(value.reasons).size === value.reasons.length

export function decodeStockClassTransfers(body: unknown, company: string): StockClassTransferList | null {
  if (!rec(body) || !exactKeys(body, KEYS) || typeof body.companyId !== 'string' || body.companyId.toLowerCase() !== company.toLowerCase()
    || typeof body.hasMore !== 'boolean' || !Array.isArray(body.items) || !body.items.every(isItem)) return null
  const list = body as unknown as StockClassTransferList
  return new Set(list.items.map(item => item.changeId.toLowerCase())).size === list.items.length ? list : null
}

export async function fetchStockClassTransfers(company: string, signal?: AbortSignal): Promise<ViewOutcome<StockClassTransferList>> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}/stock-class-transfers`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeStockClassTransfers(body, company)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
