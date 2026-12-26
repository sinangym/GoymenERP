/** Synthetic UI sources only; runtime/real HTTP/SQL/browser acceptance remains NOT_RUN. */
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { initialShellState, type ShellState } from '../shell/shellState'
import type { ViewOutcome } from '../shell/uiState'
import { fetchUnorderedServiceMatchOptions } from './unorderedServiceInvoiceMatchApi'
import { fetchUnorderedMatchOptions } from './unorderedInvoiceMatchApi'
import { UNORDERED_MATCH_TEXT as UM } from './unorderedInvoiceMatchText'
import { IncomingInvoiceDetailPage, IncomingInvoiceListPage } from './IncomingInvoicePages'
import { fetchIncomingInvoice, fetchIncomingInvoices, fetchInvoiceReceipts, fetchInvoiceAdditionalCosts, fetchInvoiceClosureOptions, fetchInvoiceCorrection, fetchInvoiceDuplicates, submitInvoiceCommand } from './incomingInvoiceApi'
import { INVOICE_DUPLICATE_REASON, INVOICE_DUPLICATE_TEXT } from './invoiceDuplicateText'
import { closedInvoiceFixture, incomingInvoiceFixture, invoiceClosureFixture, invoiceReceiptFixture, invoiceTestId as id, waitingInvoiceFixture } from './incomingInvoiceFixtures.testSupport'
import { INVOICE_CORRECTION_PROBLEM, INVOICE_CORRECTION_TEXT as CT } from './invoiceCorrectionText'
import { correctionFixture } from './InvoiceCorrection.testSupport'
import { INCOMING_INVOICE_CLOSE_PROBLEM, INCOMING_INVOICE_CLOSURE, INCOMING_INVOICE_FINANCE_REFUSAL, INCOMING_INVOICE_FINANCE_REFUSED, INCOMING_INVOICE_FINANCE_WAITING, INCOMING_INVOICE_FINANCE_WAITS, INCOMING_INVOICE_PROBLEM_TEXT, INCOMING_INVOICE_TEXT as T } from './incomingInvoiceText'
import { PURCHASE_KG_PRICE_UNAVAILABLE_TEXT } from './purchaseOrderDetailText'
import { currencyShown } from '../finance/currencyCodes'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'
import type { InvoicePage } from './incomingInvoiceContract'
let currentShell: ShellState
const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => currentShell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./unorderedServiceInvoiceMatchApi', () => ({ fetchUnorderedServiceMatchOptions: vi.fn() }))
vi.mock('./unorderedInvoiceMatchApi', () => ({ fetchUnorderedMatchOptions: vi.fn() }))
vi.mock('./incomingInvoiceApi', () => ({ fetchFinancePendingInvoices: vi.fn(() => Promise.resolve({ type: 'ok-single', data: { pageIndex: 0, hasNext: false, items: [] } })), fetchInvoiceCorrection: vi.fn(), fetchInvoiceClosureOptions: vi.fn(), fetchIncomingInvoice: vi.fn(),  fetchPendingInvoiceWeights: vi.fn(() => Promise.resolve({ type: 'ok-single', data: { truncated: false, items: [] } })), fetchIncomingInvoices: vi.fn(), fetchInvoiceReceipts: vi.fn(), fetchInvoiceAdditionalCosts: vi.fn(), fetchInvoiceDuplicates: vi.fn(), submitInvoiceCommand: vi.fn() }))
const clients: QueryClient[] = []
function mount(detail = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, refetchOnWindowFocus: false } } }); clients.push(client)
  const content = () => <QueryClientProvider client={client}><MemoryRouter initialEntries={[detail ? `/satinalma/faturalar/${id(1)}` : '/satinalma/faturalar']}>
    <Routes><Route path="/satinalma/faturalar" element={<IncomingInvoiceListPage />} />
      <Route path="/satinalma/faturalar/:invoiceId" element={<IncomingInvoiceDetailPage />} /></Routes>
  </MemoryRouter></QueryClientProvider>
  const result = render(content())
  return { ...result, refresh: () => result.rerender(content()) }
}
beforeEach(() => {
  vi.clearAllMocks(); resetAdjustmentAttemptsForTests()
  currentShell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
    activeContext: { userId: 'synthetic-actor', companyId: id(2), scopeMode: 'single', capabilityGeneration: 'g1',
      capabilities: ['purchasing.invoices.list', 'purchasing.invoices.detail', 'purchasing.invoices.match'] } }
  vi.mocked(fetchIncomingInvoices).mockResolvedValue({ type: 'ok-single', data: { pageIndex: 0, hasNext: false, items: [incomingInvoiceFixture()] } })
  vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: incomingInvoiceFixture() })
  vi.mocked(fetchInvoiceReceipts).mockResolvedValue({ type: 'ok-single', data: invoiceReceiptFixture() })
  vi.mocked(submitInvoiceCommand).mockResolvedValue({ type: 'unknown', reason: 'malformed' })
  vi.mocked(fetchInvoiceDuplicates).mockResolvedValue({ type: 'ok-single', data: { behavior: 'warn', warnings: [], truncated: false } })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetAdjustmentAttemptsForTests() })
