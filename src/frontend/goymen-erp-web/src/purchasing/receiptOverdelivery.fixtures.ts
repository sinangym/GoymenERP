/** AG-177 test fixtures: synthetic data only (SENTETIK), NOT_ENV. */
import type { PurchaseOrderDetail } from './contract'
import type { SubmitGoodsReceiptBatchRequest } from './goodsReceiptBatchContract'
import type { GoodsReceiptRequest } from './goodsReceiptContract'

export const COMPANY = '11111111-1111-1111-1111-111111111111'
export const ORDER = '22222222-2222-2222-2222-222222222222'
export const LINE = '33333333-3333-3333-3333-333333333333'
export const PRODUCT = '44444444-4444-4444-4444-444444444444'
export const UNIT = '55555555-5555-5555-5555-555555555555'
export const LOCATION = '66666666-6666-6666-6666-666666666666'
export const SLICE1 = '77777777-7777-4777-8777-777777777771'
export const SLICE2 = '77777777-7777-4777-8777-777777777772'
export const BATCH = '99999999-9999-4999-8999-999999999999'
export const APPROVAL_REQUIRED = 'purchasing_goods_receipt_overdelivery_approval_required'
export const detail: PurchaseOrderDetail = { order: { id: ORDER, companyId: COMPANY, status: 'Approved', version: '3', supplierPartyId: PRODUCT,
  companyAccountId: UNIT, sourceRequestId: null, effectiveOn: '2026-12-22', createdAtUtc: '2026-12-22T09:00:00Z',
  updatedAtUtc: '2026-12-22T09:00:00Z', lineCount: 1 }, lines: [{ lineId: LINE, lineNo: 1, kind: 'General', parentLineId: null,
    sourceRequestLineId: null, productId: PRODUCT, productVersion: '7', unitId: UNIT, ordered: '1000', technical: '0', committed: '1000', accepted: '0', remaining: '1000' }],
  acceptances: [] }
export const json = (body: unknown, status = 200, replay = false) => new Response(JSON.stringify(body), {
  status, headers: { 'Content-Type': 'application/json', ...(replay ? { 'Idempotency-Replayed': 'true' } : {}) },
})
export const slice = (sliceId: string, sliceNo: number, over: Record<string, unknown> = {}) => ({ sliceId, sliceNo, deliveryDate: `2026-12-2${sliceNo}`,
  scheduleVersion: '4', quantity: '500', linkedReceivedQuantity: '0', remainingQuantity: '500', ...over })
export const options = (over: Record<string, unknown> = {}) => ({ source: { companyId: COMPANY, purchaseOrderId: ORDER,
  purchaseOrderLineId: LINE, purchaseOrderVersion: '3', productId: PRODUCT, productVersion: '7', unitId: UNIT, effectiveOn: '2026-12-22' },
locations: [{ locationId: LOCATION, locationCode: 'D-01', locationName: 'Mal Kabul', siteName: 'Fabrika' }], searchWindowFull: false,
futureSupply: { companyId: COMPANY, purchaseOrderId: ORDER, purchaseOrderGeneralLineId: LINE, unitId: UNIT, activeAllocatedQuantity: '0' },
lineUnitKind: 'Kilogram', ...over })
export const policy = { warningPercent: '2', approvalPercent: '5', policyVersion: '4' }
/** 1000 kg expected, 1100 kg received: 100 kg (10 %) above, over the 5 % approval threshold. */
export const needsApproval = { outcome: 'ApprovalRequired', basis: 'OrderLine', expectedQuantity: '1000', excessQuantity: '100', orderLineExcessQuantity: '100', ...policy }
export const receipt = (payload: GoodsReceiptRequest) => ({ companyId: COMPANY, acceptanceId: payload.acceptanceId, purchaseOrderId: ORDER,
  purchaseOrderLineId: LINE, purchaseOrderVersion: '4', productId: PRODUCT, productVersion: '7', unitId: UNIT, acceptedQuantity: payload.acceptedQuantity,
  remainingQuantity: '0', lotId: payload.lotId, labelId: payload.labelId, labelCode: payload.labelCode, labelVersion: '1', movementId: payload.movementId,
  locationId: payload.locationId, measuredQuantityKg: payload.measuredQuantityKg, initialBlock: 'Free', occurredAtUtc: payload.occurredAtUtc })
export function batch(over: Record<string, unknown> = {}) {
  return { companyId: COMPANY, batchId: BATCH, purchaseOrderId: ORDER, purchaseOrderLineId: LINE, status: 'PendingApproval', version: '1',
    expectedQuantityKg: '1000', receivedQuantityKg: '1100', differenceKg: '100', varianceOutcome: 'OutsideTolerance', tolerancePercent: '2',
    varianceAcknowledged: false, locationId: LOCATION, occurredAtUtc: '2026-12-22T10:00:00Z', preparedBy: 'SENTETIK-hazirlayan',
    preparedAtUtc: '2026-12-22T10:01:00Z', decidedBy: null, decidedAtUtc: null, decisionReason: null, overdelivery: needsApproval,
    pendingDecisions: ['Variance', 'Overdelivery'],
    labels: [{ lineNo: 1, acceptanceId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', lotId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
      labelId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', movementId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd', labelCode: 'SENTETIK-1',
      labelCodeSource: 'Entered', supplierLabelNumber: null, measuredQuantityKg: '1100', heatNumber: null, coilNumber: null }], ...over }
}
export const submitted = (sent: SubmitGoodsReceiptBatchRequest, over: Record<string, unknown> = {}) => {
  const [label] = sent.labels
  return batch({ batchId: sent.batchId, locationId: sent.locationId, labels: [{ lineNo: 1, acceptanceId: label.acceptanceId, lotId: label.lotId,
    labelId: label.labelId, movementId: label.movementId, labelCode: label.labelCode, labelCodeSource: 'Entered', supplierLabelNumber: null,
    measuredQuantityKg: label.measuredQuantityKg, heatNumber: label.heatNumber, coilNumber: label.coilNumber }], ...over })
}
export const varianceGiven = { decidedBy: 'SENTETIK-kg', decidedAtUtc: '2026-12-22T11:00:00Z' }
export const overdeliveryGiven = (reason: string | null = null) => ({ overdeliveryDecision: { decidedBy: 'SENTETIK-fazla', decidedAtUtc: '2026-12-22T11:30:00Z', reason } })
export const without = (source: Record<string, unknown>, name: string) => Object.fromEntries(Object.entries(source).filter(([key]) => key !== name))
