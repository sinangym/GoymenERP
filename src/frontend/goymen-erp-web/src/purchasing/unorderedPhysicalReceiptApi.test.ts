import { afterEach, expect, it, vi } from 'vitest'
import type { UnorderedAcceptanceRecord } from './unorderedAcceptanceContract'
import { decodeUnorderedPhysicalOptions, decodeUnorderedPhysicalReceipt, isUnorderedPhysicalRequest,
  recordUnorderedPhysicalReceipt, fetchUnorderedPhysicalOptions, type UnorderedPhysicalRequest } from './unorderedPhysicalReceiptApi'
const id = (n: number) => `${n.toString().padStart(8, '0')}-abcd-4abc-8abc-abcdefabcdef`
const source: UnorderedAcceptanceRecord = {
  source: { companyId: id(1), acceptanceId: id(2), acceptanceLineId: id(3), version: 1,
    supplierPartyId: id(4), companyAccountId: id(5), subject: { kind: 'Goods', productId: id(6), productVersion: '9' },
    unitId: id(7), acceptedQuantity: '2', uninvoicedQuantity: '2', occurredAtUtc: '2026-11-28T06:00:00+00:00',
    evidence: { documentId: id(8), documentVersion: 1, sha256: 'a'.repeat(64), sourceLineId: 'SENTETIK-line' }, controlEvidence: [],
    declaration: { businessDate: '2026-11-28', reason: null } },
  partyVersion: '3', accountVersion: '4', unitProfile: { profileId: id(9), version: 5 },
  recordedBy: 'SENTETIK-recorder', recordedAtUtc: '2026-11-28T07:00:00+00:00',
}
const scope = { companyId: id(1), actorId: 'SENTETIK-physical', sessionBinding: 'SENTETIK-session', contextRevision: 1 }
const request: UnorderedPhysicalRequest = { receiptId: id(10), expectedAcceptanceVersion: '1', lotId: id(11), labelId: id(12),
  movementId: id(13), locationId: id(14), labelCode: 'SENTETIK-label', heatNumber: null, coilNumber: null, measuredQuantityKg: '2', pieceCount: null }
function receipt() {
  return { record: { occurrence: source, physical: request, recordedBy: scope.actorId, recordedAtUtc: '2026-11-28T08:00:00+00:00',
    stock: { companyId: id(1), receiptId: id(10), acceptanceId: id(2), acceptanceLineId: id(3), acceptanceVersion: '1', productId: id(6), productVersion: '9',
      unitId: id(7), unitProfileId: id(9), unitProfileVersion: 5, acceptedQuantity: '2', businessDate: '2026-11-28', occurredAtUtc: source.source.occurredAtUtc,
      lotId: id(11), labelId: id(12), labelVersion: '1', movementId: id(13), quantityKg: '2', pieceCount: null, originalCorrelationId: 'SENTETIK-original' } },
    isReplay: false, originalCorrelationId: 'SENTETIK-original' }
}
afterEach(() => vi.unstubAllGlobals())
it('binds actual owner read and receipt to the entire immutable source, actors and physical identities', () => {
  const options = { occurrence: source, locations: [{ locationId: id(14), locationCode: 'SENTETIK', locationName: 'SENTETIK location', siteName: 'SENTETIK site' }], searchWindowFull: false }
  expect(decodeUnorderedPhysicalOptions(options, source)).not.toBeNull()
  expect(decodeUnorderedPhysicalOptions({ ...options, occurrence: { ...source, source: { ...source.source, version: 2 } } }, source)).toBeNull()
  expect(decodeUnorderedPhysicalOptions({ ...options, locations: [...options.locations, ...options.locations] }, source)).toBeNull()
  expect(decodeUnorderedPhysicalReceipt(receipt(), source, request, scope.actorId)).not.toBeNull()
  for (const [key, value] of Object.entries({ companyId: id(99), acceptedQuantity: '1', unitProfileVersion: 6,
    businessDate: '2026-11-29', movementId: id(99), quantityKg: '1', originalCorrelationId: 'foreign' })) {
    const bad = receipt(); Object.assign(bad.record.stock, { [key]: value })
    expect(decodeUnorderedPhysicalReceipt(bad, source, request, scope.actorId)).toBeNull()
  }
  expect(decodeUnorderedPhysicalReceipt(receipt(), source, request, 'foreign')).toBeNull()
  expect(isUnorderedPhysicalRequest({ ...request, measuredQuantityKg: '0' })).toBe(false)
  expect(isUnorderedPhysicalRequest({ ...request, pieceCount: 1.1 })).toBe(false)
  expect(isUnorderedPhysicalRequest({ ...request, expectedAcceptanceVersion: '01' })).toBe(false)
})
it('uses only the native occurrence route with the supplied original key and refuses a late context change', async () => {
  const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify(receipt()), { status: 201 }))
  vi.stubGlobal('fetch', fetcher)
  const outcome = await recordUnorderedPhysicalReceipt(scope, source, request, 'SENTETIK-original-key', () => scope)
  expect(outcome.type).toBe('applied')
  expect(fetcher.mock.calls[0][0]).toContain(`/unordered-acceptances/${id(2)}/lines/${id(3)}/physical-receipt`)
  expect(fetcher.mock.calls[0][1]).toMatchObject({ method: 'POST', cache: 'no-store', body: JSON.stringify(request), headers: { 'Idempotency-Key': 'SENTETIK-original-key', 'X-Company-Id': id(1) } })
  expect(await recordUnorderedPhysicalReceipt(scope, source, request, 'SENTETIK-original-key', () => ({ ...scope, contextRevision: 2 }))).toEqual({ type: 'unknown', reason: 'unexpected' })
  expect(fetcher).toHaveBeenCalledTimes(1)
})
it('never confirms an off-contract or response-release-denied command and never admits stale source options', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 403 })))
  expect(await recordUnorderedPhysicalReceipt(scope, source, request, 'SENTETIK', () => scope)).toEqual({ type: 'unknown', reason: 'unexpected' })
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ ...receipt(), isReplay: true }), { status: 201 })))
  expect((await recordUnorderedPhysicalReceipt(scope, source, request, 'SENTETIK', () => scope)).type).toBe('unknown')
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 200 })))
  expect((await fetchUnorderedPhysicalOptions(scope, source, () => scope)).type).toBe('malformed')
})
