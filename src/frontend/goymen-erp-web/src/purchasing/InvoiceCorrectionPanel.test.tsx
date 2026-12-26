/** Synthetic UI sources only; real HTTP/SQL/browser acceptance is not shown here. */
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { correctionDocument, correctionFixture, correctionReceipt } from './InvoiceCorrection.testSupport'
import { InvoiceCorrectionPanel } from './InvoiceCorrectionPanel'
import { fetchInvoiceCorrection } from './incomingInvoiceApi'
import { invoiceTestId as id, waitingInvoiceFixture } from './incomingInvoiceFixtures.testSupport'
import type { InvoiceCorrection } from './invoiceCorrectionContract'
import { INVOICE_CORRECTION_PROBLEM, INVOICE_CORRECTION_TEXT as T } from './invoiceCorrectionText'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./incomingInvoiceApi', () => ({ fetchInvoiceCorrection: vi.fn() }))
const clients: QueryClient[] = [], submit = vi.fn()
const answered = (value: InvoiceCorrection) => vi.mocked(fetchInvoiceCorrection).mockResolvedValue({ type: 'ok-single', data: value })
function mount(part: { canLink?: boolean; canSettle?: boolean; locked?: boolean } = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  return render(<MemoryRouter><QueryClientProvider client={client}><InvoiceCorrectionPanel company={id(2)} namespace="synthetic" entry={1} invoice={waitingInvoiceFixture()}
    locked={false} canLink canSettle pathOf={(invoice) => `/fatura/${invoice}`} submit={submit} {...part} /></QueryClientProvider></MemoryRouter>)
}
const linked = (part = {}) => correctionFixture({ documents: [correctionDocument({ linked: true, status: 'FinanceAccepted', ...part }), correctionDocument({ invoiceId: id(42), officialNumber: 'SENTETIK-3' })] })
const amount = (label: string) => screen.getByText(label).nextElementSibling?.textContent
beforeEach(() => { vi.clearAllMocks(); answered(correctionFixture()) })
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

describe('ALS-D168 invoice correction panel (SENTETIK)', () => {
  it.each([[{ type: 'http', status: 401 } as const, 'unauthenticated'], [{ type: 'http', status: 403 } as const, 'forbidden'], [{ type: 'http', status: 404 } as const, 'not-found'],
    [{ type: 'http', status: 503 } as const, 'service-unavailable'], [{ type: 'malformed' } as const, 'malformed-response'], [{ type: 'network-error' } as const, 'network-error']])('a failed read %o is its own state', async (outcome, state) => {
    vi.mocked(fetchInvoiceCorrection).mockResolvedValue(outcome)
    const { container } = mount()
    expect(container.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    await waitFor(() => expect(container.querySelector(`[data-state="${state}"]`)).not.toBeNull())
    expect(auth.report).toHaveBeenCalledTimes(state === 'forbidden' || state === 'unauthenticated' ? 1 : 0); expect(screen.queryByRole('button', { name: T.settle })).toBeNull()
  })
  it('shows received, returned and left, and the expected amount apart from the confirmed debt', async () => {
    mount(); const row = within(await screen.findByRole('table', { name: T.receipts })).getAllByRole('row')[1]
    expect(within(row).getAllByRole('cell').map((cell) => cell.textContent).slice(0, 5)).toEqual(['SENTETIK-PO / 1', '10', '2', '8', '0'])
    expect(amount(T.expected)).toMatch(/^80\.00 /); expect(amount(T.confirmed)).toBe(T.none)
    expect(screen.getByText(T.next)).toBeTruthy(); expect(screen.queryByRole('group', { name: T.settleHeading })).toBeNull()
  })
  it('says unknown, never zero, when the price is not known', async () => {
    answered(correctionFixture({ expectedNet: null, receipts: [correctionReceipt({ expectedNet: null, remainingQuantity: '7.5' })], documents: [] }))
    mount(); await screen.findByText(T.noDocuments)
    expect(amount(T.expected)).toBe(T.unknown); expect(screen.getByText('7,5')).toBeTruthy(); expect(screen.queryByText(/^0/)).not.toBeNull() // Only the invoiced quantity is 0.
    expect(within(screen.getByRole('table', { name: T.receipts })).getByText(T.unknown)).toBeTruthy()
  })
  it('links one document, not one that is used, and only with the right', async () => {
    answered(correctionFixture({ documents: [correctionDocument(), correctionDocument({ invoiceId: id(43), officialNumber: 'SENTETIK-USED', blockedCode: 'purchasing_invoice_correction_already_used' })] }))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.linkOf('SENTETIK-RIGHT', T.link) }))
    expect(submit.mock.calls).toEqual([[{ action: 'correction-link', request: { expectedVersion: '2', correctedInvoiceId: id(41) } }]])
    expect(screen.queryByRole('button', { name: T.linkOf('SENTETIK-USED', T.link) })).toBeNull()
    expect(screen.getByText(INVOICE_CORRECTION_PROBLEM.purchasing_invoice_correction_already_used)).toBeTruthy()
    expect(screen.queryByText(/purchasing_invoice|Matched/)).toBeNull(); expect(screen.getByRole('link', { name: 'SENTETIK-RIGHT' }).getAttribute('href')).toBe(`/fatura/${id(41)}`)
    cleanup(); mount({ canLink: false }); await screen.findByRole('link', { name: 'SENTETIK-RIGHT' }); expect(screen.queryByRole('button')).toBeNull()
  })
  it('settles the linked document with a note, and can still take another document', async () => {
    answered({ ...linked(), confirmedPayable: '96.00' }); mount()
    fireEvent.click(await screen.findByRole('button', { name: T.settle }))
    expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); expect(submit).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText(T.settleReason), { target: { value: ' SENTETIK ' } }); fireEvent.click(screen.getByRole('button', { name: T.settle }))
    fireEvent.click(screen.getByRole('button', { name: T.linkOf('SENTETIK-3', T.relink) }))
    expect(submit.mock.calls.map((call) => call[0])).toEqual([{ action: 'correction-settlement', request: { expectedVersion: '2', correctedInvoiceId: id(41), reason: 'SENTETIK' } },
      { action: 'correction-link', request: { expectedVersion: '2', correctedInvoiceId: id(42) } }])
    expect(amount(T.confirmed)).toMatch(/^96\.00 /); expect(screen.getByText(T.notOfficial)).toBeTruthy()
  })
  it('does not offer the check before the document is final, without the right, or while a command runs', async () => {
    answered(linked({ status: 'Matched' })); mount(); expect(await screen.findByText(T.settleWaits)).toBeTruthy(); expect(screen.queryByRole('button', { name: T.settle })).toBeNull()
    cleanup(); answered(linked()); mount({ canSettle: false }); await screen.findByText(T.settleHint); expect(screen.getByText(T.notReopened)).toBeTruthy(); expect(screen.queryByRole('button', { name: T.settle })).toBeNull()
    cleanup(); mount({ locked: true }); const group = await screen.findByRole('group', { name: T.settleHeading }); expect(group).toHaveProperty('disabled', true)
    expect(screen.getByRole('button', { name: T.linkOf('SENTETIK-3', T.relink) })).toHaveProperty('disabled', true)
  })
})
