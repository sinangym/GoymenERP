import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { creditLimitAttemptStoreKey } from './CreditLimitCommand'
import { CreditLimitPage } from './CreditLimitPage'
import { CREDIT_LIMIT_SUCCESS, CREDIT_LIMIT_TEXT as T, creditLimitAccountName, creditLimitHiddenParty, shortCreditLimitReference } from './CreditLimitText'
import {
  account,
  candidates,
  CL_ACCOUNT,
  CL_OTHER_ACCOUNT,
  CL_COMPANY,
  CL_CURRENCY,
  CL_PARTY,
  historyPage,
  jsonResponse,
  listPage,
  partyDisplay,
  proposedSet,
  approvedSet,
  refusal,
  succeeded,
} from './creditLimitFixtures'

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

interface Call {
  readonly url: string
  readonly method: string
  readonly company: string | undefined
  readonly key: string | undefined
  readonly body: unknown
}

type Answer = (call: Call) => Response | Promise<Response>

/** Reads answer from `reads` by path; every POST goes to `command`. */
function serve(reads: { list?: Answer; account?: Answer; history?: Answer; candidates?: Answer; counterparties?: Answer },
  command?: Answer) {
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
    if (url.includes('/counterparties')) return (reads.counterparties ?? (() => jsonResponse(counterpartyPage([]))))(call)
    if (url.endsWith('/currency-candidates')) return (reads.candidates ?? (() => jsonResponse(candidates())))(call)
    if (url.endsWith('/history')) return (reads.history ?? (() => jsonResponse(historyPage([approvedSet()]))))(call)
    if (url.includes('/accounts/')) return (reads.account ?? (() => jsonResponse(account())))(call)
    return (reads.list ?? (() => jsonResponse(listPage([account()]))))(call)
  }))
  return calls
}

const posts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST')

const counterpartyPage = (items: unknown[]) => ({ items, nextCursor: null, hasMore: false, totalCount: null, countScope: null })
const counterpartyRow = (id: string, account: string, code: string, legalName: string) => ({
  id, code, kind: 1, legalName, tradeName: null, isActive: true, version: 1,
  companyAccounts: [{ id: account, companyId: CL_COMPANY, roles: 1, isActive: true, version: 1 }],
})

function signIn(companyId: string | null = CL_COMPANY, sessionBinding: string | null = SESSION) {
  shell.state = {
    activeContext: { scopeMode: companyId === null ? 'group' : 'single', companyId, userId: ACTOR },
    routeEntryGeneration: 0,
    sessionBinding,
  }
}

function renderPage(props: { canPropose?: boolean; canApprove?: boolean } = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  const view = render(<QueryClientProvider client={client}>
    <CreditLimitPage canPropose={props.canPropose ?? false} canApprove={props.canApprove ?? false} />
  </QueryClientProvider>)
  return { ...view, client }
}

