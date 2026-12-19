import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../shell/shellState'
import { fetchPrintJob, fetchPrintJobs, sendPrintCommand } from './printApi'
import { clearPrintAttempts } from './printAttempt'
import { PRINT_CAPABILITY, type PrintJob } from './printContract'
import { PrintQueuePage } from './PrintQueuePage'
import { PRINT_TEXT as T } from './printText'

// SENTETIK data. Written in the belge-yazdirma slice; NOT RUN there (node_modules absent; nothing installed).
const company = '58000000-0000-4000-8000-000000000001'
let currentShell: ShellState
vi.mock('../shell/shellContext', () => ({ useShellState: () => currentShell }))
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ actorId: 'SENTETIK-clerk' })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
vi.mock('./printApi', () => ({ fetchPrintJobs: vi.fn(), fetchPrintJob: vi.fn(), sendPrintCommand: vi.fn() }))
vi.mock('../documents/api', () => ({ DOCUMENTS_API_BASE: '/api/v1' }))
const clients: QueryClient[] = []

const base: PrintJob = {
  id: '58000000-0000-4000-8000-0000000000a1', companyId: company, status: 'Queued', origin: 'Automatic',
  trigger: 'finance.receipt.submitted-for-approval', sourceKind: 'finance.manual-bank-payment',
  sourceId: '58000000-0000-4000-8000-0000000000b1', documentId: '58000000-0000-4000-8000-0000000000c1', documentVersion: '4',
  printerKey: 'muhasebe', attemptCount: 0, dispatchPending: false, failureCode: null, reprintOfJobId: null, reprintReason: null,
  requestedBy: 'SENTETIK-maker', queuedAtUtc: '2026-12-20T09:00:00Z', sentAtUtc: null, printedAtUtc: null, failedAtUtc: null, cancelledAtUtc: null, version: '1',
}
const failed: PrintJob = { ...base, status: 'Failed', attemptCount: 1, failureCode: 'printer_unavailable', failedAtUtc: '2026-12-20T09:00:01Z', version: '3' }
const sent: PrintJob = { ...base, status: 'Sent', attemptCount: 1, sentAtUtc: '2026-12-20T09:00:01Z', version: '3' }

function shell(capabilities: string[]): ShellState {
  return { ...initialShellState, phase: 'idle', committedContextRevision: 1, sessionEpoch: 1, activeContext: {
    userId: 'SENTETIK-clerk', companyId: company, scopeMode: 'single', capabilityGeneration: 'g1', capabilities } }
}
function page(items: PrintJob[]) {
  return { type: 'ok-single' as const, data: { companyId: company, items, nextCursor: null } }
}
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  return render(<QueryClientProvider client={client}><PrintQueuePage /></QueryClientProvider>)
}

