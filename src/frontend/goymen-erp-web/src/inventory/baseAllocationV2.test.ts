import { afterEach, describe, expect, it, vi } from 'vitest'
import { decodeBaseAllocation, decodeBaseLabelAllocations, releaseBaseAllocation, resizeBaseAllocation, type BaseAllocation, decodeBaseCandidates, createBaseAllocation } from './baseAllocationV2'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
const id = (n: number) => `82400000-0000-4000-8000-${String(n).padStart(12, '0')}`
const label: InventoryLabelPhysicalV2 = { companyId: id(1), labelId: id(2), labelVersion: '9007199254740993', labelCode: 'SENTETIK', productId: id(3), productVersion: '1', lotId: id(4), quantityKind: 'BaseUnit', unitId: id(5), unitProfileId: id(6), unitProfileVersion: 1, quantityScale: 0, physicalQuantity: '3', freePhysicalQuantity: '3', blockedPhysicalQuantity: '0', quantityKg: null, costStatus: 'Unavailable', balances: [] }
const original: BaseAllocation = { allocationId: id(7), companyId: label.companyId, version: '9007199254740993', status: 'Active', labelId: label.labelId, productId: label.productId, demandKind: 'sales.order-line', demandId: id(8), demandLineId: id(9), demandProductVersion: '1', unitId: label.unitId, unitProfileId: id(6), unitProfileVersion: '1', quantityScale: 0, allocatedQuantity: '2', remainingQuantity: '2', reason: 'SENTETIK satış tahsisi', reservedUntilUtc: null, createdAtUtc: '2026-11-29T08:00:00Z', updatedAtUtc: '2026-11-29T08:00:00Z' }
const page = { labelId: label.labelId, labelVersion: label.labelVersion, items: [{ allocation: original, releasedAtUtc: null, releaseReason: null, changes: [] }], windowFull: false }
const response = (body: unknown, headers: Record<string, string> = {}) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json', ...headers } })
afterEach(() => { vi.unstubAllGlobals(); vi.doUnmock('./api'); vi.resetModules() })
describe('Base allocation actual-owner wire, synthetic NOT_ENV', () => {
  it('preserves exact physical quantity and Int64 source versions', () => {
    expect(decodeBaseLabelAllocations(page, label)).toEqual(page)
    expect(decodeBaseAllocation({ ...original, allocatedKg: '0' }, label)).toBeNull()
  })
  it.each([{ companyId: id(10) }, { unitProfileVersion: '2' }, { remainingQuantity: '2.01' }, { version: 9007199254740992 }, { status: 'Released' }])('refuses an unproven allocation %j', delta => {
    expect(decodeBaseAllocation({ ...original, ...delta }, label)).toBeNull()
  })
  it('refuses a stale physical label version rather than merging quantities from different reads', () => {
    expect(decodeBaseLabelAllocations({ ...page, labelVersion: '9007199254740994' }, label)).toBeNull()
  })
  it('reuses the native HTTP transport and keeps unknown release retries on the same key/content', async () => {
    const released = { ...original, status: 'Released', remainingQuantity: '0', version: '9007199254740994' }
    const fetcher = vi.fn().mockRejectedValueOnce(new TypeError('network')).mockResolvedValueOnce(response(released, {
      'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'native-original',
    }))
    vi.stubGlobal('fetch', fetcher)
    const request = { expectedAllocationVersion: original.version, reason: 'SENTETIK serbest bırakma' }
    expect((await releaseBaseAllocation(label, original, request, 'same-key')).type).toBe('unknown')
    expect((await releaseBaseAllocation(label, original, request, 'same-key')).type).toBe('applied')
    expect(fetcher.mock.calls[0]).toEqual(fetcher.mock.calls[1])
  })
  it('binds a resize to the exact owner target and refuses a changed request response', async () => {
    const changed = { ...original, remainingQuantity: '1', allocatedQuantity: '1', version: '9007199254740994' }
    const request = { expectedAllocationVersion: original.version, reason: 'SENTETIK miktar', salesOrderId: original.demandId,
      salesOrderLineId: original.demandLineId, targetLabelId: label.labelId, expectedTargetLabelVersion: label.labelVersion, quantity: '1', newAllocationId: null }
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response({ kind: 'Resize', allocation: changed, replaced: null })))
    expect((await resizeBaseAllocation(label, original, request, 'key')).type).toBe('applied')
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response({ kind: 'Resize', allocation: { ...changed, demandId: id(10) }, replaced: null })))
    expect((await resizeBaseAllocation(label, original, request, 'key')).type).toBe('unknown')
  })
})

