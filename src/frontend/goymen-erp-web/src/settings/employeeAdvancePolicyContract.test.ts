import { describe, expect, it } from 'vitest'
import { decodeAdvancePolicy, isAdvanceAmount } from './employeeAdvancePolicyContract'
const COMPANY = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const TRY = '11111111-1111-4111-8111-111111111111'
const currencies = [{ currencyId: TRY, code: 'TRY', displayLabel: 'Türk lirası' }]
const row = { version: '1', currencyId: TRY, limit: '10000', openDays: 30, recordedBy: 'SENTETIK', recordedAtUtc: '2026-12-22T10:00:00Z', reason: 'SENTETIK' }
describe('employee advance policy decoder (S28.2)', () => {
  it('decodes the missing and the recorded policy', () => {
    expect(decodeAdvancePolicy({ companyId: COMPANY, version: '0', history: [], currencies }, COMPANY)?.limit).toBeNull()
    expect(decodeAdvancePolicy({ companyId: COMPANY, currencyId: null, limit: null, openDays: null, version: '0', history: [], currencies }, COMPANY)?.version).toBe('0')
    expect(decodeAdvancePolicy({ companyId: COMPANY, currencyId: TRY, limit: '10000', openDays: 30, version: '1', history: [row], currencies }, COMPANY)?.openDays).toBe(30)
  })
  it('fails closed on a seeded default, a mismatch, another company or an unknown field', () => {
    expect(decodeAdvancePolicy({ companyId: COMPANY, currencyId: TRY, limit: '10000', openDays: 30, version: '0', history: [], currencies }, COMPANY)).toBeNull()
    expect(decodeAdvancePolicy({ companyId: COMPANY, currencyId: TRY, limit: '9000', openDays: 30, version: '1', history: [row], currencies }, COMPANY)).toBeNull()
    expect(decodeAdvancePolicy({ companyId: COMPANY, currencyId: TRY, limit: '10000', openDays: 30, version: '1', history: [row], currencies }, TRY)).toBeNull()
    expect(decodeAdvancePolicy({ companyId: COMPANY, version: '0', history: [], currencies, extra: 1 }, COMPANY)).toBeNull()
    expect(decodeAdvancePolicy({ companyId: COMPANY, currencyId: TRY, limit: '10000', openDays: 367, version: '1', history: [{ ...row, openDays: 367 }], currencies }, COMPANY)).toBeNull()
  })
  it('accepts only a positive plain decimal amount', () => {
    for (const value of ['1', '10000', '12500.5', '0.01']) expect(isAdvanceAmount(value)).toBe(true)
    for (const value of ['0', '-1', '1e3', '10.0', '01', '1,5', '', ' 1']) expect(isAdvanceAmount(value)).toBe(false)
  })
})