describe('Incoming invoice workspace (synthetic, NOT_ENV)', () => {
  const reasons = (outcome: string, texts: Readonly<Record<string, string>>, general: string) => [...Object.entries(texts), ['SENTETIK_other_code', general],
    [undefined, general]].map(([reason, shown]) => [outcome, reason, shown] as const)
  it.each([...reasons('refused', INCOMING_INVOICE_FINANCE_REFUSAL, INCOMING_INVOICE_FINANCE_REFUSED),
    ...reasons('unavailable', INCOMING_INVOICE_FINANCE_WAITING, INCOMING_INVOICE_FINANCE_WAITS), ['retry', undefined, INCOMING_INVOICE_FINANCE_WAITS] as const])(
    'YOL-D259: a finalised invoice Finance did not take says why (%s, %s)', async (financeOutcome, financeReason, shown) => {
    currentShell = { ...currentShell, activeContext: { ...currentShell.activeContext!, capabilities: [...currentShell.activeContext!.capabilities, 'purchasing.invoices.finalize'] } }
    const invoice = { ...incomingInvoiceFixture(), status: 'FinancePending' as const, version: '3', finalizedVersion: '3' }
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
    vi.mocked(submitInvoiceCommand).mockResolvedValue({ type: 'applied', response: { invoice, isReplay: false, originalCorrelationId: 'SENTETIK',
      financeOutcome, ...(financeReason === undefined ? {} : { financeReason }) } })
    mount(true); fireEvent.click(await screen.findByRole('button', { name: T.retryFinance }))
    expect((await screen.findByRole('alert')).textContent).toBe(shown)
    expect(screen.queryByText(/finance_invoice|SENTETIK_other/)).toBeNull()
  })
  describe('ALS-D157: closing an invoice of returned goods', () => {
    beforeEach(() => {
      currentShell = { ...currentShell, activeContext: { ...currentShell.activeContext!, capabilities: ['purchasing.invoices.detail', 'purchasing.invoices.approve-variance'] } }
      vi.mocked(fetchInvoiceClosureOptions).mockResolvedValue({ type: 'ok-single', data: invoiceClosureFixture() })
    })
    const form = async () => within(await screen.findByRole('group', { name: T.closeForm }))
    it('sends the chosen return with a reason and names the refusal, also after the invoice is read again', async () => {
      vi.mocked(submitInvoiceCommand).mockResolvedValue({ type: 'failed', status: 409, code: 'purchasing_invoice_return_already_used', isReplay: false })
      mount(true); const closing = await form()
      await closing.findByText(T.closeHint)
      fireEvent.click(closing.getByRole('button', { name: T.closeSubmit }))
      expect(closing.getByRole('alert').textContent).toBe(T.closeInvalid); expect(submitInvoiceCommand).not.toHaveBeenCalled()
      fireEvent.click(closing.getByRole('checkbox', { name: T.select }))
      fireEvent.change(closing.getByLabelText(T.closeReason), { target: { value: ' SENTETIK mal geri gitti ' } })
      fireEvent.click(closing.getByRole('button', { name: T.closeSubmit }))
      await waitFor(() => expect(fetchIncomingInvoice).toHaveBeenCalledTimes(2))
      await waitFor(() => expect(screen.queryByText(INCOMING_INVOICE_CLOSE_PROBLEM.purchasing_invoice_return_already_used)).not.toBeNull())
      await waitFor(() => expect(screen.getByRole('button', { name: T.closeSubmit }).closest('fieldset')).toHaveProperty('disabled', false))
      expect(screen.getByText(INCOMING_INVOICE_CLOSE_PROBLEM.purchasing_invoice_return_already_used)).toBeTruthy()
      expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'closure', request: { expectedVersion: '1', reason: 'SENTETIK mal geri gitti',
        returns: [{ purchaseOrderId: id(11), goodsAcceptanceId: id(13), supplierReturnId: id(20) }] } })
      expect(screen.queryByText(/purchasing_invoice/)).toBeNull()
    })
    it('shows a return of unknown goods with its reason, not as a choice', async () => {
      const page = invoiceClosureFixture()
      vi.mocked(fetchInvoiceClosureOptions).mockResolvedValue({ type: 'ok-single', data: { ...page,
        items: [{ ...page.items[0], blockedCode: 'purchasing_invoice_return_source_unknown' }] } })
      mount(true); const closing = await form()
      await closing.findByText(INCOMING_INVOICE_PROBLEM_TEXT.purchasing_invoice_return_source_unknown)
      expect(closing.queryByRole('checkbox')).toBeNull()
    })
    it.each([['empty-no-data', { type: 'ok-single', data: { ...invoiceClosureFixture(), items: [] } }], ['service-unavailable', { type: 'http', status: 503 }],
      ['malformed-response', { type: 'malformed' }]] as const)('has its own %s state and nothing to send', async (state, answer) => {
      vi.mocked(fetchInvoiceClosureOptions).mockResolvedValue(answer as Awaited<ReturnType<typeof fetchInvoiceClosureOptions>>)
      mount(true); const group = await screen.findByRole('group', { name: T.closeForm })
      await waitFor(() => expect(group.querySelector(`[data-state="${state}"]`)).not.toBeNull())
      expect(within(group).queryByRole('button', { name: T.closeSubmit })).toBeNull()
    })
    it('is not offered without the permission or after matching', async () => {
      vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: { ...incomingInvoiceFixture(), status: 'Matched' } })
      mount(true); await screen.findByRole('button', { name: T.refresh }); expect(screen.queryByRole('group', { name: T.closeForm })).toBeNull()
      cleanup(); currentShell = { ...currentShell, activeContext: { ...currentShell.activeContext!, capabilities: ['purchasing.invoices.detail'] } }
      vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: incomingInvoiceFixture() })
      mount(true); await screen.findByRole('button', { name: T.refresh }); expect(screen.queryByRole('group', { name: T.closeForm })).toBeNull()
      expect(fetchInvoiceClosureOptions).not.toHaveBeenCalled()
    })
  })
  it('keeps a share as it was typed and refuses one that reads two ways instead of guessing', async () => {
    mount(true); fireEvent.click(await screen.findByRole('checkbox', { name: T.select }))
    fireEvent.change(screen.getByLabelText(T.share), { target: { value: '12.500' } }); fireEvent.click(screen.getByRole('button', { name: T.match }))
    expect(screen.getByRole('alert').textContent).toBe(T.ambiguousNumber); expect(submitInvoiceCommand).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText(T.share), { target: { value: '12,500' } }); expect(screen.getByLabelText(T.share)).toHaveProperty('value', '12,500')
    fireEvent.click(screen.getByRole('button', { name: T.match })); await screen.findByText(T.unknown)
    expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toMatchObject({ action: 'matching', request: { receipts: [{ quantity: '12.5' }] } })
  })
  it('shows why a receipt with a return of unknown goods cannot be chosen instead of hiding it', async () => {
    const page = invoiceReceiptFixture()
    vi.mocked(fetchInvoiceReceipts).mockResolvedValue({ type: 'ok-single', data: { ...page,
      items: [{ ...page.items[0], blockedCode: 'purchasing_invoice_return_source_unknown' }] } })
    mount(true)
    await screen.findByText(INCOMING_INVOICE_PROBLEM_TEXT.purchasing_invoice_return_source_unknown)
    expect(screen.queryByRole('checkbox', { name: T.select })).toBeNull()
    expect(screen.queryByText(/purchasing_invoice/)).toBeNull()
  })
  it('WP15: shows the rule-based duplicate warning without blocking the workspace', async () => {
    vi.mocked(fetchInvoiceDuplicates).mockResolvedValue({ type: 'ok-single', data: { behavior: 'warn', truncated: true, warnings: [
      { hidden: false, invoiceId: id(70), code: 'purchasing.invoice-duplicate.same-supplier-number', officialNumber: 'sentetik-0001', invoiceDate: '2026-11-20',
        link: `/satinalma/faturalar/${id(70)}` },
      { hidden: true, code: 'purchasing.invoice-duplicate.same-ettn' }, { hidden: true, code: 'purchasing.invoice-duplicate.same-supplier-date-amount' }] } })
    mount(true)
    const panel = await screen.findByTestId('invoice-duplicates')
    expect(await within(panel).findByRole('alert')).toHaveProperty('textContent', INVOICE_DUPLICATE_TEXT.warning)
    expect(within(panel).getByRole('link', { name: 'sentetik-0001' }).getAttribute('href')).toBe(`/satinalma/faturalar/${id(70)}`)
    expect(within(panel).getByText('20.11.2026')).toBeTruthy()
    expect(within(panel).getByText(INVOICE_DUPLICATE_REASON['purchasing.invoice-duplicate.same-supplier-number'])).toBeTruthy()
    expect(within(panel).getByText(INVOICE_DUPLICATE_TEXT.truncated)).toBeTruthy()
    // A look-alike this person does not see is named by its rule only, and leads nowhere.
    const reasonBeside = (text: string) => within(panel).getByText(text).nextElementSibling?.textContent
    expect(reasonBeside('Aynı numaralı kayıt var; yetkili kişiye sorun.')).toBe(INVOICE_DUPLICATE_REASON['purchasing.invoice-duplicate.same-ettn'])
    expect(reasonBeside('Benzer kayıt var; yetkili kişiye sorun.')).toBe(INVOICE_DUPLICATE_REASON['purchasing.invoice-duplicate.same-supplier-date-amount'])
    expect(within(panel).getAllByRole('link')).toHaveLength(1)
    expect(vi.mocked(fetchInvoiceDuplicates).mock.calls[0].slice(0, 2)).toEqual([id(2), id(1)])
  })
  it('WP15: no match says so and a failed check is its own retryable state', async () => {
    mount(true)
    expect(await screen.findByTestId('invoice-duplicates-none')).toHaveProperty('textContent', INVOICE_DUPLICATE_TEXT.none)
    cleanup(); clients.splice(0).forEach((client) => client.clear())
    vi.mocked(fetchInvoiceDuplicates).mockResolvedValue({ type: 'http', status: 503 })
    mount(true)
    const panel = await screen.findByTestId('invoice-duplicates')
    await waitFor(() => expect(panel.querySelector('[data-state="service-unavailable"]')).not.toBeNull())
  })
  it('submits a partial expense as money, keeps official quantities intact and retries the exact expense selection and key', async () => {
    const existing = incomingInvoiceFixture(), line = { ...existing.lines[0], productId: '00000000-0000-0000-0000-000000000000', itemType: 'Expense', linePurpose: 'expense' }
    const invoice = { ...existing, lines: [line] }
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
    vi.mocked(fetchInvoiceAdditionalCosts).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceLineId: line.id,
      invoiceVersion: invoice.version, currencyId: invoice.currencyId, pageIndex: 0, hasNext: false,
      items: [{ costId: id(90), purchaseOrderId: id(91), purchaseOrderNumber: 'SENTETIK-EXP-1', description: 'SENTETIK taşıma', expenseTypeId: null,
        expenseTypeName: null, businessDate: '2026-11-17', netAmount: '10000', availableNetAmount: '4000', vatPercent: line.vatPercent }] } })
    mount(true); await screen.findByText(/SENTETIK taşıma/)
    expect(fetchInvoiceReceipts).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('checkbox', { name: T.select }))
    fireEvent.change(screen.getByLabelText(T.expenseShare), { target: { value: '4000,00' } })
    fireEvent.click(screen.getByRole('button', { name: T.match })); await screen.findByText(T.unknown)
    const first = vi.mocked(submitInvoiceCommand).mock.calls[0]
    expect(first[2]).toEqual({ action: 'matching', request: { expectedVersion: '1', receipts: [], additionalCosts: [
      { invoiceLineId: line.id, purchaseOrderId: id(91), costId: id(90), netAmount: '4000' }] } })
    fireEvent.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(2))
    expect(vi.mocked(submitInvoiceCommand).mock.calls[1]).toEqual(first)
  })
  it('searches by the official number and opens the actual record without a technical-id field', async () => {
    mount()
    expect((await screen.findByRole('link', { name: 'SENTETIK-2026-0001' })).getAttribute('href')).toBe(`/satinalma/faturalar/${id(1)}`)
    fireEvent.change(screen.getByLabelText(T.number), { target: { value: 'SENTETIK-2026' } })
    fireEvent.click(screen.getByRole('button', { name: T.search }))
    await waitFor(() => expect(fetchIncomingInvoices).toHaveBeenLastCalledWith(id(2), 'SENTETIK-2026', 0, expect.any(AbortSignal)))
    expect(screen.queryByDisplayValue(id(1))).toBeNull()
  })
  it('shows no invoice data and reports a permission refusal to the current auth boundary', async () => {
    vi.mocked(fetchIncomingInvoices).mockResolvedValue({ type: 'http', status: 403 })
    mount()
    await waitFor(() => expect(auth.report).toHaveBeenCalledWith(403, expect.anything()))
    expect(screen.queryByText('SENTETIK-2026-0001')).toBeNull()
  })
  it('keeps a malformed write unresolved and retries the exact same selection and key', async () => {
    mount(true)
    await screen.findByText(/SENTETIK-PO-01/)
    fireEvent.click(screen.getByRole('checkbox', { name: T.select }))
    fireEvent.change(screen.getByLabelText(T.share), { target: { value: '2,000000' } })
    fireEvent.click(screen.getByRole('button', { name: T.match }))
    await screen.findByText(T.unknown)
    const first = vi.mocked(submitInvoiceCommand).mock.calls[0]
    expect(first[2]).toEqual({ action: 'matching', request: { expectedVersion: '1', receipts: [
      { invoiceLineId: id(8), purchaseOrderId: id(11), acceptanceId: id(13), quantity: '2' }] } })
    expect(screen.getByRole('button', { name: T.match }).matches(':disabled')).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(2))
    expect(vi.mocked(submitInvoiceCommand).mock.calls[1]).toEqual(first)
  })
  it('does not calculate or submit a match when one of the receipt quantities is missing', async () => {
    mount(true); await screen.findByText(/SENTETIK-PO-01/)
    fireEvent.click(screen.getByRole('checkbox', { name: T.select }))
    fireEvent.click(screen.getByRole('button', { name: T.match }))
    expect(await screen.findByText(T.invalidSelection)).not.toBeNull()
    expect(submitInvoiceCommand).not.toHaveBeenCalled()
  })
  it('AK-3b: shows the line and document kg price as the server sent them, in the invoice currency, with the reasons in words', async () => {
    const existing = incomingInvoiceFixture()
    const invoice = { ...existing, kgPrice: { theoreticalKgPrice: '20.25', theoreticalUnavailable: null, realKgPrice: '19.99', realUnavailable: null } as const,
      lines: [{ ...existing.lines[0], kgPrice: { theoreticalKgPrice: '20.25', theoreticalUnavailable: null, realKgPrice: null, realUnavailable: 'WeighedKgUnavailable' } as const }] }
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
    mount(true)
    const document = await screen.findByTestId('incoming-invoice-kg-price')
    const currency = currencyShown(invoice.currencyId, null)
    expect(within(document).getByRole('heading').textContent).toBe(T.kgPriceHeading)
    expect(within(document).getAllByRole('definition').map((cell) => cell.textContent))
      .toEqual([T.kgPricePerKg('20.25', currency), T.kgPricePerKg('19.99', currency)])
    expect(within(screen.getByTestId('incoming-invoice-line-1-kg-price')).getAllByRole('definition').map((cell) => cell.textContent))
      .toEqual([T.kgPricePerKg('20.25', currency), PURCHASE_KG_PRICE_UNAVAILABLE_TEXT.WeighedKgUnavailable])
  })
  it('AK-3b: a document hidden by a service or expense line shows the reason, never a figure; no kg price member draws nothing', async () => {
    const hidden = { theoreticalKgPrice: null, theoreticalUnavailable: 'NotAllLinesHaveKg', realKgPrice: null, realUnavailable: 'NotAllLinesHaveKg' } as const
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: { ...incomingInvoiceFixture(), kgPrice: hidden } })
    const first = mount(true)
    expect(within(await screen.findByTestId('incoming-invoice-kg-price')).getAllByRole('definition').map((cell) => cell.textContent))
      .toEqual([PURCHASE_KG_PRICE_UNAVAILABLE_TEXT.NotAllLinesHaveKg, PURCHASE_KG_PRICE_UNAVAILABLE_TEXT.NotAllLinesHaveKg])
    expect(screen.queryByTestId('incoming-invoice-line-1-kg-price')).toBeNull()
    first.unmount()
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: incomingInvoiceFixture() })
    mount(true); await screen.findByText(/SENTETIK-PO-01/)
    expect(screen.queryByTestId('incoming-invoice-kg-price')).toBeNull()
  })
  it.each([
    ['malformed (decoder fail-closed)', { type: 'malformed' }, 'malformed-response'],
    ['503', { type: 'http', status: 503 }, 'service-unavailable'],
    ['409', { type: 'http', status: 409 }, 'conflict'],
    ['404', { type: 'http', status: 404 }, 'not-found'],
  ] as const)('AK-3b: a %s invoice read draws its state and no kg price', async (_, outcome, state) => {
    vi.mocked(fetchIncomingInvoice).mockResolvedValue(outcome)
    mount(true)
    await screen.findByText((_content, element) => element?.getAttribute('data-state') === state)
    expect(screen.queryByTestId('incoming-invoice-kg-price')).toBeNull()
  })
  it('ALS-D157: a closed invoice is listed with the others, says why in words and offers no action', async () => {
    const closed = closedInvoiceFixture(), code = closed.closure!.kind
    vi.mocked(fetchIncomingInvoices).mockResolvedValue({ type: 'ok-single', data: { pageIndex: 0, hasNext: false, items: [{ ...incomingInvoiceFixture(), id: id(77) }, closed] } })
    const list = mount(); await screen.findByText(new RegExp('Borçsuz kapatıldı'))
    expect(screen.getByText(new RegExp('Kaydedildi'))).toBeTruthy()
    list.unmount()
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: closed })
    const { container } = mount(true)
    const section = within(await screen.findByRole('region', { name: T.closureHeading }))
    expect(section.getByText(INCOMING_INVOICE_CLOSURE[code])).toBeTruthy()
    expect(section.getByText(`${T.closureReason}: SENTETIK mal geri gitti`)).toBeTruthy()
    for (const raw of [code, 'SENTETIK-closer', closed.closure!.returns[0].supplierReturnId]) expect(container.textContent).not.toContain(raw)
    for (const action of [T.match, T.approve, T.finalize]) expect(screen.queryByRole('button', { name: action })).toBeNull()
  })
  it('ALS-D168: a waiting invoice is listed as open, sends the link and names its refusal, and closes only with all its returns', async () => {
    currentShell = { ...currentShell, activeContext: { ...currentShell.activeContext!, capabilities: ['purchasing.invoices.detail', 'purchasing.invoices.match', 'purchasing.invoices.approve-variance'] } }
    const waiting = waitingInvoiceFixture()
    vi.mocked(fetchIncomingInvoices).mockResolvedValue({ type: 'ok-single', data: { pageIndex: 0, hasNext: false, items: [waiting] } })
    const list = mount(); await screen.findByText(/Düzeltilmiş fatura bekleniyor/); list.unmount()
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: waiting })
    vi.mocked(fetchInvoiceClosureOptions).mockResolvedValue({ type: 'ok-single', data: { ...invoiceClosureFixture(), invoiceVersion: '2' } })
    vi.mocked(fetchInvoiceCorrection).mockResolvedValue({ type: 'ok-single', data: correctionFixture() })
    vi.mocked(submitInvoiceCommand).mockResolvedValue({ type: 'failed', status: 409, code: 'purchasing_invoice_correction_mismatch', isReplay: false })
    mount(true)
    fireEvent.click(await screen.findByRole('button', { name: CT.linkOf('SENTETIK-RIGHT', CT.link) }))
    expect(await screen.findByText(INVOICE_CORRECTION_PROBLEM.purchasing_invoice_correction_mismatch)).toBeTruthy()
    expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'correction-link', request: { expectedVersion: '2', correctedInvoiceId: id(41) } })
    expect(screen.getByText(T.closeRestHint)).toBeTruthy(); expect(screen.queryByText(T.closeHint)).toBeNull()
    for (const action of [T.match, T.approve, T.finalize]) expect(screen.queryByRole('button', { name: action })).toBeNull()
  })
  it('ALS-D157: a closed invoice that corrected an earlier wrong one links to it', async () => {
    const closed = closedInvoiceFixture()
    vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: { ...closed, closure: { ...closed.closure!, kind: 'CorrectedInvoiceExpected', previousInvoiceId: id(78),
      correction: { correctedInvoiceId: id(79), officialNumber: 'SENTETIK-RIGHT', linkedBy: 'SENTETIK-linker', linkedAtUtc: '2026-12-24T08:00:00+00:00',
        settlement: { settledBy: 'SENTETIK-checker', reason: 'SENTETIK kontrol', settledAtUtc: '2026-12-24T08:00:00+00:00' } } } } })
    const { container } = mount(true)
    expect((await screen.findByRole('link', { name: T.closurePrevious })).getAttribute('href')).toContain(id(78))
    expect(screen.getByRole('link', { name: CT.corrected('SENTETIK-RIGHT') }).getAttribute('href')).toContain(id(79))
    expect(screen.getByText(CT.notReopened)).toBeTruthy()
    expect(screen.getByText(`${CT.settled}: SENTETIK kontrol`)).toBeTruthy(); expect(container.textContent).not.toContain('SENTETIK-checker')
    expect(fetchInvoiceCorrection).not.toHaveBeenCalled()
  })
  it('AK-3b: names the whole-piece matching refusal (409) in user words and keeps the conflict state', async () => {
    vi.mocked(submitInvoiceCommand).mockResolvedValue({ type: 'failed', status: 409, code: 'purchasing_invoice_piece_quantity_invalid' })
    mount(true); await screen.findByText(/SENTETIK-PO-01/)
    fireEvent.click(screen.getByRole('checkbox', { name: T.select }))
    fireEvent.change(screen.getByLabelText(T.share), { target: { value: '1,5' } })
    fireEvent.click(screen.getByRole('button', { name: T.match }))
    expect(await screen.findByText(INCOMING_INVOICE_PROBLEM_TEXT.purchasing_invoice_piece_quantity_invalid)).not.toBeNull()
    expect(screen.queryByText(T.conflict)).toBeNull()
    expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'matching', request: { expectedVersion: '1', receipts: [
      { invoiceLineId: id(8), purchaseOrderId: id(11), acceptanceId: id(13), quantity: '1.5' }] } })
  })
  it('does not reveal the former company when its late read completes after a context switch', async () => {
    let finish!: (answer: ViewOutcome<InvoicePage>) => void
    vi.mocked(fetchIncomingInvoices).mockImplementationOnce(() => new Promise((resolve) => { finish = resolve }))
      .mockResolvedValue({ type: 'ok-single', data: { pageIndex: 0, hasNext: false, items: [] } })
    const view = mount()
    await waitFor(() => expect(fetchIncomingInvoices).toHaveBeenCalledTimes(1))
    currentShell = { ...currentShell, committedContextRevision: 2, activeContext: { ...currentShell.activeContext!, companyId: id(99) } }
    view.refresh()
    await waitFor(() => expect(fetchIncomingInvoices).toHaveBeenCalledTimes(2))
    await act(async () => finish({ type: 'ok-single', data: { pageIndex: 0, hasNext: false, items: [incomingInvoiceFixture()] } }))
    expect(screen.queryByText('SENTETIK-2026-0001')).toBeNull()
  })
})

