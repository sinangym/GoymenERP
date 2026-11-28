import { afterEach, describe, expect, it, vi } from 'vitest'
import { decodeBaseScrap, fetchBaseScraps, recordBaseScrap, decideBaseScrap, isBaseScrapQuantity, type BaseScrapView } from './stockScrapBaseV2'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
const id = (n: number) => `82400000-0000-4000-8000-${String(n).padStart(12, '0')}`
const label: InventoryLabelPhysicalV2 = { companyId: id(1), labelId: id(2), labelVersion: '9007199254740993', labelCode: 'SENTETIK', productId: id(3), productVersion: 'v1', lotId: id(4), quantityKind: 'BaseUnit', unitId: id(5), unitProfileId: id(6), unitProfileVersion: 1, quantityScale: 2, physicalQuantity: '3', freePhysicalQuantity: '3', blockedPhysicalQuantity: '0', quantityKg: null, costStatus: 'Unavailable', balances: [] }
const view: BaseScrapView = { scrapId: id(7), companyId: label.companyId, labelId: label.labelId, labelVersion: label.labelVersion, ownerKind: 'Company', ownerId: label.companyId, custodianKind: 'Company', custodianId: label.companyId, locationId: id(8), productId: label.productId, block: 'Free', unitId: label.unitId, unitProfileId: id(6), unitProfileVersion: '1', quantityScale: 2, bookQuantity: '3', scrapQuantity: '1', remainingQuantity: '2', scrappedAtUtc: '2026-11-29T08:00:00Z', reason: 'Hasarlı malzeme', recordedAtUtc: '2026-11-29T08:00:01Z', status: 'PendingApproval', decision: null }
const request = { scrapId: view.scrapId, labelId: label.labelId, expectedLabelVersion: label.labelVersion, scrapQuantity: '1', scrappedAtUtc: view.scrappedAtUtc, reason: view.reason }
const response = (body: unknown, status = 201, headers: Record<string, string> = {}) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
afterEach(() => vi.unstubAllGlobals())
describe('Base-unit scrap native proof, synthetic NOT_ENV', () => {
  it('preserves canonical quantity and native Int64 version strings without a kg placeholder', () => {
    expect(decodeBaseScrap(view, label)).toEqual(view)
    expect(decodeBaseScrap({ ...view, quantityKg: '0' }, label)).toBeNull()
  })
  it.each([{ companyId: id(9) }, { unitProfileVersion: '2' }, { unitId: id(9) }, { labelVersion: 9007199254740992 }, { scrapQuantity: '1.001' }, { status: 'Approved' }, { decision: {} }])('refuses mismatched or incomplete native proof %j', delta => {
    expect(decodeBaseScrap({ ...view, ...delta }, label)).toBeNull()
  })
  it.each(['0', '-1', '1.00', '1e2', '0.001', '1.0000000000000000001'])('refuses invalid canonical physical quantity %s', quantity => {
    expect(isBaseScrapQuantity(quantity, 2)).toBe(false)
  })
  it('keeps an unknown request frozen for retry using the same native transport', async () => {
    const fetcher = vi.fn().mockRejectedValueOnce(new TypeError('network')).mockResolvedValueOnce(response(view, 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'native-original' }))
    vi.stubGlobal('fetch', fetcher)
    expect((await recordBaseScrap(label, request, 'same-frozen-key')).type).toBe('unknown')
    expect(await recordBaseScrap(label, request, 'same-frozen-key')).toEqual({ type: 'applied', response: view, replayed: true })
    const first = fetcher.mock.calls[0] as [string, RequestInit], second = fetcher.mock.calls[1] as [string, RequestInit]
    expect(first).toEqual(second)
    expect(JSON.parse(first[1].body as string).expectedLabelVersion).toBe('9007199254740993')
    expect(first[1].body).not.toContain('quantityKg')
  })
  it('does not accept a record answer for different source content', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response({ ...view, scrapQuantity: '2' })))
    expect(await recordBaseScrap(label, request, 'key')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })
  it('binds a decision to the exact native pending source and movement proof', async () => {
    const decided = { ...view, status: 'Approved', decision: { decision: 'Approved', reason: 'Kontrol edildi', decidedAtUtc: '2026-11-29T09:00:00Z', scrapMovementId: id(10) } }
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response(decided)))
    expect((await decideBaseScrap(label, view, { decision: 'Approve', reason: 'Kontrol edildi' }, 'key')).type).toBe('applied')
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response({ ...decided, bookQuantity: '4' })))
    expect((await decideBaseScrap(label, view, { decision: 'Approve', reason: 'Kontrol edildi' }, 'key')).type).toBe('unknown')
  })
  it('refuses a malformed or foreign list instead of projecting a partial success', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response({ labelId: label.labelId, items: [view, { ...view, scrapId: id(11), companyId: id(9) }], windowFull: false }, 200)))
    expect(await fetchBaseScraps(label, new AbortController().signal)).toEqual({ type: 'malformed' })
  })
})
