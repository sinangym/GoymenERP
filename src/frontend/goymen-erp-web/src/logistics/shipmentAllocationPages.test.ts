import { afterEach, describe, expect, it, vi } from 'vitest'
import { fetchShipmentAllocations } from './api'
import type { InstructionLine } from './contract'

// AG-178, synthetic NOT_ENV: every Active allocation of the line is reachable, 100 per page.
const COMPANY = '11111111-1111-4111-8111-111111111111'
const id = (n: number) => `22222222-2222-4222-8222-${String(n).padStart(12, '0')}`
const line = { sourceOrderId: id(1), sourceOrderLineId: id(2), productId: id(3) } as InstructionLine
const item = (n: number) => ({ labelVersion: '1', allocation: { allocationId: id(100 + n), companyId: COMPANY, version: '1',
  status: 'Active', labelId: id(5), productId: id(3), demandKind: 'sales.order-line', demandId: id(1), demandLineId: id(2),
  demandProductVersion: '1', allocatedKg: '1', remainingKg: '1' } })
const page = (from: number, count: number, searchWindowFull: boolean) =>
  new Response(JSON.stringify({ items: Array.from({ length: count }, (_, i) => item(from + i)), searchWindowFull }),
    { status: 200, headers: { 'Content-Type': 'application/json' } })

afterEach(() => vi.unstubAllGlobals())

describe('shipment allocation pages', () => {
  it('reads Active pages after the last id until the window is no longer full', async () => {
    const urls: string[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string) => {
      urls.push(url)
      return urls.length === 1 ? page(0, 100, true) : page(100, 50, false)
    }))

    const outcome = await fetchShipmentAllocations(line, COMPANY)

    expect(outcome.type === 'ok-single' && [outcome.data.items.length, outcome.data.searchWindowFull]).toEqual([150, false])
    expect(urls[0]).toContain('activeOnly=true')
    expect(urls[0]).not.toContain('after=')
    expect(urls[1]).toContain(`after=${id(199)}`)
  })

  it('refuses a page that repeats an allocation', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => page(0, 100, true)))
    expect((await fetchShipmentAllocations(line, COMPANY)).type).toBe('malformed')
  })
})
