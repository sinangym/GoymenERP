import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { PurchaseCostReversalPanel } from './PurchaseCostReversalPanel'
import { decodePurchaseCostReversals } from './purchaseCostReversalApi'

const company = 'b5440000-0000-4000-8000-000000000001'
const report = vi.hoisted(() => vi.fn())
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report }) }))
const item = (patch: Record<string, unknown> = {}) => ({ eventId: 'b5440000-0000-4000-8000-000000000002', invoiceId: 'b5440000-0000-4000-8000-000000000004',
  cancellationId: 'b5440000-0000-4000-8000-000000000003', cancelledOn: '2026-12-24', reversedDifference: '-129600.00', salesAdjustment: '-302400.00', total: '-432000.00',
  soldParts: 2, firstSaleDay: '2026-11-28', lastSaleDay: '2026-12-05', reasons: ['purchase_cost_reversal_owner_undecided'], ...patch })
const list = (patch: Record<string, unknown> = {}) => ({ companyId: company, items: [item()], hasMore: false, ...patch })
const mount = (body: unknown, status = 200) => {
  const fetch = vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })); vi.stubGlobal('fetch', fetch)
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><PurchaseCostReversalPanel company={company} namespace="SENTETIK" /></QueryClientProvider>)
  return fetch
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); report.mockClear() })

describe('the cost of sold goods of cancelled purchase invoices', () => {
  it('asks only when it is opened and shows the amounts and why they wait', async () => {
    const fetch = mount(list({ hasMore: true, items: [item({ reasons: ['purchase_cost_reversal_owner_undecided', 'SENTETIK-new'] })] }))
    expect(fetch).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Maliyet farklarını göster' }))
    const table = await screen.findByRole('table')
    for (const text of ['-129600.00', '-302400.00', '-432000.00', '2026-11-28 – 2026-12-05', 'belli değil. Tanınmayan bekleme nedeni (SENTETIK-new)']) expect(table.textContent).toContain(text)
    expect(screen.getByText(/Fiş üretilmez/)).toBeTruthy(); expect(screen.getByText('Yalnız son 1 kayıt gösteriliyor.')).toBeTruthy()
  })
  it('says when there is none and reports a refused read', async () => {
    mount(list({ items: [] })); fireEvent.click(screen.getByRole('button')); expect(await screen.findByText('Satılmış mala dokunan alış faturası iptali yok.')).toBeTruthy()
    cleanup(); mount({}, 403); fireEvent.click(screen.getByRole('button')); await vi.waitFor(() => expect(report).toHaveBeenCalledWith(403, 'SENTETIK'))
  })
  it.each([{ companyId: 'b5440000-0000-4000-8000-000000000009' }, { extra: 1 }, { hasMore: null }, { items: [item(), item()] }, { items: [item({ reasons: [] })] },
    { items: [item({ total: '-432.000,00' })] }, { items: [item({ firstSaleDay: null })] }, { items: [item({ soldParts: 0 })] }, { items: [item({ cancelledOn: '24.12.2026' })] }])(
    'refuses an answer it cannot trust: %o', patch => expect(decodePurchaseCostReversals(JSON.parse(JSON.stringify(list(patch))), company)).toBeNull())
  it('accepts a cancellation that took back only the difference', () =>
    expect(decodePurchaseCostReversals(list({ items: [item({ soldParts: 0, firstSaleDay: null, lastSaleDay: null })] }), company)).not.toBeNull())
})
