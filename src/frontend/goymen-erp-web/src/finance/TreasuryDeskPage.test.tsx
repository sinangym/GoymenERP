import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { account, CA_COMPANY, CA_CURRENCY, CA_OTHER_CURRENCY, caId, candidates, item, jsonResponse, masterPage } from './cashAccountFixtures'
import { TreasuryDeskPage, type TreasuryDeskPageProps } from './TreasuryDeskPage'
import { TREASURY_DESK_TEXT as T } from './treasuryDeskText'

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

const TODAY = '2026-12-14'
const BANK_1 = 'bbbbbbbb-0000-4000-8000-000000000001'
const BANK_2 = 'bbbbbbbb-0000-4000-8000-000000000002'
const ALL: TreasuryDeskPageProps = {
  canReadBankAccounts: true, canReadCashAccounts: true, canReadCurrencyCandidates: false, today: TODAY,
}

const bank = (id: string, currencyId: string, overrides: Record<string, unknown> = {}) => ({
  id, companyId: CA_COMPANY, currencyId, displayName: `SENTETIK banka ${id.slice(-1)}`, isActive: true,
  isUsableForReceipt: true, version: 'v1', ...overrides,
})
const bankPage = (items: readonly Record<string, unknown>[]) => ({ companyId: CA_COMPANY, items })

interface Call { readonly url: string; readonly company: string | undefined }
type Answer = (call: Call) => Response | Promise<Response>

const BALANCE_RE = /\/finance\/treasury-balances\/(bank|cash)\/([^/?]+)(?:\?throughDate=([0-9-]+))?$/

/** The server's answer for a balance read: the account's own currency, the requested date, the given text. */
function balanceBody(url: string, currencyId: string, balance: string, overrides: Record<string, unknown> = {}) {
  const match = BALANCE_RE.exec(url)
  if (match === null) throw new Error(`not a balance read: ${url}`)
  return {
    companyId: CA_COMPANY,
    kind: match[1] === 'bank' ? 'Bank' : 'Cash',
    accountId: decodeURIComponent(match[2]),
    currencyId,
    throughDate: match[3] ?? null,
    balance,
    ...overrides,
  }
}

const CURRENCY_OF: Record<string, string> = { [BANK_1]: CA_CURRENCY, [BANK_2]: CA_OTHER_CURRENCY, [caId(1)]: CA_CURRENCY }
const DEFAULT_BALANCE: Record<string, string> = { [BANK_1]: '1234567.50', [BANK_2]: '-250.00', [caId(1)]: '0' }

function serve(answers: { banks?: Answer; cash?: Answer; currencies?: Answer; balance?: Answer } = {}) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const headers = (init.headers ?? {}) as Record<string, string>
    const call: Call = { url, company: headers['X-Company-Id'] }
    calls.push(call)
    if (BALANCE_RE.test(url)) {
      return (answers.balance ?? ((c: Call) => {
        const id = decodeURIComponent(BALANCE_RE.exec(c.url)?.[2] ?? '')
        return jsonResponse(balanceBody(c.url, CURRENCY_OF[id], DEFAULT_BALANCE[id]))
      }))(call)
    }
    if (url.endsWith('/finance/bank-accounts')) {
      return (answers.banks ?? (() => jsonResponse(bankPage([bank(BANK_1, CA_CURRENCY), bank(BANK_2, CA_OTHER_CURRENCY)]))))(call)
    }
    if (url.endsWith('/currency-candidates')) return (answers.currencies ?? (() => jsonResponse(candidates())))(call)
    if (url.endsWith('/finance/cash-accounts')) {
      return (answers.cash ?? (() => jsonResponse(masterPage([
        item(account()),
        item(account({ id: caId(2), displayName: 'SENTETIK önerilen kasa', status: 'Proposed', isActive: false })),
        item(account({ id: caId(3), displayName: 'SENTETIK reddedilen kasa', status: 'Rejected', isActive: false,
          rejectionReason: 'SENTETIK' })),
      ]))))(call)
    }
    return new Response(null, { status: 599 })
  }))
  return calls
}

const balanceReads = (calls: readonly Call[]) => calls.filter((call) => BALANCE_RE.test(call.url))

