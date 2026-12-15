import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CASH_ACCOUNT_PROPOSAL_TARGET, cashAccountAttemptStoreKey } from './cashAccountCommand'
import { CashAccountsPage, type CashAccountsPageProps } from './CashAccountsPage'
import {
  CASH_ACCOUNT_PENDING_CHANGE,
  CASH_ACCOUNT_STATUS,
  CASH_ACCOUNT_SUCCESS,
  CASH_ACCOUNT_TEXT as T,
  cashAccountIssueText,
} from './cashAccountText'
import {
  account,
  CA_COMPANY,
  CA_CURRENCY,
  caId,
  candidates,
  commandResult,
  item,
  jsonResponse,
  masterPage,
} from './cashAccountFixtures'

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

const SESSION = 'sentetik-oturum'
const ACTOR = 'actor-a'
const BINDING = { sessionBinding: SESSION, actorId: ACTOR, companyId: CA_COMPANY }
const NONE: CashAccountsPageProps = {
  canPropose: false, canProposePassivation: false, canProposeReactivation: false,
  canDecideOpening: false, canDecidePassivation: false, canDecideReactivation: false,
}
const ALL: CashAccountsPageProps = {
  canPropose: true, canProposePassivation: true, canProposeReactivation: true,
  canDecideOpening: true, canDecidePassivation: true, canDecideReactivation: true,
}

interface Call {
  readonly url: string
  readonly method: string
  readonly company: string | undefined
  readonly key: string | undefined
  readonly body: unknown
}

type Answer = (call: Call) => Response | Promise<Response>

function serve(reads: { list?: Answer; currencies?: Answer }, command?: Answer) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const headers = (init.headers ?? {}) as Record<string, string>
    const call: Call = {
      url,
      method: init.method ?? 'GET',
      company: headers['X-Company-Id'],
      key: headers['Idempotency-Key'],
      body: typeof init.body === 'string' ? JSON.parse(init.body) : null,
    }
    calls.push(call)
    if (call.method === 'POST') return command === undefined ? new Response(null, { status: 503 }) : command(call)
    if (url.endsWith('/currency-candidates')) return (reads.currencies ?? (() => jsonResponse(candidates())))(call)
    return (reads.list ?? (() => jsonResponse(masterPage())))(call)
  }))
  return calls
}

const posts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST')
const listReads = (calls: readonly Call[]) =>
  calls.filter((call) => call.method === 'GET' && /\/finance\/cash-accounts$/.test(call.url))

function signIn(companyId: string | null = CA_COMPANY, sessionBinding: string | null = SESSION) {
  shell.state = {
    activeContext: { scopeMode: companyId === null ? 'group' : 'single', companyId, userId: ACTOR },
    routeEntryGeneration: 0,
    sessionBinding,
  }
}

function renderPage(props: CashAccountsPageProps = NONE) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}>
    <MemoryRouter><CashAccountsPage {...props} /></MemoryRouter>
  </QueryClientProvider>)
}

const root = () => screen.getByTestId('finance-cash-accounts')
const row = async (id: string) => {
  await screen.findByRole('table', { name: T.listCaption })
  const found = root().querySelector(`[data-account="${id}"]`) as HTMLElement | null
  expect(found).not.toBeNull()
  return found as HTMLElement
}
const stateBlock = async (kind: string) => {
  await waitFor(() => expect(root().querySelector(`[data-state="${kind}"]`)).not.toBeNull())
}

beforeEach(() => {
  boundary.capture.mockClear()
  boundary.report.mockClear()
  sessionStorage.clear()
  signIn()
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  sessionStorage.clear()
})

