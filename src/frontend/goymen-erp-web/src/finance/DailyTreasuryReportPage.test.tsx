import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CA_COMPANY, CA_CURRENCY, CA_OTHER_COMPANY, CA_OTHER_CURRENCY, candidates, jsonResponse } from './cashAccountFixtures'
import { DailyTreasuryReportPage, type DailyTreasuryReportPageProps } from './DailyTreasuryReportPage'
import { DR_BANK, DR_CASH, DR_DAY, DR_USD_BANK, reportAccount, reportBody, total } from './dailyTreasuryReportFixtures'
import { DAILY_TREASURY_REPORT_TEXT as T } from './dailyTreasuryReportText'

// Synthetic consumer tests, NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
const shell = vi.hoisted(() => ({
  state: {
    activeContext: null as null | { scopeMode: string; companyId: string | null; userId: string },
    routeEntryGeneration: 0,
    sessionBinding: null as string | null,
  },
}))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => shell.state,
}))
vi.mock('../shell/shellState', async (original) => ({
  ...await original<typeof import('../shell/shellState')>(),
  contextKey: (state: typeof shell.state) => state.activeContext === null
    ? null : [state.activeContext.userId, state.activeContext.scopeMode, state.activeContext.companyId ?? 'group', 'g', '0'],
}))

const NONE: DailyTreasuryReportPageProps = { canReadCurrencyCandidates: false }
const REPORT_RE = /\/finance\/daily-treasury-report(?:\?businessDate=([0-9-]+))?$/

interface Call { readonly url: string; readonly company: string | undefined }
type Answer = (call: Call) => Response | Promise<Response>

/** The server's answer: the asked day, or the server's day when none was asked. */
function sameDay(call: Call, overrides: Record<string, unknown> = {}) {
  return jsonResponse(reportBody({ businessDate: REPORT_RE.exec(call.url)?.[1] ?? DR_DAY, ...overrides }))
}

function serve(answers: { report?: Answer; currencies?: Answer } = {}) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const headers = (init.headers ?? {}) as Record<string, string>
    const call: Call = { url, company: headers['X-Company-Id'] }
    calls.push(call)
    if (REPORT_RE.test(url)) return (answers.report ?? ((c: Call) => sameDay(c)))(call)
    if (url.endsWith('/currency-candidates')) return (answers.currencies ?? (() => jsonResponse(candidates())))(call)
    return new Response(null, { status: 599 })
  }))
  return calls
}

const reportReads = (calls: readonly Call[]) => calls.filter((call) => REPORT_RE.test(call.url))

function signIn(companyId: string | null = CA_COMPANY) {
  shell.state = {
    activeContext: { scopeMode: companyId === null ? 'group' : 'single', companyId, userId: 'actor-a' },
    routeEntryGeneration: 0,
    sessionBinding: 'sentetik-oturum',
  }
}

function renderPage(props: DailyTreasuryReportPageProps = NONE) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}>
    <MemoryRouter><DailyTreasuryReportPage {...props} /></MemoryRouter>
  </QueryClientProvider>)
}

const root = () => screen.getByTestId('finance-daily-treasury-report')
const ready = async () => {
  await waitFor(() => expect(root().querySelector('[data-report-state="ready"]')).not.toBeNull())
  return root().querySelector('[data-report-state="ready"]') as HTMLElement
}
const accountOf = (id: string) => root().querySelector(`[data-account="${id}"]`) as HTMLElement
const figure = (scope: HTMLElement, name: string) => scope.querySelector(`[data-figure="${name}"]`)?.textContent
const stateOf = async (kind: string) => {
  await waitFor(() => expect(root().querySelector(`[data-state="${kind}"]`)).not.toBeNull())
  return root().querySelector(`[data-state="${kind}"]`) as HTMLElement
}

