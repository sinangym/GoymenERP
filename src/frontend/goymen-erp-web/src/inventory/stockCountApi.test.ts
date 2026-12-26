import { afterEach, expect, it, vi } from 'vitest'
import { decideStockCount } from './stockCountApi'

afterEach(() => vi.unstubAllGlobals())
it.each(['inventory_permission_unregistered', 'inventory_stock_count_unavailable', 'settings_provider_unavailable'])
('keeps a coded 503 %s unknown: an earlier send of the key may be saved', async (code) => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ code }), { status: 503 })))
  expect(await decideStockCount('82400000-0000-4000-8000-000000000002', { decision: 'Approve', reason: 'SENTETIK approval' },
    { companyId: '82400000-0000-4000-8000-000000000001', idempotencyKey: 'synthetic-frozen-key' }))
    .toEqual({ type: 'unknown', reason: 'service-unavailable', code })
})
