/**
 * P2-f1b given instrument decoder: exact member sets, the bound company, disclosure ⇔ money, the version / status
 * invariant and the command result's shape. SENTETIK fixtures only.
 */

import { describe, expect, it } from 'vitest'
import {
  decodeGivenInstrument,
  decodeGivenInstrumentCommandResult,
  decodeGivenInstrumentDetail,
  decodeGivenInstrumentPage,
} from './givenInstrumentContract'
import { GIVEN_COMPANY, GIVEN_CURRENCY, givenBody, givenDetailBody, givenMovementBody } from './givenInstrumentFixtures'

const OTHER_COMPANY = 'e0000000-0000-4000-8000-00000000000e'

describe('decodeGivenInstrument', () => {
  it('decodes the server shape exactly', () => {
    const decoded = decodeGivenInstrument(givenBody(), GIVEN_COMPANY)
    expect(decoded.ok).toBe(true)
    if (decoded.ok) {
      expect(decoded.value.status).toBe('Issued')
      expect(decoded.value.amount).toEqual({ disclosure: 'Visible', money: { amount: '1500.00', currencyId: GIVEN_CURRENCY } })
    }
  })

  it.each([
    ['a missing member', (() => { const { description: _ignored, ...rest } = givenBody(); return rest })()],
    ['an extra member', givenBody({ treasuryAccountId: null })],
    ['an unknown status', givenBody({ status: 'Bounced' })],
    ['an unknown kind', givenBody({ kind: 'Bill' })],
    ['a number amount', givenBody({ amount: { disclosure: 'Visible', money: { amount: 1500, currencyId: GIVEN_CURRENCY } } })],
    ['money in another currency', givenBody({ amount: { disclosure: 'Visible', money: { amount: '1500.00', currencyId: OTHER_COMPANY } } })],
    ['a redacted amount with digits', givenBody({ amount: { disclosure: 'Redacted', money: { amount: '1', currencyId: GIVEN_CURRENCY } } })],
    ['a zero amount', givenBody({ amount: { disclosure: 'Visible', money: { amount: '0', currencyId: GIVEN_CURRENCY } } })],
    ['a first version that is not issued', givenBody({ status: 'Paid' })],
    ['a second version still issued', givenBody({ version: '2' })],
    ['a status date before the issue', givenBody({ statusChangedOn: '2026-09-30' })],
    ['an empty bank account', givenBody({ bankAccountId: '00000000-0000-0000-0000-000000000000' })],
    ['a null serial', givenBody({ serialNumber: null })],
  ])('refuses %s', (_name, value) => {
    expect(decodeGivenInstrument(value, GIVEN_COMPANY).ok).toBe(false)
  })

  it('refuses another company', () => {
    expect(decodeGivenInstrument(givenBody(), OTHER_COMPANY).ok).toBe(false)
  })
})

describe('decodeGivenInstrumentDetail / Page / CommandResult', () => {
  it('a final instrument offers no next step', () => {
    const paid = givenBody({ status: 'Paid', version: '2', statusChangedOn: '2026-11-30' })
    expect(decodeGivenInstrumentDetail(givenDetailBody(paid, []), GIVEN_COMPANY).ok).toBe(true)
    expect(decodeGivenInstrumentDetail(givenDetailBody(paid, ['Pay']), GIVEN_COMPANY).ok).toBe(false)
    expect(decodeGivenInstrumentDetail(givenDetailBody(givenBody(), ['Collect']), GIVEN_COMPANY).ok).toBe(false)
    expect(decodeGivenInstrumentDetail(givenDetailBody(givenBody(), ['Pay'], [givenMovementBody({ toStatus: 'X' })]),
      GIVEN_COMPANY).ok).toBe(false)
  })

  it('a page binds every item to the company', () => {
    expect(decodeGivenInstrumentPage({ companyId: GIVEN_COMPANY, items: [givenBody()], nextCursor: null }, GIVEN_COMPANY).ok)
      .toBe(true)
    expect(decodeGivenInstrumentPage({ companyId: GIVEN_COMPANY, items: [givenBody({ companyId: OTHER_COMPANY })],
      nextCursor: null }, GIVEN_COMPANY).ok).toBe(false)
  })

  it('a refusal carries no resource and a replay names its first correlation', () => {
    const refusal = { outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'serialNumber', code: 'given_instrument_serial_clash' }] }
    expect(decodeGivenInstrumentCommandResult(refusal, GIVEN_COMPANY).ok).toBe(true)
    expect(decodeGivenInstrumentCommandResult({ ...refusal, resource: givenBody() }, GIVEN_COMPANY).ok).toBe(false)
    expect(decodeGivenInstrumentCommandResult({ ...refusal, outcome: 'Succeeded', resource: givenBody(), isReplay: true,
      originalCorrelationId: '' }, GIVEN_COMPANY).ok).toBe(false)
  })
})