it('reloads durable accepted reviews under Match without Decide and retries exact native unordered matching', async () => {
  const existing = incomingInvoiceFixture(), line = { ...existing.lines[0], linePurpose: 'resale' }, invoice = { ...existing, version: '9007199254740993', lines: [line] }
  const option = { reviewId: id(91), invoiceLineId: line.id, acceptanceId: id(92), acceptanceLineId: id(93), acceptanceVersion: '9007199254740995',
    receiptId: id(94), productId: line.productId, unitId: line.unitId, unitProfileId: id(95), unitProfileVersion: '7', quantity: '2',
    currencyId: invoice.currencyId, amounts: line.amounts, functionalAmounts: line.functionalAmounts }
  vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
  vi.mocked(fetchUnorderedMatchOptions).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceVersion: invoice.version,
    pageIndex: 0, hasMore: false, items: [option] } })
  mount(true); fireEvent.click(await screen.findByRole('button', { name: UM.open }))
  fireEvent.click(await screen.findByRole('checkbox', { name: UM.select }))
  fireEvent.click(screen.getByRole('button', { name: UM.submit })); await screen.findByText(T.unknown)
  const first = vi.mocked(submitInvoiceCommand).mock.calls[0]
  expect(first[2]).toEqual({ action: 'unordered-matching', request: { expectedVersion: '9007199254740993', reviewIds: [id(91)] } })
  fireEvent.click(screen.getByRole('button', { name: T.retry })); await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(2))
  expect(vi.mocked(submitInvoiceCommand).mock.calls[1]).toEqual(first)
  expect(fetchUnorderedMatchOptions).toHaveBeenCalledTimes(1)
})

