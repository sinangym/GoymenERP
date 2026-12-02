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
import { fetchIncomingInvoice, fetchIncomingInvoices, fetchInvoiceReceipts, fetchInvoiceAdditionalCosts, fetchInvoiceDuplicates, submitInvoiceCommand } from './incomingInvoiceApi'
import { INVOICE_DUPLICATE_REASON, INVOICE_DUPLICATE_TEXT } from './invoiceDuplicateText'
import { incomingInvoiceFixture, invoiceReceiptFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { INCOMING_INVOICE_PROBLEM_TEXT, INCOMING_INVOICE_TEXT as T } from './incomingInvoiceText'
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
vi.mock('./incomingInvoiceApi', () => ({ fetchIncomingInvoice: vi.fn(), fetchIncomingInvoices: vi.fn(), fetchInvoiceReceipts: vi.fn(), fetchInvoiceAdditionalCosts: vi.fn(), fetchInvoiceDuplicates: vi.fn(), submitInvoiceCommand: vi.fn() }))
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
  it('WP15: shows the rule-based duplicate warning without blocking the workspace', async () => {
    vi.mocked(fetchInvoiceDuplicates).mockResolvedValue({ type: 'ok-single', data: { behavior: 'warn', truncated: true, warnings: [
      { invoiceId: id(70), code: 'purchasing.invoice-duplicate.same-supplier-number', officialNumber: 'sentetik-0001', invoiceDate: '2026-11-20',
        link: `/satinalma/faturalar/${id(70)}` }] } })
    mount(true)
    const panel = await screen.findByTestId('invoice-duplicates')
    expect(await within(panel).findByRole('alert')).toHaveProperty('textContent', INVOICE_DUPLICATE_TEXT.warning)
    expect(within(panel).getByRole('link', { name: 'sentetik-0001' }).getAttribute('href')).toBe(`/satinalma/faturalar/${id(70)}`)
    expect(within(panel).getByText('20.11.2026')).toBeTruthy()
    expect(within(panel).getByText(INVOICE_DUPLICATE_REASON['purchasing.invoice-duplicate.same-supplier-number'])).toBeTruthy()
    expect(within(panel).getByText(INVOICE_DUPLICATE_TEXT.truncated)).toBeTruthy()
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
  fireEvent.change(screen.getByLabelText(UM.serviceQuantity), { target: { value: '2,00' } })
  fireEvent.click(screen.getByRole('button', { name: UM.mixedSubmit }))
  await waitFor(() => expect(submitInvoiceCommand).toHaveBeenCalledTimes(1))
  expect(vi.mocked(submitInvoiceCommand).mock.calls[0][2]).toEqual({ action: 'unordered-mixed-matching', request: { expectedVersion: invoice.version,
    reviewIds: [id(91)], serviceSelections: [{ invoiceLineId: service.id, controlId: id(71), quantity: '2' }] } })
})
