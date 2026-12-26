import { describe, expect, it } from 'vitest'
import { allowedClasses, decodePurposeView, purposeRule, PURPOSE_SOURCE, type PurposeRoles } from './contract'

const COMPANY = '11111111-1111-1111-1111-111111111111'
const PRODUCT = '22222222-2222-2222-2222-222222222222'
const R = (purchasable: boolean | null, sellable: boolean | null, productionInput: boolean | null, productionOutput: boolean | null): PurposeRoles =>
  ({ purchasable, sellable, productionInput, productionOutput })
const base = { companyId: COMPANY, productId: PRODUCT, productVersion: '7', isDraft: false, roles: R(null, null, null, null), derivedRoles: [],
  profileVersion: '0', boughtForResale: null, customerGoodsProcessing: null, defaultPurchasePurpose: null, workCenters: [], allowedClasses: [],
  updatedAtUtc: null, pending: null, sourceVersion: PURPOSE_SOURCE }

describe('Z-01 purpose profile contract (roles are the single source)', () => {
  it('derives Trade only from the resale flag (with purchasable and sellable), and Production only from production input', () => {
    expect(allowedClasses(R(true, true, false, false), false)).toEqual([])
    expect(allowedClasses(R(true, true, false, false), true)).toEqual([2])
    expect(allowedClasses(R(true, false, false, false), true)).toEqual([])
    expect(allowedClasses(R(true, true, true, true), false)).toEqual([1])
    expect(allowedClasses(R(null, null, null, null), true)).toEqual([])
  })
  it('mirrors the server rule', () => {
    expect(purposeRule({ roles: R(false, false, false, false), boughtForResale: false, customerGoodsProcessing: false, defaultPurchasePurpose: 3, workCenters: [] })).toBe('attributeRequired')
    expect(purposeRule({ roles: R(true, true, true, true), boughtForResale: false, customerGoodsProcessing: false, defaultPurchasePurpose: 2, workCenters: [] })).toBe('purposeMismatch')
    expect(purposeRule({ roles: R(true, true, true, false), boughtForResale: true, customerGoodsProcessing: false, defaultPurchasePurpose: 2, workCenters: [] })).toBeNull()
    expect(purposeRule({ roles: R(null, true, true, false), boughtForResale: false, customerGoodsProcessing: false, defaultPurchasePurpose: 3, workCenters: [] })).toBe('invalid')
  })
  it('accepts an unset profile only without values, and refuses classes that do not match the roles', () => {
    expect(decodePurposeView(base, COMPANY, PRODUCT)).not.toBeNull()
    expect(decodePurposeView({ ...base, allowedClasses: [2] }, COMPANY, PRODUCT)).toBeNull()
    expect(decodePurposeView({ ...base, roles: R(true, true, false, false), allowedClasses: [2] }, COMPANY, PRODUCT)).toBeNull()
    expect(decodePurposeView({ ...base, roles: R(true, true, false, false) }, COMPANY, PRODUCT)).not.toBeNull()
    expect(decodePurposeView({ ...base, defaultPurchasePurpose: 2 }, COMPANY, PRODUCT)).toBeNull()
    expect(decodePurposeView({ ...base, extra: 1 }, COMPANY, PRODUCT)).toBeNull()
  })
})
