import { describe, expect, it } from 'vitest'
import { decodeGoodsReceiptOverdeliveryPolicy, overdeliveryPercentInput } from './goodsReceiptOverdeliveryPolicyContract'

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const row = { policyId: '11111111-1111-4111-8111-111111111111', version: '1', warningPercent: '0', approvalPercent: '0.000001', publishedBy: 'SENTETIK', publishedAtUtc: '2026-11-17T09:00:00+00:00', reason: 'SENTETIK yayın' }
const fixture = () => ({ companyId: company, version: '1', current: { ...row }, versions: [{ ...row }] })
describe('AG-177 strict company policy contract', () => {
  it('distinguishes no publication from an actual published zero without calculating an excess', () => {
    expect(decodeGoodsReceiptOverdeliveryPolicy({ companyId: company, version: '0', current: null, versions: [] }, company)?.current).toBeNull()
    expect(decodeGoodsReceiptOverdeliveryPolicy(fixture(), company)?.current?.warningPercent).toBe('0')
    expect(overdeliveryPercentInput('100')).toBe(true)
    expect(overdeliveryPercentInput('99.999999')).toBe(true)
    for (const bad of ['100.1', '101', '2,5', '02', '']) expect(overdeliveryPercentInput(bad)).toBe(false)
    expect(overdeliveryPercentInput('0.0000001')).toBe(false)
  })
  it('rejects foreign company, malformed decimals, missing current, extra fields and contradictory history', () => {
    expect(decodeGoodsReceiptOverdeliveryPolicy(fixture(), 'bbbbbbbb-0000-4000-8000-000000000002')).toBeNull()
    expect(decodeGoodsReceiptOverdeliveryPolicy({ ...fixture(), current: null }, company)).toBeNull()
    expect(decodeGoodsReceiptOverdeliveryPolicy({ ...fixture(), extra: true }, company)).toBeNull()
    expect(decodeGoodsReceiptOverdeliveryPolicy({ ...fixture(), versions: [] }, company)).toBeNull()
    for (const warningPercent of [0, '-1', '1e2', '0.0000001', '0.00']) {
      const bad = { ...row, warningPercent }
      expect(decodeGoodsReceiptOverdeliveryPolicy({ ...fixture(), current: bad, versions: [bad] }, company)).toBeNull()
    }
    expect(decodeGoodsReceiptOverdeliveryPolicy({ ...fixture(), current: { ...row, approvalPercent: '1' } }, company)).toBeNull()
  })
})
