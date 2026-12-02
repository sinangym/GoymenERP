import { beforeEach, describe, expect, it, vi } from 'vitest'
import { decodeInventoryLabelPhysicalV2, type InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { fetchInventoryLabelPhysicalV2 } from './labelPhysicalApiV2'

const COMPANY = '11111111-1111-1111-1111-111111111111'
const LABEL = '22222222-2222-2222-2222-222222222222'
const ID = '33333333-3333-3333-3333-333333333333'
function fixture(): InventoryLabelPhysicalV2 {
  return { companyId: COMPANY, labelId: LABEL, labelVersion: '3', labelCode: 'SYN-BASE', productId: ID,
    productVersion: 'product-v1', lotId: ID, quantityKind: 'BaseUnit', unitId: ID, unitProfileId: ID,
    unitProfileVersion: 3, quantityScale: 2, physicalQuantity: '10.25', freePhysicalQuantity: '10.25', blockedPhysicalQuantity: '0',
    quantityKg: null, costStatus: 'NotProjected', balances: [{ ownerKind: 'Company', ownerId: COMPANY,
      custodianKind: 'Company', custodianId: COMPANY, locationId: ID, block: 'Free', quantity: '10.25', quantityKg: null, pieceCount: null }] }
}
beforeEach(() => vi.restoreAllMocks())

describe('frozen physical label contract V2', () => {
  it('retains exact decimal strings, the actual profile and null kg without computing quantities', () => {
    expect(decodeInventoryLabelPhysicalV2(fixture(), COMPANY, LABEL)).toEqual(fixture())
  })
  it.each([
    { companyId: ID }, { labelId: ID }, { quantityKg: '10.25' }, { costStatus: 'Known' }, { productVersion: null },
    { unitProfileVersion: 9007199254740992 }, { quantityScale: 0 }, { unitProfileId: null }, { unknown: true },
    { physicalQuantity: 10.25 }, { physicalQuantity: '10.250' }, { quantityKind: 'Other' },
  ])('rejects mismatched or unproven fields %s', (change) => {
    expect(decodeInventoryLabelPhysicalV2({ ...fixture(), ...change }, COMPANY, LABEL)).toBeNull()
  })
  it('rejects missing members, unknown row fields, duplicate rows and enum coercion', () => {
    const { unitProfileId: omitted, ...missing } = fixture()
    expect(omitted).not.toBeNull()
    expect(decodeInventoryLabelPhysicalV2(missing, COMPANY, LABEL)).toBeNull()
    for (const change of [{ quantityKg: '0' }, { ownerKind: ['Company'] }, { quantity: '1.001' }, { extra: true }]) {
      expect(decodeInventoryLabelPhysicalV2({ ...fixture(), balances: [{ ...fixture().balances[0], ...change }] }, COMPANY, LABEL)).toBeNull()
    }
    expect(decodeInventoryLabelPhysicalV2({ ...fixture(), balances: [...fixture().balances, ...fixture().balances] }, COMPANY, LABEL)).toBeNull()
  })
  it('uses the V2 owner path with the existing private company request boundary', async () => {
    const request = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(new Response(JSON.stringify(fixture()), { status: 200 }))
    await expect(fetchInventoryLabelPhysicalV2(COMPANY, LABEL)).resolves.toEqual({ type: 'ok-single', data: fixture() })
    expect(request).toHaveBeenCalledWith(`/api/v2/inventory/labels/${LABEL}/physical`, expect.objectContaining({ cache: 'no-store', headers: expect.objectContaining({ 'X-Company-Id': COMPANY }) }))
  })
  it.each([401, 403, 404, 409, 503])('preserves owner HTTP failure %s', async (status) => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(new Response('{}', { status }))
    await expect(fetchInventoryLabelPhysicalV2(COMPANY, LABEL)).resolves.toEqual({ type: 'http', status, body: {} })
  })
})

function pricedFixture(): InventoryLabelPhysicalV2 {
  return { ...fixture(), costStatus: 'Known', baseUnitCosts: [{ locationId: ID, currencyId: ID, poolVersion: '9007199254740993', unitId: ID,
    unitProfileId: ID, unitProfileVersion: '3', quantityScale: 2, poolQuantity: '20.5', averageCostPerBaseUnit: '123.4567' }] }
}
it('decodes only actual bound stored base-unit pool costs and retains I64/text losslessly', () => {
  expect(decodeInventoryLabelPhysicalV2(pricedFixture(), COMPANY, LABEL)).toEqual(pricedFixture())
  for (const costStatus of ['Hidden','Unavailable'] as const) expect(decodeInventoryLabelPhysicalV2({ ...fixture(), costStatus }, COMPANY, LABEL)?.costStatus).toBe(costStatus)
})
it.each([{ poolVersion: '9007199254740992x' }, { unitProfileVersion: '4' }, { poolQuantity: '0' }, { averageCostPerBaseUnit: '0' },
  { averageCostPerBaseUnit: '123.45678' }, { locationId: LABEL }, { quantityScale: 3 }, { extra: true }])('refuses mismatched or unproven cost fields %j', delta => {
  const value = pricedFixture()
  expect(decodeInventoryLabelPhysicalV2({ ...value, baseUnitCosts: [{ ...value.baseUnitCosts![0], ...delta }] }, COMPANY, LABEL)).toBeNull()
})
it('does not disclose a supplied cost under hidden/unavailable or duplicate/partial location proof', () => {
  const value = pricedFixture()
  expect(decodeInventoryLabelPhysicalV2({ ...value, costStatus: 'Hidden' }, COMPANY, LABEL)).toBeNull()
  expect(decodeInventoryLabelPhysicalV2({ ...value, costStatus: 'Unavailable' }, COMPANY, LABEL)).toBeNull()
  expect(decodeInventoryLabelPhysicalV2({ ...value, baseUnitCosts: [...value.baseUnitCosts!, ...value.baseUnitCosts!] }, COMPANY, LABEL)).toBeNull()
})

