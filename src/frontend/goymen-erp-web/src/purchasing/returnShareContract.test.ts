import { describe, expect, it } from 'vitest'
import hostRaw from './examples/return-share-host.json?raw'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { decodeReturnShareResponse, decodeReturnShares } from './returnShareContract'
import { returnShareClaimFixture, returnShareReturnFixture, returnSharesFixture, waitingShareFixture } from './returnShareFixtures.testSupport'

const read = (value: unknown) => decodeReturnShares(value, id(1))
const decided = { decidedAtUtc: '2026-12-24T10:00:00Z', canApprove: false, canRefuse: false } as const
describe('ALS-D170 return share decoder (SENTETIK)', () => {
  it('reads an unknown return, a waiting claim and decided ones', () => {
    for (const value of [returnSharesFixture(), returnSharesFixture({}, { returns: [] }), waitingShareFixture(), waitingShareFixture({ changed: true, canApprove: false }),
      returnSharesFixture({ state: 'Approved', claims: [returnShareClaimFixture({ claimId: id(40), state: 'Refused', decisionReason: 'SENTETIK', ...decided }),
        returnShareClaimFixture({ state: 'Approved', ...decided })] }), returnSharesFixture({ state: 'Known', invoices: [] })]) expect(read(value)).toEqual(value)
    expect(read(returnSharesFixture({}, { orderId: id(2) }))).toBeNull()
  })
  // The API test writes this file's text from the real serializer and fails when they differ.
  it('reads what the host really sends', () => {
    const host: unknown = JSON.parse(hostRaw), decoded = decodeReturnShareResponse(host, id(1), false)
    expect(decoded).toEqual(host)
    expect(decoded?.order.returns.map((entry) => [entry.state, entry.claims.map((claim) => claim.state)])).toEqual([['Waiting', ['Refused', 'Requested']]])
  })
  it.each(Object.keys(returnShareReturnFixture()))('refuses a return without %s', (key) => {
    const { [key as 'state']: _, ...rest } = returnShareReturnFixture()
    expect(read({ ...returnSharesFixture(), returns: [rest] })).toBeNull()
  })
  it.each(Object.keys(returnShareClaimFixture()))('refuses a claim without %s', (key) => {
    const { [key as 'state']: _, ...rest } = returnShareClaimFixture()
    expect(read(returnSharesFixture({ state: 'Waiting', claims: [rest as never] }))).toBeNull()
  })
  it.each([
    ['an extra field', { ...returnSharesFixture(), extra: 1 }], ['a quantity as a number', returnSharesFixture({ quantity: 2 as never })], ['a signed part', waitingShareFixture({ invoicedQuantity: '-1' })],
    ['an unknown state', returnSharesFixture({ state: 'Open' as never })], ['a waiting return without a claim', returnSharesFixture({ state: 'Waiting' })],
    ['a claim on a return that does not wait', returnSharesFixture({ claims: [returnShareClaimFixture()] })], ['an approved return without its claim', returnSharesFixture({ state: 'Approved' })],
    ['a changed claim that can be approved', waitingShareFixture({ changed: true })], ['a refusal without its reason', returnSharesFixture({ claims: [returnShareClaimFixture({ state: 'Refused', ...decided })] })],
    ['the same invoice twice', waitingShareFixture({ invoiceIds: [id(51), id(51)] })],
  ])('refuses %s', (_, value) => expect(read(value)).toBeNull())
  it('refuses a response whose replay flag or claim does not agree', () => {
    const body = { claimId: id(41), order: waitingShareFixture(), isReplay: false, originalCorrelationId: 'SENTETIK' }
    expect(decodeReturnShareResponse(body, id(1), false)).toEqual(body); expect(decodeReturnShareResponse(body, id(1), true)).toBeNull()
    expect(decodeReturnShareResponse({ ...body, claimId: id(42) }, id(1), false)).toBeNull()
  })
})
