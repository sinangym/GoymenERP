/** Synthetic UI sources only. */
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { PendingInvoiceWeightList } from './PendingInvoiceWeightList'
import { fetchPendingInvoiceWeights } from './incomingInvoiceApi'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { pendingWeightFixture } from './invoiceWeightFixtures.testSupport'
import { INVOICE_WEIGHT_PROBLEM, INVOICE_WEIGHT_TEXT as T } from './invoiceWeightText'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./incomingInvoiceApi', () => ({ fetchPendingInvoiceWeights: vi.fn() }))
const clients: QueryClient[] = []
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  render(<QueryClientProvider client={client}><MemoryRouter><PendingInvoiceWeightList company={id(2)} namespace="synthetic" entry={1} /></MemoryRouter></QueryClientProvider>)
}
beforeEach(() => vi.clearAllMocks())
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })
describe('ALS-D162 weights waiting for approval (SENTETIK)', () => {
  it('names the invoice, the line and what stops the approval', async () => {
    vi.mocked(fetchPendingInvoiceWeights).mockResolvedValue({ type: 'ok-single', data: { truncated: true, items: [pendingWeightFixture({ ownEntry: true }),
      pendingWeightFixture({ invoiceId: id(5), officialNumber: 'SENTETIK-2', lineNo: 3, blockedCode: 'purchasing_invoice_weight_used_by_final_return_invoice' })] } })
    mount()
    expect((await screen.findByRole('link', { name: 'SENTETIK-2' })).getAttribute('href')).toBe(`/satinalma/faturalar/${id(5)}`)
    expect(screen.getByText(/fatura satırı 3/)).toBeTruthy(); expect(screen.getByText(T.pendingOwn)).toBeTruthy(); expect(screen.getByText(T.pendingMore)).toBeTruthy()
    expect(screen.getByRole('note').textContent).toBe(INVOICE_WEIGHT_PROBLEM.purchasing_invoice_weight_used_by_final_return_invoice)
    expect(screen.queryByText(/purchasing_/)).toBeNull()
  })
  it('shows nothing while none waits, and a failed read as its own state', async () => {
    vi.mocked(fetchPendingInvoiceWeights).mockResolvedValue({ type: 'ok-single', data: { truncated: false, items: [] } })
    mount(); await waitFor(() => expect(fetchPendingInvoiceWeights).toHaveBeenCalled()); expect(screen.queryByTestId('pending-weights')).toBeNull()
    cleanup(); vi.mocked(fetchPendingInvoiceWeights).mockResolvedValue({ type: 'http', status: 503 }); mount()
    await waitFor(() => expect(screen.getByTestId('pending-weights').querySelector('[data-state="service-unavailable"]')).not.toBeNull())
    cleanup(); vi.mocked(fetchPendingInvoiceWeights).mockResolvedValue({ type: 'http', status: 403 }); mount()
    await waitFor(() => expect(auth.report).toHaveBeenCalledWith(403, { synthetic: true }))
  })
})
