/** AG-177 (ALS-D94, ALS-D114, ALS-D116): the strict decoders of the slices, the judgement and the two decisions. SENTETIK, NOT_ENV. */
import { describe, expect, it } from 'vitest'
import { decodeGoodsReceiptBatch } from './goodsReceiptBatchContract'
import { decodeGoodsReceiptOptions, decodeGoodsReceiptResponse, type GoodsReceiptRequest } from './goodsReceiptContract'
import { decodeReceiptDeliverySlices, decodeReceiptOverdelivery } from './receiptOverdeliveryContract'
import { COMPANY, ORDER, LINE, LOCATION, SLICE1, SLICE2, detail, slice, options, policy, needsApproval, receipt, batch,
  varianceGiven, overdeliveryGiven, without } from './receiptOverdelivery.fixtures'

describe('AG-177 decoders', () => {
  it('reads the judgement and refuses an inconsistent one', () => {
    const linked = { ...needsApproval, basis: 'DeliverySlice', deliverySliceId: SLICE1, deliveryScheduleVersion: '4' }
    expect(decodeReceiptOverdelivery(needsApproval)).toEqual(needsApproval)
    expect(decodeReceiptOverdelivery(linked)).toEqual(linked)
    for (const bad of [null, { ...needsApproval, extra: 1 }, without(needsApproval, 'policyVersion'), { ...needsApproval, outcome: 'Guessed' },
      { ...needsApproval, outcome: 'None' }, { ...needsApproval, excessQuantity: '0', orderLineExcessQuantity: '0' }, { ...needsApproval, expectedQuantity: 1000 },
      { ...needsApproval, basis: 'DeliverySlice' }, { ...linked, basis: 'OrderLine' }, without(linked, 'deliveryScheduleVersion'),
      { outcome: 'Warning', basis: 'OrderLine', expectedQuantity: '10', excessQuantity: '1', orderLineExcessQuantity: '1' }]) {
      expect(decodeReceiptOverdelivery(bad)).toBeNull()
    }
  })

  it('reads the slices of one schedule version only', () => {
    expect(decodeReceiptDeliverySlices([slice(SLICE1, 1), slice(SLICE2, 2)])).toHaveLength(2)
    for (const bad of [[], [slice(SLICE1, 2)], [slice(SLICE1, 1), slice(SLICE1, 2)], [slice(SLICE1, 1), slice(SLICE2, 2, { scheduleVersion: '5' })],
      [slice(SLICE1, 1, { remainingQuantity: 5 })], [slice(SLICE1, 1, { note: 'x' })]]) expect(decodeReceiptDeliverySlices(bad)).toBeNull()
    expect(decodeGoodsReceiptOptions(options({ deliverySlices: [slice(SLICE1, 1)] }), detail, detail.lines[0])?.deliverySlices).toHaveLength(1)
    expect(decodeGoodsReceiptOptions(options({ deliverySlices: [] }), detail, detail.lines[0])).toBeNull()
    expect(decodeGoodsReceiptOptions(options({ lineUnitKind: 'Ton' }), detail, detail.lines[0])).toBeNull()
  })

  it.each<[string, Record<string, unknown>]>([
    ['both decisions pending', batch()],
    ['only the overdelivery pending', batch({ ...varianceGiven, version: '2', pendingDecisions: ['Overdelivery'] })],
    ['only the kg variance pending', batch({ ...overdeliveryGiven(), version: '2', pendingDecisions: ['Variance'] })],
    ['posted with both decisions', without(batch({ ...varianceGiven, ...overdeliveryGiven(), status: 'Posted', version: '3' }), 'pendingDecisions')],
    ['rejected for the overdelivery', without(batch({ ...overdeliveryGiven('SENTETIK neden'), status: 'Rejected', version: '2' }), 'pendingDecisions')],
    ['rejected for the kg variance after the overdelivery approval', without(batch({ ...overdeliveryGiven(), ...varianceGiven, decisionReason: 'SENTETIK neden',
      status: 'Rejected', version: '3' }), 'pendingDecisions')],
  ])('accepts a batch with %s', (_, value) => { expect(decodeGoodsReceiptBatch(value, COMPANY, ORDER)).toEqual(value) })

  it.each<[string, Record<string, unknown>]>([
    ['a pending batch that names no missing decision', without(batch(), 'pendingDecisions')],
    ['a pending batch that hides one', batch({ pendingDecisions: ['Variance'] })],
    ['an unknown decision kind', batch({ pendingDecisions: ['Variance', 'Price'] })],
    ['a posted batch without its overdelivery decision', without(batch({ ...varianceGiven, status: 'Posted', version: '2' }), 'pendingDecisions')],
    ['a posted batch that still names one', batch({ ...varianceGiven, ...overdeliveryGiven(), status: 'Posted', version: '3', pendingDecisions: ['Variance'] })],
    ['the preparer deciding the overdelivery', batch({ pendingDecisions: ['Variance'],
      overdeliveryDecision: { decidedBy: 'SENTETIK-hazirlayan', decidedAtUtc: '2026-12-22T11:30:00Z', reason: null } })],
    ['a rejection without a reason', without(batch({ ...overdeliveryGiven(), status: 'Rejected' }), 'pendingDecisions')],
    ['an overdelivery decision nobody needed', without(batch({ ...varianceGiven, ...overdeliveryGiven(), status: 'Posted',
      overdelivery: { ...needsApproval, outcome: 'Warning' } }), 'pendingDecisions')],
  ])('refuses %s', (_, value) => { expect(decodeGoodsReceiptBatch(value, COMPANY, ORDER)).toBeNull() })

  it('takes a single receipt answer only about the slice that was sent and never one that needed the approval', () => {
    const sent: GoodsReceiptRequest = { expectedPurchaseOrderVersion: '3', expectedProductVersion: '7', acceptanceId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
      acceptedQuantity: '510', measuredQuantityKg: '510', locationId: LOCATION, lotId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
      labelId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', labelCode: 'SENTETIK-1', heatNumber: null, coilNumber: null,
      movementId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd', occurredAtUtc: '2026-12-22T10:00:00.000Z', deliverySliceId: SLICE1, deliveryScheduleVersion: '4' }
    const judged = { outcome: 'Silent', basis: 'DeliverySlice', expectedQuantity: '500', excessQuantity: '10', orderLineExcessQuantity: '0',
      deliverySliceId: SLICE1, deliveryScheduleVersion: '4', ...policy }
    const answer = (overdelivery?: unknown) => ({ receipt: receipt(sent), isReplay: false, originalCorrelationId: 'c', ...(overdelivery === undefined ? {} : { overdelivery }) })
    expect(decodeGoodsReceiptResponse(answer(judged), detail, LINE, sent, false)?.overdelivery).toEqual(judged)
    expect(decodeGoodsReceiptResponse(answer(), detail, LINE, sent, false)).toBeNull()
    expect(decodeGoodsReceiptResponse(answer({ ...judged, deliverySliceId: SLICE2 }), detail, LINE, sent, false)).toBeNull()
    expect(decodeGoodsReceiptResponse(answer({ ...judged, outcome: 'ApprovalRequired' }), detail, LINE, sent, false)).toBeNull()
  })
})
