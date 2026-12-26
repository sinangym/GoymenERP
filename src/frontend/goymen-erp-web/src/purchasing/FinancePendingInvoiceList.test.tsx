/** Synthetic UI sources only. */
import { StrictMode } from 'react'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { FinancePendingInvoiceList } from './FinancePendingInvoiceList'
import { fetchFinancePendingInvoices, submitInvoiceCommand } from './incomingInvoiceApi'
import { incomingInvoiceFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { FINANCE_PENDING_TEXT as T, INCOMING_INVOICE_FINANCE_REFUSAL, INCOMING_INVOICE_FINANCE_WAITING, INCOMING_INVOICE_TEXT } from './incomingInvoiceText'
import type { IncomingInvoice, InvoicePage } from './incomingInvoiceContract'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./incomingInvoiceApi', () => ({ fetchFinancePendingInvoices: vi.fn(), submitInvoiceCommand: vi.fn() }))
const clients: QueryClient[] = []
function mount(canSend = true) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  render(<StrictMode><QueryClientProvider client={client}><MemoryRouter>
    <FinancePendingInvoiceList company={id(2)} namespace="synthetic" entry={1} canSend={canSend} /></MemoryRouter></QueryClientProvider></StrictMode>)
}
const waiting = (n: number): IncomingInvoice => ({ ...incomingInvoiceFixture(), id: id(n), officialNumber: `SENTETIK-${n}`, status: 'FinancePending', version: '3', finalizedVersion: '3' })
const page = (items: readonly IncomingInvoice[], pageIndex = 0, hasNext = false) => ({ type: 'ok-single' as const, data: { pageIndex, hasNext, items } as InvoicePage })
const answer = (invoice: IncomingInvoice, financeOutcome: string, financeReason?: string) => ({ type: 'applied' as const,
  response: { invoice, isReplay: false, originalCorrelationId: 'SENTETIK', financeOutcome, ...(financeReason === undefined ? {} : { financeReason }) } })
const row = (n: number) => screen.getByRole('link', { name: `SENTETIK-${n}` }).closest('li')?.textContent
const resend = async () => fireEvent.click(await screen.findByRole('button', { name: T.resend }))
beforeEach(() => { vi.clearAllMocks(); resetAdjustmentAttemptsForTests() })
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetAdjustmentAttemptsForTests() })

describe('YOL-D259 invoices waiting for Finance (SENTETIK)', () => {
  it('sends each invoice once, one after the other, and keeps going when one is not taken', async () => {
    const items = [waiting(11), waiting(12), waiting(13), waiting(14)]
    vi.mocked(fetchFinancePendingInvoices).mockResolvedValue(page(items))
    let open = 0, most = 0
    vi.mocked(submitInvoiceCommand).mockImplementation(async (_company, invoiceId) => {
      most = Math.max(most, ++open); await Promise.resolve(); open--
      return invoiceId === id(11) ? answer(items[0], 'unavailable', 'finance_invoice_opening_cutoff_not_configured')
        : invoiceId === id(12) ? { type: 'failed', status: 409, code: 'SENTETIK_code', isReplay: false }
          : invoiceId === id(13) ? answer(items[2], 'refused', 'finance_invoice_in_opening') : answer({ ...items[3], status: 'FinanceAccepted', version: '4' }, 'admitted')
    })
    mount(); await resend()
    await screen.findByText(T.progress(4, 4))
    expect(row(11)).toContain(INCOMING_INVOICE_FINANCE_WAITING.finance_invoice_opening_cutoff_not_configured)
    expect(row(12)).toContain(T.changed); expect(row(13)).toContain(INCOMING_INVOICE_FINANCE_REFUSAL.finance_invoice_in_opening); expect(row(14)).toContain(T.admitted)
    expect(screen.queryByText(/finance_|SENTETIK_code/)).toBeNull()
    const calls = vi.mocked(submitInvoiceCommand).mock.calls
    expect(calls.map((call) => call[1])).toEqual([id(11), id(12), id(13), id(14)]); expect(most).toBe(1)
    expect(calls.every((call) => call[2].action === 'finance-admission' && call[2].request.expectedVersion === '3')).toBe(true)
    expect(new Set(calls.map((call) => call[3])).size).toBe(4)
    expect(screen.queryByRole('button', { name: T.resend })).toBeNull()
    vi.mocked(fetchFinancePendingInvoices).mockResolvedValue(page(items.slice(0, 1)))
    fireEvent.click(screen.getByRole('button', { name: T.reload }))
    await screen.findByRole('button', { name: T.resend }); expect(screen.queryByRole('link', { name: 'SENTETIK-14' })).toBeNull()
  })
  it('asks an answer that never came again with the same key and does not stop at it', async () => {
    vi.mocked(fetchFinancePendingInvoices).mockResolvedValue(page([waiting(11), waiting(12)]))
    vi.mocked(submitInvoiceCommand).mockImplementation(async (_company, invoiceId) => invoiceId === id(11) ? { type: 'unknown', reason: 'network-error' } : answer(waiting(12), 'admitted'))
    mount(); await resend(); await screen.findByText(T.progress(2, 2))
    expect(row(11)).toContain(T.unknown); expect(row(12)).toContain(T.admitted)
    vi.mocked(submitInvoiceCommand).mockResolvedValue(answer(waiting(11), 'admitted'))
    vi.mocked(fetchFinancePendingInvoices).mockResolvedValue(page([waiting(11)]))
    fireEvent.click(screen.getByRole('button', { name: T.reload })); await resend(); await screen.findByText(T.progress(1, 1))
    const keys = vi.mocked(submitInvoiceCommand).mock.calls.filter((call) => call[1] === id(11)).map((call) => call[3])
    expect(keys).toHaveLength(2); expect(keys[0]).toBe(keys[1]); expect(row(11)).toContain(T.admitted)
  })
  it('turns the page, so invoices that keep waiting do not hide the later ones', async () => {
    vi.mocked(fetchFinancePendingInvoices).mockImplementation(async (_company, index) => index === 0 ? page([waiting(11)], 0, true) : page([waiting(12)], 1))
    mount(); fireEvent.click(await screen.findByRole('button', { name: INCOMING_INVOICE_TEXT.next }))
    await screen.findByRole('link', { name: 'SENTETIK-12' })
    fireEvent.click(screen.getByRole('button', { name: INCOMING_INVOICE_TEXT.previous })); await screen.findByRole('link', { name: 'SENTETIK-11' })
  })
  it('shows the list without the button to a reader, nothing while none waits, and a failed read as its own state', async () => {
    vi.mocked(fetchFinancePendingInvoices).mockResolvedValue(page([waiting(11)]))
    mount(false); await screen.findByRole('link', { name: 'SENTETIK-11' }); expect(screen.queryByRole('button', { name: T.resend })).toBeNull()
    cleanup(); vi.mocked(fetchFinancePendingInvoices).mockClear(); vi.mocked(fetchFinancePendingInvoices).mockResolvedValue(page([]))
    mount(); await waitFor(() => expect(fetchFinancePendingInvoices).toHaveBeenCalled()); expect(screen.queryByTestId('finance-pending')).toBeNull()
    cleanup(); vi.mocked(fetchFinancePendingInvoices).mockResolvedValue({ type: 'http', status: 503 }); mount()
    await waitFor(() => expect(screen.getByTestId('finance-pending').querySelector('[data-state="service-unavailable"]')).not.toBeNull())
    cleanup(); vi.mocked(fetchFinancePendingInvoices).mockResolvedValue({ type: 'http', status: 403 }); mount()
    await waitFor(() => expect(auth.report).toHaveBeenCalledWith(403, { synthetic: true }))
  })
})
