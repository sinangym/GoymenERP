import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { ReconciliationPage } from './ReconciliationPage'
import { RECONCILIATION_TEXT as T } from './reconciliationText'
import { clearPendingControlAccountCommands } from './pendingReconciliationCommands'
import {
  approvedControlAccount,
  controlAccount,
  lateAcceptance,
  partyLine,
  reconciliationReport,
  RECON_ACTOR,
  RECON_COMPANY,
  RECON_HASH,
  RECON_MAKER,
  RECON_ROW,
  stockLine,
} from './reconciliationTesting'

const shell = vi.hoisted(() => ({
  state: {
    routeEntryGeneration: 1,
    sessionEpoch: 3,
    activeContext: { companyId: '', userId: '', scopeMode: 'single' } as { companyId: string | null; userId: string; scopeMode: string },
  },
  report: vi.fn(),
  saved: vi.fn(),
}))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell.state }))
vi.mock('../shell/shellState', () => ({
  contextKey: (state: typeof shell.state) => state.activeContext?.companyId ?? null,
  contextKeyString: (key: string) => key,
}))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK-snapshot', report: shell.report }) }))
vi.mock('../sales/orderPdf', async (original) => ({ ...(await original<typeof import('../sales/orderPdf')>()), saveOrderPdf: shell.saved }))

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
const problem = (status: number, code?: string) => json(code === undefined ? { status } : { status, code }, status)

interface Call { readonly url: string; readonly init?: RequestInit }
function install(respond: (url: string, init?: RequestInit) => Response | Promise<Response>): Call[] {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    calls.push({ url, init })
    return respond(url, init)
  }))
  return calls
}
const header = (call: Call, name: string) => (call.init?.headers as Record<string, string>)[name]

function mount(canManage = false, canApprove = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><ReconciliationPage canManage={canManage} canApprove={canApprove} /></QueryClientProvider>)
}
async function runReport(date = '2026-11-30') {
  fireEvent.change(screen.getByLabelText(T.asOf), { target: { value: date } })
  fireEvent.click(screen.getByRole('button', { name: T.run }))
}
const openMappings = () => fireEvent.click(screen.getByRole('button', { name: T.mappingTab }))

beforeEach(() => {
  shell.state.activeContext = { companyId: RECON_COMPANY, userId: RECON_ACTOR, scopeMode: 'single' }
  Object.defineProperty(navigator, 'onLine', { value: true, configurable: true })
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  shell.report.mockReset()
  shell.saved.mockReset()
  clearPendingControlAccountCommands()
})