it('keeps an empty durable options page navigable without pretending reviews are missing', async () => {
  const existing = incomingInvoiceFixture(), invoice = { ...existing, lines: [{ ...existing.lines[0], linePurpose: 'resale' }] }
  vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
  vi.mocked(fetchUnorderedMatchOptions).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceVersion: invoice.version,
    pageIndex: 0, hasMore: true, items: [] } })
  mount(true); fireEvent.click(await screen.findByRole('button', { name: UM.open }))
  await screen.findByText(UM.empty); expect(screen.getByRole('button', { name: UM.next }).hasAttribute('disabled')).toBe(false)
  expect(screen.getByText(UM.more)).toBeTruthy(); expect(submitInvoiceCommand).not.toHaveBeenCalled()
})


it('selects multiple durable reviewed receipt shares for one invoice line without local allocation arithmetic', async () => {
  const existing = incomingInvoiceFixture(), line = { ...existing.lines[0], linePurpose: 'resale' }, invoice = { ...existing, lines: [line] }
  const first = { reviewId: id(91), invoiceLineId: line.id, acceptanceId: id(92), acceptanceLineId: id(93), acceptanceVersion: '1',
    receiptId: id(94), productId: line.productId, unitId: line.unitId, unitProfileId: id(95), unitProfileVersion: '7', quantity: '1', acceptedQuantity: '2',
    currencyId: invoice.currencyId, amounts: line.amounts, functionalAmounts: line.functionalAmounts }
  const second = { ...first, reviewId: id(96), acceptanceId: id(97), acceptanceLineId: id(98), receiptId: id(99) }
  vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
  vi.mocked(fetchUnorderedMatchOptions).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceVersion: invoice.version,
    pageIndex: 0, hasMore: false, items: [first, second] } })
  mount(true); fireEvent.click(await screen.findByRole('button', { name: UM.open }))
  const choices = await screen.findAllByRole('checkbox', { name: UM.select })
  fireEvent.click(choices[0]); fireEvent.click(choices[1]); expect((choices[0] as HTMLInputElement).checked).toBe(true); expect((choices[1] as HTMLInputElement).checked).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: UM.submit }))
  await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(1))
  expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'unordered-matching', request: { expectedVersion: invoice.version, reviewIds: [id(91), id(96)] } })
})

