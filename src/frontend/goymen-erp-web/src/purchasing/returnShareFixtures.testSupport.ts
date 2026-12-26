/** SENTETIK: 10 received, 8 invoiced, 2 sent back without a word on which. */
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import type { ReturnShareClaim, ReturnShareReturn, ReturnShares } from './returnShareContract'

export const returnShareClaimFixture = (change: Partial<ReturnShareClaim> = {}): ReturnShareClaim => ({ claimId: id(41), state: 'Requested', invoicedQuantity: '1', uninvoicedQuantity: '1',
  dispatchNo: 'SENTETIK-IRS-1', invoiceIds: [id(51)], reason: 'SENTETIK belgeler okundu', requestedAtUtc: '2026-12-24T09:00:00Z', decisionReason: null, decidedAtUtc: null,
  changed: false, canApprove: true, canRefuse: true, ...change })
export const returnShareReturnFixture = (change: Partial<ReturnShareReturn> = {}): ReturnShareReturn => ({ supplierReturnId: id(11), goodsAcceptanceId: id(12), lineId: id(13), lineNo: 1,
  productId: id(31), unitId: id(30), quantity: '2', returnedAtUtc: '2026-12-23T09:00:00Z', state: 'Unknown', maximumInvoiced: '2', maximumUninvoiced: '2',
  invoices: [{ invoiceId: id(51), documentNo: 'SENTETIK-F-1', invoiceDate: '2026-12-01', quantity: '8' }], claims: [], ...change })
export const returnSharesFixture = (change: Partial<ReturnShareReturn> = {}, view: Partial<ReturnShares> = {}): ReturnShares =>
  ({ orderId: id(1), orderVersion: '5', canRequest: true, returns: [returnShareReturnFixture(change)], ...view })
export const waitingShareFixture = (change: Partial<ReturnShareClaim> = {}): ReturnShares => returnSharesFixture({ state: 'Waiting', claims: [returnShareClaimFixture(change)] })
