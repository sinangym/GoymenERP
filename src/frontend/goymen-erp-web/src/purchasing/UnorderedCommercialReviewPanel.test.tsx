import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { initialShellState, type ShellState } from '../shell/shellState'
import { UnorderedCommercialReviewPanel } from './UnorderedCommercialReviewPanel'
import { commercialFixture } from './unorderedCommercialFixtures.testSupport'
import { fetchCommercialCandidates, fetchCommercialPreview, recordCommercialReview } from './unorderedCommercialApi'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'
import { INCOMING_INVOICE_TEXT } from './incomingInvoiceText'
import { UNORDERED_COMMERCIAL_TEXT as T } from './unorderedCommercialText'
let shell: ShellState
const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({})), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./unorderedCommercialApi', async original => ({ ...await original<typeof import('./unorderedCommercialApi')>(),
  fetchCommercialCandidates: vi.fn(), fetchCommercialPreview: vi.fn(), recordCommercialReview: vi.fn() }))
const clients: QueryClient[] = []
const fixture = commercialFixture()
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } }); clients.push(client)
  const content = () => <QueryClientProvider client={client}><UnorderedCommercialReviewPanel company={fixture.binding.company}
    namespace="session-1" entry={1} invoice={fixture.binding.invoice} line={fixture.binding.line} disabled={false} onPendingChange={() => undefined} /></QueryClientProvider>
  const result = render(content()); return { ...result, refresh: () => result.rerender(content()) }
}
beforeEach(() => {
  vi.clearAllMocks(); resetAdjustmentAttemptsForTests()
  shell = { ...initialShellState, phase: 'idle', activeContext: { userId: 'reviewer', companyId: fixture.binding.company,
    scopeMode: 'single', capabilityGeneration: 'g1', capabilities: ['purchasing.unordered-commercial-review.decide'] } }
  vi.mocked(fetchCommercialCandidates).mockResolvedValue({ type: 'ok-single', data: { companyId: fixture.binding.company,
    invoiceId: fixture.binding.invoice.id, invoiceLineId: fixture.binding.line.id, invoiceVersion: fixture.binding.invoice.version,
    pageIndex: 0, hasNext: false, items: [fixture.preview] } })
  vi.mocked(fetchCommercialPreview).mockResolvedValue({ type: 'ok-single', data: fixture.preview })
  vi.mocked(recordCommercialReview).mockResolvedValue({ type: 'unknown', reason: 'network-error' })
})
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); resetAdjustmentAttemptsForTests() })
async function choose() { fireEvent.click(screen.getByRole('button', { name: T.open })); fireEvent.click(await screen.findByRole('button', { name: T.choose })); await screen.findByText(fixture.preview.invoice.officialNumber) }
describe('native commercial panel fences', () => {
  it('does not read candidates without the exact narrow capability', () => {
    shell = { ...shell, activeContext: { ...shell.activeContext!, capabilities: ['purchasing.invoices.detail'] } }
    mount(); expect(screen.queryByRole('button', { name: T.open })).toBeNull(); expect(fetchCommercialCandidates).not.toHaveBeenCalled()
  })
  it('requires a reason and freezes the actual review body/key through unknown retry', async () => {
    mount(); await choose(); fireEvent.click(screen.getByRole('button', { name: T.accept })); expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.invalid)
    expect(recordCommercialReview).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText(T.reason), { target: { value: ' Gerçek belge kontrol edildi. ' } })
    fireEvent.click(screen.getByRole('button', { name: T.accept })); await screen.findByText(T.unknown)
    const first = vi.mocked(recordCommercialReview).mock.calls[0]
    expect(first[2]).toMatchObject({ expectedInvoiceVersion: '9007199254740993', expectedAcceptanceVersion: '9007199254740997', decision: 1, reason: 'Gerçek belge kontrol edildi.' })
    fireEvent.click(screen.getByRole('button', { name: T.retry })); await waitFor(() => expect(recordCommercialReview).toHaveBeenCalledTimes(2))
    expect(vi.mocked(recordCommercialReview).mock.calls[1]).toEqual(first)
  })
  it('reads no receipts for a share that reads two ways and says how to write it', async () => {
    mount(); fireEvent.click(screen.getByRole('button', { name: T.open })); await screen.findByRole('button', { name: T.choose })
    const before = vi.mocked(fetchCommercialCandidates).mock.calls.length
    fireEvent.change(screen.getByLabelText(T.share), { target: { value: '12.500' } })
    expect((await screen.findByRole('alert')).textContent).toBe(INCOMING_INVOICE_TEXT.ambiguousNumber)
    expect(vi.mocked(fetchCommercialCandidates).mock.calls.length).toBe(before)
    fireEvent.change(screen.getByLabelText(T.share), { target: { value: '12,500' } })
    await waitFor(() => expect(vi.mocked(fetchCommercialCandidates).mock.lastCall?.[0]).toMatchObject({ matchedQuantity: '12.5' }))
    expect(screen.getByLabelText(T.share)).toHaveProperty('value', '12,500')
  })
  it('refuses native maker action without adding another approval stage', async () => {
    shell = { ...shell, activeContext: { ...shell.activeContext!, userId: fixture.preview.receipt.physicalPreparedBy } }
    mount(); await choose(); expect(await screen.findByText(T.maker)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.accept })).toBeNull(); expect(recordCommercialReview).not.toHaveBeenCalled()
  })
  it('does not project a late candidate response after company access changes', async () => {
    let settle!: (value: Awaited<ReturnType<typeof fetchCommercialCandidates>>) => void
    vi.mocked(fetchCommercialCandidates).mockImplementation(() => new Promise(resolve => { settle = resolve }))
    const view = mount(); fireEvent.click(screen.getByRole('button', { name: T.open })); await waitFor(() => expect(fetchCommercialCandidates).toHaveBeenCalledTimes(1))
    shell = { ...shell, activeContext: { ...shell.activeContext!, companyId: fixture.preview.receipt.acceptanceId } }; view.refresh()
    settle({ type: 'ok-single', data: { companyId: fixture.binding.company, invoiceId: fixture.binding.invoice.id,
      invoiceLineId: fixture.binding.line.id, invoiceVersion: fixture.binding.invoice.version, pageIndex: 0, hasNext: false, items: [fixture.preview] } })
    await waitFor(() => expect(screen.queryByRole('button', { name: T.choose })).toBeNull())
    expect(recordCommercialReview).not.toHaveBeenCalled()
  })
})
