/**
 * H-2 (FNS-D204): the treasury balance decoder fails closed — exact members, the verified company, the requested kind,
 * account and date, and exact signed decimal text. Synthetic (SENTETIK) values only.
 */

import { describe, expect, it } from 'vitest'
import {
  decodeTreasuryBalance,
  formatSignedDecimalTr,
  isSignedDecimalText,
  type TreasuryBalanceRequest,
} from './treasuryBalanceContract'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const OTHER = '99999999-9999-4999-8999-999999999999'
const ACCOUNT = 'bbbbbbbb-0000-4000-8000-000000000001'
const CURRENCY = '22222222-2222-4222-8222-222222222222'
const REQUEST: TreasuryBalanceRequest = { kind: 'bank', accountId: ACCOUNT, throughDate: '2026-12-14' }

const body = (overrides: Record<string, unknown> = {}): Record<string, unknown> => ({
  companyId: COMPANY,
  kind: 'Bank',
  accountId: ACCOUNT,
  currencyId: CURRENCY,
  throughDate: '2026-12-14',
  balance: '1234.50',
  ...overrides,
})

describe('decodeTreasuryBalance', () => {
  it('keeps the server text byte for byte', () => {
    expect(decodeTreasuryBalance(body({ balance: '-0001234.5000' }), COMPANY, REQUEST)).toEqual({
      ok: true,
      value: { companyId: COMPANY, kind: 'bank', accountId: ACCOUNT, currencyId: CURRENCY, throughDate: '2026-12-14',
        balance: '-0001234.5000' },
    })
    expect(decodeTreasuryBalance(body({ kind: 'Cash', throughDate: null, balance: '0' }), COMPANY,
      { kind: 'cash', accountId: ACCOUNT.toUpperCase(), throughDate: null }).ok).toBe(true)
  })

  it.each([
    ['a missing member', (() => { const value = body(); delete value.balance; return value })()],
    ['an extra member', body({ total: '1' })],
    ['another company', body({ companyId: OTHER })],
    ['another kind', body({ kind: 'Cash' })],
    ['a lower-case kind', body({ kind: 'bank' })],
    ['another account', body({ accountId: OTHER })],
    ['another date', body({ throughDate: '2026-12-13' })],
    ['a null date for a dated read', body({ throughDate: null })],
    ['an impossible date', body({ throughDate: '2026-02-30' })],
    ['a nil currency', body({ currencyId: '00000000-0000-0000-0000-000000000000' })],
    ['a numeric balance', body({ balance: 1234.5 })],
    ['a null balance', body({ balance: null })],
    ['a comma balance', body({ balance: '1234,50' })],
    ['a plus sign', body({ balance: '+1' })],
    ['a negative zero', body({ balance: '-0.00' })],
    ['an exponent', body({ balance: '1e3' })],
    ['spaces', body({ balance: ' 1' })],
  ])('refuses %s', (_name, value) => {
    expect(decodeTreasuryBalance(value, COMPANY, REQUEST)).toEqual({ ok: false })
  })

  it('refuses a body that is not an object', () => {
    for (const value of [null, [], 'x', 1]) expect(decodeTreasuryBalance(value, COMPANY, REQUEST).ok).toBe(false)
  })
})

describe('signed decimal display', () => {
  it('regroups digits only and keeps the sign', () => {
    expect(formatSignedDecimalTr('1234567.50')).toBe('1.234.567,50')
    expect(formatSignedDecimalTr('-1000')).toBe('-1.000')
    expect(formatSignedDecimalTr('0')).toBe('0')
    expect(formatSignedDecimalTr('1,5')).toBeNull()
    expect(isSignedDecimalText('-0')).toBe(false)
  })
})