beforeEach(() => {
  vi.clearAllMocks()
  clearPrintAttempts()
  currentShell = shell(Object.values(PRINT_CAPABILITY))
  vi.mocked(fetchPrintJobs).mockResolvedValue(page([base]))
  vi.mocked(fetchPrintJob).mockResolvedValue({ type: 'ok-single', data: { job: base, history: [] } })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

describe('AG-112 print queue', () => {
  it('shows queued, sent and failed as different texts and never as printed', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([base, { ...sent, id: '58000000-0000-4000-8000-0000000000a2' },
      { ...failed, id: '58000000-0000-4000-8000-0000000000a3' }]))
    mount()
    const table = within(await screen.findByRole('table', { name: T.caption }))
    expect(table.getByText(T.status.Queued)).toBeTruthy()
    expect(table.getByText(T.status.Sent)).toBeTruthy()
    expect(table.getByText(T.failure.printer_unavailable, { exact: false })).toBeTruthy()
    expect(table.queryByText(T.status.Printed)).toBeNull()
    expect(screen.getByRole('table', { name: T.caption }).querySelectorAll('[data-status="Failed"]')).toHaveLength(1)
  })
  it('is forbidden without the read capability and asks nothing', () => {
    currentShell = shell([PRINT_CAPABILITY.retry])
    mount()
    expect(screen.getByRole('alert').getAttribute('data-state')).toBe('forbidden')
    expect(fetchPrintJobs).not.toHaveBeenCalled()
  })
  it('tells empty apart from filtered-empty', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([]))
    mount()
    await waitFor(() => expect(screen.getByRole('alert').getAttribute('data-state')).toBe('empty-no-data'))
    fireEvent.change(screen.getByLabelText(T.filter), { target: { value: 'Failed' } })
    await waitFor(() => expect(screen.getByRole('alert').getAttribute('data-state')).toBe('empty-filtered'))
  })
  it.each([
    [401, 'unauthenticated'], [403, 'forbidden'], [503, 'service-unavailable'],
  ] as const)('maps a %s read to its own state and reports the authority answer', async (status, state) => {
    vi.mocked(fetchPrintJobs).mockResolvedValue({ type: 'http', status })
    mount()
    await waitFor(() => expect(screen.getByRole('alert').getAttribute('data-state')).toBe(state))
    expect(security.report).toHaveBeenCalledWith(status, expect.anything())
  })
  it('shows a malformed answer as malformed with a retry', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue({ type: 'malformed' })
    mount()
    await waitFor(() => expect(screen.getByRole('alert').getAttribute('data-state')).toBe('malformed-response'))
    expect(screen.getByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
  })
  it('offers retry only on a failed job and only with the retry capability', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([failed]))
    currentShell = shell([PRINT_CAPABILITY.read])
    const view = mount()
    await screen.findByRole('table', { name: T.caption })
    expect(screen.queryByRole('button', { name: T.retry })).toBeNull()
    view.unmount()
    currentShell = shell([PRINT_CAPABILITY.read, PRINT_CAPABILITY.retry])
    mount()
    expect(await screen.findByRole('button', { name: T.retry })).toBeTruthy()
  })
  it('keeps the same idempotency key when a retry outcome is unknown', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([failed]))
    vi.mocked(sendPrintCommand).mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'applied', result: { outcome: 'Succeeded', job: { ...failed, status: 'Queued', failureCode: null,
        failedAtUtc: null, version: '4' }, isReplay: true, originalCorrelationId: 'c-1', code: null } })
    mount()
    fireEvent.click(await screen.findByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: T.sameKeyRetry }))
    expect(await screen.findByText(T.replayed)).toBeTruthy()
    const [first, second] = vi.mocked(sendPrintCommand).mock.calls
    expect(first[1]).toBe(second[1])
    expect(first[2]).toEqual({ kind: 'retry', jobId: failed.id, expectedVersion: '3' })
  })
  it('requires a reason before a reprint is sent and sends it with the job version', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([sent]))
    vi.mocked(sendPrintCommand).mockResolvedValue({ type: 'refused', status: 403, code: null })
    mount()
    fireEvent.click(await screen.findByRole('button', { name: T.reprint }))
    fireEvent.click(screen.getAllByRole('button', { name: T.reprint })[1])
    expect(await screen.findByText(T.reprintReasonInvalid)).toBeTruthy()
    expect(sendPrintCommand).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText(T.reprintReason), { target: { value: 'Kâğıt sıkıştı' } })
    fireEvent.click(screen.getAllByRole('button', { name: T.reprint })[1])
    await waitFor(() => expect(sendPrintCommand).toHaveBeenCalledWith(company, expect.any(String),
      { kind: 'reprint', jobId: sent.id, expectedVersion: '3', reason: 'Kâğıt sıkıştı' }))
    await waitFor(() => expect(screen.getAllByRole('alert').some((block) => block.getAttribute('data-state') === 'forbidden')).toBe(true))
  })
  it('confirms printed only for a sent job', async () => {
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([base]))
    const view = mount()
    await screen.findByRole('table', { name: T.caption })
    expect(screen.queryByRole('button', { name: T.confirmPrinted })).toBeNull()
    view.unmount()
    vi.mocked(fetchPrintJobs).mockResolvedValue(page([sent]))
    vi.mocked(sendPrintCommand).mockResolvedValue({ type: 'refused', status: 409, code: 'version_conflict' })
    mount()
    fireEvent.click(await screen.findByRole('button', { name: T.confirmPrinted }))
    expect(await screen.findByText(T.refused.version_conflict)).toBeTruthy()
    expect(vi.mocked(sendPrintCommand).mock.calls[0][2]).toEqual({ kind: 'physical-outcome', jobId: sent.id, expectedVersion: '3', printed: true })
  })
})
