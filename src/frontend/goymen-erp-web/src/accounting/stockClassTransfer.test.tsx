import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StockClassTransferPanel } from './StockClassTransferPanel'
import { decodeStockClassTransfers } from './stockClassTransferApi'

const company = '52725000-0000-4000-8000-000000000001'
const report = vi.hoisted(() => vi.fn())
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report }) }))
const item = (patch: Record<string, unknown> = {}) => ({ eventId: '52725000-0000-4000-8000-000000000002', changeId: '52725000-0000-4000-8000-000000000003', kind: 'Correction',
  productId: '52725000-0000-4000-8000-000000000004', locationId: '52725000-0000-4000-8000-000000000005', fromClass: 'Trade', toClass: 'Production', quantityKg: '100', changedOn: '2026-12-24',
  valueOut: '-3750.00', valueIn: '4000.00', salesAdjustment: '-250.00', roundingDifference: '0.00', soldCostMoved: '0.00', soldParts: 1, firstSaleDay: '2026-09-18', lastSaleDay: '2026-09-18',
  reasons: ['voucher_owner_mikro'], ...patch })
const list = (patch: Record<string, unknown> = {}) => ({ companyId: company, items: [item()], hasMore: false, ...patch })
const mount = (body: unknown, status = 200) => {
  const fetch = vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })); vi.stubGlobal('fetch', fetch)
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><StockClassTransferPanel company={company} namespace="SENTETIK" /></QueryClientProvider>)
  return fetch
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); report.mockClear() })

describe('transfers between stock accounts', () => {
  it('asks only when it is opened and shows quantity, amounts and who makes the voucher', async () => {
    const fetch = mount(list({ hasMore: true })); expect(fetch).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Virmanları göster' }))
    const table = await screen.findByRole('table')
    for (const text of ['Yanlış sınıf düzeltildi', 'Ticari mal (153) → Üretimde kullanılacak (150)', '100', '-3750.00', '4000.00', '-250.00', 'elle bir kez girilir. Satış günü 2026-09-18.'])
      expect(table.textContent).toContain(text)
    expect(screen.getByText('Yalnız son 1 kayıt gösteriliyor.')).toBeTruthy()
  })
  it('says what it does not know instead of an amount or an account', async () => {
    mount(list({ items: [item({ kind: 'SENTETIKtur', fromClass: 'Unknown', toClass: 'SENTETIKsinif', valueOut: null, roundingDifference: null,
      reasons: ['voucher_owner_unknown', 'stock_class_transfer_class_unknown', 'stock_class_transfer_cost_pending', 'SENTETIK-new'] })] }))
    fireEvent.click(screen.getByRole('button')); const text = (await screen.findByRole('table')).textContent
    for (const part of ['Tanınmayan değişiklik (SENTETIKtur)', 'Sınıf seçilmemişti → Tanınmayan sınıf (SENTETIKsinif)', 'Bekliyor', 'sahibi tanımlı değil', 'Tanınmayan bekleme nedeni (SENTETIK-new)'])
      expect(text).toContain(part)
  })
  it('says when there is none and reports a refused read', async () => {
    mount(list({ items: [] })); fireEvent.click(screen.getByRole('button')); expect(await screen.findByText('Amacı değişen mal yok.')).toBeTruthy()
    cleanup(); mount({}, 403); fireEvent.click(screen.getByRole('button')); await vi.waitFor(() => expect(report).toHaveBeenCalledWith(403, 'SENTETIK'))
  })
  it.each([{ companyId: '52725000-0000-4000-8000-000000000009' }, { extra: 1 }, { hasMore: null }, { items: [item(), item()] }, { items: [item({ reasons: [] })] },
    { items: [item({ valueIn: '4.000,00' })] }, { items: [item({ firstSaleDay: null })] }, { items: [item({ soldParts: 0 })] }, { items: [item({ changedOn: '24.12.2026' })] }, { items: [item({ quantityKg: '-1' })] }])(
    'refuses an answer it cannot trust: %o', patch => expect(decodeStockClassTransfers(JSON.parse(JSON.stringify(list(patch))), company)).toBeNull())
})
