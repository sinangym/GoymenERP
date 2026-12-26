/** FX-E: the strict realized exchange report decoder — exact keys, known enums, two-decimal TL, in-range days. SENTETIK. */

import { describe, expect, it } from 'vitest'
import { decodeRealizedExchangeAnswer, decodeRealizedExchangeReport } from './realizedExchangeContract'
import {
  CANDIDATE,
  EXCHANGE_FROM_DAY,
  EXCHANGE_TO_DAY,
  PENDING_LINE,
  REVERSED_LINE,
  exchangeLine,
  exchangeReport,
} from './realizedExchangeFixtures'
import { COMPANY_A, COMPANY_B } from './testHarness'

const decode = (value: unknown) => decodeRealizedExchangeReport(value, COMPANY_A, EXCHANGE_FROM_DAY, EXCHANGE_TO_DAY)

describe('realized exchange report decoder', () => {
  it('accepts the server report and keeps its figures as text', () => {
    const decoded = decode(exchangeReport())
    expect(decoded.ok).toBe(true)
    if (!decoded.ok) return
    expect(decoded.value.lines[0].difference).toBe('50.00')
    expect(decoded.value.lines[0].reversedOn).toBeNull()
    expect(decoded.value.reversed[0].reversedOn).toBe('2026-12-07')
    expect(decoded.value.candidates[0].netTry).toBe('50.00')
  })

  it.each([
    ['another company', { companyId: COMPANY_B }],
    ['another range', { from: '2026-11-30' }],
    ['an extra key', { extra: 1 }],
    ['a one-decimal TL total', { gainTry: '50.0' }],
    ['a measured line without its TL figures', { lines: [exchangeLine({ difference: null })] }],
    ['a pending line among measured lines', { lines: [PENDING_LINE] }],
    ['a measured line among pending lines', { pending: [exchangeLine()] }],
    ['a reversed line without its day', { reversed: [exchangeLine()] }],
    ['a live line with a reversal day', { lines: [REVERSED_LINE] }],
    ['a settlement day outside the range', { lines: [exchangeLine({ settlementDay: '2026-12-10' })] }],
    ['an unknown status', { lines: [exchangeLine({ status: 'Guess' })] }],
    ['an unknown source', { candidates: [{ ...CANDIDATE, source: 'Offset' }] }],
    ['a candidate with no lines', { candidates: [{ ...CANDIDATE, lines: 0 }] }],
    ['a numeric amount', { lines: [exchangeLine({ amount: 100 })] }],
  ])('fails closed on %s', (_name, overrides) => {
    expect(decode(exchangeReport(overrides)).ok).toBe(false)
  })

  it('accepts an offset leg as its own source', () => {
    const decoded = decode(exchangeReport({
      lines: [exchangeLine({ source: 'OffsetPayable' })],
      candidates: [{ ...CANDIDATE, source: 'OffsetReceivable' }],
    }))
    expect(decoded.ok).toBe(true)
    if (!decoded.ok) return
    expect(decoded.value.lines[0].source).toBe('OffsetPayable')
    expect(decoded.value.candidates[0].source).toBe('OffsetReceivable')
  })

  it('accepts an endorsement allocation as its own source (P2-f1d)', () => {
    const decoded = decode(exchangeReport({
      lines: [exchangeLine({ source: 'Endorsement' })],
      candidates: [{ ...CANDIDATE, source: 'Endorsement' }],
    }))
    expect(decoded.ok).toBe(true)
    if (!decoded.ok) return
    expect(decoded.value.lines[0].source).toBe('Endorsement')
    expect(decoded.value.candidates[0].source).toBe('Endorsement')
  })

  it('accepts a card-closed foreign payable as its own source (KK-1c)', () => {
    const decoded = decode(exchangeReport({ lines: [exchangeLine({ source: 'CompanyCardPayable' })], candidates: [] }))
    expect(decoded.ok).toBe(true)
    if (!decoded.ok) return
    expect(decoded.value.lines[0].source).toBe('CompanyCardPayable')
    expect(decode(exchangeReport({ lines: [exchangeLine({ source: 'CompanyCard' })], candidates: [] })).ok).toBe(false)
  })

  it('maps the two stated refusals and nothing else', () => {
    const answer = (value: unknown) => decodeRealizedExchangeAnswer(value, COMPANY_A, EXCHANGE_FROM_DAY, EXCHANGE_TO_DAY)
    expect(answer({ realizedExchangeRefusal: 'TooManyFacts' })).toEqual({
      ok: true, value: { kind: 'refused', refusal: 'TooManyFacts' },
    })
    expect(answer({ realizedExchangeRefusal: 'Other' }).ok).toBe(false)
    expect(answer(exchangeReport()).ok).toBe(true)
  })
})
