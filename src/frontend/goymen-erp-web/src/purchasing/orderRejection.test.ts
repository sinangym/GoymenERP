import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { decodePurchaseOrderCommandResponse, decodePurchaseOrderDetail } from './contract'
import { resubmitPurchaseOrder } from './orderResubmissionApi'
import {
  pendingOrderResubmissionKey,
  recallPendingOrderResubmission,
  releasePendingOrderResubmission,
  reservePendingOrderResubmission,
} from './pendingResubmissionStore'

// SENTETIK: synthetic identities and texts only.
const companyId = '11111111-1111-4111-8111-111111111111'
const orderId = '22222222-2222-4222-8222-222222222222'
const lineId = '33333333-3333-4333-8333-333333333333'
const productId = '44444444-4444-4444-8444-444444444444'
const unitId = '55555555-5555-4555-8555-555555555555'
const keyId = '66666666-6666-4666-8666-666666666666'
const actorId = '77777777-7777-4777-8777-777777777777'
const partyId = '88888888-8888-4888-8888-888888888888'
const at = '2026-12-14T09:00:00Z'

const unpricedLine = { lineId, lineNo: 1, kind: 'General', parentLineId: null, sourceRequestLineId: null, productId, productVersion: '7',
  unitId, ordered: '10', technical: '0', committed: '10', accepted: '0', remaining: '10', cancelled: '0' }
const line = { ...unpricedLine, price: null }
const { cancelled: _cancelled, ...legacyLine } = unpricedLine
const summary = (status: string) => ({
  id: orderId, companyId, status, version: '5', supplierPartyId: partyId, companyAccountId: '99999999-9999-4999-8999-999999999999',
  sourceRequestId: null, effectiveOn: '2026-12-14', createdAtUtc: at, updatedAtUtc: at, lineCount: 1,
})
const readSummary = (status: string) => ({
  ...summary(status), supplierDisplay: { partyId, code: 'CAR-000001', legalName: 'SENTETIK Tedarik', tradeName: null },
})
const rejection = { rejectedBy: 'SENTETIK-onayci', rejectedAtUtc: at, reason: 'SENTETIK fiyat yanlış' }
const body = (status = 'Draft', extra: Record<string, unknown> = {}) => ({
  order: readSummary(status), lines: [line], acceptances: [], cancellation: null, priceDisclosure: 'Withheld', currency: null,
  pricePending: null, ...extra,
})