it('reloads service controls and submits only chosen real control identities and exact quantity shares', async () => {
  const existing = incomingInvoiceFixture(), line = { ...existing.lines[0], linePurpose: 'service', itemType: 'Service', serviceTypeId: id(70) }, invoice = { ...existing, lines: [line] }
  vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
  vi.mocked(fetchUnorderedServiceMatchOptions).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceVersion: invoice.version,
    pageIndex: 0, hasMore: false, items: [{ controlId: id(71), acceptanceId: id(72), acceptanceLineId: id(73), acceptanceVersion: '1',
      serviceTypeId: id(70), serviceTypeVersion: '1', unitId: line.unitId, unitProfileId: id(74), unitProfileVersion: '7', quantityScale: 2,
      acceptedQuantity: '10', availableQuantity: '6', invoiceLineIds: [line.id] }] } })
  mount(true); fireEvent.click(await screen.findByRole('button', { name: UM.serviceOpen }))
  fireEvent.click(await screen.findByRole('checkbox', { name: UM.serviceSelect }))
  fireEvent.change(screen.getByLabelText(UM.serviceQuantity), { target: { value: '12.500' } })
  fireEvent.click(screen.getByRole('button', { name: UM.serviceSubmit }))
  expect(screen.getByRole('alert').textContent).toBe(T.ambiguousNumber); expect(submitInvoiceCommand).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText(UM.serviceQuantity), { target: { value: '2,00' } })
  fireEvent.click(screen.getByRole('button', { name: UM.serviceSubmit }))
  await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(1))
  expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'unordered-service-matching', request: { expectedVersion: invoice.version,
    selections: [{ invoiceLineId: line.id, controlId: id(71), quantity: '2' }] } })
  const original = vi.mocked(submitInvoiceCommand).mock.calls[0]
  await screen.findByText(T.unknown); fireEvent.click(screen.getByRole('button', { name: T.retry }))
  await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(2))
  expect(vi.mocked(submitInvoiceCommand).mock.calls[1]).toEqual(original)
})

