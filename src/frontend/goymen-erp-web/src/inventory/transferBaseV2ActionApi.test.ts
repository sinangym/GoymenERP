import { afterEach, expect, it, vi } from 'vitest'
import { baseOutgoingOwner, isBaseTransferAction, sendBaseTransferAction, type BaseTransferAction } from './transferBaseV2ActionApi'
import { decodeTransferOutgoingDocumentForOwner, decodeTransferOutgoingDocument } from './transferDispatchApi'
import type { BaseTransfer } from './transferBaseV2Contract'
const C = '11111111-1111-4111-8111-111111111111', ID = '22222222-2222-4222-8222-222222222222'
const LINE = '33333333-3333-4333-8333-333333333333', DOC = '44444444-4444-4444-8444-444444444444'
const AT = '2026-11-29T08:00:00Z'
const transfer = (): BaseTransfer => ({ companyId: C, transferId: ID, version: '9007199254740993', status: 'Planned', sourceLocationId: C,
  destinationLocationId: ID, sourceCustodianKind: 'Company', sourceCustodianId: C, destinationCustodianKind: 'Company', destinationCustodianId: C,
  plannedAtUtc: AT, dispatchedAtUtc: null, lines: [{ lineId: LINE, labelId: ID, expectedLabelVersion: '3', plannedQuantity: '10.25', unitId: C,
    unitProfileId: C, unitProfileVersion: '2', quantityScale: 2, acceptedQuantity: '0', dispatchedQuantity: null, remainingTransitQuantity: null, status: 'Planned' }] })
const document = () => ({ companyId: C, documentId: DOC, transferId: ID, orderedTransferLineIds: [LINE], eDispatchNumber: null,
  status: 'Effective' as const, version: 2, createdBy: 'SENTETIK-actor', createdAtUtc: AT, effectiveBy: 'SENTETIK-actor', effectiveAtUtc: AT,
  cancelledBy: null, cancelledAtUtc: null, cancellationReason: null })
const request = (): BaseTransferAction => ({ kind: 'dispatch', transfer: transfer(), actorId: 'SENTETIK-actor', document: document(),
  payload: { expectedTransferVersion: transfer().version, dispatchedAtUtc: AT, outgoingDocumentId: DOC, expectedOutgoingDocumentVersion: '2' } })
const dispatched = () => ({ ...transfer(), version: '9007199254740994', status: 'InTransit', dispatchedAtUtc: AT,
  lines: transfer().lines.map(line => ({ ...line, dispatchedQuantity: line.plannedQuantity, remainingTransitQuantity: line.plannedQuantity, status: 'InTransit',
    buckets: [{ sequence: 1, block: 'Free', dispatchedQuantity: line.plannedQuantity, acceptedQuantity: '0', remainingTransitQuantity: line.plannedQuantity }] })) })
afterEach(() => vi.unstubAllGlobals())
it('shares only quantity-free outgoing owner evidence and never admits a typed DTO through the legacy KG guard', () => {
  expect(decodeTransferOutgoingDocumentForOwner(document(), baseOutgoingOwner(transfer()))?.documentId).toBe(DOC)
  expect(decodeTransferOutgoingDocumentForOwner({ ...document(), companyId: ID }, baseOutgoingOwner(transfer()))).toBeNull()
  expect(decodeTransferOutgoingDocumentForOwner({ ...document(), orderedTransferLineIds: [DOC] }, baseOutgoingOwner(transfer()))).toBeNull()
  // Deliberately malformed for the legacy decoder: its native KG gate must remain closed.
  expect(decodeTransferOutgoingDocument(document(), transfer() as never)).toBeNull()
})
it('sends exact native typed dispatch source/version without rounding or a kilogram carrier', async () => {
  const fetcher = vi.fn(async () => new Response(JSON.stringify(dispatched()), { status: 201 })); vi.stubGlobal('fetch', fetcher)
  const outcome = await sendBaseTransferAction(C, request(), 'SENTETIK-frozen-key')
  expect(outcome.type).toBe('applied')
  const [path, init] = fetcher.mock.calls[0] as unknown as [string, RequestInit]
  expect(path).toBe(`/api/v2/inventory/transfers/${ID}/dispatch`)
  expect(JSON.parse(String(init.body))).toEqual(request().payload)
  expect(new Headers(init.headers).get('Idempotency-Key')).toBe('SENTETIK-frozen-key')
  expect(String(init.body)).not.toContain('Kg')
})
it.each([{ version: '9007199254740995' }, { companyId: ID }, { lines: [{ ...dispatched().lines[0], plannedQuantity: '10.26' }] }])('keeps malformed owner success unresolved %j', async delta => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ ...dispatched(), ...delta }), { status: 201 })))
  expect(await sendBaseTransferAction(C, request(), 'SENTETIK-key')).toEqual({ type: 'unknown', reason: 'unexpected' })
})
it('requires real replay proof and rejects request version drift before a request leaves', async () => {
  const fetcher = vi.fn(async () => new Response(JSON.stringify(dispatched()), { status: 200,
    headers: { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-original' } })); vi.stubGlobal('fetch', fetcher)
  expect(await sendBaseTransferAction(C, request(), 'SENTETIK-key')).toEqual(expect.objectContaining({ type: 'applied', replayed: true }))
  const original = request()
  expect(isBaseTransferAction({ ...original, payload: { ...original.payload, expectedTransferVersion: '2' } })).toBe(false)
  expect(await sendBaseTransferAction(ID, original, 'SENTETIK-key')).toEqual({ type: 'unknown', reason: 'unexpected' })
  expect(fetcher).toHaveBeenCalledTimes(1)
})