async function openAccount(user: ReturnType<typeof userEvent.setup>) {
  // The default list carries no party display, so the account is the first one whose party is not shown.
  await user.click(await screen.findByRole('button', { name: creditLimitAccountName(creditLimitHiddenParty(1)) }))
  return screen.findByTestId('finance-credit-limit-detail')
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

describe('CreditLimitPage reads', () => {
  it('asks for a single company and reads nothing in a group context', () => {
    signIn(null)
    const calls = serve({})
    renderPage({ canApprove: true })
    expect(screen.getByTestId('finance-credit-limits').querySelector('[data-state="no-authorized-company"]')).not.toBeNull()
    expect(calls).toHaveLength(0)
  })

  it('shows loading, then the list with a caption and the limit as given', async () => {
    let release: (value: Response) => void = () => {}
    serve({ list: () => new Promise<Response>((resolve) => { release = resolve }) })
    renderPage()
    expect(screen.getByRole('heading', { level: 1, name: T.title })).not.toBeNull()
    expect(document.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    expect(screen.queryByRole('table')).toBeNull()
    release(jsonResponse(listPage([account()])))
    const table = await screen.findByRole('table', { name: T.tableCaption })
    const row = table.querySelector(`[data-account="${CL_ACCOUNT}"]`)
    expect(row).not.toBeNull()
    expect(row?.textContent).toContain('150.000,50')
    expect(screen.getByText(T.pendingHidden)).not.toBeNull()
  })

  it('names the account by its party code and name, never by id fragments', async () => {
    serve({ list: () => jsonResponse(listPage([account()], CL_COMPANY, partyDisplay({ tradeName: 'SENTETIK ALFA' }))) })
    const user = userEvent.setup()
    renderPage({ canApprove: true })
    const table = await screen.findByRole('table', { name: T.tableCaption })
    const row = table.querySelector(`[data-account="${CL_ACCOUNT}"]`)
    const label = 'CAR-000101 - SENTETIK ALFA TICARET (SENTETIK ALFA)'
    expect(row?.textContent).toContain(label)
    expect(row?.textContent).not.toContain(shortCreditLimitReference(CL_ACCOUNT))
    expect(row?.textContent).not.toContain(shortCreditLimitReference(CL_PARTY))
    expect(screen.queryByText(T.partyHidden)).toBeNull()
    expect(within(table).queryByRole('columnheader', { name: 'Cari hesap' })).toBeNull()
    await user.click(screen.getByRole('button', { name: creditLimitAccountName(label) }))
    const detail = await screen.findByTestId('finance-credit-limit-detail')
    expect(within(detail).getByRole('heading', { level: 2 }).textContent).toBe(`${T.detailHeading} — ${label}`)
  })

  it('numbers the accounts whose party is not shown so each row and button stays distinct, never by id', async () => {
    const OTHER_PARTY = 'dddddddd-0000-4000-8000-000000000007'
    const THIRD_ACCOUNT = 'eeeeeeee-0000-4000-8000-000000000008'
    const THIRD_PARTY = 'dddddddd-0000-4000-8000-000000000009'
    const other = (companyAccountId: string, partyId: string) =>
      account({ companyAccountId, partyId, effective: approvedSet({ companyAccountId, partyId }) })
    serve({ list: () => jsonResponse({ companyId: CL_COMPANY, items: [
      { account: account(), partyDisplay: null },
      { account: other(CL_OTHER_ACCOUNT, OTHER_PARTY),
        partyDisplay: partyDisplay({ code: 'CAR-000102', legalName: 'SENTETIK BETA', tradeName: ' ' }) },
      { account: other(THIRD_ACCOUNT, THIRD_PARTY), partyDisplay: null },
    ] }) })
    const user = userEvent.setup()
    renderPage()
    const table = await screen.findByRole('table', { name: T.tableCaption })
    const first = table.querySelector(`[data-account="${CL_ACCOUNT}"]`)
    const third = table.querySelector(`[data-account="${THIRD_ACCOUNT}"]`)
    expect(first?.textContent).toContain(creditLimitHiddenParty(1))
    expect(third?.textContent).toContain(creditLimitHiddenParty(2))
    expect(first?.textContent).not.toContain(shortCreditLimitReference(CL_PARTY))
    expect(first?.textContent).not.toContain(shortCreditLimitReference(CL_ACCOUNT))
    expect(screen.getAllByText(T.partyHidden)).toHaveLength(1)
    // A blank trade name adds no brackets.
    const shown = table.querySelector(`[data-account="${CL_OTHER_ACCOUNT}"]`)
    expect(shown?.textContent).toContain('CAR-000102 - SENTETIK BETA')
    expect(shown?.textContent).not.toContain('(')
    // Every open button has its own accessible name.
    const names = within(table).getAllByRole('button').map((button) => button.getAttribute('aria-label'))
    expect(new Set(names).size).toBe(3)
    await user.click(screen.getByRole('button', { name: creditLimitAccountName(creditLimitHiddenParty(2)) }))
    const detail = await screen.findByTestId('finance-credit-limit-detail')
    expect(within(detail).getByRole('heading', { level: 2 }).textContent)
      .toBe(`${T.detailHeading} — ${creditLimitHiddenParty(2)}`)
  })

  it('shows the empty state for a company without limits', async () => {
    serve({ list: () => jsonResponse(listPage([])) })
    renderPage()
    await waitFor(() => expect(document.querySelector('[data-state="empty-no-data"]')).not.toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('reports a 403 to the shell boundary and draws no table', async () => {
    serve({ list: () => new Response(null, { status: 403 }) })
    renderPage()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 }))
    expect(document.querySelector('[data-state="forbidden"]')).not.toBeNull()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('treats an answer of another company as malformed, not as data', async () => {
    serve({ list: () => jsonResponse(listPage([account()], '99999999-9999-4999-8999-999999999999')) })
    renderPage()
    await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows a removed limit as "limit yok", never zero', async () => {
    const removed = approvedSet({ kind: 'Remove', currencyId: null, amount: null })
    serve({ list: () => jsonResponse(listPage([account({ effective: removed })])) })
    renderPage()
    const table = await screen.findByRole('table', { name: T.tableCaption })
    expect(within(table).getByText(T.noLimitRemoved)).not.toBeNull()
    expect(table.textContent).not.toContain('0,00')
  })
})

describe('CreditLimitPage approver', () => {
  it('opens the detail with the history table and sets a limit naming the account revision', async () => {
    const user = userEvent.setup()
    const calls = serve({}, () => jsonResponse(succeeded(approvedSet({ id: 'aaaaaaaa-0000-4000-8000-000000000007',
      amount: '175000.25', revision: '2' }))))
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    expect(await within(detail).findByRole('table', { name: T.historyCaption })).not.toBeNull()

    const form = detail.querySelector('form[data-form="set"]') as HTMLFormElement
    expect(form).not.toBeNull()
    await user.selectOptions(await within(form).findByLabelText(T.currency), CL_CURRENCY)
    await user.type(within(form).getByLabelText(T.amount), '175000,25')
    await user.click(within(form).getByRole('button', { name: T.setSubmit }))

    expect(await within(form).findByText(CREDIT_LIMIT_SUCCESS.set)).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(/\/finance\/credit-limits$/)
    expect(post.company).toBe(CL_COMPANY)
    expect(post.key).toMatch(/^[0-9a-f]{32}$/)
    expect(post.body).toEqual({ partyId: CL_PARTY, companyAccountId: CL_ACCOUNT, currencyId: CL_CURRENCY, amount: '175000.25',
      expectedRevision: '1' })
    // A definite answer releases the stored key.
    const storeKey = creditLimitAttemptStoreKey({ sessionBinding: SESSION, actorId: ACTOR, companyId: CL_COMPANY }, 'set', CL_ACCOUNT)
    expect(storeKey).not.toBeNull()
    expect(sessionStorage.getItem(storeKey ?? '')).toBeNull()
  })

  it('refuses to send a set without a currency or a valid amount', async () => {
    const user = userEvent.setup()
    const calls = serve({})
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const form = detail.querySelector('form[data-form="set"]') as HTMLFormElement
    await within(form).findByLabelText(T.currency)
    await user.type(within(form).getByLabelText(T.amount), '0')
    await user.click(within(form).getByRole('button', { name: T.setSubmit }))
    expect(within(form).getByText(T.currencyRequired)).not.toBeNull()
    expect(within(form).getByText(T.amountError['not-positive'])).not.toBeNull()
    expect(posts(calls)).toHaveLength(0)
  })

  it('removes a limit naming the account revision', async () => {
    const user = userEvent.setup()
    const calls = serve({}, () => jsonResponse(succeeded(approvedSet({ id: 'aaaaaaaa-0000-4000-8000-000000000008', kind: 'Remove',
      currencyId: null, amount: null, revision: '2' }))))
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const remove = detail.querySelector('[data-form="remove"]') as HTMLElement
    await user.click(within(remove).getByRole('button', { name: T.removeSubmit }))
    expect(await within(remove).findByText(CREDIT_LIMIT_SUCCESS.remove)).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(/\/finance\/credit-limits\/removals$/)
    expect(post.body).toEqual({ partyId: CL_PARTY, companyAccountId: CL_ACCOUNT, expectedRevision: '1' })
  })

  it('approves another person\'s proposal by its version', async () => {
    const user = userEvent.setup()
    const pending = account({ pending: proposedSet() })
    const calls = serve({ list: () => jsonResponse(listPage([pending])), account: () => jsonResponse(pending) },
      () => jsonResponse(succeeded(approvedSet({ id: proposedSet().id, isDirect: false, amount: '200000', revision: '2',
        version: '2' }))))
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const decision = await waitFor(() => {
      const element = detail.querySelector('[data-form="decision"]')
      expect(element).not.toBeNull()
      return element as HTMLElement
    })
    await user.click(within(decision).getByRole('button', { name: T.approve }))
    expect(await within(decision).findByText(CREDIT_LIMIT_SUCCESS.approve)).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(new RegExp(`/proposals/${proposedSet().id}/approval$`))
    expect(post.body).toEqual({ expectedVersion: '1' })
  })

  it('requires a reason before a rejection and sends it trimmed', async () => {
    const user = userEvent.setup()
    const pending = account({ pending: proposedSet() })
    const calls = serve({ list: () => jsonResponse(listPage([pending])), account: () => jsonResponse(pending) },
      () => jsonResponse(succeeded(proposedSet({ status: 'Rejected', rejectionReason: 'SENTETIK gerekçe',
        decidedAtUtc: '2026-11-14T10:00:00+00:00', version: '2' }))))
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const decision = await waitFor(() => {
      const element = detail.querySelector('[data-form="decision"]')
      expect(element).not.toBeNull()
      return element as HTMLElement
    })
    await user.click(within(decision).getByRole('button', { name: T.reject }))
    expect(within(decision).getByText(T.rejectReasonRequired)).not.toBeNull()
    expect(posts(calls)).toHaveLength(0)

    await user.type(within(decision).getByLabelText(T.rejectReason), '  SENTETIK gerekçe  ')
    await user.click(within(decision).getByRole('button', { name: T.reject }))
    expect(await within(decision).findByText(CREDIT_LIMIT_SUCCESS.reject)).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(new RegExp(`/proposals/${proposedSet().id}/rejection$`))
    expect(post.body).toEqual({ expectedVersion: '1', reason: 'SENTETIK gerekçe' })
  })

  it('hides the decision for the caller\'s own proposal', async () => {
    const user = userEvent.setup()
    const own = account({ pending: proposedSet(), isOwnPending: true })
    serve({ list: () => jsonResponse(listPage([own])), account: () => jsonResponse(own) })
    renderPage({ canApprove: true, canPropose: true })
    const detail = await openAccount(user)
    expect(await within(detail).findByText(new RegExp(T.ownPending))).not.toBeNull()
    expect(detail.querySelector('[data-form="decision"]')).toBeNull()
    expect(within(detail).queryByRole('button', { name: T.approve })).toBeNull()
    // A pending proposal also hides a second proposal form.
    expect(detail.querySelector('form[data-form="propose"]')).toBeNull()
  })

  it('shows a version conflict with a reload action, never a success', async () => {
    const user = userEvent.setup()
    serve({}, () => jsonResponse(refusal('VersionConflict', [{ field: 'expectedRevision', code: 'version_conflict' }]), 409))
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const remove = detail.querySelector('[data-form="remove"]') as HTMLElement
    await user.click(within(remove).getByRole('button', { name: T.removeSubmit }))
    expect(await within(remove).findByText(T.outcome.VersionConflict)).not.toBeNull()
    expect(within(remove).getByRole('button', { name: T.reload })).not.toBeNull()
    expect(within(remove).queryByText(CREDIT_LIMIT_SUCCESS.remove)).toBeNull()
  })

  it('keeps the same key after an unknown outcome and resends the same command', async () => {
    const user = userEvent.setup()
    let answer: () => Response = () => new Response(null, { status: 503 })
    const calls = serve({}, () => answer())
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const remove = detail.querySelector('[data-form="remove"]') as HTMLElement
    await user.click(within(remove).getByRole('button', { name: T.removeSubmit }))
    expect(await within(remove).findByText(T.unknownTitle)).not.toBeNull()

    const storeKey = creditLimitAttemptStoreKey({ sessionBinding: SESSION, actorId: ACTOR, companyId: CL_COMPANY }, 'remove', CL_ACCOUNT)
    expect(storeKey).toBe(`goymen.finance.credit-limit.remove.v1:${SESSION}:${ACTOR}:${CL_COMPANY}:${CL_ACCOUNT}`)
    const stored = JSON.parse(sessionStorage.getItem(storeKey ?? '') ?? 'null') as { key: string } | null
    expect(stored?.key).toBe(posts(calls)[0].key)

    answer = () => jsonResponse(succeeded(approvedSet({ id: 'aaaaaaaa-0000-4000-8000-000000000009', kind: 'Remove', currencyId: null,
      amount: null, revision: '2' })))
    await user.click(within(remove).getByRole('button', { name: T.resend }))
    expect(await within(remove).findByText(CREDIT_LIMIT_SUCCESS.remove)).not.toBeNull()
    const [first, second] = posts(calls)
    expect(second.key).toBe(first.key)
    expect(second.body).toEqual(first.body)
    expect(sessionStorage.getItem(storeKey ?? '')).toBeNull()
  })

  it('stores nothing while the server gave no session binding', async () => {
    signIn(CL_COMPANY, null)
    const user = userEvent.setup()
    serve({}, () => new Response(null, { status: 503 }))
    renderPage({ canApprove: true })
    const detail = await openAccount(user)
    const remove = detail.querySelector('[data-form="remove"]') as HTMLElement
    await user.click(within(remove).getByRole('button', { name: T.removeSubmit }))
    expect(await within(remove).findByText(T.unknownTitle)).not.toBeNull()
    expect(sessionStorage.length).toBe(0)
  })
})

describe('CreditLimitPage proposer', () => {
  it('proposes a removal without currency or amount', async () => {
    const user = userEvent.setup()
    const calls = serve({}, () => jsonResponse(succeeded(proposedSet({ kind: 'Remove', currencyId: null, amount: null }))))
    renderPage({ canPropose: true })
    const detail = await openAccount(user)
    expect(detail.querySelector('form[data-form="set"]')).toBeNull()
    expect(detail.querySelector('[data-form="remove"]')).toBeNull()
    const form = detail.querySelector('form[data-form="propose"]') as HTMLFormElement
    await user.click(within(form).getByLabelText(T.proposeKindRemove))
    await user.click(within(form).getByRole('button', { name: T.proposeSubmit }))
    expect(await within(form).findByText(CREDIT_LIMIT_SUCCESS.propose)).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(/\/finance\/credit-limits\/proposals$/)
    expect(post.body).toEqual({ partyId: CL_PARTY, companyAccountId: CL_ACCOUNT, kind: 'Remove', currencyId: null, amount: null,
      expectedRevision: '1' })
  })

  it('proposes a limit for a new account chosen in the Cari search box at revision "0", and asks for a choice first', async () => {
    const user = userEvent.setup()
    const NEW_PARTY = 'dddddddd-0000-4000-8000-000000000010'
    const NEW_ACCOUNT = 'eeeeeeee-0000-4000-8000-000000000011'
    const calls = serve({
      counterparties: (call) => jsonResponse(counterpartyPage(call.url.includes('q=Yeni')
        ? [counterpartyRow(NEW_PARTY, NEW_ACCOUNT, 'C-900', 'SENTETIK Yeni')] : [])),
    }, () => jsonResponse(succeeded(proposedSet({ partyId: NEW_PARTY, companyAccountId: NEW_ACCOUNT }))))
    renderPage({ canPropose: true })
    await user.click(await screen.findByRole('button', { name: T.newHeading }))
    const section = screen.getByTestId('finance-credit-limit-new')
    // No identity is typed: the box searches Cari's list.
    expect(within(section).queryByRole('textbox')).toBeNull()
    await user.click(within(section).getByRole('button', { name: T.open }))
    expect(within(section).getByText(T.partyRequired)).not.toBeNull()

    const box = within(section).getByRole('combobox', { name: T.party })
    await user.type(box, 'Yeni{Enter}')
    await waitFor(() => expect(calls.some((call) => call.url.includes('/counterparties') && call.url.includes('q=Yeni')
      && call.company === CL_COMPANY)).toBe(true))
    await user.click(await within(section).findByRole('option', { name: 'C-900 - SENTETIK Yeni' }))
    await user.click(within(section).getByRole('button', { name: T.open }))
    const form = section.querySelector('form[data-form="propose"]') as HTMLFormElement
    expect(form).not.toBeNull()
    await user.selectOptions(await within(form).findByLabelText(T.currency), CL_CURRENCY)
    await user.type(within(form).getByLabelText(T.amount), '50000')
    await user.click(within(form).getByRole('button', { name: T.proposeSubmit }))
    expect(await within(form).findByText(CREDIT_LIMIT_SUCCESS.propose)).not.toBeNull()
    expect(posts(calls)[0].body).toEqual({ partyId: NEW_PARTY, companyAccountId: NEW_ACCOUNT, kind: 'Set', currencyId: CL_CURRENCY,
      amount: '50000', expectedRevision: '0' })
  })
})