const invoiceShare = { invoiceId: ID, invoiceLineId: ID, invoiceLineNo: 1, sourceEventId: ID, receiptId: ID, locationId: ID,
  unitId: ID, unitProfileId: ID, unitProfileVersion: '3', quantityScale: 2, acceptedQuantity: '10.25', matchedQuantity: '2', currencyId: ID,
  invoiceValue: { numerator: '1501', denominator: '100' }, exactInvoiceValue: '15.01' }
it('retains invoiced-share evidence separately from the unavailable whole pool', () => {
  const value = { ...fixture(), costStatus: 'Unavailable', baseUnitInvoiceShares: [invoiceShare] }
  expect(decodeInventoryLabelPhysicalV2(value, COMPANY, LABEL)).toEqual(value)
  expect(decodeInventoryLabelPhysicalV2({ ...value, costStatus: 'Hidden' }, COMPANY, LABEL)).toBeNull()
  expect(decodeInventoryLabelPhysicalV2({ ...value, costStatus: 'NotProjected' }, COMPANY, LABEL)).toBeNull()
  expect(decodeInventoryLabelPhysicalV2({ ...value, baseUnitInvoiceShares: [invoiceShare, invoiceShare] }, COMPANY, LABEL)).toBeNull()
})
it.each([{ unitProfileVersion: '4' }, { matchedQuantity: 2 }, { matchedQuantity: '2.001' }, { invoiceValue: { numerator: '1501', denominator: '0' } },
  { exactInvoiceValue: '15.010' }, { invoiceLineNo: 0 }, { amount: 0 }])('refuses malformed or differently bound invoice-share evidence %j', delta => {
  expect(decodeInventoryLabelPhysicalV2({ ...fixture(), costStatus: 'Unavailable', baseUnitInvoiceShares: [{ ...invoiceShare, ...delta }] }, COMPANY, LABEL)).toBeNull()
})

function splitGenealogy() {
  const edge = { transformationId: ID, kind: 'Split', occurredAtUtc: '2026-11-29T10:00:00Z',
    sourceLabelId: ID, sourceCode: 'SYN-ROOT', sourceLabelVersion: '1', sourceQuantityKg: null,
    outputLabelId: LABEL, outputCode: 'SYN-BASE', outputLabelVersion: '3', outputQuantityKg: null,
    baseQuantity: { unitId: ID, unitProfileId: ID, unitProfileVersion: '3', quantityScale: 2, sourceQuantity: '10.25', outputQuantity: '4' } }
  return { labelId: LABEL, labelCode: 'SYN-BASE', windowFull: false, edges: [edge,
    { ...edge, outputLabelId: '44444444-4444-4444-8444-444444444444', outputCode: 'SYN-REST',
      baseQuantity: { ...edge.baseQuantity, outputQuantity: '6.25' } }] }
}
it('uses the existing genealogy decoder for exact base quantities without populating kilograms', () => {
  const value = { ...fixture(), baseUnitGenealogy: splitGenealogy() }
  expect(decodeInventoryLabelPhysicalV2(value, COMPANY, LABEL)).toEqual(value)
  expect(decodeInventoryLabelPhysicalV2({ ...value, baseUnitGenealogy: { ...splitGenealogy(), windowFull: true } }, COMPANY, LABEL)?.baseUnitGenealogy?.windowFull).toBe(true)
})
it.each([
  { sourceQuantityKg: '10.25' }, { baseQuantity: null }, { kind: 'Manufacturing' },
  { baseQuantity: { ...splitGenealogy().edges[0].baseQuantity, unitProfileVersion: '4' } },
  { baseQuantity: { ...splitGenealogy().edges[0].baseQuantity, outputQuantity: '4.001' } },
  { baseQuantity: { ...splitGenealogy().edges[0].baseQuantity, outputQuantity: '5' } },
])('rejects mixed or mismatched genealogy evidence %j', delta => {
  const genealogy = splitGenealogy()
  expect(decodeInventoryLabelPhysicalV2({ ...fixture(), baseUnitGenealogy: { ...genealogy, edges: [{ ...genealogy.edges[0], ...delta }, genealogy.edges[1]] } }, COMPANY, LABEL)).toBeNull()
})
it('refuses foreign roots, null genealogy and partial transformations rather than showing a complete empty tree', () => {
  const genealogy = splitGenealogy()
  for (const value of [null, { ...genealogy, labelId: ID }, { ...genealogy, labelCode: 'OTHER' },
    { ...genealogy, edges: genealogy.edges.slice(0, 1) }]) {
    expect(decodeInventoryLabelPhysicalV2({ ...fixture(), baseUnitGenealogy: value }, COMPANY, LABEL)).toBeNull()
  }
})
