import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { ProductionCostPanel } from './ProductionCostPanel'
import { decodeProductionCosts } from './productionCostApi'

const company = 'b0726000-0000-4000-8000-000000000001'
const report = vi.hoisted(() => vi.fn())
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report }) }))
const order = (patch: Record<string, unknown> = {}) => ({ orderId: 'b0726000-0000-4000-8000-000000000002', lastDay: '2026-12-24', issuedKg: '600', customerKg: '0',
  material: '18000.00', closed: '9000.00', leftInProgress: '9000.00', roundingDifference: '0.00', reasons: [], ...patch })
const overview = (patch: Record<string, unknown> = {}) => ({ companyId: company, workInProgress: '9500.00', leftInOrders: '9000.00', semiFinished: '500.00',
  hasUnknownCost: false, orders: [order()], hasMoreOrders: false, ...patch })
const mount = (body: unknown, status = 200) => {
  const fetch = vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })); vi.stubGlobal('fetch', fetch)
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><ProductionCostPanel company={company} namespace="SENTETIK" /></QueryClientProvider>)
  return fetch
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); report.mockClear() })

describe('material that is still in production', () => {
  it('asks only when it is opened and shows the figures and the reasons as they came', async () => {
    const fetch = mount(overview({ hasUnknownCost: true, hasMoreOrders: true, orders: [order({ reasons: ['manufacturing_stock_class_unknown', 'SENTETIK-new'] })] }))
    expect(fetch).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Üretim maliyetini göster' }))
    const table = await screen.findByRole('table')
    expect(table.textContent).toContain('9000.00'); expect(table.textContent).toContain('Stok sınıfı bekleniyor. Tanınmayan bekleme nedeni (SENTETIK-new)')
    expect(screen.getByText('9500.00 TL')).toBeTruthy(); expect(screen.getByText(/Bu ekran fiş üretmez/)).toBeTruthy()
    expect(screen.getByText(/toplamlar onu içermez/)).toBeTruthy(); expect(screen.getByText(/Yalnız ilk 1 iş emri/)).toBeTruthy()
  })
  it('says when nothing came yet and reports a refused read', async () => {
    mount(overview({ orders: [] })); fireEvent.click(screen.getByRole('button')); expect(await screen.findByText('Henüz üretim maliyeti kaydı gelmedi.')).toBeTruthy()
    cleanup(); mount({}, 403); fireEvent.click(screen.getByRole('button')); await vi.waitFor(() => expect(report).toHaveBeenCalledWith(403, 'SENTETIK'))
  })
  it.each([{ companyId: 'b0726000-0000-4000-8000-000000000009' }, { workInProgress: '1' }, { semiFinished: null }, { hasUnknownCost: undefined }, { extra: 1 }, { orders: null },
    { orders: [order(), order()] }, { orders: [order({ reasons: ['a', 'a'] })] }, { orders: [order({ lastDay: '24.12.2026' })] }, { orders: [order({ material: '1.234,00' })] }])(
    'refuses an answer it cannot trust: %o', patch => expect(decodeProductionCosts(JSON.parse(JSON.stringify(overview(patch))), company)).toBeNull())
})