function response(payload: unknown, status = 200, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(payload), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

beforeEach(() => sessionStorage.clear())
afterEach(() => vi.unstubAllGlobals())

describe('KLN-D130 purchase order rejection mark on the detail wire', () => {
  it('decodes a Draft with its last rejection exactly as sent', () => {
    expect(decodePurchaseOrderDetail(body('Draft', { rejection }))?.rejection).toEqual(rejection)
    // The 4000-character bound is the owner's; the full reason is kept.
    const long = { ...rejection, reason: 'R'.repeat(4000) }
    expect(decodePurchaseOrderDetail(body('Draft', { rejection: long }))?.rejection?.reason).toHaveLength(4000)
    // A current body without the price members still carries the mark.
    expect(decodePurchaseOrderDetail({ order: readSummary('Draft'), lines: [unpricedLine], acceptances: [],
      cancellation: null, rejection })?.rejection).toEqual(rejection)
  })

  it('leaves the key absent when the order carries no mark', () => {
    const decoded = decodePurchaseOrderDetail(body('Draft'))
    expect(decoded).not.toBeNull()
    expect(decoded !== null && Object.prototype.hasOwnProperty.call(decoded, 'rejection')).toBe(false)
    expect(decodePurchaseOrderDetail(body('Approved'))?.rejection).toBeUndefined()
  })

  it.each([
    ['a null mark', body('Draft', { rejection: null })],
    ['a mark that is not an object', body('Draft', { rejection: 'SENTETIK' })],
    ['an array mark', body('Draft', { rejection: [rejection] })],
    ['a missing reason', body('Draft', { rejection: { rejectedBy: rejection.rejectedBy, rejectedAtUtc: at } })],
    ['an extra key', body('Draft', { rejection: { ...rejection, revision: '1' } })],
    ['a blank reason', body('Draft', { rejection: { ...rejection, reason: '   ' } })],
    ['a reason over 4000 characters', body('Draft', { rejection: { ...rejection, reason: 'R'.repeat(4001) } })],
    ['a blank rejecter', body('Draft', { rejection: { ...rejection, rejectedBy: '' } })],
    ['a non-string rejecter', body('Draft', { rejection: { ...rejection, rejectedBy: 7 } })],
    ['a malformed instant', body('Draft', { rejection: { ...rejection, rejectedAtUtc: 'dün' } })],
    ['an instant without offset', body('Draft', { rejection: { ...rejection, rejectedAtUtc: '2026-12-14T09:00:00' } })],
    ['a mark on an approved order', body('Approved', { rejection })],
    ['a mark on a cancelled order', body('Cancelled', { rejection,
      lines: [{ ...line, remaining: '0', cancelled: '10' }],
      cancellation: { cancelledBy: 'SENTETIK', cancelledAtUtc: at, reason: 'SENTETIK' } })],
    ['a mark on a body from before A1-3', { order: readSummary('Draft'), lines: [legacyLine], acceptances: [], rejection }],
  ])('refuses %s', (_name, payload) => {
    expect(decodePurchaseOrderDetail(payload)).toBeNull()
  })

  it('reads the same mark on a command response body', () => {
    const command = (detail: unknown) => ({ detail: { ...detail as object, order: summary('Draft') }, isReplay: false, originalCorrelationId: 'corr' })
    expect(decodePurchaseOrderCommandResponse(command(body('Draft', { rejection })))?.detail.rejection).toEqual(rejection)
    expect(decodePurchaseOrderCommandResponse(command(body('Draft', { rejection: { ...rejection, extra: 1 } })))).toBeNull()
  })
})

describe('KLN-D130 purchase order resubmission command', () => {
  const command = (status: string, isReplay: boolean, extra: Record<string, unknown> = {}) => ({
    detail: { ...body(status, extra), order: summary(status) }, isReplay, originalCorrelationId: 'corr-1',
  })

  it('posts the expected version with the idempotency key and applies the unmarked Draft', async () => {
    const fetch = vi.fn(async () => response(command('Draft', false)))
    vi.stubGlobal('fetch', fetch)
    const outcome = await resubmitPurchaseOrder(companyId, orderId, '5', keyId)
    expect(outcome.type).toBe('applied')
    const [url, init] = fetch.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toContain(`/purchasing/orders/${orderId}/resubmission`)
    expect(init.method).toBe('POST')
    expect(JSON.parse(String(init.body))).toEqual({ expectedVersion: '5' })
    const headers = init.headers as Record<string, string>
    expect(headers['Idempotency-Key']).toBe(keyId)
    expect(headers['X-Company-Id']).toBe(companyId)
  })

  it('treats a fresh answer that still carries the mark, another order or another company as unknown', async () => {
    for (const payload of [
      command('Draft', false, { rejection }),
      command('Approved', false),
      { ...command('Draft', false), detail: { ...command('Draft', false).detail, order: { ...summary('Draft'), companyId: partyId } } },
      { ...command('Draft', false), detail: { ...command('Draft', false).detail, order: { ...summary('Draft'), id: lineId } } },
      { detail: null, isReplay: false, originalCorrelationId: 'corr-1' },
    ]) {
      vi.stubGlobal('fetch', vi.fn(async () => response(payload)))
      expect(await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).toEqual({ type: 'unknown', reason: 'undecodable' })
    }
  })

  it('accepts a replay at the order\'s current state only with agreeing replay headers', async () => {
    const headers = { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-1' }
    vi.stubGlobal('fetch', vi.fn(async () => response(command('Approved', true), 200, headers)))
    expect(await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).toMatchObject({ type: 'applied', replayed: true })
    vi.stubGlobal('fetch', vi.fn(async () => response(command('Approved', true))))
    expect((await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).type).toBe('unknown')
    vi.stubGlobal('fetch', vi.fn(async () => response(command('Draft', false), 200, headers)))
    expect((await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).type).toBe('unknown')
  })

  it.each([
    [409, 'purchasing_order_not_preparer'], [409, 'purchasing_order_not_rejected'], [409, 'version_conflict'],
    [403, 'forbidden'], [404, null], [422, 'validation_failed'],
  ])('reports a definite %i refusal with its code', async (status, code) => {
    vi.stubGlobal('fetch', vi.fn(async () => response(code === null ? {} : { code }, status)))
    expect(await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).toEqual({ type: 'failed', status, code, replayed: false })
  })

  it('keeps no answer, a 5xx and an unexpected status unknown', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('SENTETIK') }))
    expect((await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).type).toBe('unknown')
    vi.stubGlobal('fetch', vi.fn(async () => response({ code: 'service_unavailable' }, 503)))
    expect(await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).toEqual({ type: 'unknown', reason: 'service-unavailable' })
    vi.stubGlobal('fetch', vi.fn(async () => response({}, 302)))
    expect(await resubmitPurchaseOrder(companyId, orderId, '5', keyId)).toEqual({ type: 'unknown', reason: 'unexpected-status' })
  })

  it('binds the pending attempt to the session, actor, company and order and ignores a snapshot that does not decode', () => {
    expect(pendingOrderResubmissionKey(1, null, companyId, orderId)).toBeNull()
    expect(pendingOrderResubmissionKey(1, actorId, companyId, 'SENTETIK')).toBeNull()
    const key = pendingOrderResubmissionKey(1, actorId, companyId, orderId)
    expect(key).toBe(`goymen.purchasing.order-resubmission.v1:1:${actorId}:${companyId}:${orderId}`)
    const snapshot = { actorId, companyId, orderId, expectedVersion: '5', idempotencyKey: keyId }
    reservePendingOrderResubmission(key, snapshot)
    expect(recallPendingOrderResubmission(key)).toEqual(snapshot)
    releasePendingOrderResubmission(key, lineId)
    expect(recallPendingOrderResubmission(key)).toEqual(snapshot)
    releasePendingOrderResubmission(key, keyId)
    expect(recallPendingOrderResubmission(key)).toBeNull()
    sessionStorage.setItem(key as string, JSON.stringify({ ...snapshot, expectedVersion: '0' }))
    expect(recallPendingOrderResubmission(key)).toBeNull()
  })
})
