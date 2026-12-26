/** SENTETIK: 20 t approved without a price, all of it received. */
import type { PurchaseOrderLinePrice } from './contract'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import type { OrderRevisionItem, OrderRevisions, RevisableLine } from './orderRevisionContract'

export const revisionPriceFixture = (change: Partial<PurchaseOrderLinePrice> = {}): PurchaseOrderLinePrice => ({ unitPrice: '30', priceUnitId: id(30), discountPercent: null,
  discountAmount: null, netUnitPrice: '30', lineAmount: '600000', deferralPercent: null, deferralAmount: null, ...change })
export const revisableLineFixture = (change: Partial<RevisableLine> = {}): RevisableLine => ({ lineId: id(11), lineNo: 1, productId: id(31), unitId: id(30), ordered: '20000',
  accepted: '20000', pricePending: true, price: null, state: 'Open', certificateRequest: null, ...change })
export const revisionItemFixture = (change: Partial<OrderRevisionItem> = {}): OrderRevisionItem => ({ revisionId: id(41), revisionNo: 2, state: 'Requested', currencyCode: 'TRY',
  prices: [{ lineId: id(11), lineNo: 1, wasPending: true, previousPrice: null, price: revisionPriceFixture() }], certificates: [], exchangeRate: null, reason: 'SENTETIK fiyat belli oldu',
  requestedAtUtc: '2026-12-24T09:00:00Z', decisionReason: null, decidedAtUtc: null, changed: false, canApprove: true, canRefuse: true, ...change })
export const orderRevisionsFixture = (change: Partial<OrderRevisions> = {}): OrderRevisions => ({ orderId: id(1), orderVersion: '5', revisionNo: 1, priceDisclosure: 'Visible',
  currency: { currencyId: id(60), currencyCode: 'TRY', scale: 2 }, exchangeRate: null, rateState: 'NotApplicable', canRequest: true, lines: [revisableLineFixture()], revisions: [], ...change })
export const pendingRevisionFixture = (change: Partial<OrderRevisionItem> = {}): OrderRevisions => orderRevisionsFixture({ canRequest: false, revisions: [revisionItemFixture(change)] })
