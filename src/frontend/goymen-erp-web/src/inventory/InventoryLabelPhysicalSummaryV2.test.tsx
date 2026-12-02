import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, it } from 'vitest'
import { InventoryLabelPhysicalSummaryV2 } from './InventoryLabelPhysicalSummaryV2'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
afterEach(cleanup)
it('shows only the genuine invoiced share while keeping whole-pool valuation unavailable', () => {
  const id = '33333333-3333-4333-8333-333333333333'
  const detail: InventoryLabelPhysicalV2 = { companyId: id, labelId: id, labelVersion: '1', labelCode: 'SENTETIK', productId: id, productVersion: '1', lotId: id,
    quantityKind: 'BaseUnit', unitId: id, unitProfileId: id, unitProfileVersion: 1, quantityScale: 2, physicalQuantity: '10.25', freePhysicalQuantity: '10.25', blockedPhysicalQuantity: '0',
    quantityKg: null, costStatus: 'Unavailable', balances: [], baseUnitInvoiceShares: [{ invoiceId: id, invoiceLineId: id, invoiceLineNo: 1, sourceEventId: id, receiptId: id,
      locationId: id, unitId: id, unitProfileId: id, unitProfileVersion: '1', quantityScale: 2, acceptedQuantity: '10.25', matchedQuantity: '2', currencyId: id,
      invoiceValue: { numerator: '1501', denominator: '100' }, exactInvoiceValue: '15.01' }] }
  render(<MemoryRouter><InventoryLabelPhysicalSummaryV2 detail={detail} canReadProduct={false} stockSearch={null} /></MemoryRouter>)
  expect(screen.getByText('Bu konumun doğrulanmış temel birim maliyeti henüz okunamıyor.')).toBeTruthy()
  expect(screen.getByRole('heading', { name: 'Kaydedilmiş faturalanan payların maliyet kanıtı' })).toBeTruthy()
  expect(screen.getByText('15.01')).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Konum ve ürünün kayıtlı ortalama maliyeti' })).toBeNull()
})

it('shows rooted child identities and actual base quantities without an invented kilogram amount', () => {
  const id = '33333333-3333-4333-8333-333333333333'
  const source = '44444444-4444-4444-8444-444444444444'
  const remainder = '55555555-5555-4555-8555-555555555555'
  const edge = { transformationId: id, kind: 'Split' as const, occurredAtUtc: '2026-11-29T10:00:00Z',
    sourceLabelId: source, sourceCode: 'SENTETIK-ROOT', sourceLabelVersion: '1', sourceQuantityKg: null,
    outputLabelId: id, outputCode: 'SENTETIK-CHILD', outputLabelVersion: '2', outputQuantityKg: null,
    baseQuantity: { unitId: id, unitProfileId: id, unitProfileVersion: '1', quantityScale: 0, sourceQuantity: '3', outputQuantity: '1' } }
  const detail: InventoryLabelPhysicalV2 = { companyId: id, labelId: id, labelVersion: '2', labelCode: 'SENTETIK-CHILD', productId: id, productVersion: '1', lotId: id,
    quantityKind: 'BaseUnit', unitId: id, unitProfileId: id, unitProfileVersion: 1, quantityScale: 0,
    physicalQuantity: '1', freePhysicalQuantity: '1', blockedPhysicalQuantity: '0', quantityKg: null, costStatus: 'NotProjected', balances: [],
    baseUnitGenealogy: { labelId: id, labelCode: 'SENTETIK-CHILD', windowFull: true, edges: [edge,
      { ...edge, outputLabelId: remainder, outputCode: 'SENTETIK-REST', baseQuantity: { ...edge.baseQuantity, outputQuantity: '2' } }] } }
  render(<MemoryRouter><InventoryLabelPhysicalSummaryV2 detail={detail} canReadProduct={false} stockSearch={null} /></MemoryRouter>)
  expect(screen.getByRole('heading', { name: 'Temel birimde fiziksel etiket soy ağacı' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'SENTETIK-CHILD' }).getAttribute('href')).toContain(id)
  expect(screen.getAllByRole('link', { name: 'SENTETIK-ROOT' })).toHaveLength(2)
  expect(screen.getByText('Daha eski soy ağacı kayıtları bu görünümde yer almıyor.')).toBeTruthy()
  expect(screen.queryByText(/3 kg|1 kg|2 kg/)).toBeNull()
})