it('submits mixed genuine material reviews and service controls in one retained invoice attempt', async () => {
  const existing = incomingInvoiceFixture(), material = { ...existing.lines[0], linePurpose: 'resale' },
    service = { ...material, id: id(65), lineNo: 2, linePurpose: 'service', itemType: 'Service', serviceTypeId: id(70) }, invoice = { ...existing, lines: [material, service] }
  vi.mocked(fetchIncomingInvoice).mockResolvedValue({ type: 'ok-single', data: invoice })
  vi.mocked(fetchUnorderedMatchOptions).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceVersion: invoice.version,
    pageIndex: 0, hasMore: false, items: [{ reviewId: id(91), invoiceLineId: material.id, acceptanceId: id(92), acceptanceLineId: id(93), acceptanceVersion: '1',
      receiptId: id(94), productId: material.productId, unitId: material.unitId, unitProfileId: id(95), unitProfileVersion: '7', quantity: material.quantity,
      currencyId: invoice.currencyId, amounts: material.amounts, functionalAmounts: material.functionalAmounts }] } })
  vi.mocked(fetchUnorderedServiceMatchOptions).mockResolvedValue({ type: 'ok-single', data: { invoiceId: invoice.id, invoiceVersion: invoice.version,
    pageIndex: 0, hasMore: false, items: [{ controlId: id(71), acceptanceId: id(72), acceptanceLineId: id(73), acceptanceVersion: '1',
      serviceTypeId: id(70), serviceTypeVersion: '1', unitId: service.unitId, unitProfileId: id(74), unitProfileVersion: '7', quantityScale: 2,
      acceptedQuantity: '10', availableQuantity: '6', invoiceLineIds: [service.id] }] } })
  mount(true); fireEvent.click(await screen.findByRole('button', { name: UM.open }))
  fireEvent.click(await screen.findByRole('checkbox', { name: UM.select }))
  fireEvent.click(screen.getByRole('button', { name: UM.mixedSubmit }))
  expect(submitInvoiceCommand).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: UM.serviceOpen }))
  fireEvent.click(await screen.findByRole('checkbox', { name: UM.serviceSelect }))
  fireEvent.change(screen.getByLabelText(UM.serviceQuantity), { target: { value: '12.500' } })
  fireEvent.click(screen.getByRole('button', { name: UM.mixedSubmit }))
  expect(screen.getByRole('alert').textContent).toBe(T.ambiguousNumber); expect(submitInvoiceCommand).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText(UM.serviceQuantity), { target: { value: '2,00' } })
  fireEvent.click(screen.getByRole('button', { name: UM.mixedSubmit }))
  await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(1))
  expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'unordered-mixed-matching', request: { expectedVersion: invoice.version,
    reviewIds: [id(91)], serviceSelections: [{ invoiceLineId: service.id, controlId: id(71), quantity: '2' }] } })
})
