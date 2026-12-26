import { act, cleanup, renderHook } from '@testing-library/react'
import { useCommandAttempt } from '../settings/useCommandAttempt'
import { afterEach, expect, it, vi } from 'vitest'
import type { UnorderedAcceptanceRecord } from './unorderedAcceptanceContract'
import { fetchUnorderedPhysicalOptionsById, decodeUnorderedPhysicalOptions, decodeUnorderedPhysicalReceipt, isUnorderedPhysicalRequest,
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
function receipt(physical = request) {
  return { record: { occurrence: source, physical, recordedBy: scope.actorId, recordedAtUtc: '2026-11-28T08:00:00+00:00',
    stock: { companyId: id(1), receiptId: physical.receiptId, acceptanceId: id(2), acceptanceLineId: id(3), acceptanceVersion: '1', productId: id(6), productVersion: '9',
      unitId: id(7), unitProfileId: id(9), unitProfileVersion: 5, acceptedQuantity: '2', businessDate: '2026-11-28', occurredAtUtc: source.source.occurredAtUtc,
      lotId: physical.lotId, labelId: physical.labelId, labelVersion: '1', movementId: physical.movementId, quantityKg: '2', pieceCount: null, originalCorrelationId: 'SENTETIK-original' } },
    isReplay: false, originalCorrelationId: 'SENTETIK-original' }
}
afterEach(() => {cleanup();sessionStorage.clear();vi.unstubAllGlobals()})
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
it.each([false, true])('settles a refused cost class even after an unknown answer (%s): nothing was received under the key', async (retry) => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ code: 'purchasing_receipt_cost_class_unavailable' }), { status: 422 })))
  expect(await recordUnorderedPhysicalReceipt(scope, source, { ...request, costClass: 'Trade' }, 'SENTETIK', () => scope, retry))
    .toMatchObject({ type: 'refused', status: 422, code: 'purchasing_receipt_cost_class_unavailable' })
})
it('never confirms an off-contract or response-release-denied command and never admits stale source options', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 403 })))
  expect(await recordUnorderedPhysicalReceipt(scope, source, request, 'SENTETIK', () => scope)).toEqual({ type: 'unknown', reason: 'unexpected' })
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ ...receipt(), isReplay: true }), { status: 201 })))
  expect((await recordUnorderedPhysicalReceipt(scope, source, request, 'SENTETIK', () => scope)).type).toBe('unknown')
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 200 })))
  expect((await fetchUnorderedPhysicalOptions(scope, source, () => scope)).type).toBe('malformed')
})

it('admits only bound base quantity and frozen profile without fabricated kg or mixed units', () => {
  const base = { ...request, measuredQuantityKg: null, baseQuantity: '2' }
  expect(isUnorderedPhysicalRequest(base)).toBe(true)
  expect(isUnorderedPhysicalRequest({ ...base, measuredQuantityKg: '2' })).toBe(false)
  expect(isUnorderedPhysicalRequest({ ...base, pieceCount: 2 })).toBe(false)
  const original = receipt()
  const answer = { ...original, record: { ...original.record, physical: base,
    stock: { ...original.record.stock, quantityKg: null, baseQuantity: '2' } } }
  expect(decodeUnorderedPhysicalReceipt(answer, source, base, scope.actorId)).not.toBeNull()
  expect(decodeUnorderedPhysicalReceipt({ ...answer, record: { ...answer.record, stock: { ...answer.record.stock, baseQuantity: '1' } } }, source, base, scope.actorId)).toBeNull()
  const options = { occurrence: source, locations: [], searchWindowFull: false,
    baseUnit: { unitId: source.source.unitId, unitProfileId: source.unitProfile.profileId, unitProfileVersion: source.unitProfile.version, scale: 0 } }
  expect(decodeUnorderedPhysicalOptions(options, source)).not.toBeNull()
  expect(decodeUnorderedPhysicalOptions({ ...options, baseUnit: { ...options.baseUnit, unitProfileVersion: 6 } }, source)).toBeNull()
})
it('reloads through the narrow authorized owner route and retains an already admitted receipt without mutable master lookups', async () => {
  const options = { occurrence: source, locations: [], searchWindowFull: false, existingReceipt: receipt().record }
  const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify(options), { status: 200 }))
  vi.stubGlobal('fetch', fetcher)
  expect((await fetchUnorderedPhysicalOptionsById(scope, id(2), id(3), () => scope)).type).toBe('ok-single')
  expect(fetcher.mock.calls[0][0]).toContain(`/unordered-acceptances/${id(2)}/lines/${id(3)}/physical-options`)
  expect(fetcher.mock.calls[0][1]).toMatchObject({ cache: 'no-store', headers: { 'X-Company-Id': id(1) } })
  const bad = { ...options, occurrence: { ...source, source: { ...source.source, companyId: id(99) } } }
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(bad), { status: 200 })))
  expect((await fetchUnorderedPhysicalOptionsById(scope, id(2), id(3), () => scope)).type).toBe('malformed')
  expect((await fetchUnorderedPhysicalOptionsById(scope, id(2), id(3), () => ({ ...scope, contextRevision: 2 }))).type).toBe('fence-stale')
})

