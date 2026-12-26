/** Synthetic UI sources only; real HTTP/SQL/browser acceptance is not shown here. */
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { ReturnSharePanel } from './ReturnSharePanel'
import { fetchReturnShares, submitReturnShare } from './returnShareApi'
import type { ReturnShares } from './returnShareContract'
import { returnShareClaimFixture, returnShareReturnFixture, returnSharesFixture, waitingShareFixture } from './returnShareFixtures.testSupport'
import { RETURN_SHARE_PROBLEM, RETURN_SHARE_TEXT as T } from './returnShareText'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./returnShareApi', () => ({ fetchReturnShares: vi.fn(), submitReturnShare: vi.fn() }))
const clients: QueryClient[] = [], settled = vi.fn()
const answered = (value: ReturnShares) => vi.mocked(fetchReturnShares).mockResolvedValue({ type: 'ok-single', data: value })
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  return render(<QueryClientProvider client={client}><ReturnSharePanel company={id(2)} fenceKey="synthetic" orderId={id(1)} orderVersion="5" onSettled={settled} /></QueryClientProvider>)
}
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const sent = () => vi.mocked(submitReturnShare).mock.calls.map((call) => call[2])
const bill = returnShareReturnFixture().invoices[0]!
function fill(invoiced: string, uninvoiced: string) { type(T.invoiced, invoiced); type(T.uninvoiced, uninvoiced); type(T.dispatchNo, ' SENTETIK-IRS-1 '); type(T.reason, ' SENTETIK ') }
beforeEach(() => { vi.clearAllMocks(); resetAdjustmentAttemptsForTests(); answered(returnSharesFixture()); vi.mocked(submitReturnShare).mockResolvedValue({ type: 'unknown', reason: 'network-error' }) })
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetAdjustmentAttemptsForTests() })

describe('ALS-D170 return share panel (SENTETIK)', () => {
  it('shows loading, then nothing on an order whose returns are all known', async () => {
    answered(returnSharesFixture({}, { returns: [] }))
    const { container } = mount()
    expect(container.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    await waitFor(() => expect(screen.queryByTestId('return-share')).toBeNull())
  })
  it.each([[{ type: 'http', status: 403 } as const, 'forbidden'], [{ type: 'http', status: 404 } as const, 'not-found'], [{ type: 'http', status: 503 } as const, 'service-unavailable'],
    [{ type: 'malformed' } as const, 'malformed-response'], [{ type: 'network-error' } as const, 'network-error']])('a failed read %o is its own state', async (outcome, state) => {
    vi.mocked(fetchReturnShares).mockResolvedValue(outcome); mount()
    await waitFor(() => expect(screen.getByTestId('return-share').querySelector(`[data-state="${state}"]`)).not.toBeNull())
    expect(auth.report).toHaveBeenCalledTimes(state === 'forbidden' ? 1 : 0)
  })
  it('sends one invoiced and one uninvoiced with the documents that say so', async () => {
    mount(); await screen.findByText(T.limits(returnShareReturnFixture())); expect(screen.getByText(T.waits)).toBeTruthy()
    click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidQuantity)
    fill('1', '1'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidInvoice); expect(sent()).toEqual([])
    fireEvent.click(screen.getByLabelText(T.invoice(bill))); type(T.dispatchNo, ' '); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidDispatch)
    type(T.dispatchNo, ' SENTETIK-IRS-1 '); type(T.reason, ' '); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason)
    type(T.reason, ' SENTETIK '); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', supplierReturnId: id(11), goodsAcceptanceId: id(12), invoicedQuantity: '1', uninvoicedQuantity: '1',
      dispatchNo: 'SENTETIK-IRS-1', invoiceIds: [id(51)], reason: 'SENTETIK' } }])
  })
  it('goods without an invoice name none, and a comma is a decimal point', async () => {
    answered(returnSharesFixture({ quantity: '2.5' })); mount(); await screen.findByText(T.waits)
    fill('0', '2,5'); fireEvent.click(screen.getByLabelText(T.invoice(bill))); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidInvoice)
    fireEvent.click(screen.getByLabelText(T.invoice(bill))); click(T.request)
    expect(sent()).toEqual([expect.objectContaining({ request: expect.objectContaining({ invoicedQuantity: '0', uninvoicedQuantity: '2.5', invoiceIds: [] }) })])
  })
  it('another person sees both parts, the dispatch note and the invoice, and approves', async () => {
    answered(waitingShareFixture()); mount(); await screen.findByText(T.parts(returnShareClaimFixture()))
    expect(screen.getByRole('list', { name: T.invoices }).textContent).toBe(T.invoice(bill)); expect(screen.queryByRole('button', { name: T.request })).toBeNull()
    click(T.refuse); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); click(T.approve)
    expect(sent()).toEqual([{ action: 'decision', claimId: id(41), request: { approved: true, reason: null } }])
  })
  it('the writer may only take it back, and a changed one is not approved', async () => {
    answered(waitingShareFixture({ canApprove: false })); mount(); await screen.findByText(T.otherPerson)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull(); type(T.note, 'SENTETIK'); click(T.refuse)
    expect(sent()).toEqual([{ action: 'decision', claimId: id(41), request: { approved: false, reason: 'SENTETIK' } }]); cleanup(); resetAdjustmentAttemptsForTests()
    answered(waitingShareFixture({ canApprove: false, changed: true })); mount(); await screen.findByText(T.changed); expect(screen.queryByText(T.otherPerson)).toBeNull()
  })
  it('without the permission there is no form', async () => {
    answered(returnSharesFixture({}, { canRequest: false })); mount(); await screen.findByText(T.waits)
    expect(screen.queryByRole('button', { name: T.request })).toBeNull()
  })
  it.each(Object.entries(RETURN_SHARE_PROBLEM))('says %s in words', async (code, words) => {
    vi.mocked(submitReturnShare).mockResolvedValue({ type: 'failed', status: 409, code }); answered(waitingShareFixture()); mount()
    await screen.findByRole('button', { name: T.approve }); click(T.approve); expect((await screen.findByRole('alert')).textContent).toBe(words)
  })
  it('an unanswered request keeps its key and locks the form; the answer reads the order again', async () => {
    mount(); await screen.findByText(T.waits); fill('0', '2'); click(T.request); await screen.findByText(T.unknown)
    expect((screen.getByLabelText(T.invoiced).closest('fieldset') as HTMLFieldSetElement).disabled).toBe(true)
    vi.mocked(submitReturnShare).mockResolvedValue({ type: 'applied', response: { claimId: id(41), order: waitingShareFixture(), isReplay: true, originalCorrelationId: 'SENTETIK' } } as never)
    answered(waitingShareFixture()); click(T.retry); await screen.findByText(T.requested)
    const keys = vi.mocked(submitReturnShare).mock.calls.map((call) => call[3]); expect(keys).toHaveLength(2); expect(keys[0]).toBe(keys[1]); expect(settled).toHaveBeenCalled()
  })
})
