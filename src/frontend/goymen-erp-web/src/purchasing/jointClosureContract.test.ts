import { describe, expect, it } from 'vitest'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import hostRaw from './examples/joint-closure-host.json?raw'
import { decodeJointClosure, decodeJointClosureResponse } from './jointClosureContract'
import { jointClosureFixture, jointDocumentFixture, jointGoodsFixture, jointItemFixture, jointPendingFixture, jointWorkFixture } from './jointClosureFixtures.testSupport'

const read = (value: unknown) => decodeJointClosure(value, id(1))
const material = { subcontractorPartyId: id(50), transferId: id(51), place: 'AtSubcontractor', labelCode: 'SENTETIK-BOBIN', quantityKg: '2000' } as const
describe('ALS-D167 joint closure decoder (SENTETIK)', () => {
  it('reads an open order, a proposal and a decided one', () => {
    for (const value of [jointClosureFixture(), jointPendingFixture(), jointClosureFixture({ serviceOrders: [jointDocumentFixture({ materialState: 'Found', materials: [material] })],
      closures: [jointItemFixture({ state: 'Approved', decidedAtUtc: '2026-12-24T10:00:00Z', canApprove: false, canRefuse: false })] })]) expect(read(value)).toEqual(value)
    expect(read(jointClosureFixture({ orderId: id(2) }))).toBeNull()
  })
  // The API test writes this file's text from the real serializer and fails when they differ.
  it('reads what the host really sends', () => {
    const host: unknown = JSON.parse(hostRaw), decoded = decodeJointClosureResponse(host, id(1), false)
    expect(decoded).toEqual(host)
    expect(decoded?.order.serviceOrders.map((entry) => entry.materialState)).toEqual(['Found', 'Unavailable'])
    expect(decoded?.order.serviceOrders[0].materials[0].sharedWithOtherSource).toBe(true)
    expect(decoded?.order.closures.map((entry) => entry.state)).toEqual(['Refused', 'Requested'])
  })
  it.each(Object.keys(jointClosureFixture()))('refuses a view without %s', (key) => {
    const { [key as 'goods']: _, ...rest } = jointClosureFixture()
    expect(read(rest)).toBeNull()
  })
  it.each(Object.keys(jointItemFixture()))('refuses a closure without %s', (key) => {
    const { [key as 'state']: _, ...rest } = jointItemFixture()
    expect(read({ ...jointPendingFixture(), closures: [rest] })).toBeNull()
  })
  it.each([
    ['an extra field', { extra: 1 }], ['a number as quantity', { goods: [{ ...jointGoodsFixture(), remaining: 4 }] }],
    ['a goods line that names a document', { goods: [{ ...jointGoodsFixture(), serviceOrderId: id(20) }] }], ['a closed line as open', { goods: [jointGoodsFixture({ remaining: '0' })] }],
    ['a line twice', { goods: [jointGoodsFixture(), jointGoodsFixture()] }], ['a service line without its document', { serviceOrders: [] }],
    ['goods away without saying which', { serviceOrders: [jointDocumentFixture({ materialState: 'Found' })] }],
    ['an unknown answer with goods', { serviceOrders: [jointDocumentFixture({ materialState: 'Unavailable', materials: [material] })] }],
    ['a shared label that is not shared', { serviceOrders: [{ ...jointDocumentFixture(), materialState: 'Found', materials: [{ ...material, sharedWithOtherSource: false }] }] }],
    ['an unknown place', { serviceOrders: [{ ...jointDocumentFixture(), materialState: 'Found', materials: [{ ...material, place: 'Lost' }] }] }],
    ['a request while one is pending', { closures: [jointItemFixture()] }],
    ['two pending proposals', { canRequest: false, closures: [jointItemFixture(), jointItemFixture({ closureId: id(41) })] }],
    ['a changed balance that can be approved', { canRequest: false, closures: [jointItemFixture({ balanceChanged: true })] }],
    ['a refusal without a reason', { closures: [jointItemFixture({ state: 'Refused', decidedAtUtc: '2026-12-24T10:00:00Z', canApprove: false, canRefuse: false })] }],
    ['a closure of nothing', { canRequest: false, closures: [jointItemFixture({ goods: null, services: [] })] }],
    ['a request on an order without a bound document', { isJoint: false }],
    ['a service line without a name', { services: [{ ...jointWorkFixture(), name: null }] }],
  ])('refuses %s', (_, change) => { expect(read({ ...jointClosureFixture(), ...change })).toBeNull() })
  it('accepts a command answer only for its own closure and its own replay header', () => {
    const answer = { closureId: id(40), order: jointPendingFixture(), isReplay: false, originalCorrelationId: 'SENTETIK' }
    expect(decodeJointClosureResponse(answer, id(1), false)).toEqual(answer)
    expect(decodeJointClosureResponse(answer, id(1), true)).toBeNull()
    expect(decodeJointClosureResponse({ ...answer, closureId: id(41) }, id(1), false)).toBeNull()
    expect(decodeJointClosureResponse({ ...answer, originalCorrelationId: '' }, id(1), false)).toBeNull()
  })
})
