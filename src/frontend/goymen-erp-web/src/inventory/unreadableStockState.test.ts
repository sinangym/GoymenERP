import { afterEach, describe, expect, it, vi } from 'vitest'
import { recordLabelTransformation } from './labelTransformationApi'
import type { LabelTransformationRequest } from './labelTransformationContract'
import { decideStockCount } from './stockCountApi'
import { decideStockScrap } from './stockScrapApi'

const ID = '82400000-0000-4000-8000-000000000002'
const context = { companyId: '82400000-0000-4000-8000-000000000001', idempotencyKey: 'SENTETIK-ayni-anahtar' }
const split: LabelTransformationRequest = { transformationId: ID, kind: 'Split', sources: [{ labelId: ID, expectedLabelVersion: '1' }],
  outputs: [{ labelId: context.companyId, code: 'SENTETIK-1', quantityKg: '1' }], occurredAtUtc: '2026-12-26T08:00:00.000Z', reason: 'SENTETIK' }

afterEach(() => vi.unstubAllGlobals())
describe('a stored state that cannot be read, SENTETIK', () => {
  // A first try may have been recorded with its answer lost, so the same key has to stay for the next one: a new key would move the stock twice.
  it.each([
    ['inventory_stock_scrap_unavailable', () => decideStockScrap(ID, { decision: 'Approve', reason: 'SENTETIK' }, context)],
    ['inventory_stock_count_unavailable', () => decideStockCount(ID, { decision: 'Approve', reason: 'SENTETIK' }, context)],
    ['inventory_label_genealogy_unavailable', () => recordLabelTransformation(split, context)],
  ])('%s leaves the outcome unknown', async (code, send) => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ code }), { status: 503 })))
    expect(await send()).toEqual({ type: 'unknown', reason: 'service-unavailable', code })
  })
})