it('never releases a retained receipt after current receipt authority is refused or a company fence changes', async () => {
  const options = { occurrence: source, locations: [], searchWindowFull: false, existingReceipt: receipt().record }
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(options), { status: 403 })))
  expect(await fetchUnorderedPhysicalOptionsById(scope, id(2), id(3), () => scope)).toMatchObject({ type: 'http', status: 403 })
  let live = scope
  vi.stubGlobal('fetch', vi.fn().mockImplementation(() => {
    live = { ...scope, companyId: id(99) }
    return Promise.resolve(new Response(JSON.stringify(options), { status: 200 }))
  }))
  expect(await fetchUnorderedPhysicalOptionsById(scope, id(2), id(3), () => live)).toEqual({ type: 'fence-stale' })
})


it.each([[409,'concurrent_change'],[422,'validation_failed']] as const)('releases a native pre-commit %s refusal for an edited physical attempt without reusing its key',async(status,code)=>{
 const edited={...request,receiptId:id(21),lotId:id(22),labelId:id(23),movementId:id(24),labelCode:'SENTETIK-corrected-label'}
 const fetcher=vi.fn().mockResolvedValueOnce(new Response(JSON.stringify({code}),{status}))
  .mockResolvedValueOnce(new Response(JSON.stringify(receipt(edited)),{status:201}))
 vi.stubGlobal('fetch',fetcher)
 const execute=(body:unknown,key:string)=>recordUnorderedPhysicalReceipt(scope,source,body as UnorderedPhysicalRequest,key,()=>scope)
 const view=renderHook(()=>useCommandAttempt({storeKey:'SENTETIK-unordered-physical',execute,accepts:isUnorderedPhysicalRequest}))
 await act(async()=>{await view.result.current.run(request,key=>execute(request,key))})
 expect(view.result.current.status).toMatchObject({kind:'refused',status,code})
 expect(view.result.current.hasPendingRetry).toBe(false)
 await act(async()=>{await view.result.current.run(edited,key=>execute(edited,key))})
 expect(view.result.current.status.kind).toBe('applied')
 expect(fetcher.mock.calls[1][1].headers['Idempotency-Key']).not.toBe(fetcher.mock.calls[0][1].headers['Idempotency-Key'])
 expect(JSON.parse(fetcher.mock.calls[1][1].body)).toEqual(edited)
})
it.each([[409,'same_key_payload_mismatch'],[409,'unknown-conflict'],[422,'unknown-validation']] as const)('does not settle an unproven refusal %s/%s',async(status,code)=>{
 vi.stubGlobal('fetch',vi.fn().mockResolvedValue(new Response(JSON.stringify({code}),{status})))
 expect((await recordUnorderedPhysicalReceipt(scope,source,request,'SENTETIK',()=>scope)).type).toBe('unknown')
})


it.each([[409,'concurrent_change'],[422,'validation_failed']] as const)('keeps unknown replay %s/%s bound to its original body and key',async(status,code)=>{
 const replay={...receipt(),isReplay:true}
 const fetcher=vi.fn().mockResolvedValueOnce(new Response('{}',{status:403}))
  .mockResolvedValueOnce(new Response(JSON.stringify({code}),{status}))
  .mockResolvedValueOnce(new Response(JSON.stringify(replay),{status:201,headers:{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'}}))
 vi.stubGlobal('fetch',fetcher)
 const key='SENTETIK-original-unknown'
 expect((await recordUnorderedPhysicalReceipt(scope,source,request,key,()=>scope)).type).toBe('unknown')
 expect((await recordUnorderedPhysicalReceipt(scope,source,request,key,()=>scope,true)).type).toBe('unknown')
 expect(await recordUnorderedPhysicalReceipt(scope,source,request,key,()=>scope,true)).toMatchObject({type:'applied',replayed:true})
 for(const call of fetcher.mock.calls){expect(call[1].headers['Idempotency-Key']).toBe(key);expect(JSON.parse(call[1].body)).toEqual(request)}
})