describe('Mutabakat — fark raporu (SENTETIK)', () => {
  it('asks for a date first and refuses an invalid one without calling the server', async () => {
    const calls = install(() => json(reconciliationReport()))
    mount()
    expect(screen.getByText(T.pickDate)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: T.run }))
    expect(screen.getByText(T.invalidDate)).toBeTruthy()
    expect(calls).toHaveLength(0)
  })

  it('shows the server figures, status as text, the reason, the stock parts, the current-value warning and the hash', async () => {
    const unavailable = partyLine({ subledgerKind: 'Bank', scopeId: 'e0422000-0000-4000-8000-0000000000b1', status: 'Unavailable',
      subledger: null, difference: null, unavailableReason: 'subledger_read_denied' })
    const calls = install(() => json(reconciliationReport([partyLine(), unavailable, stockLine()])))
    mount()
    await runReport()
    const table = await screen.findByRole('table', { name: new RegExp(T.tableCaption) })
    expect(calls[0].url).toContain('/accounting/reconciliation?asOf=2026-11-30')
    expect(header(calls[0], 'X-Company-Id')).toBe(RECON_COMPANY)
    const rows = within(table).getAllByRole('row')
    // The server's 1440 − 1410 = 30 is shown as written, never recomputed.
    expect(within(rows[1]).getByText('1.440')).toBeTruthy()
    expect(within(rows[1]).getByText('1.410')).toBeTruthy()
    expect(within(rows[1]).getByText('30')).toBeTruthy()
    expect(within(rows[1]).getByText('Fark var')).toBeTruthy()
    expect(within(rows[2]).getByText('Okunamadı')).toBeTruthy()
    expect(within(rows[2]).getByText('Alt defteri görme yetkiniz yok.')).toBeTruthy()
    expect(within(rows[3]).getByText('Güncel değer')).toBeTruthy()
    expect(screen.getAllByRole('columnheader').every((cell) => cell.getAttribute('scope') === 'col')).toBe(true)
    const stock = screen.getByRole('table', { name: new RegExp(T.stockCaption) })
    expect(within(stock).getByText('1.000,004')).toBeTruthy()
    expect(within(stock).getByText('Dışarıda')).toBeTruthy()
    expect(within(stock).getByText('40,5')).toBeTruthy()
    expect(screen.getByRole('note').textContent).toContain('2026-12-20T09:30:00+00:00')
    expect(screen.getByText(RECON_HASH)).toBeTruthy()
    expect(screen.getByText(T.summary(1, 1, 1))).toBeTruthy()
  })

  it('shows the server late-acceptance note on the party line without changing its difference', async () => {
    install(() => json(reconciliationReport([partyLine({ lateAcceptance: lateAcceptance({ itemCount: 2, amount: '1250.5' }) })])))
    mount()
    await runReport()
    const note = await screen.findByRole('note')
    expect(note.textContent).toContain(T.lateAcceptance('2026-11-30', 2, '1.250,5'))
    const table = screen.getByRole('table', { name: new RegExp(T.tableCaption) })
    expect(within(within(table).getAllByRole('row')[1]).getByText('30')).toBeTruthy()
  })

  it('shows an empty report as no data, not as an error', async () => {
    install(() => json(reconciliationReport([])))
    mount()
    await runReport()
    expect(await screen.findByText(T.emptyReport)).toBeTruthy()
  })

  it.each([
    [401, 'unauthenticated'],
    [403, 'forbidden'],
  ] as const)('reports %s to the auth boundary', async (status, kind) => {
    install(() => problem(status))
    mount()
    await runReport()
    await waitFor(() => expect(document.querySelector(`[data-state="${kind}"]`)).not.toBeNull())
    expect(shell.report).toHaveBeenCalledWith(status, 'SENTETIK-snapshot')
  })

  it('offers a retry on 503 and reads again', async () => {
    let first = true
    const calls = install(() => {
      if (first) {
        first = false
        return problem(503)
      }
      return json(reconciliationReport())
    })
    mount()
    await runReport()
    await waitFor(() => expect(document.querySelector('[data-state="service-unavailable"]')).not.toBeNull())
    fireEvent.click(within(document.querySelector('[data-state="service-unavailable"]') as HTMLElement).getByRole('button'))
    expect(await screen.findByRole('table', { name: new RegExp(T.tableCaption) })).toBeTruthy()
    expect(calls).toHaveLength(2)
  })

  it('treats a foreign company or another date as malformed', async () => {
    install(() => json(reconciliationReport(undefined, { asOf: '2026-11-29' })))
    mount()
    await runReport()
    await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
  })

  it('shows the offline state when the network is down', async () => {
    Object.defineProperty(navigator, 'onLine', { value: false, configurable: true })
    install(() => { throw new TypeError('SENTETIK offline') })
    mount()
    await runReport()
    await waitFor(() => expect(document.querySelector('[data-state="offline"]')).not.toBeNull())
  })

  it('downloads the server file of the same date and reports a refused one', async () => {
    let refuse = false
    const calls = install((url) => {
      if (url.includes('/export')) {
        return refuse ? problem(403) : new Response('SENTETIK', { status: 200, headers: { 'Content-Type': 'text/csv',
          'Content-Disposition': "attachment; filename=mutabakat-2026-11-30.csv; filename*=UTF-8''mutabakat-2026-11-30.csv" } })
      }
      return json(reconciliationReport())
    })
    mount()
    await runReport()
    fireEvent.click(await screen.findByRole('button', { name: T.downloadCsv }))
    expect(await screen.findByText(T.downloaded('mutabakat-2026-11-30.csv'))).toBeTruthy()
    const exportCall = calls.find((call) => call.url.includes('/export'))!
    expect(exportCall.url).toContain('/accounting/reconciliation/export?asOf=2026-11-30&format=csv')
    expect(shell.saved).toHaveBeenCalledTimes(1)
    refuse = true
    fireEvent.click(screen.getByRole('button', { name: T.downloadXlsx }))
    expect(await screen.findByText(T.downloadFailed)).toBeTruthy()
    expect(shell.report).toHaveBeenCalledWith(403, 'SENTETIK-snapshot')
  })

  it('needs one company context', () => {
    shell.state.activeContext = { companyId: null, userId: RECON_ACTOR, scopeMode: 'single' }
    install(() => json(reconciliationReport()))
    mount()
    expect(document.querySelector('[data-state="no-authorized-company"]')).not.toBeNull()
  })
})

