import { describe, expect, it } from 'vitest'
import { decodeWeighingDifferencePolicy, weighingRateInput } from './weighingDifferencePolicyContract'

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const row = { policyId: '11111111-1111-4111-8111-111111111111', version: '1', excessApprovalRatePercent: '0.5', publishedBy: 'SENTETIK', publishedAtUtc: '2026-11-17T09:00:00+00:00', reason: 'SENTETIK yayın' }
const fixture = () => ({ companyId: company, version: '1', current: { ...row }, versions: [{ ...row }] })
describe('SAT-D344 strict company rate contract', () => {
  it('distinguishes no publication from a published rate and never accepts zero', () => {
    expect(decodeWeighingDifferencePolicy({ companyId: company, version: '0', current: null, versions: [] }, company)?.current).toBeNull()
    expect(decodeWeighingDifferencePolicy(fixture(), company)?.current?.excessApprovalRatePercent).toBe('0.5')
    expect(weighingRateInput('100')).toBe(true)
    expect(weighingRateInput('0.0001')).toBe(true)
    for (const bad of ['0', '0.0000', '100.1', '101', '0,5', '02', '-1', '']) expect(weighingRateInput(bad)).toBe(false)
    expect(weighingRateInput('0.00001')).toBe(false)
  })
  it('rejects foreign company, malformed decimals, missing current, extra fields and contradictory history', () => {
    expect(decodeWeighingDifferencePolicy(fixture(), 'bbbbbbbb-0000-4000-8000-000000000002')).toBeNull()
    expect(decodeWeighingDifferencePolicy({ ...fixture(), current: null }, company)).toBeNull()
    expect(decodeWeighingDifferencePolicy({ ...fixture(), extra: true }, company)).toBeNull()
    expect(decodeWeighingDifferencePolicy({ ...fixture(), versions: [] }, company)).toBeNull()
    for (const excessApprovalRatePercent of [0.5, '0', '-1', '1e2', '0.00001', '0.50']) {
      const bad = { ...row, excessApprovalRatePercent }
      expect(decodeWeighingDifferencePolicy({ ...fixture(), current: bad, versions: [bad] }, company)).toBeNull()
    }
    expect(decodeWeighingDifferencePolicy({ ...fixture(), current: { ...row, excessApprovalRatePercent: '1' } }, company)).toBeNull()
  })
})
