/** SENTETIK: 10 of sheet with 6 received, 10 of slitting with 4 done. */
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import type { JointClosingLine, JointClosure, JointClosureItem, JointOpenLine, JointServiceOrder } from './jointClosureContract'

export const jointGoodsFixture = (change: Partial<JointOpenLine> = {}): JointOpenLine => ({ serviceOrderId: null, documentNumber: null, lineId: id(11), lineNo: 1, name: null,
  unitId: id(30), unitCode: 'kg', ordered: '10', accepted: '6', remaining: '4', canSelect: true, ...change })
export const jointWorkFixture = (change: Partial<JointOpenLine> = {}): JointOpenLine => ({ serviceOrderId: id(20), documentNumber: 'SENTETIK-HS-1', lineId: id(21), lineNo: null,
  name: 'SENTETIK dilme', unitId: id(30), unitCode: 'kg', ordered: '10', accepted: '4', remaining: '6', canSelect: true, ...change })
export const jointDocumentFixture = (change: Partial<JointServiceOrder> = {}): JointServiceOrder => ({ serviceOrderId: id(20), documentNumber: 'SENTETIK-HS-1', version: '3',
  materialState: 'None', materials: [], ...change })
const closing = ({ remaining, canSelect: _, ...line }: JointOpenLine): JointClosingLine => ({ ...line, closing: remaining })
export const jointItemFixture = (change: Partial<JointClosureItem> = {}): JointClosureItem => ({ closureId: id(40), state: 'Requested', goods: closing(jointGoodsFixture()),
  services: [closing(jointWorkFixture())], noLinkedLine: false, reason: 'SENTETIK kalan gelmeyecek', requestedAtUtc: '2026-12-24T09:00:00Z', decisionReason: null,
  decidedAtUtc: null, balanceChanged: false, canApprove: true, canRefuse: true, ...change })
export const jointClosureFixture = (change: Partial<JointClosure> = {}): JointClosure => ({ orderId: id(1), orderVersion: '5', isJoint: true, canRequest: true, isSuggested: true,
  goods: [jointGoodsFixture()], services: [jointWorkFixture()], serviceOrders: [jointDocumentFixture()], closures: [], ...change })
export const jointPendingFixture = (change: Partial<JointClosureItem> = {}): JointClosure => jointClosureFixture({ canRequest: false, closures: [jointItemFixture(change)] })