describe('Mutabakat — kontrol hesapları (SENTETIK)', () => {
  it('loads, then shows an empty list as no data', async () => {
    install(() => json({ items: [] }))
    mount()
    openMappings()
    expect(document.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    expect(await screen.findByText(T.emptyMappings)).toBeTruthy()
  })

  it('hides every writer action without the controls', async () => {
    install(() => json({ items: [controlAccount()] }))
    mount(false, false)
    openMappings()
    await screen.findByRole('table', { name: T.mappingCaption })
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(screen.queryByRole('button', { name: T.create })).toBeNull()
    expect(screen.getByText(T.pendingActivate)).toBeTruthy()
  })

  it('does not offer one\'s own request for approval, but lets the preparer withdraw it', async () => {
    shell.state.activeContext = { companyId: RECON_COMPANY, userId: RECON_MAKER, scopeMode: 'single' }
    install(() => json({ items: [controlAccount()] }))
    mount(true, true)
    openMappings()
    expect(await screen.findByText(T.ownRequest)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(screen.getByRole('button', { name: T.withdraw })).toBeTruthy()
  })

  it('approves another person\'s request with a key and the row version, and shows the result', async () => {
    let approved = false
    const calls = install((_url, init) => {
      if (init?.method === 'POST') {
        approved = true
        return json(approvedControlAccount())
      }
      return json({ items: [approved ? approvedControlAccount() : controlAccount()] })
    })
    mount(false, true)
    openMappings()
    fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.applied)).toBeTruthy()
    const post = calls.find((call) => call.init?.method === 'POST')!
    expect(post.url).toContain(`/accounting/subledger-control-accounts/${RECON_ROW}/approval`)
    expect(JSON.parse(post.init!.body as string)).toEqual({ expectedVersion: '1' })
    expect(header(post, 'Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('shows the server\'s self-approval refusal (403) instead of deciding it on the screen', async () => {
    install((_url, init) => (init?.method === 'POST' ? problem(403) : json({ items: [controlAccount()] })))
    mount(false, true)
    openMappings()
    fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(new RegExp('hazırlayan onaylayamaz'))).toBeTruthy()
    expect(shell.report).toHaveBeenCalledWith(403, 'SENTETIK-snapshot')
  })

  it('explains a 409 by its code', async () => {
    install((_url, init) => (init?.method === 'POST' ? problem(409, 'accounting_subledger_control_account_no_pending_change')
      : json({ items: [controlAccount()] })))
    mount(false, true)
    openMappings()
    fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(/Onaylanacak bekleyen istek yok/)).toBeTruthy()
  })

  it('freezes an unknown outcome and re-sends the SAME key and body, even after a remount', async () => {
    const posts: Call[] = []
    let answer: 'fail' | 'ok' = 'fail'
    const calls = install((_url, init) => {
      if (init?.method === 'POST') {
        posts.push({ url: _url, init })
        return answer === 'fail' ? problem(503) : json(approvedControlAccount())
      }
      return json({ items: [controlAccount()] })
    })
    const first = mount(false, true)
    openMappings()
    fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.approve }) as HTMLButtonElement).disabled).toBe(true)
    first.unmount()
    mount(false, true)
    openMappings()
    answer = 'ok'
    fireEvent.click(await screen.findByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.applied)).toBeTruthy()
    expect(posts).toHaveLength(2)
    expect(header(posts[1], 'Idempotency-Key')).toBe(header(posts[0], 'Idempotency-Key'))
    expect(posts[1].init!.body).toBe(posts[0].init!.body)
    expect(calls.length).toBeGreaterThan(posts.length)
  })

  it('treats a replay without its original correlation as unknown, and a proper replay as applied', async () => {
    let headers: Record<string, string> = { 'Idempotency-Replayed': 'true' }
    install((_url, init) => (init?.method === 'POST' ? json(approvedControlAccount(), 200, headers) : json({ items: [controlAccount()] })))
    mount(false, true)
    openMappings()
    fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    headers = { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-corr' }
    fireEvent.click(screen.getByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.replayed)).toBeTruthy()
  })

  it('treats an answer for another row as unknown', async () => {
    install((_url, init) => (init?.method === 'POST'
      ? json(approvedControlAccount({ id: 'e0422000-0000-4000-8000-0000000000c9' })) : json({ items: [controlAccount()] })))
    mount(false, true)
    openMappings()
    fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
  })

  it('prepares a bank row only with its bank account and sends nulls for the rest', async () => {
    const calls = install((_url, init) => (init?.method === 'POST'
      ? json(controlAccount({ subledgerKind: 'Bank', scopeId: 'e0422000-0000-4000-8000-0000000000b1', requestedByUserId: RECON_ACTOR,
        createdByUserId: RECON_ACTOR, updatedByUserId: RECON_ACTOR }), 201)
      : json({ items: [] })))
    mount(true, false)
    openMappings()
    await screen.findByText(T.emptyMappings)
    fireEvent.change(screen.getByLabelText(T.accountId), { target: { value: 'e0422000-0000-4000-8000-000000000120' } })
    fireEvent.change(screen.getByLabelText(T.subledgerKind), { target: { value: 'Bank' } })
    fireEvent.click(screen.getByRole('button', { name: T.create }))
    expect(screen.getByText(T.invalidCreate)).toBeTruthy()
    expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(0)
    fireEvent.change(screen.getByLabelText(T.scopeId), { target: { value: 'e0422000-0000-4000-8000-0000000000b1' } })
    fireEvent.click(screen.getByRole('button', { name: T.create }))
    expect(await screen.findByText(T.applied)).toBeTruthy()
    const post = calls.find((call) => call.init?.method === 'POST')!
    expect(JSON.parse(post.init!.body as string)).toEqual({ accountId: 'e0422000-0000-4000-8000-000000000120', subledgerKind: 'Bank',
      scopeId: 'e0422000-0000-4000-8000-0000000000b1', currencyId: null })
  })
})
