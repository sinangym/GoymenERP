/** Synthetic decoder sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { describe, expect, it } from 'vitest'
import { MAPPING_SOURCE, decodeMappingPage, mappingMissing } from './contract'
import { proposalFor } from './proposal'

const COMPANY = '11111111-1111-1111-1111-111111111111'
const row = (over: Record<string, unknown> = {}) => ({ productId: '22222222-2222-2222-2222-222222222222', code: 'MAM-0001', name: 'SENTETIK mamul',
  productVersion: '3', isDraft: false, roles: { purchasable: false, sellable: true, productionInput: false, productionOutput: true },
  profileVersion: '0', boughtForResale: null, customerGoodsProcessing: null, defaultPurchasePurpose: null, workCenters: [], allowedClasses: [],
  pending: null, missing: ['defaultPurchasePurpose', 'workCenters'], ...over })
const page = (items: unknown[], nextAfter: string | null = null, over: Record<string, unknown> = {}) =>
  ({ companyId: COMPANY, items, nextAfter, sourceVersion: MAPPING_SOURCE, ...over })

describe('Z-01 mapping list decoder', () => {
  it('accepts an ordered page whose cursor is its last code', () => {
    const decoded = decodeMappingPage(page([row(), row({ productId: '33333333-3333-3333-3333-333333333333', code: 'MAM-0002' })], 'MAM-0002'), COMPANY, null)
    expect(decoded?.items.map((item) => item.code)).toEqual(['MAM-0001', 'MAM-0002'])
  })

  it('fails closed on a wrong company, an unordered page, a stale cursor, a non-producible card or a gap list that disagrees', () => {
    expect(decodeMappingPage(page([row()]), '99999999-9999-9999-9999-999999999999', null)).toBeNull()
    expect(decodeMappingPage(page([row({ code: 'B' }), row({ code: 'A' })]), COMPANY, null)).toBeNull()
    expect(decodeMappingPage(page([row()]), COMPANY, 'MAM-0001')).toBeNull()
    expect(decodeMappingPage(page([row()], 'MAM-9999'), COMPANY, null)).toBeNull()
    expect(decodeMappingPage(page([row({ roles: { purchasable: false, sellable: true, productionInput: false, productionOutput: null } })]), COMPANY, null)).toBeNull()
    expect(decodeMappingPage(page([row({ missing: [] })]), COMPANY, null)).toBeNull()
    expect(decodeMappingPage(page([row({ extra: 1 })]), COMPANY, null)).toBeNull()
    expect(decodeMappingPage(page([row()], null, { sourceVersion: 'other' }), COMPANY, null)).toBeNull()
  })

  it('mirrors the server gap rule', () => {
    expect(mappingMissing(null, 0)).toEqual(['defaultPurchasePurpose', 'workCenters'])
    expect(mappingMissing(3, 1)).toEqual([])
  })

  it('builds a bulk proposal only for an active card with evaluated roles and an allowed purpose, keeping its work centers', () => {
    const active = decodeMappingPage(page([row({ roles: { purchasable: true, sellable: true, productionInput: true, productionOutput: true },
      allowedClasses: [1] })]), COMPANY, null)!.items[0]
    const proposal = proposalFor(active, 1, 'SENTETIK')
    expect(typeof proposal).toBe('object')
    expect(proposal).toMatchObject({ expectedProductVersion: '3', expectedProfileVersion: '0', defaultPurchasePurpose: 1, workCenters: [], boughtForResale: false })
    expect(proposalFor(active, 2, 'SENTETIK')).toBe('purposeNotAllowed')
    expect(proposalFor({ ...active, isDraft: true }, 1, 'SENTETIK')).toBe('notProposable')
    const pending = { proposalId: '44444444-4444-4444-4444-444444444444', status: 1 as const, expectedProfileVersion: '0',
      profile: { roles: { purchasable: true, sellable: true, productionInput: true, productionOutput: true }, boughtForResale: false,
        customerGoodsProcessing: false, defaultPurchasePurpose: 1 as const, workCenters: [] },
      proposedBy: '55555555-5555-5555-5555-555555555555', proposedInCompanyId: COMPANY, reason: 'SENTETIK', proposedAtUtc: '2026-12-26T06:00:00Z',
      decidedBy: null, decidedAtUtc: null, decisionReason: null }
    expect(proposalFor({ ...active, pending }, 1, 'SENTETIK')).toBe('notProposable')
    // D P2: a row's pending proposal is decoded in full, never accepted as a bare id.
    expect(decodeMappingPage(page([row({ pending })]), COMPANY, null)?.items[0].pending?.reason).toBe('SENTETIK')
    expect(decodeMappingPage(page([row({ pending: '44444444-4444-4444-4444-444444444444' })]), COMPANY, null)).toBeNull()
    expect(proposalFor({ ...active, roles: { ...active.roles, sellable: null } }, 1, 'SENTETIK')).toBe('notProposable')
  })
})
