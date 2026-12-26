/** Synthetic UI sources only; real HTTP/SQL/browser acceptance is not shown here. */
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fetchPurchasingCurrencyCandidates } from './api'
import type { PurchaseOrderAcceptanceHistory } from './contract'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { OrderRevisionPanel } from './OrderRevisionPanel'
import { fetchOrderRevisions, submitOrderRevision } from './orderRevisionApi'
import type { OrderRevisions } from './orderRevisionContract'
import { orderRevisionsFixture, pendingRevisionFixture, revisableLineFixture, revisionItemFixture, revisionPriceFixture } from './orderRevisionFixtures.testSupport'
import { ORDER_REVISION_LINE_STATE, ORDER_REVISION_PROBLEM, ORDER_REVISION_TEXT as T } from './orderRevisionText'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./orderRevisionApi', () => ({ fetchOrderRevisions: vi.fn(), submitOrderRevision: vi.fn() }))
vi.mock('./api', async (original) => ({ ...await original<object>(), fetchPurchasingCurrencyCandidates: vi.fn() }))
const clients: QueryClient[] = [], settled = vi.fn()
const answered = (value: OrderRevisions) => vi.mocked(fetchOrderRevisions).mockResolvedValue({ type: 'ok-single', data: value })
function mount(receipts: readonly PurchaseOrderAcceptanceHistory[] = []) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  return render(<QueryClientProvider client={client}><OrderRevisionPanel company={id(2)} fenceKey="synthetic" orderId={id(1)} orderVersion="5" receipts={receipts} onSettled={settled} /></QueryClientProvider>)
}
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const box = (name: string) => screen.getByRole('checkbox', { name }) as HTMLInputElement
const sent = () => vi.mocked(submitOrderRevision).mock.calls.map((call) => call[2])
const cells = () => within(screen.getByRole('table', { name: T.changes })).getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))
const priced = (change = {}) => revisableLineFixture({ lineId: id(12), lineNo: 2, pricePending: false, price: revisionPriceFixture({ unitPrice: '28', discountPercent: '2.5', netUnitPrice: '27.3' }), ...change })
beforeEach(() => { vi.clearAllMocks(); resetAdjustmentAttemptsForTests(); answered(orderRevisionsFixture()); vi.mocked(submitOrderRevision).mockResolvedValue({ type: 'unknown', reason: 'network-error' }) })
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetAdjustmentAttemptsForTests() })

describe('ALS-D9 order revision panel (SENTETIK)', () => {
  it('shows loading, then nothing on an order without a line to revise', async () => {
    answered(orderRevisionsFixture({ canRequest: false, lines: [] }))
    const { container } = mount()
    expect(container.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    await waitFor(() => expect(screen.queryByTestId('order-revision')).toBeNull())
  })
  it.each([[{ type: 'http', status: 403 } as const, 'forbidden'], [{ type: 'http', status: 404 } as const, 'not-found'], [{ type: 'http', status: 503 } as const, 'service-unavailable'],
    [{ type: 'malformed' } as const, 'malformed-response'], [{ type: 'network-error' } as const, 'network-error']])('a failed read %o is its own state', async (outcome, state) => {
    vi.mocked(fetchOrderRevisions).mockResolvedValue(outcome); mount()
    await waitFor(() => expect(screen.getByTestId('order-revision').querySelector(`[data-state="${state}"]`)).not.toBeNull())
    expect(auth.report).toHaveBeenCalledTimes(state === 'forbidden' ? 1 : 0)
  })
  it('offers the one line without a price and sends the typed price with the version that was seen', async () => {
    mount(); await screen.findByText(T.inForce(1)); expect(screen.getByRole('list', { name: T.lines }).textContent).toContain(T.noPrice)
    expect(box(T.pick(revisableLineFixture())).checked).toBe(true); expect(screen.queryByText(T.replaces)).toBeNull(); expect(screen.queryByLabelText(T.currency)).toBeNull()
    type(T.unitPrice, 'otuz'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidPrice)
    type(T.unitPrice, '30,5'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); expect(sent()).toEqual([])
    type(T.reason, ' SENTETIK '); type(T.discountKind, 'percent'); type(T.discount, '2,5'); type(T.deferralKind, 'amount'); type(T.deferral, '1'); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', reason: 'SENTETIK',
      prices: [{ lineId: id(11), price: { unitPrice: '30.5', discountPercent: '2.5', deferralAmount: '1' } }] } }])
  })
  it('picks nothing among several lines and says that a new price replaces the discount too', async () => {
    const lines = [revisableLineFixture(), priced(), priced({ lineId: id(13), lineNo: 3, state: 'Invoiced' }), priced({ lineId: id(14), lineNo: 4, state: 'NeedsLineApproval' })]
    answered(orderRevisionsFixture({ lines })); mount(); await screen.findByText(T.inForce(1)); type(T.reason, 'SENTETIK')
    expect(screen.getAllByRole('checkbox').map((item) => (item as HTMLInputElement).checked)).toEqual([false, false])
    const facts = screen.getByRole('list', { name: T.lines }).textContent
    for (const part of [ORDER_REVISION_LINE_STATE.Invoiced, ORDER_REVISION_LINE_STATE.NeedsLineApproval, '28 TRY (iskonto %2,5; net 27,3 TRY)']) expect(facts).toContain(part)
    click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidLines)
    fireEvent.click(box(T.pick(lines[1]!))); expect(screen.getByText(T.replaces)).toBeTruthy(); type(T.unitPrice, '29'); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', reason: 'SENTETIK', prices: [{ lineId: id(12), price: { unitPrice: '29' } }] } }])
  })
  it('an order without a currency asks for it, and without the list no price is sent', async () => {
    answered(orderRevisionsFixture({ currency: null }))
    vi.mocked(fetchPurchasingCurrencyCandidates).mockResolvedValue({ type: 'http', status: 503 })
    mount(); await screen.findByText(T.currencyFailed); type(T.unitPrice, '30'); type(T.reason, 'SENTETIK'); click(T.request)
    expect(sent()).toEqual([]); cleanup()
    vi.mocked(fetchPurchasingCurrencyCandidates).mockResolvedValue({ type: 'ok-single', data: { items: [{ currencyId: id(60), code: 'TRY', displayLabel: 'SENTETIK lira' }] } as never })
    mount(); await screen.findByLabelText(T.currency); type(T.unitPrice, '30'); type(T.reason, 'SENTETIK'); click(T.request)
    expect(screen.getByText(T.invalidCurrency)).toBeTruthy(); type(T.currency, id(60)); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', reason: 'SENTETIK', currencyId: id(60), prices: [{ lineId: id(11), price: { unitPrice: '30' } }] } }])
  })
  it('sends another certificate request and rate without touching the price of an invoiced line', async () => {
    const line = priced({ state: 'Invoiced', certificateRequest: 'Type31' })
    answered(orderRevisionsFixture({ lines: [line], rateState: 'Open', exchangeRate: { rate: '40.25', rateDate: '2026-12-01' } }))
    mount([{ acceptanceId: id(70), lineId: id(12), quantity: '12.5', recordedAtUtc: '2026-12-24T09:00:00Z', certificateRequest: 'Type31' },
      { acceptanceId: id(71), lineId: id(12), quantity: '7', recordedAtUtc: '2026-12-24T09:00:00Z' }])
    await screen.findByText('Siparişin kuru: 40,25 (01.12.2026)'); expect(screen.queryAllByRole('checkbox')).toEqual([]); type(T.reason, 'SENTETIK')
    const receipts = within(screen.getByRole('region', { name: T.receipts })).getAllByRole('listitem').map((item) => item.textContent)
    expect(receipts).toHaveLength(1); expect(receipts[0]).toContain('12,5 — 3.1')
    click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidLines)
    type(T.rate, '42'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidRate)
    type(T.rate, ''); type(T.rateDate, '2026-12-05'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidRate); expect(sent()).toEqual([])
    type(T.rate, '42,5'); type(T.certificate(line), 'Type32'); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', reason: 'SENTETIK', prices: [], certificates: [{ lineId: id(12), certificateRequest: 'Type32' }],
      exchangeRate: { rate: '42.5', rateDate: '2026-12-05' } } }])
  })
  it('an unchanged certificate choice is not sent, and a matched order shows its rate but takes none', async () => {
    const line = priced({ certificateRequest: 'Type31' })
    answered(orderRevisionsFixture({ lines: [line], rateState: 'Invoiced', exchangeRate: { rate: '40', rateDate: '2026-12-01' } })); mount()
    await screen.findByText(new RegExp(T.rateInvoiced)); expect(screen.queryByLabelText(T.rate)).toBeNull(); type(T.reason, 'SENTETIK')
    type(T.certificate(line), 'Type32'); type(T.certificate(line), 'Type31'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidLines); expect(sent()).toEqual([])
  })
  it('says why the rate of an order with a line by line approved expense takes no change', async () => {
    answered(orderRevisionsFixture({ rateState: 'NeedsLineApproval', exchangeRate: { rate: '40', rateDate: '2026-12-01' } })); mount()
    await screen.findByText(new RegExp(T.rateNeedsLineApproval)); expect(screen.queryByLabelText(T.rate)).toBeNull()
  })
  it('the approver reads the certificate and the rate that change, with no price table when no price does', async () => {
    answered(pendingRevisionFixture({ prices: [], certificates: [{ lineId: id(11), lineNo: 1, previous: 'Type31', current: 'Type32' }],
      exchangeRate: { previous: { rate: '40', rateDate: '2026-12-01' }, current: { rate: '42.5', rateDate: '2026-12-05' } } }))
    mount(); await screen.findByText('Kur: 40 (01.12.2026) → 42,5 (05.12.2026)'); expect(screen.getByRole('list', { name: T.certificates }).textContent).toBe('Satır 1: 3.1 → 3.2')
    expect(screen.queryByRole('table')).toBeNull()
  })
  it('names the waiting revision, and the approver sees before, after, amount and reason', async () => {
    answered(pendingRevisionFixture()); mount(); await screen.findByText(T.waiting(2)); expect(screen.getByText(T.inForce(1))).toBeTruthy()
    expect(cells()).toEqual([[T.line(1), T.noPrice, '30 TRY', '600000 TRY']]); expect(screen.getByText(/SENTETIK fiyat belli oldu/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.request })).toBeNull()
    click(T.approve); expect(sent()).toEqual([{ action: 'decision', revisionId: id(41), request: { approved: true, reason: null } }])
  })
  it('the proposer cannot approve but can take it back with a reason', async () => {
    answered(pendingRevisionFixture({ canApprove: false })); mount(); await screen.findByText(T.otherPerson)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    click(T.refuse); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); expect(sent()).toEqual([])
    type(T.note, 'SENTETIK'); click(T.refuse); expect(sent()).toEqual([{ action: 'decision', revisionId: id(41), request: { approved: false, reason: 'SENTETIK' } }])
  })
  it('a changed order is said and leaves only the refusal', async () => {
    answered(pendingRevisionFixture({ canApprove: false, changed: true })); mount(); await screen.findByText(T.changed)
    expect(screen.queryByText(T.otherPerson)).toBeNull(); expect(screen.queryByRole('button', { name: T.approve })).toBeNull(); expect(screen.getByRole('button', { name: T.refuse })).toBeTruthy()
  })
  it('hidden prices are said to be hidden, not missing', async () => {
    const prices = [{ lineId: id(12), lineNo: 2, wasPending: false, previousPrice: null, price: null }]
    answered({ ...pendingRevisionFixture({ canApprove: false, prices }), priceDisclosure: 'Withheld', lines: [priced({ price: null })] })
    mount(); await screen.findByText(T.withheld); expect(cells()).toEqual([[T.line(2), T.hiddenPrice, T.hiddenPrice, T.hiddenPrice]])
    expect(screen.queryByText(T.noPrice)).toBeNull(); expect(screen.queryByText(T.otherPerson)).toBeNull()
  })
  it.each(Object.keys(ORDER_REVISION_PROBLEM))('explains %s without showing the code and reads the order again', async (code) => {
    vi.mocked(submitOrderRevision).mockResolvedValue({ type: 'failed', status: 409, code, isReplay: false })
    mount(); await screen.findByText(T.inForce(1)); type(T.unitPrice, '30'); type(T.reason, 'SENTETIK'); click(T.request)
    await screen.findByText(ORDER_REVISION_PROBLEM[code]!); expect(screen.queryByText(new RegExp(code))).toBeNull()
    await waitFor(() => expect(fetchOrderRevisions).toHaveBeenCalledTimes(2)); expect(settled).toHaveBeenCalledTimes(1)
  })
  it('an unresolved answer locks the form and is checked again with the same key', async () => {
    mount(); await screen.findByText(T.inForce(1)); type(T.unitPrice, '30'); type(T.reason, 'SENTETIK'); click(T.request); await screen.findByText(T.unknown)
    expect((screen.getByRole('group', { name: T.form }) as HTMLFieldSetElement).disabled).toBe(true)
    vi.mocked(submitOrderRevision).mockResolvedValue({ type: 'applied', response: { revisionId: id(41), order: pendingRevisionFixture(), isReplay: true, originalCorrelationId: 'SENTETIK' } })
    answered(pendingRevisionFixture({ canApprove: false })); click(T.retry); await screen.findByText(T.requested)
    const [first, second] = vi.mocked(submitOrderRevision).mock.calls
    expect(second![3]).toBe(first![3]); expect(second![2]).toEqual(first![2]); await screen.findByTestId('order-revision-pending')
  })
  it('keeps the decided revisions in view', async () => {
    const decided = { decidedAtUtc: '2026-12-24T10:00:00Z', canApprove: false, canRefuse: false } as const
    answered(orderRevisionsFixture({ revisionNo: 2, canRequest: false, lines: [priced({ state: 'Invoiced' })], revisions: [revisionItemFixture({ state: 'Approved', ...decided }),
      revisionItemFixture({ revisionId: id(40), revisionNo: null, state: 'Refused', decisionReason: 'SENTETIK pahalı', ...decided })] }))
    mount(); const history = within(await screen.findByRole('region', { name: T.history }))
    expect(history.getByText('SENTETIK pahalı')).toBeTruthy(); expect(history.getByText(/Rev 2 — Onaylandı/)).toBeTruthy(); expect(screen.getByText(T.inForce(2))).toBeTruthy()
  })
})