describe('CashAccountsPage read states', () => {
  it('shows the loading state and then the accounts with status, activity and pending decision', async () => {
    serve({ list: () => jsonResponse(masterPage([
      item(account()),
      item(account({ id: caId(2), displayName: 'Şube kasa', status: 'Passive', isActive: false })),
      item(account({ id: caId(3), displayName: 'Eski kasa', status: 'Approved', pendingChange: 'Passivation' })),
    ])) })
    renderPage()
    expect(root().querySelector('[data-state="initial-loading"]')).not.toBeNull()
    const approved = await row(caId(1))
    expect(within(approved).getByText(CASH_ACCOUNT_STATUS.Approved)).toBeTruthy()
    expect(within(approved).getByText(T.activeYes)).toBeTruthy()
    const passive = await row(caId(2))
    expect(within(passive).getByText(CASH_ACCOUNT_STATUS.Passive)).toBeTruthy()
    expect(within(passive).getByText(T.activeNo)).toBeTruthy()
    expect(within(await row(caId(3))).getByText(CASH_ACCOUNT_PENDING_CHANGE.Passivation)).toBeTruthy()
  })

  it('names a currency only from the candidates a proposer reads; a reader sees no guessed code', async () => {
    const calls = serve({})
    renderPage()
    expect(within(await row(caId(1))).getByText(T.currencyUnnamed(CA_CURRENCY))).toBeTruthy()
    expect(calls.some((call) => call.url.endsWith('/currency-candidates'))).toBe(false)
    cleanup()
    serve({})
    renderPage({ ...NONE, canPropose: true })
    await waitFor(async () => expect(within(await row(caId(1))).getByText('TRY')).toBeTruthy())
  })

  it('sends the verified company and shows the empty state', async () => {
    const calls = serve({ list: () => jsonResponse(masterPage([])) })
    renderPage()
    await stateBlock('empty-no-data')
    expect(listReads(calls)[0].company).toBe(CA_COMPANY)
  })

  it.each([
    [401, 'unauthenticated', true],
    [403, 'forbidden', true],
    [503, 'service-unavailable', false],
  ])('maps %s to %s and reports auth answers to the boundary', async (status, kind, reported) => {
    serve({ list: () => new Response(null, { status }) })
    renderPage()
    await stateBlock(kind)
    expect(boundary.report).toHaveBeenCalledTimes(reported ? 1 : 0)
  })

  it('refuses a malformed body or another company\'s answer and retries on request', async () => {
    let answer: Response = jsonResponse(masterPage(undefined, '99999999-9999-4999-8999-999999999999'))
    const calls = serve({ list: () => answer })
    renderPage()
    await stateBlock('malformed-response')
    answer = jsonResponse(masterPage())
    await userEvent.click(within(root()).getByRole('button'))
    await row(caId(1))
    expect(listReads(calls)).toHaveLength(2)
  })

  it('reads nothing without a single verified company', async () => {
    signIn(null)
    const calls = serve({})
    renderPage(ALL)
    await stateBlock('no-authorized-company')
    expect(calls).toHaveLength(0)
  })
})

describe('CashAccountsPage capabilities and decisions', () => {
  it('offers no control without the propose capabilities', async () => {
    serve({ list: () => jsonResponse(masterPage([
      item(account()),
      item(account({ id: caId(2), status: 'Passive', isActive: false })),
    ])) })
    renderPage()
    await row(caId(1))
    expect(screen.queryByRole('button', { name: new RegExp(T.passivationOpen) })).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(T.reactivationOpen) })).toBeNull()
    expect(root().querySelector('form[data-form="propose"]')).toBeNull()
  })

  it('offers passivation only on an approved account and reactivation only on a passive one, never while a change waits', async () => {
    serve({ list: () => jsonResponse(masterPage([
      item(account()),
      item(account({ id: caId(2), status: 'Passive', isActive: false })),
      item(account({ id: caId(3), pendingChange: 'Passivation' })),
      item(account({ id: caId(4), status: 'Proposed', isActive: false })),
    ])) })
    renderPage(ALL)
    expect(within(await row(caId(1))).queryByText(T.passivationOpen)).not.toBeNull()
    expect(within(await row(caId(1))).queryByText(T.reactivationOpen)).toBeNull()
    expect(within(await row(caId(2))).queryByText(T.reactivationOpen)).not.toBeNull()
    expect(within(await row(caId(3))).queryByRole('button')).toBeNull()
    expect(within(await row(caId(4))).queryByRole('button')).toBeNull()
  })

  it('offers no approve or reject control; a pending decision links to Onaylarım only for someone else who may decide', async () => {
    serve({ list: () => jsonResponse(masterPage([
      item(account({ id: caId(4), status: 'Proposed', isActive: false }), true),
      item(account({ id: caId(5), status: 'Proposed', isActive: false }), false),
      item(account({ id: caId(6), pendingChange: 'Passivation' }), false, true),
      item(account({ id: caId(7), status: 'Passive', isActive: false, pendingChange: 'Reactivation' })),
    ])) })
    renderPage({ ...ALL, canDecideReactivation: false })
    const own = await row(caId(4))
    expect(within(own).getByText(T.ownProposal)).toBeTruthy()
    expect(within(own).queryByRole('link')).toBeNull()
    expect(within(await row(caId(5))).getByRole('link', { name: T.inboxLink }).getAttribute('href')).toBe('/onaylarim/kuyruk')
    const ownChange = await row(caId(6))
    expect(within(ownChange).getByText(T.ownPendingChange)).toBeTruthy()
    expect(within(ownChange).queryByRole('link')).toBeNull()
    expect(within(await row(caId(7))).queryByRole('link')).toBeNull()
    expect(screen.queryByRole('button', { name: /onayla|reddet/i })).toBeNull()
  })
})

