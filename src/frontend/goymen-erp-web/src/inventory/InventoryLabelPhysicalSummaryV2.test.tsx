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
