/**
 * `GET /api/v1/sales/customer-returns/stock-status?returnId=…` — where the goods that came back from the returns' shipments
 * stand in the warehouse. Information only: nothing on the screen is enabled or disabled by it. Anything that cannot be read
 * is `null`, which the screen says as "okunamadı", never as "no goods".
 */
import { useEffect, useState } from 'react'
import { headers, request } from './api'
import { SALES_CUSTOMER_RETURNS_PATH } from './customerReturnContract'
import { isReferenceId } from './wirePrimitives'

export const STOCK_STATUS_BATCH = 100

const STATES = ['awaiting_entry', 'not_entered', 'in_stock', 'no_stock_record', 'unreadable'] as const
const QUANTITIES = ['returnedKg', 'acceptedKg', 'rejectedKg', 'waitingKg', 'sentBackKg'] as const

export type ReturnedGoodsState = (typeof STATES)[number]
export type ReturnedGoods = {
  readonly logisticsReturnId: string
  readonly shipmentId: string
  readonly state: ReturnedGoodsState
} & Readonly<Record<(typeof QUANTITIES)[number], string | null>>

export interface ReturnStockStatus {
  readonly customerReturnId: string
  readonly readable: boolean
  readonly goods: readonly ReturnedGoods[]
}

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as Record<string, unknown>) : null

function decodeGoods(value: unknown): ReturnedGoods | null {
  const o = record(value)
  if (o === null || !isReferenceId(o.logisticsReturnId) || !isReferenceId(o.shipmentId)
    || !STATES.includes(o.state as ReturnedGoodsState)) return null
  // Absent and null both mean "no number"; a number is present for every quantity of goods that are in stock.
  if (!QUANTITIES.every((key) => o[key] === undefined || o[key] === null || typeof o[key] === 'string')) return null
  if (o.state === 'in_stock' && !QUANTITIES.every((key) => typeof o[key] === 'string')) return null
  return {
    logisticsReturnId: o.logisticsReturnId,
    shipmentId: o.shipmentId,
    state: o.state as ReturnedGoodsState,
    ...(Object.fromEntries(QUANTITIES.map((key) => [key, (o[key] as string | undefined) ?? null])) as Record<
      (typeof QUANTITIES)[number],
      string | null
    >),
  }
}

export function decodeStockStatus(body: unknown): readonly ReturnStockStatus[] | null {
  const items = record(body)?.items
  if (!Array.isArray(items)) return null
  const decoded = items.map((value) => {
    const o = record(value)
    if (o === null || !isReferenceId(o.customerReturnId) || typeof o.readable !== 'boolean' || !Array.isArray(o.goods)) return null
    const goods = o.goods.map(decodeGoods)
    return goods.includes(null)
      ? null
      : { customerReturnId: o.customerReturnId, readable: o.readable, goods: goods as ReturnedGoods[] }
  })
  return decoded.includes(null) ? null : (decoded as ReturnStockStatus[])
}

async function fetchStockStatus(ids: readonly string[], companyId: string, signal: AbortSignal) {
  const query = ids.map((id) => `returnId=${encodeURIComponent(id)}`).join('&')
  const raw = await request(`${SALES_CUSTOMER_RETURNS_PATH}/stock-status?${query}`, { headers: headers(companyId) }, signal)
  return 'failure' in raw || raw.status !== 200 ? null : decodeStockStatus(raw.body)
}

/** `undefined` while loading; per return `null` when it could not be read. */
export function useStockStatuses(ids: readonly string[], companyId: string | null) {
  const wanted = ids.join(',')
  const [state, setState] = useState<{ key: string; byId: ReadonlyMap<string, ReturnStockStatus | null> } | null>(null)
  const key = `${companyId ?? ''}|${wanted}`

  useEffect(() => {
    if (companyId === null || wanted === '') return
    const controller = new AbortController()
    const all = wanted.split(',')
    const batches = Array.from({ length: Math.ceil(all.length / STOCK_STATUS_BATCH) }, (_, index) =>
      all.slice(index * STOCK_STATUS_BATCH, (index + 1) * STOCK_STATUS_BATCH))
    void Promise.all(batches.map(async (batch) => {
      const items = await fetchStockStatus(batch, companyId, controller.signal).catch(() => null)
      return batch.map((id) => [id, items?.find((item) => item.customerReturnId === id) ?? null] as const)
    })).then((entries) => {
      if (!controller.signal.aborted) setState({ key, byId: new Map(entries.flat()) })
    })
    return () => controller.abort()
  }, [companyId, wanted, key])

  return state?.key === key ? state.byId : undefined
}