function signIn(companyId: string | null = CA_COMPANY) {
  shell.state = {
    activeContext: { scopeMode: companyId === null ? 'group' : 'single', companyId, userId: 'actor-a' },
    routeEntryGeneration: 0,
    sessionBinding: 'sentetik-oturum',
  }
}

function renderPage(props: TreasuryDeskPageProps = ALL) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}>
    <MemoryRouter><TreasuryDeskPage {...props} /></MemoryRouter>
  </QueryClientProvider>)
}

const root = () => screen.getByTestId('finance-treasury-desk')
const section = (kind: 'bank' | 'cash') => screen.getByTestId(`treasury-desk-${kind}`)
async function row(kind: 'bank' | 'cash', id: string) {
  await waitFor(() => expect(section(kind).querySelector(`[data-account="${id}"]`)).not.toBeNull())
  return section(kind).querySelector(`[data-account="${id}"]`) as HTMLElement
}
async function balanceOf(kind: 'bank' | 'cash', id: string, state = 'ready') {
  const found = await row(kind, id)
  await waitFor(() => expect(found.querySelector(`[data-balance-state="${state}"]`)).not.toBeNull())
  return found.querySelector('[data-balance-state]') as HTMLElement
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

describe('TreasuryDeskPage', () => {
  it('shows each account with its own balance text as of today, in its own currency, and no total', async () => {
    const calls = serve()
    renderPage()
    expect(root().querySelector('[data-state="initial-loading"]')).not.toBeNull()
    expect((screen.getByTestId('treasury-desk-date') as HTMLInputElement).value).toBe(TODAY)

    expect((await balanceOf('bank', BANK_1)).textContent).toBe('1.234.567,50')
    expect((await balanceOf('bank', BANK_2)).textContent).toBe('-250,00')
    expect((await balanceOf('cash', caId(1))).textContent).toBe('0')
    expect(within(await row('bank', BANK_2)).getByText(T.currencyUnnamed(CA_OTHER_CURRENCY))).toBeTruthy()

    // Proposals and rejections are not treasury accounts yet: no row, no balance read.
    expect(section('cash').querySelector(`[data-account="${caId(2)}"]`)).toBeNull()
    expect(section('cash').querySelector(`[data-account="${caId(3)}"]`)).toBeNull()
    const reads = balanceReads(calls)
    expect(reads.map((call) => call.url.replace(/^.*\/treasury-balances/, '')).sort()).toEqual([
      `/bank/${BANK_1}?throughDate=${TODAY}`,
      `/bank/${BANK_2}?throughDate=${TODAY}`,
      `/cash/${caId(1)}?throughDate=${TODAY}`,
    ])
    expect(reads.every((call) => call.company === CA_COMPANY)).toBe(true)
    // No line adds or converts across accounts.
    expect(root().textContent).not.toMatch(/toplam/i)
    expect(calls.some((call) => call.url.endsWith('/currency-candidates'))).toBe(false)
  })

  it('names a currency only from the candidates a proposer may read', async () => {
    serve()
    renderPage({ ...ALL, canReadCurrencyCandidates: true })
    await waitFor(async () => expect((await balanceOf('bank', BANK_1)).textContent).toBe('1.234.567,50 TRY'))
    expect((await balanceOf('bank', BANK_2)).textContent).toBe('-250,00 USD')
  })

  it('keeps a failed balance on its own row, never as zero, and retries only that read', async () => {
    let failing = true
    const calls = serve({
      balance: (call) => {
        if (call.url.includes(BANK_2) && failing) return new Response(null, { status: 503 })
        const id = decodeURIComponent(BALANCE_RE.exec(call.url)?.[2] ?? '')
        return jsonResponse(balanceBody(call.url, CURRENCY_OF[id], DEFAULT_BALANCE[id]))
      },
    })
    renderPage()
    const failed = await balanceOf('bank', BANK_2, 'unavailable')
    expect(failed.textContent).toContain(T.balance.unavailable)
    expect(failed.textContent).not.toMatch(/\b0\b/)
    expect((await balanceOf('bank', BANK_1)).textContent).toBe('1.234.567,50')
    expect((await balanceOf('cash', caId(1))).textContent).toBe('0')

    failing = false
    const before = balanceReads(calls).length
    await userEvent.click(within(failed).getByRole('button', { name: T.balance.retry }))
    expect((await balanceOf('bank', BANK_2)).textContent).toBe('-250,00')
    expect(balanceReads(calls).length).toBe(before + 1)
  })

  it.each([
    [403, 'forbidden', T.balance.forbidden, true],
    [404, 'not-found', T.balance.notFound, false],
    [401, 'unauthenticated', T.balance.unauthenticated, true],
  ])('maps a %s balance answer to its own row state', async (status, state, text, reported) => {
    serve({ balance: (call) => call.url.includes(BANK_1) ? new Response(null, { status }) : jsonResponse(
      balanceBody(call.url, CURRENCY_OF[decodeURIComponent(BALANCE_RE.exec(call.url)?.[2] ?? '')],
        DEFAULT_BALANCE[decodeURIComponent(BALANCE_RE.exec(call.url)?.[2] ?? '')])) })
    renderPage()
    const cell = await balanceOf('bank', BANK_1, state)
    expect(cell.textContent).toBe(text)
    expect(within(cell).queryByRole('button')).toBeNull()
    expect((await balanceOf('bank', BANK_2)).textContent).toBe('-250,00')
    if (reported) expect(boundary.report).toHaveBeenCalledWith(status, { token: 1 })
  })

  it.each([
    ['another currency', { currencyId: CA_OTHER_CURRENCY }],
    ['an extra member', { total: '1' }],
    ['a numeric balance', { balance: 1234.5 }],
    ['another date', { throughDate: '2026-12-13' }],
  ])('shows an answer with %s as malformed, not as a balance', async (_name, overrides) => {
    serve({ balance: (call) => jsonResponse(balanceBody(call.url, CA_CURRENCY, '10', call.url.includes(BANK_1) ? overrides : {})) })
    renderPage()
    expect((await balanceOf('bank', BANK_1, 'malformed')).textContent).toContain(T.balance.malformed)
  })

  it('reads the balances again for another date and asks none for an invalid date', async () => {
    const calls = serve()
    renderPage()
    await balanceOf('bank', BANK_1)
    const input = screen.getByTestId('treasury-desk-date')
    fireEvent.change(input, { target: { value: '2026-06-30' } })
    await waitFor(() => expect(balanceReads(calls).filter((call) => call.url.endsWith('throughDate=2026-06-30'))).toHaveLength(3))
    expect((await balanceOf('bank', BANK_1)).textContent).toBe('1.234.567,50')

    const before = balanceReads(calls).length
    fireEvent.change(input, { target: { value: '' } })
    await waitFor(() => expect(screen.getAllByText(T.dateInvalid).length).toBeGreaterThan(0))
    expect(balanceReads(calls).length).toBe(before)
  })

  it('reads no list the caller may not see and says so in that section only', async () => {
    const calls = serve()
    renderPage({ ...ALL, canReadBankAccounts: false })
    expect(within(section('bank')).getByText(T.bankNotAllowed)).toBeTruthy()
    expect((await balanceOf('cash', caId(1))).textContent).toBe('0')
    expect(calls.some((call) => call.url.endsWith('/finance/bank-accounts'))).toBe(false)
    expect(balanceReads(calls).some((call) => call.url.includes('/bank/'))).toBe(false)
  })

  it('keeps a failed list in its own section while the other section works', async () => {
    serve({ banks: () => new Response(null, { status: 503 }) })
    renderPage()
    await waitFor(() => expect(section('bank').querySelector('[data-state="service-unavailable"]')).not.toBeNull())
    expect((await balanceOf('cash', caId(1))).textContent).toBe('0')
  })

  it('shows the empty and the malformed list states', async () => {
    serve({ banks: () => jsonResponse(bankPage([])), cash: () => jsonResponse({ companyId: CA_COMPANY }) })
    renderPage()
    await waitFor(() => expect(section('bank').querySelector('[data-state="empty-no-data"]')).not.toBeNull())
    await waitFor(() => expect(section('cash').querySelector('[data-state="malformed-response"]')).not.toBeNull())
  })

  it('reads nothing without a single authorized company', async () => {
    const calls = serve()
    signIn(null)
    renderPage()
    expect(root().querySelector('[data-state="no-authorized-company"]')).not.toBeNull()
    expect(calls).toHaveLength(0)
  })
})