const source = { companyId: label.companyId, salesOrderId: original.demandId, salesOrderLineId: original.demandLineId, productId: label.productId, productVersion: '1', orderUnitId: label.unitId! }
const candidate = { labelId: label.labelId, labelVersion: label.labelVersion, labelCode: label.labelCode, unitId: label.unitId!, unitProfileId: label.unitProfileId!, unitProfileVersion: '1', quantityScale: 0, unreservedQuantity: '3' }
it('binds native candidates to the actual Sales line and frozen unit proof without losing Int64 versions', () => {
  const candidates = { ...source, items: [candidate], truncated: false }
  expect(decodeBaseCandidates(candidates, source)).toEqual(candidates)
  for (const delta of [{ companyId: id(11) }, { productVersion: '2' }, { salesOrderLineId: id(11) }]) expect(decodeBaseCandidates({ ...candidates, ...delta }, source)).toBeNull()
  for (const delta of [{ unitId: id(11) }, { labelVersion: 9007199254740992 }, { quantityScale: 29 }, { unreservedQuantity: '1.1' }, { quantityKg: '3' }])
    expect(decodeBaseCandidates({ ...candidates, items: [{ ...candidate, ...delta }] }, source)).toBeNull()
  expect(decodeBaseCandidates({ ...candidates, items: [candidate, candidate] }, source)).toBeNull()
})
it('creates only from the genuine selected source and retains same-key retry with no kilogram body', async () => {
  const request = { allocationId: original.allocationId, salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId,
    labelId: candidate.labelId, expectedLabelVersion: candidate.labelVersion, quantity: '2', reason: original.reason, reservedUntilUtc: null }
  const created = { ...original, version: '1' }
  const fetcher = vi.fn().mockRejectedValueOnce(new TypeError('network')).mockResolvedValueOnce(response(created, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'native-original' }))
  vi.stubGlobal('fetch', fetcher)
  expect((await createBaseAllocation(source, candidate, request, 'native-key')).type).toBe('unknown')
  expect((await createBaseAllocation(source, candidate, request, 'native-key')).type).toBe('applied')
  expect(fetcher.mock.calls[0]).toEqual(fetcher.mock.calls[1])
  expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual(request)
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ ...created, demandLineId: id(11) }), { status: 201 })))
  expect((await createBaseAllocation(source, candidate, request, 'another-key')).type).toBe('unknown')
})


describe('configured base-allocation V2 transport boundary', () => {
  async function configured(apiBase: string) {
    vi.resetModules()
    vi.doMock('./api', async importOriginal => ({ ...await importOriginal<typeof import('./api')>(), API_BASE: apiBase }))
    return import('./baseAllocationV2')
  }
  const createRequest = { allocationId: original.allocationId, salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId,
    labelId: candidate.labelId, expectedLabelVersion: candidate.labelVersion, quantity: '2', reason: original.reason, reservedUntilUtc: null }
  const releaseRequest = { expectedAllocationVersion: original.version, reason: original.reason }
  const resizeRequest = { ...releaseRequest, salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId,
    targetLabelId: label.labelId, expectedTargetLabelVersion: label.labelVersion, quantity: '1', newAllocationId: null }
  async function exercise(api: typeof import('./baseAllocationV2')) {
    const signal = new AbortController().signal
    return [await api.fetchBaseLabelAllocations(label, signal), await api.fetchBaseCandidates(source, signal),
      await api.createBaseAllocation(source, candidate, createRequest, 'create-key'),
      await api.releaseBaseAllocation(label, original, releaseRequest, 'release-key'),
      await api.resizeBaseAllocation(label, original, resizeRequest, 'resize-key')]
  }
  it.each(['/erp/api/v1', '/erp/api/v1/', 'https://synthetic.invalid/erp/api/v1', 'https://synthetic.invalid/erp/api/v1/'])('preserves configured host/prefix for every native route: %s', async apiBase => {
    const api = await configured(apiBase)
    const fetcher = vi.fn().mockImplementation(() => Promise.resolve(response({})))
    vi.stubGlobal('fetch', fetcher)
    await exercise(api)
    const base = apiBase.replace(/\/api\/v1\/?$/, '/api/v2')
    expect(fetcher.mock.calls.map(call => call[0])).toEqual([
      `${base}/inventory/labels/${label.labelId}/physical-allocations`,
      `${base}/inventory/physical-allocations/suggestions?${new URLSearchParams({ salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId })}`,
      `${base}/inventory/physical-allocations`, `${base}/inventory/physical-allocations/${original.allocationId}/release`,
      `${base}/inventory/physical-allocations/${original.allocationId}/change`,
    ])
    expect(JSON.parse(fetcher.mock.calls[2][1].body)).toEqual(createRequest)
    expect(fetcher.mock.calls[2][1].headers['Idempotency-Key']).toBe('create-key')
  })
  it.each(['/erp/api/v10', 'https://synthetic.invalid/erp/api/v1?redirect=/api/v2', '/erp'])('does not send reads or commands to a guessed root for malformed suffix: %s', async apiBase => {
    const api = await configured(apiBase)
    const fetcher = vi.fn(); vi.stubGlobal('fetch', fetcher)
    expect(await exercise(api)).toEqual([{ type: 'malformed' }, { type: 'malformed' },
      ...Array.from({ length: 3 }, () => ({ type: 'unknown', reason: 'undecodable' }))])
    expect(fetcher).not.toHaveBeenCalled()
  })
})
