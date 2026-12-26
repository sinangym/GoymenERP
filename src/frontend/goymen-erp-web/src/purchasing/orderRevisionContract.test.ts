import { describe, expect, it } from 'vitest'
import hostRaw from './examples/order-revision-host.json?raw'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { decodeOrderRevisionResponse, decodeOrderRevisions } from './orderRevisionContract'
import { orderRevisionsFixture, pendingRevisionFixture, revisableLineFixture, revisionItemFixture, revisionPriceFixture } from './orderRevisionFixtures.testSupport'

const read = (value: unknown) => decodeOrderRevisions(value, id(1))
const decided = { decidedAtUtc: '2026-12-24T10:00:00Z', canApprove: false, canRefuse: false } as const
describe('ALS-D9 order revision decoder (SENTETIK)', () => {
  it('reads an open order, a proposal, decided ones and hidden prices', () => {
    const priced = revisableLineFixture({ pricePending: false, price: revisionPriceFixture(), state: 'Invoiced' })
    const hidden = { ...revisionItemFixture({ canApprove: false }), prices: [{ lineId: id(11), lineNo: 1, wasPending: false, previousPrice: null, price: null }] }
    for (const value of [orderRevisionsFixture(), orderRevisionsFixture({ currency: null }), orderRevisionsFixture({ rateState: 'Open', exchangeRate: { rate: '40.25', rateDate: '2026-12-01' }, lines: [] }),
      orderRevisionsFixture({ lines: [revisableLineFixture({ state: 'Invoiced', certificateRequest: 'Type31' })] }),
      pendingRevisionFixture({ prices: [], certificates: [{ lineId: id(11), lineNo: 1, previous: 'NotSpecified', current: 'Type32' }] }),
      pendingRevisionFixture({ prices: [], exchangeRate: { previous: null, current: { rate: '40', rateDate: '2026-12-01' } } }), pendingRevisionFixture(),
      orderRevisionsFixture({ revisionNo: 2, canRequest: false, lines: [priced], revisions: [revisionItemFixture({ state: 'Approved', ...decided }),
        revisionItemFixture({ revisionId: id(40), state: 'Refused', revisionNo: null, decisionReason: 'SENTETIK', ...decided })] }),
      orderRevisionsFixture({ priceDisclosure: 'Withheld', canRequest: false, lines: [{ ...priced, price: null }], revisions: [hidden] })]) expect(read(value)).toEqual(value)
    expect(read(orderRevisionsFixture({ orderId: id(2) }))).toBeNull()
  })
  // The API test writes this file's text from the real serializer and fails when they differ.
  it('reads what the host really sends', () => {
    const host: unknown = JSON.parse(hostRaw), decoded = decodeOrderRevisionResponse(host, id(1), false)
    expect(decoded).toEqual(host)
    expect(decoded?.order.lines.map((entry) => [entry.pricePending, entry.state])).toEqual([[true, 'Open'], [false, 'Invoiced']])
    expect([decoded?.order.exchangeRate, decoded?.order.rateState, decoded?.order.lines[0]?.certificateRequest]).toEqual([{ rate: '40.25', rateDate: '2026-12-01' }, 'Invoiced', 'Type32'])
    expect(decoded?.order.revisions.map((entry) => [entry.state, entry.revisionNo])).toEqual([['Refused', null], ['Requested', 2]])
  })
  it.each(Object.keys(orderRevisionsFixture()))('refuses a view without %s', (key) => {
    const { [key as 'lines']: _, ...rest } = orderRevisionsFixture()
    expect(read(rest)).toBeNull()
  })
  it.each(Object.keys(revisionItemFixture()))('refuses a revision without %s', (key) => {
    const { [key as 'state']: _, ...rest } = revisionItemFixture()
    expect(read({ ...pendingRevisionFixture(), revisions: [rest] })).toBeNull()
  })
  it.each([
    ['an extra field', { extra: 1 }], ['a price as a number', { lines: [{ ...revisableLineFixture(), pricePending: false, price: { ...revisionPriceFixture(), unitPrice: 30 } }] }],
    ['a priced line that shows no price', { lines: [revisableLineFixture({ pricePending: false })] }], ['a pending line with a price', { lines: [revisableLineFixture({ price: revisionPriceFixture() })] }],
    ['a price that should be hidden', { priceDisclosure: 'Withheld', canRequest: false, lines: [revisableLineFixture({ pricePending: false, price: revisionPriceFixture() })] }],
    ['a line twice', { lines: [revisableLineFixture(), revisableLineFixture()] }], ['an unknown line state', { lines: [{ ...revisableLineFixture(), state: 'Closed' }] }],
    ['a request with nothing open', { lines: [revisableLineFixture({ state: 'NeedsLineApproval' })] }], ['a request without seeing prices', { priceDisclosure: 'Withheld' }],
    ['a price without a currency', { currency: null, lines: [revisableLineFixture({ pricePending: false, price: revisionPriceFixture() })] }],
    ['a request while one is pending', { revisions: [revisionItemFixture()] }], ['revision number zero', { revisionNo: 0 }],
    ['two pending proposals', { canRequest: false, revisions: [revisionItemFixture(), revisionItemFixture({ revisionId: id(42) })] }],
    ['a changed proposal that can be approved', { canRequest: false, revisions: [revisionItemFixture({ changed: true })] }],
    ['a refusal without a reason', { revisions: [revisionItemFixture({ state: 'Refused', revisionNo: null, ...decided })] }],
    ['a refusal with a number', { revisions: [revisionItemFixture({ state: 'Refused', decisionReason: 'SENTETIK', ...decided })] }],
    ['a rate as a number', { rateState: 'Open', exchangeRate: { rate: 40.25, rateDate: '2026-12-01' } }], ['a zero rate', { rateState: 'Open', exchangeRate: { rate: '0', rateDate: '2026-12-01' } }],
    ['a rate without its day', { rateState: 'Open', exchangeRate: { rate: '40', rateDate: null } }], ['a rate without a currency', { currency: null, rateState: 'Open' }],
    ['an unknown rate state', { rateState: 'Closed' }], ['an unknown certificate', { lines: [{ ...revisableLineFixture(), certificateRequest: '3.1' }] }],
    ['a certificate change that changes nothing', { canRequest: false, revisions: [revisionItemFixture({ certificates: [{ lineId: id(11), lineNo: 1, previous: 'Type31', current: 'Type31' }] })] }],
    ['a rate change without the new rate', { canRequest: false, revisions: [{ ...revisionItemFixture(), exchangeRate: { previous: null, current: null } }] }],
    ['a proposal of nothing', { canRequest: false, revisions: [revisionItemFixture({ prices: [] })] }],
  ])('refuses %s', (_, change) => { expect(read({ ...orderRevisionsFixture(), ...change })).toBeNull() })
  it('accepts a command answer only for its own revision and its own replay header', () => {
    const answer = { revisionId: id(41), order: pendingRevisionFixture(), isReplay: false, originalCorrelationId: 'SENTETIK' }
    expect(decodeOrderRevisionResponse(answer, id(1), false)).toEqual(answer)
    expect(decodeOrderRevisionResponse(answer, id(1), true)).toBeNull()
    expect(decodeOrderRevisionResponse({ ...answer, revisionId: id(99) }, id(1), false)).toBeNull()
    expect(decodeOrderRevisionResponse({ ...answer, extra: 1 }, id(1), false)).toBeNull()
  })
})
