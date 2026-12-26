/** Synthetic UI sources only; real HTTP/SQL/browser acceptance is not shown here. */
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { initialShellState, type ShellState } from '../shell/shellState'
import { InvoiceWeightPanel } from './InvoiceWeightPanel'
import { fetchInvoiceWeights, submitInvoiceWeightCommand } from './incomingInvoiceApi'
import { incomingInvoiceFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import type { InvoiceWeightShare } from './invoiceWeightContract'
import { invoiceWeightsFixture, weightShareFixture, weightStepFixture, returnWeightFixture } from './invoiceWeightFixtures.testSupport'
import { INVOICE_WEIGHT_BASIS, INVOICE_WEIGHT_PROBLEM, INVOICE_WEIGHT_TEXT as T } from './invoiceWeightText'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'

let currentShell: ShellState
const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => currentShell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./incomingInvoiceApi', () => ({ fetchInvoiceWeights: vi.fn(), submitInvoiceWeightCommand: vi.fn() }))
const clients: QueryClient[] = []
const allow = (...names: string[]) => { currentShell = { ...currentShell, activeContext: { userId: 'synthetic-actor', companyId: id(2), scopeMode: 'single',
  capabilityGeneration: 'g1', capabilities: names } } }
const answered = (...shares: InvoiceWeightShare[]) => vi.mocked(fetchInvoiceWeights).mockResolvedValue({ type: 'ok-single', data: invoiceWeightsFixture(...shares) })
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  return render(<QueryClientProvider client={client}><InvoiceWeightPanel company={id(2)} namespace="synthetic" entry={1} invoice={incomingInvoiceFixture()} /></QueryClientProvider>)
}
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const radio = (name: string) => screen.getByRole('radio', { name }) as HTMLInputElement
const sent = () => vi.mocked(submitInvoiceWeightCommand).mock.calls.map((call) => call[2])
beforeEach(() => {
  vi.clearAllMocks(); resetAdjustmentAttemptsForTests()
  currentShell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1 }
  allow('purchasing.invoices.match', 'purchasing.invoices.approve-variance'); answered()
  vi.mocked(submitInvoiceWeightCommand).mockResolvedValue({ type: 'unknown', reason: 'network-error' })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetAdjustmentAttemptsForTests() })

describe('ALS-D162 invoice weight panel (SENTETIK)', () => {
  it('shows loading, then nothing when the invoice took whole receipts', async () => {
    answered(weightShareFixture({ state: 'NotAsked', basis: 'WholeReceipt', shareKg: '12000', quantity: '4' }))
    const { container } = mount()
    expect(container.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    await waitFor(() => expect(screen.queryByTestId('invoice-weights')).toBeNull())
  })
  it.each([[{ type: 'http', status: 403 } as const, 'forbidden'], [{ type: 'http', status: 404 } as const, 'not-found'], [{ type: 'http', status: 503 } as const, 'service-unavailable'],
    [{ type: 'malformed' } as const, 'malformed-response'], [{ type: 'network-error' } as const, 'network-error']])('a failed read %o is its own state, never "no question"', async (outcome, state) => {
    vi.mocked(fetchInvoiceWeights).mockResolvedValue(outcome)
    mount()
    await waitFor(() => expect(screen.getByTestId('invoice-weights').querySelector(`[data-state="${state}"]`)).not.toBeNull())
    expect(auth.report).toHaveBeenCalledTimes(state === 'forbidden' ? 1 : 0)
  })
  it('chooses nothing for ordinary goods and "different" for coils', async () => {
    mount(); await screen.findByText(T.question)
    expect([radio(T.same).checked, radio(T.different).checked]).toEqual([false, false])
    click(T.save); expect(screen.getByRole('alert').textContent).toBe(T.invalidAnswer)
    expect(submitInvoiceWeightCommand).not.toHaveBeenCalled()
    cleanup(); answered(weightShareFixture({ suggestDifferent: true })); mount(); await screen.findByText(T.coilHint)
    expect(radio(T.different).checked).toBe(true)
  })
  it('asks for the valid weight and the reason, then sends the exact figures of the receipt line', async () => {
    answered(weightShareFixture({ suggestDifferent: true, goodsAcceptanceLineId: id(9) }))
    mount(); await screen.findByText(T.question)
    type(T.documentKg, '3410,125'); type(T.scaleKg, 'yok'); click(T.save); expect(screen.getByRole('alert').textContent).toBe(T.invalidWeight)
    type(T.scaleKg, '3400'); click(T.save); expect(screen.getByRole('alert').textContent).toBe(T.invalidSource)
    type(T.source, 'Document'); click(T.save); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason)
    type(T.reason, ' SENTETIK irsaliye '); click(T.save); await screen.findByText(T.unknown)
    expect(sent()).toEqual([{ action: 'answer', request: { expectedVersion: '0', invoiceLineId: weightShareFixture().invoiceLineId, goodsAcceptanceId: id(60),
      goodsAcceptanceLineId: id(9), sameWeight: false, documentKg: '3410.125', scaleKg: '3400', labelKg: null, source: 'Document', reason: 'SENTETIK irsaliye' } }])
  })
  it('asks only for the weight of the goods that went back, never the piece ratio, and names that return', async () => {
    answered(weightShareFixture({ state: 'NotAsked', basis: 'RemainingWeight', shareKg: null, returns: [returnWeightFixture()] }))
    mount(); await screen.findByText(T.returnHeading('1'))
    expect(screen.queryByRole('radio')).toBeNull()
    click(T.save); expect(screen.getByRole('alert').textContent).toBe(T.invalidWeight)
    type(T.documentKg, '120'); type(T.source, 'Document'); type(T.reason, 'SENTETIK irsaliye'); click(T.save); await screen.findByText(T.unknown)
    expect(sent()).toEqual([{ action: 'answer', request: expect.objectContaining({ expectedVersion: '0', adjustmentId: id(70), sameWeight: false, documentKg: '120', source: 'Document' }) }])
  })
  it('lets another person approve the weight of a return, or says what stops it', async () => {
    const pending = returnWeightFixture({ version: '1', state: 'ApprovalPending', canDecide: true, steps: [weightStepFixture({ sameWeight: false })] })
    answered(weightShareFixture({ state: 'NotAsked', basis: 'RemainingWeight', shareKg: null, returns: [pending] }))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve })); await screen.findByText(T.unknown)
    expect(sent()).toEqual([{ action: 'decision', request: expect.objectContaining({ expectedVersion: '1', adjustmentId: id(70), approve: true, reason: null }) }])
    cleanup(); answered(weightShareFixture({ state: 'NotAsked', basis: 'RemainingWeight', shareKg: null,
      returns: [{ ...pending, blockedCode: 'purchasing_invoice_weight_used_by_return_invoice' }] }))
    mount(); expect((await screen.findByRole('button', { name: T.approve }) as HTMLButtonElement).disabled).toBe(true)
  })
  it('repeats an unknown command with the same key and body, then says it was saved', async () => {
    mount(); await screen.findByText(T.question)
    fireEvent.click(radio(T.same)); click(T.save); await screen.findByText(T.unknown)
    vi.mocked(submitInvoiceWeightCommand).mockResolvedValue({ type: 'applied', response: { weights: invoiceWeightsFixture(), isReplay: true, originalCorrelationId: 'SENTETIK' } })
    click(T.retry); await screen.findByText(T.saved)
    const [first, second] = vi.mocked(submitInvoiceWeightCommand).mock.calls
    expect(second).toEqual(first)
  })
  const pending = weightShareFixture({ state: 'ApprovalPending', version: '1', canDecide: true,
    steps: [weightStepFixture({ documentKg: '3410.125', scaleKg: '3400', source: 'Document', hasDifference: true, reason: 'SENTETIK irsaliye' })] })
  it('shows the difference to another person, who approves or refuses with a reason', async () => {
    answered(pending); mount(); await screen.findByText(T.difference)
    expect(screen.getByText(/belge 3410,125 kg, kantar 3400 kg, geçerli: belge — SENTETIK irsaliye/)).toBeTruthy()
    click(T.reject); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason)
    click(T.approve); await screen.findByText(T.unknown)
    expect(sent()).toEqual([{ action: 'decision', request: { expectedVersion: '1', invoiceLineId: pending.invoiceLineId, goodsAcceptanceId: id(60),
      goodsAcceptanceLineId: null, approve: true, reason: null } }])
  })
  it('says why a correction cannot be approved yet and still lets it be refused', async () => {
    answered({ ...pending, blockedCode: 'purchasing_invoice_weight_used_by_final_return_invoice' }); mount()
    await screen.findByText(INVOICE_WEIGHT_PROBLEM.purchasing_invoice_weight_used_by_final_return_invoice)
    expect([T.approve, T.reject].map((name) => (screen.getByRole('button', { name }) as HTMLButtonElement).disabled)).toEqual([true, false])
    cleanup(); answered({ ...pending, blockedCode: 'SENTETIK_other' }); mount(); await screen.findByText(T.blocked)
    expect(screen.queryByText(/SENTETIK_other/)).toBeNull()
  })
  it('asks the answer again when its weight is not the equal share, and a reason when nothing can be compared yet', async () => {
    const code = 'purchasing_invoice_weight_contradicts_equal_share'
    answered(weightShareFixture({ blockedCode: code, version: '1', steps: [weightStepFixture({ sameWeight: true, documentKg: '3000' })], equalShareKg: '2800' })); mount()
    await screen.findByText(INVOICE_WEIGHT_PROBLEM[code]); expect(screen.getByText(T.question)).toBeTruthy()
    cleanup(); answered(weightShareFixture({ equalShareKg: null })); mount(); await screen.findByText(T.question)
    fireEvent.click(radio(T.same)); type(T.documentKg, '5000'); click(T.save)
    expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); expect(submitInvoiceWeightCommand).not.toHaveBeenCalled()
  })
  it('asks why an "equal" answer comes with another weight, not when the weight is the equal share', async () => {
    mount(); await screen.findByText(T.question); fireEvent.click(radio(T.same))
    type(T.documentKg, '3000,001'); click(T.save); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason)
    type(T.documentKg, '3000,0'); click(T.save); await screen.findByText(T.unknown)
    expect(sent()).toMatchObject([{ request: { sameWeight: true, documentKg: '3000', reason: null } }])
  })
  it('offers no approval for an own entry or without the permission', async () => {
    answered({ ...pending, canDecide: false }); mount(); await screen.findByText(T.ownEntry)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    cleanup(); allow('purchasing.invoices.match'); answered(pending); mount(); await screen.findByText(T.noApproval)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    cleanup(); allow(); mount(); await screen.findByText(T.noApproval)
    expect(screen.queryByRole('button', { name: T.correct })).toBeNull()
  })
  it.each([['purchasing_invoice_weight_used_by_return_invoice', INVOICE_WEIGHT_PROBLEM.purchasing_invoice_weight_used_by_return_invoice], ['SENTETIK_other', T.conflict]])(
    'says why the command was refused without a raw code (%s)', async (code, text) => {
      vi.mocked(submitInvoiceWeightCommand).mockResolvedValue({ type: 'failed', status: 409, code, isReplay: false })
      mount(); await screen.findByText(T.question); fireEvent.click(radio(T.same)); click(T.save)
      expect((await screen.findByRole('alert')).textContent).toBe(text)
      expect(screen.queryByText(/purchasing_|SENTETIK_other|AnswerMissing|Waiting/)).toBeNull()
    })
  it('a decided weight is corrected only on request and as "different"', async () => {
    answered(weightShareFixture({ state: 'Decided', basis: 'EqualWeight', shareKg: '3000', version: '1', steps: [weightStepFixture({ sameWeight: true })] }))
    mount(); await screen.findByText(INVOICE_WEIGHT_BASIS.EqualWeight); expect(screen.queryByText(T.question)).toBeNull()
    click(T.correct); expect(radio(T.different).checked).toBe(true); click(T.cancel); expect(screen.queryByText(T.question)).toBeNull()
  })
})