describe('CashAccountsPage commands', () => {
  it('proposes a new account with the chosen candidate, one Idempotency-Key and a re-read after success', async () => {
    const proposed = account({ id: caId(9), displayName: 'Yeni kasa', status: 'Proposed', isActive: false, version: '1' })
    const calls = serve({}, () => jsonResponse(commandResult(proposed)))
    renderPage({ ...NONE, canPropose: true })
    await row(caId(1))
    await userEvent.type(screen.getByLabelText(T.displayName), '  Yeni kasa ')
    await userEvent.selectOptions(await screen.findByLabelText(T.currency), CA_CURRENCY)
    await userEvent.click(screen.getByRole('button', { name: T.proposeSubmit }))
    expect(await screen.findByText(CASH_ACCOUNT_SUCCESS.propose)).toBeTruthy()
    const [post] = posts(calls)
    expect(post.url).toMatch(/\/finance\/cash-accounts$/)
    expect(post.body).toEqual({ displayName: 'Yeni kasa', currencyId: CA_CURRENCY })
    expect(post.key).toMatch(/^[0-9a-f]{32}$/)
    expect(post.company).toBe(CA_COMPANY)
    await waitFor(() => expect(listReads(calls).length).toBeGreaterThanOrEqual(2))
    expect(sessionStorage.getItem(cashAccountAttemptStoreKey(BINDING, 'propose', CASH_ACCOUNT_PROPOSAL_TARGET) ?? '')).toBeNull()
  })

  it('checks only that a name and a currency were given before sending', async () => {
    const calls = serve({})
    renderPage({ ...NONE, canPropose: true })
    await row(caId(1))
    await screen.findByLabelText(T.currency)
    await userEvent.click(screen.getByRole('button', { name: T.proposeSubmit }))
    expect(screen.getByText(T.displayNameRequired)).toBeTruthy()
    expect(screen.getByText(T.currencyRequired)).toBeTruthy()
    expect(posts(calls)).toHaveLength(0)
  })

  it('says so when Settings gives no currency candidate', async () => {
    serve({ currencies: () => jsonResponse(candidates([])) })
    renderPage({ ...NONE, canPropose: true })
    expect(await screen.findByText(T.noCurrencies)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.proposeSubmit }) as HTMLButtonElement).disabled).toBe(true)
  })

  it('keeps the SAME key for a resend after an unknown outcome and persists it before sending', async () => {
    let answer: () => Response = () => new Response(null, { status: 503 })
    const calls = serve({}, () => answer())
    renderPage({ ...NONE, canProposePassivation: true })
    await userEvent.click(within(await row(caId(1))).getByRole('button', { name: new RegExp(T.passivationOpen) }))
    await userEvent.click(screen.getByRole('button', { name: T.confirm }))
    expect(await screen.findByText(T.unknownTitle)).toBeTruthy()
    const stored = sessionStorage.getItem(cashAccountAttemptStoreKey(BINDING, 'passivation', caId(1)) ?? '')
    expect(stored).not.toBeNull()
    answer = () => jsonResponse(commandResult(account({ pendingChange: 'Passivation', version: '4' })))
    await userEvent.click(screen.getByRole('button', { name: T.resend }))
    expect(await screen.findByText(CASH_ACCOUNT_SUCCESS.passivation)).toBeTruthy()
    const sent = posts(calls)
    expect(sent).toHaveLength(2)
    expect(sent[1].key).toBe(sent[0].key)
    expect(sent[0].url).toMatch(new RegExp(`/finance/cash-accounts/${caId(1)}/passivation$`))
    expect(sent[0].body).toEqual({ expectedVersion: '3' })
    expect(sessionStorage.getItem(cashAccountAttemptStoreKey(BINDING, 'passivation', caId(1)) ?? '')).toBeNull()
  })

  it('treats a success whose replay headers disagree with the body as unknown', async () => {
    serve({}, () => jsonResponse(commandResult(account({ pendingChange: 'Passivation', version: '4' }),
      { isReplay: true, originalCorrelationId: 'corr-1' })))
    renderPage({ ...NONE, canProposePassivation: true })
    await userEvent.click(within(await row(caId(1))).getByRole('button', { name: new RegExp(T.passivationOpen) }))
    await userEvent.click(screen.getByRole('button', { name: T.confirm }))
    expect(await screen.findByText(T.unknownTitle)).toBeTruthy()
  })

  it('shows a replayed success as the recorded answer when the headers agree', async () => {
    serve({ list: () => jsonResponse(masterPage([item(account({ status: 'Passive', isActive: false }))])) },
      () => jsonResponse(commandResult(account({ status: 'Passive', isActive: false, pendingChange: 'Reactivation',
        version: '6' }), { isReplay: true, originalCorrelationId: 'corr-1' }), 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-1' }))
    renderPage({ ...NONE, canProposeReactivation: true })
    await userEvent.click(within(await row(caId(1))).getByRole('button', { name: new RegExp(T.reactivationOpen) }))
    await userEvent.click(screen.getByRole('button', { name: T.confirm }))
    expect(await screen.findByText(CASH_ACCOUNT_SUCCESS.reactivation)).toBeTruthy()
    expect(screen.getByText(T.replayNote)).toBeTruthy()
  })

  it('shows the server\'s refusal code (balance not zero) without re-implementing the rule', async () => {
    serve({}, () => jsonResponse(commandResult(null, {
      issues: [{ field: 'balance', code: 'cash_account_balance_not_zero' }],
    }), 422))
    renderPage({ ...NONE, canProposePassivation: true })
    await userEvent.click(within(await row(caId(1))).getByRole('button', { name: new RegExp(T.passivationOpen) }))
    await userEvent.click(screen.getByRole('button', { name: T.confirm }))
    expect(await screen.findByText(cashAccountIssueText('cash_account_balance_not_zero'))).toBeTruthy()
  })

  it('offers a re-read after a version conflict', async () => {
    const calls = serve({}, () => jsonResponse(commandResult(null, {
      outcome: 'VersionConflict', issues: [{ field: 'expectedVersion', code: 'version_conflict' }],
    }), 409))
    renderPage({ ...NONE, canProposePassivation: true })
    await userEvent.click(within(await row(caId(1))).getByRole('button', { name: new RegExp(T.passivationOpen) }))
    await userEvent.click(screen.getByRole('button', { name: T.confirm }))
    await userEvent.click(await screen.findByRole('button', { name: T.reload }))
    await waitFor(() => expect(listReads(calls).length).toBeGreaterThanOrEqual(2))
  })

  it('shows a 403 status-only refusal as a definite answer and releases the key', async () => {
    serve({}, () => new Response(null, { status: 403 }))
    renderPage({ ...NONE, canProposePassivation: true })
    await userEvent.click(within(await row(caId(1))).getByRole('button', { name: new RegExp(T.passivationOpen) }))
    await userEvent.click(screen.getByRole('button', { name: T.confirm }))
    expect(await screen.findByText(T.refusedStatus[403])).toBeTruthy()
    expect(sessionStorage.getItem(cashAccountAttemptStoreKey(BINDING, 'passivation', caId(1)) ?? '')).toBeNull()
  })
})