beforeEach(() => {
  boundary.capture.mockClear()
  boundary.report.mockClear()
  signIn()
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('DailyTreasuryReportPage', () => {
  it('asks for the server business day first and shows that day in the picker', async () => {
    const calls = serve({ report: (call) => sameDay(call, { businessDate: '2026-12-15' }) })
    renderPage()
    expect(root().querySelector('[data-state="initial-loading"]')).not.toBeNull()
    const shown = await ready()
    expect(shown.getAttribute('data-business-date')).toBe('2026-12-15')
    expect((screen.getByTestId('daily-treasury-report-date') as HTMLInputElement).value).toBe('2026-12-15')
    expect(reportReads(calls).map((call) => call.url.replace(/^.*\/finance/, ''))).toEqual(['/daily-treasury-report'])
    expect(reportReads(calls).every((call) => call.company === CA_COMPANY)).toBe(true)
    expect(shown.textContent).toContain(T.serverDay)
  })

  it('shows each account, its movements and the totals as the server states them, grouped by kind and currency', async () => {
    serve()
    renderPage()
    await ready()
    const bank = accountOf(DR_BANK)
    expect([figure(bank, 'opening'), figure(bank, 'incoming'), figure(bank, 'outgoing'), figure(bank, 'closing')])
      .toEqual(['950,00', '0', '200,25', '749,75'])
    const cash = accountOf(DR_CASH)
    expect(figure(cash, 'closing')).toBe('625,75')
    const rows = within(cash).getAllByRole('row').filter((row) => row.hasAttribute('data-source'))
    expect(rows.map((row) => row.getAttribute('data-source'))).toEqual(['Receipt', 'TransferIn'])
    expect(rows[0].textContent).toContain('SENTETIK-KT-0001')
    expect(rows[0].textContent).toContain('SENTETIK-C1 — SENTETIK Müşteri A.Ş. · SENTETIK tahsilat')
    expect(rows[0].textContent).toContain(T.source.Receipt)
    expect(rows[0].textContent).toContain(T.direction.Incoming)
    expect(rows[0].textContent).toContain('125,50')
    expect(within(accountOf(DR_USD_BANK)).getByText(T.noMovements)).toBeTruthy()

    // Bank TRY and bank USD are separate groups with their own totals; cash is its own kind.
    const banks = screen.getByTestId('daily-treasury-report-bank')
    expect([...banks.querySelectorAll('section[data-currency]')].map((group) => group.getAttribute('data-currency')))
      .toEqual([CA_CURRENCY, CA_OTHER_CURRENCY])
    expect(screen.getByTestId('daily-treasury-report-cash').contains(accountOf(DR_CASH))).toBe(true)
    // Company totals: one row per currency, the server's figures; never a line across currencies.
    const company = screen.getByTestId('daily-treasury-report-company-totals')
    const totals = [...company.querySelectorAll('tbody tr')]
    expect(totals.map((row) => row.getAttribute('data-currency'))).toEqual([CA_CURRENCY, CA_OTHER_CURRENCY])
    expect(figure(totals[0] as HTMLElement, 'closing')).toBe('1.375,50')
    expect(figure(totals[1] as HTMLElement, 'closing')).toBe('-10')
    expect(within(company).getByText(T.currencyUnnamed(CA_CURRENCY))).toBeTruthy()
  })

  it('names a currency only from the candidates a proposer may read', async () => {
    const calls = serve()
    renderPage({ canReadCurrencyCandidates: true })
    await ready()
    await waitFor(() => expect(within(screen.getByTestId('daily-treasury-report-company-totals')).getByText('TRY')).toBeTruthy())
    expect(calls.some((call) => call.url.endsWith('/currency-candidates'))).toBe(true)
  })

  it('reads the chosen day exactly and goes back to the server day when the day is cleared', async () => {
    const calls = serve({ report: (call) => sameDay(call, REPORT_RE.exec(call.url)?.[1] === undefined
      ? { businessDate: '2026-12-15' } : {}) })
    renderPage()
    await ready()
    const input = screen.getByTestId('daily-treasury-report-date') as HTMLInputElement
    fireEvent.change(input, { target: { value: '2026-06-30' } })
    await waitFor(() => expect(reportReads(calls).some((call) => call.url.endsWith('?businessDate=2026-06-30'))).toBe(true))
    await waitFor(() => expect(root().querySelector('[data-business-date="2026-06-30"]')).not.toBeNull())
    expect(root().textContent).not.toContain(T.serverDay)

    fireEvent.change(input, { target: { value: '' } })
    await waitFor(() => expect(root().querySelector('[data-business-date="2026-12-15"]')).not.toBeNull())
    expect(input.value).toBe('2026-12-15')
    expect(reportReads(calls).every((call) => call.url.endsWith('/daily-treasury-report')
      || call.url.endsWith('?businessDate=2026-06-30'))).toBe(true)
  })

  it('shows the empty state when the company has no treasury account', async () => {
    serve({ report: (call) => sameDay(call, { accounts: [], kindTotals: [], companyTotals: [] }) })
    renderPage()
    expect((await stateOf('empty-no-data')).textContent).toBeTruthy()
  })

  it('reports a 403 to the shell and shows the forbidden state', async () => {
    serve({ report: () => new Response(null, { status: 403 }) })
    renderPage()
    await stateOf('forbidden')
    expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 })
    expect(root().querySelector('[data-account]')).toBeNull()
  })

  it('shows a 503 as unavailable with a retry, never as zero, and retries the same day', async () => {
    let failing = true
    const calls = serve({ report: (call) => failing ? new Response(null, { status: 503 }) : sameDay(call) })
    renderPage()
    const failed = await stateOf('service-unavailable')
    expect(root().querySelector('[data-figure]')).toBeNull()
    failing = false
    await userEvent.click(within(failed).getByRole('button'))
    await ready()
    expect(reportReads(calls)).toHaveLength(2)
  })

  it('shows the offline state when the network is gone', async () => {
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('SENTETIK offline') }))
    renderPage()
    await stateOf('offline')
  })

  it('shows the network error state when no answer arrives', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('SENTETIK unreachable') }))
    renderPage()
    await stateOf('network-error')
  })

  it.each([
    ['another company', { companyId: CA_OTHER_COMPANY }],
    ['a numeric balance', { accounts: [reportAccount({ openingBalance: 950 })], kindTotals: [total()],
      companyTotals: [total({ kind: null })] }],
    ['an extra member', { grandTotal: '1' }],
  ])('shows an answer with %s as malformed, not as a report', async (_name, overrides) => {
    serve({ report: (call) => sameDay(call, overrides) })
    renderPage()
    await stateOf('malformed-response')
    expect(root().querySelector('[data-figure]')).toBeNull()
  })

  it('shows an answer for another day than the one chosen as malformed', async () => {
    serve({ report: (call) => REPORT_RE.exec(call.url)?.[1] === undefined ? sameDay(call) : sameDay(call, { businessDate: DR_DAY }) })
    renderPage()
    await ready()
    fireEvent.change(screen.getByTestId('daily-treasury-report-date'), { target: { value: '2026-06-30' } })
    await stateOf('malformed-response')
  })

  it('says a refused day and a day over the movement bound in their own words, never as a cut report', async () => {
    serve({ report: () => jsonResponse({ status: 422, code: 'finance_daily_treasury_report_too_many_movements' }, 422) })
    renderPage()
    await waitFor(() => expect(root().querySelector('[data-report-state="too-many-movements"]')).not.toBeNull())
    expect(screen.getByRole('alert').textContent).toBe(T.state.tooManyMovements)
    expect(root().querySelector('[data-account]')).toBeNull()
    cleanup()

    serve({ report: () => new Response(null, { status: 400 }) })
    renderPage()
    await waitFor(() => expect(root().querySelector('[data-report-state="bad-date"]')).not.toBeNull())
  })

  it('drops an answer that arrives after the read was abandoned (stale)', async () => {
    vi.stubGlobal('fetch', vi.fn(async (_url: string, init: RequestInit = {}) => {
      // The read's signal is aborted before its body is read: a late answer is never drawn.
      Object.defineProperty(init.signal ?? {}, 'aborted', { value: true })
      return { status: 200, json: async () => { throw new DOMException('SENTETIK aborted', 'AbortError') } } as unknown as Response
    }))
    renderPage()
    await stateOf('stale-rejected')
    expect(root().querySelector('[data-figure]')).toBeNull()
  })

  it('reads nothing without a single authorized company', async () => {
    const calls = serve()
    signIn(null)
    renderPage()
    expect(root().querySelector('[data-state="no-authorized-company"]')).not.toBeNull()
    expect(calls).toHaveLength(0)
  })
})
