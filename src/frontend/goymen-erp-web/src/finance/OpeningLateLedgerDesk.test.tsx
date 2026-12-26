import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { decodeOpeningLateLedgerQueue } from './OpeningLateLedgerContract'
import { OpeningLateLedgerDesk } from './OpeningLateLedgerDesk'
import { OPENING_LATE_LEDGER_TEXT as T } from './OpeningLateLedgerText'

// Synthetic consumer tests (FNS-D310), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0 }),
}))

const COMPANY = '11111111-2222-4333-8444-555555555555'
const BATCH = '9d1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d'
const OTHER = '9d1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5e'
const SHA = 'b'.repeat(64)
const PATH = '/api/v1/finance/opening-late-ledger-days'
const batch = (overrides: Record<string, unknown> = {}) => ({
  batchKind: 'openItems', batchId: BATCH, fileName: 'SENTETIK-alacak.csv', lineCount: 5, waitingLines: 2, openProposals: 0,
  submittedBy: 'SENTETIK-hazirlayan', submittedAtUtc: '2027-01-09T08:00:00+00:00', approvedAtUtc: '2027-01-09T21:30:00+00:00', ...overrides,
})
const queue = (items: readonly unknown[], total = items.length) => ({ items, total })
const view = {
  batchKind: 'openItems', batchId: BATCH, batchVersion: 4, contentSha256: SHA, items: [], deadlineState: 'Open', lastDay: '2027-01-15',
  waitingLines: [{ lineNumber: 2, documentNumber: 'SNT-2', partyCode: 'CAR-000971', partyName: 'SENTETIK KAPSAM', amount: '10',
    currencyCode: 'TRY', reasonCode: 'opening_ledger_decision_required' }], waitingTotal: 1,
}
const proposal = {
  id: OTHER, batchKind: 'openItems', batchId: BATCH, sequence: 1, ledgerOn: '2027-01-05', reason: 'SENTETIK', notInOpening: true,
  status: 'Proposed', proposedBy: 'SENTETIK-ben', proposedAtUtc: '2027-01-10T08:00:00+00:00', decidedBy: null, decidedAtUtc: null,
  decisionReason: null, version: 1, appliedLastDay: '2027-01-15', appliedLastDayVersion: 7, lineNumber: 2, contentSha256: SHA, batchVersion: 4,
}
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

let clients: QueryClient[] = []
function serve(lists: Array<() => Response>) {
  const urls: string[] = []
  let read = 0
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    urls.push(`${init.method ?? 'GET'} ${url}`)
    if (url === `${PATH}/waiting-batches`) return lists[Math.min(read++, lists.length - 1)]()
    return json(init.method === 'POST' ? proposal : view)
  }))
  return urls
}
function renderDesk(canPropose = true) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  return render(<QueryClientProvider client={client}>
    <OpeningLateLedgerDesk binding={{ sessionBinding: 'SENTETIK-oturum', actorId: 'SENTETIK-ben', companyId: COMPANY }}
      namespace="SENTETIK-ns" canPropose={canPropose} canDecide={false} />
  </QueryClientProvider>)
}
const stateOf = (kind: string) => document.querySelector(`[data-state="${kind}"]`)

beforeEach(() => { boundary.report.mockClear(); sessionStorage.clear() })
afterEach(() => {
  cleanup()
  clients.forEach((client) => client.clear())
  clients = []
  vi.unstubAllGlobals()
})

describe('bekleyen açılış dosyaları', () => {
  it('decodes the list and refuses missing, extra, mistyped and contradictory fields', () => {
    expect(decodeOpeningLateLedgerQueue(queue([batch(), batch({ batchId: OTHER, batchKind: 'instruments' })]))).not.toBeNull()
    expect(decodeOpeningLateLedgerQueue(queue([]))).toEqual({ items: [], total: 0 })
    const { fileName: _omitted, ...missing } = batch()
    for (const bad of [null, [], { items: [] }, { ...queue([]), extra: 1 }, queue([batch()], 2), queue([missing]), queue([batch({ extra: 1 })]),
      queue([batch({ waitingLines: 0 })]), queue([batch({ waitingLines: 6 })]), queue([batch({ openProposals: 3 })]),
      queue([batch({ batchKind: 'credit' })]), queue([batch({ approvedAtUtc: '2027-01-09' })]), queue([batch(), batch()])])
      expect(decodeOpeningLateLedgerQueue(bad)).toBeNull()
  })

  it('opens the chosen file and reads the list again after a proposal', async () => {
    const urls = serve([() => json(queue([batch()])), () => json(queue([batch({ openProposals: 1 })]))])
    renderDesk()
    const row = (await screen.findByRole('rowheader', { name: 'SENTETIK-alacak.csv' })).closest('tr')!
    expect(within(row).getByText('2 / 5')).toBeTruthy()
    // 21:30 UTC is already the next day in Istanbul.
    expect(row.textContent).toContain('10.01.2027 00:30')
    await userEvent.click(within(row).getByRole('button', { name: T.openBatch('SENTETIK-alacak.csv') }))
    await userEvent.click(await screen.findByLabelText(T.selectLine(2)))
    fireEvent.change(screen.getByLabelText(T.ledgerOnLabel), { target: { value: '2027-01-05' } })
    await userEvent.type(screen.getByLabelText(T.reasonLabel), 'SENTETIK')
    await userEvent.click(screen.getByLabelText(T.statementLabel))
    await userEvent.click(screen.getByRole('button', { name: T.proposeAction }))
    await waitFor(() => expect(urls.filter((url) => url === `GET ${PATH}/waiting-batches`)).toHaveLength(2))
    expect(urls.filter((url) => url.startsWith('POST'))).toEqual([`POST ${PATH}`])
  })

  it('says how many files are not shown, and that none waits', async () => {
    const many = Array.from({ length: 50 }, (_, index) => batch({ batchId: `9d1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c${(index + 16).toString(16)}` }))
    serve([() => json(queue(many, 61))])
    renderDesk()
    expect(await screen.findByText(T.batchesMore(50, 61))).toBeTruthy()
    cleanup()
    serve([() => json(queue([]))])
    renderDesk()
    expect(await screen.findByText(T.batchesEmpty)).toBeTruthy()
  })

  it.each([[401, 'unauthenticated'], [403, 'forbidden'], [503, 'service-unavailable']] as const)('shows %s as its own state', async (status, kind) => {
    serve([() => json({}, status)])
    renderDesk()
    await waitFor(() => expect(stateOf(kind)).not.toBeNull())
    expect(boundary.report).toHaveBeenCalledTimes(status === 503 ? 0 : 1)
  })

  it('shows an unreadable answer as unreadable and asks nothing without the propose permission', async () => {
    serve([() => json(queue([batch({ waitingLines: 9 })]))])
    renderDesk()
    await waitFor(() => expect(stateOf('malformed-response')).not.toBeNull())
    cleanup()
    const urls = serve([() => json(queue([batch()]))])
    renderDesk(false)
    expect(urls).toEqual([])
  })
})
