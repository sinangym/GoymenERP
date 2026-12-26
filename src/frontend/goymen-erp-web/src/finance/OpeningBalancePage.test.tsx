import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { NUMBER_ENTRY_TEXT } from '../shared/number/numberEntryText'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { openingBalanceAttemptStoreKey, PROPOSAL_TARGET } from './OpeningBalanceCommand'
import { OpeningBalancePage } from './OpeningBalancePage'
import {
  OPENING_BALANCE_DIRECTION,
  OPENING_BALANCE_REVERSAL_STATUS,
  OPENING_BALANCE_SUCCESS,
  OPENING_BALANCE_TARGET,
  OPENING_BALANCE_TEXT as T,
  OPENING_PERIOD_NOTICE,
  OPENING_PERIOD_SETTINGS_LINK,
  openingBalanceIssueText,
  shortOpeningReference,
} from './OpeningBalanceText'
import {
  approved,
  approvedWithReversal,
  currencyCandidates,
  jsonResponse,
  listPage,
  OB_ACCOUNT,
  OB_CASH,
  OB_COMPANY,
  OB_CURRENCY,
  OB_OTHER_COMPANY,
  OB_PARTY,
  obId,
  partyProposed,
  period,
  proposed,
  refusal,
  rejected,
  reversed,
  succeeded,
} from './openingBalanceFixtures'
import { TREASURY_OPENING_TEXT as TT } from './TreasuryOpeningBatchText'
import { approvedTreasuryView, tobJson, treasuryLines, treasuryPreview, treasuryView } from './treasuryOpeningFixtures'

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
const BINDING = { sessionBinding: SESSION, actorId: ACTOR, companyId: OB_COMPANY }

interface Call {
  readonly url: string
  readonly method: string
  readonly company: string | undefined
  readonly key: string | undefined
  readonly body: unknown
}

type Answer = (call: Call) => Response | Promise<Response>

/** Reads answer from `reads` by path; every POST goes to `command`. */
function serve(reads: { period?: Answer; list?: Answer; currencies?: Answer }, command?: Answer) {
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
    if (url.endsWith('/period')) return (reads.period ?? (() => jsonResponse(period())))(call)
    if (url.endsWith('/currency-candidates')) return (reads.currencies ?? (() => jsonResponse(currencyCandidates())))(call)
    return (reads.list ?? (() => jsonResponse(listPage([proposed()]))))(call)
  }))
  return calls
}

const posts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST')
const listReads = (calls: readonly Call[]) =>
  calls.filter((call) => call.method === 'GET' && /\/finance\/opening-balances$/.test(call.url))

function signIn(companyId: string | null = OB_COMPANY, sessionBinding: string | null = SESSION) {
  shell.state = {
    activeContext: { scopeMode: companyId === null ? 'group' : 'single', companyId, userId: ACTOR },
    routeEntryGeneration: 0,
    sessionBinding,
  }
}

function renderPage(canPropose = false, canApprove = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}>
    <MemoryRouter><OpeningBalancePage canPropose={canPropose} canApprove={canApprove} /></MemoryRouter>
  </QueryClientProvider>)
}

const root = () => screen.getByTestId('finance-opening-balances')
const row = async (id: string) => {
  await screen.findByRole('table', { name: T.listCaption })
  const found = root().querySelector(`[data-opening="${id}"]`) as HTMLElement | null
  expect(found).not.toBeNull()
  return found as HTMLElement
}
const form = (name: string) => {
  const found = root().querySelector(`form[data-form="${name}"]`) as HTMLElement | null
  expect(found).not.toBeNull()
  return found as HTMLElement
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

describe('OpeningBalancePage period gate', () => {
  it('asks for a single company and reads nothing in a group context', () => {
    signIn(null)
    const calls = serve({})
    renderPage(true, true)
    expect(root().querySelector('[data-state="no-authorized-company"]')).not.toBeNull()
    expect(calls).toHaveLength(0)
  })

  it.each(['Closed', 'Unavailable'] as const)('shows only the notice while the period is %s', async (state) => {
    const calls = serve({ period: () => jsonResponse(period(state)) })
    renderPage(true, true)
    const notice = await screen.findByText(OPENING_PERIOD_NOTICE[state])
    expect(notice.getAttribute('data-period')).toBe(state)
    expect(root().querySelector('table')).toBeNull()
    expect(root().querySelector('form')).toBeNull()
    expect(listReads(calls)).toHaveLength(0)
    expect(calls.some((call) => call.url.endsWith('/currency-candidates'))).toBe(false)
    // Ekran kontrolü 14 Aralık: an undefined or unreadable period points to the Settings screen; a closed one does not.
    const link = screen.queryByRole('link', { name: OPENING_PERIOD_SETTINGS_LINK })
    if (state === 'Unavailable') expect(link?.getAttribute('href')).toBe('/ayarlar/finans-acilis-donemi')
    else expect(link).toBeNull()
  })

  it('shows an unreadable period as an error and reports 403 to the boundary', async () => {
    serve({ period: () => new Response(null, { status: 403 }) })
    renderPage(true, true)
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 }))
    expect(root().querySelector('table')).toBeNull()
    expect(root().querySelector('form')).toBeNull()
  })

  it('shows a malformed period as malformed, never as open', async () => {
    serve({ period: () => jsonResponse(period('Open', null)) })
    renderPage(true, true)
    await waitFor(() => expect(root().querySelector('[data-state="malformed-response"]')).not.toBeNull())
    expect(root().querySelector('form')).toBeNull()
  })
})

describe('OpeningBalancePage list', () => {
  it('shows the openings for the verified company and no command to a reader', async () => {
    const calls = serve({ list: () => jsonResponse(listPage([proposed(), partyProposed(), approved(), rejected()])) })
    renderPage()
    const cash = await row(proposed().id)
    expect(cash.getAttribute('data-status')).toBe('Proposed')
    expect(cash.textContent).toContain('150.000,50')
    // A recorded party opening stays readable: its target, its party and direction. The page carried no
    // party name for it, so the row says the party is not shown, never an id fragment (screen review G4).
    const party = await row(partyProposed().id)
    expect(party.textContent).toContain(OPENING_BALANCE_TARGET.PartyAccount)
    expect(party.textContent).toContain(T.partyHidden)
    expect(party.textContent).not.toContain(shortOpeningReference(OB_PARTY))
    expect(cash.textContent).toContain(T.targetNameMissing)
    expect(cash.textContent).not.toContain(shortOpeningReference(OB_CASH))
    expect(party.textContent).toContain(OPENING_BALANCE_DIRECTION.Debit)
    const rejectedRow = await row(rejected().id)
    expect(rejectedRow.textContent).toContain('SENTETIK red gerekçesi')
    expect(calls.filter((call) => call.method === 'GET').every((call) => call.company === OB_COMPANY)).toBe(true)
    expect(root().querySelector('form')).toBeNull()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(calls.some((call) => call.url.endsWith('/currency-candidates'))).toBe(false)
  })

  it('names the cash or bank account and the party from the page, not by id fragments', async () => {
    const bank = approved({ targetKind: 'BankAccount', targetId: OB_ACCOUNT })
    serve({ list: () => jsonResponse(listPage([proposed(), partyProposed(), bank], OB_COMPANY,
      [{ partyId: OB_PARTY, code: 'C-SENTETIK-01', legalName: 'SENTETIK Cari A.Ş.', tradeName: null }],
      [{ targetKind: 'CashAccount', targetId: OB_CASH, displayName: 'SENTETIK Merkez Kasa' },
        { targetKind: 'BankAccount', targetId: OB_ACCOUNT, displayName: 'SENTETIK Banka TL' }])) })
    renderPage()
    const cash = await row(proposed().id)
    expect(cash.textContent).toContain(OPENING_BALANCE_TARGET.CashAccount)
    expect(cash.textContent).toContain('SENTETIK Merkez Kasa')
    expect(cash.textContent).not.toContain(T.targetNameMissing)
    expect((await row(bank.id)).textContent).toContain('SENTETIK Banka TL')
    const party = await row(partyProposed().id)
    expect(party.textContent).toContain('C-SENTETIK-01 - SENTETIK Cari A.Ş.')
    expect(party.textContent).not.toContain(T.partyHidden)
    // A party target is named by the Cari column; the account list carries no name for it, even when a bank
    // account shares its target id.
    expect(party.textContent).not.toContain(T.targetNameMissing)
    expect(party.textContent).not.toContain('SENTETIK Banka TL')
  })

  it('shows the trade name with the party and never names a target from another kind', async () => {
    const bank = approved({ targetKind: 'BankAccount', targetId: OB_CASH })
    serve({ list: () => jsonResponse(listPage([proposed(), partyProposed(), bank], OB_COMPANY,
      [{ partyId: OB_PARTY, code: 'C-SENTETIK-01', legalName: 'SENTETIK Cari A.Ş.', tradeName: 'SENTETIK Ticari' }],
      // Only a bank account carries this id; the cash opening with the same id has no name on the page.
      [{ targetKind: 'BankAccount', targetId: OB_CASH, displayName: 'SENTETIK Banka TL' }])) })
    renderPage()
    expect((await row(partyProposed().id)).textContent)
      .toContain('C-SENTETIK-01 - SENTETIK Cari A.Ş. (SENTETIK Ticari)')
    const cash = await row(proposed().id)
    expect(cash.textContent).toContain(T.targetNameMissing)
    expect(cash.textContent).not.toContain('SENTETIK Banka TL')
    expect((await row(bank.id)).textContent).toContain('SENTETIK Banka TL')
    expect(screen.queryByRole('columnheader', { name: 'Hedef kimliği' })).toBeNull()
  })

  it('shows an empty list as empty', async () => {
    serve({ list: () => jsonResponse(listPage([])) })
    renderPage()
    expect(await screen.findByText(T.listEmpty)).not.toBeNull()
  })

  it('offers no decision on the caller\'s own proposal or on a decided opening', async () => {
    serve({ list: () => jsonResponse(listPage([proposed({ isOwnProposal: true }), approved()])) })
    renderPage(false, true)
    const own = await row(proposed().id)
    expect(own.querySelector('[data-own-proposal="true"]')).not.toBeNull()
    expect(within(own).queryByRole('button', { name: T.approve })).toBeNull()
    expect(within(await row(approved().id)).queryByRole('button', { name: T.approve })).toBeNull()
  })
})

describe('OpeningBalancePage decisions', () => {
  it('approves with the version looked at and reloads the reads after success', async () => {
    const user = userEvent.setup()
    const calls = serve({}, () => jsonResponse(succeeded(approved({ id: proposed().id }))))
    renderPage(false, true)
    const target = await row(proposed().id)
    await user.click(within(target).getByRole('button', { name: T.approve }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS.approve)).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(new RegExp(`/finance/opening-balances/${proposed().id}/approve$`))
    expect(post.body).toEqual({ expectedVersion: '1' })
    expect(post.key).toMatch(/^[0-9a-f]{32}$/)
    expect(post.company).toBe(OB_COMPANY)
    await waitFor(() => expect(listReads(calls).length).toBeGreaterThan(1))
  })

  it('shows a version conflict with a reload action', async () => {
    const user = userEvent.setup()
    serve({}, () => jsonResponse(refusal('VersionConflict', [{ field: 'expectedVersion', code: 'version_conflict' }]), 409))
    renderPage(false, true)
    await user.click(within(await row(proposed().id)).getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.outcome.VersionConflict)).not.toBeNull()
    expect(screen.getByRole('button', { name: T.reload })).not.toBeNull()
  })

  it('shows the server refusing a proposer\'s own decision by its code', async () => {
    const user = userEvent.setup()
    serve({}, () => jsonResponse(refusal('ValidationFailed', [{ field: '', code: 'finance_approver_is_proposer' }]), 422))
    renderPage(false, true)
    await user.click(within(await row(proposed().id)).getByRole('button', { name: T.approve }))
    expect(await screen.findByText(openingBalanceIssueText('finance_approver_is_proposer'))).not.toBeNull()
  })

  it('requires a reason to reject and sends it trimmed with the version', async () => {
    const user = userEvent.setup()
    const calls = serve({}, () => jsonResponse(succeeded(rejected({ id: proposed().id }))))
    renderPage(false, true)
    await user.click(within(await row(proposed().id)).getByRole('button', { name: T.rejectOpen }))
    const reject = form('reject')
    await user.click(within(reject).getByRole('button', { name: T.rejectSubmit }))
    expect(await within(reject).findByText(T.rejectReasonRequired)).not.toBeNull()
    expect(posts(calls)).toHaveLength(0)
    await user.type(within(reject).getByLabelText(T.rejectReason), '  SENTETIK red gerekçesi  ')
    await user.click(within(reject).getByRole('button', { name: T.rejectSubmit }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS.reject)).not.toBeNull()
    expect(posts(calls)[0].body).toEqual({ expectedVersion: '1', reason: 'SENTETIK red gerekçesi' })
  })

  it('keeps the key of an unknown approval and resends the same command with it', async () => {
    const user = userEvent.setup()
    let answer: Response = new Response(null, { status: 503 })
    const calls = serve({}, () => answer)
    renderPage(false, true)
    await user.click(within(await row(proposed().id)).getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknownTitle)).not.toBeNull()
    const storeKey = openingBalanceAttemptStoreKey(BINDING, 'approve', proposed().id)
    expect(storeKey).not.toBeNull()
    expect(sessionStorage.getItem(storeKey as string)).not.toBeNull()
    answer = jsonResponse(succeeded(approved({ id: proposed().id })))
    await user.click(screen.getByRole('button', { name: T.resend }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS.approve)).not.toBeNull()
    const [first, second] = posts(calls)
    expect(second.key).toBe(first.key)
    expect(second.body).toEqual(first.body)
    expect(sessionStorage.getItem(storeKey as string)).toBeNull()
  })
})

describe('OpeningBalancePage reversal (FNS-D85)', () => {
  it('offers a proposer the reversal of an approved opening only and sends it with the opening version', async () => {
    const user = userEvent.setup()
    const calls = serve({ list: () => jsonResponse(listPage([proposed(), approved(), approvedWithReversal({}, {
      id: 'aaaaaaaa-0000-4000-8000-000000000006' }), reversed()])) },
    () => jsonResponse(succeeded(approvedWithReversal())))
    renderPage(true, false)
    expect(within(await row(proposed().id)).queryByRole('button', { name: T.reversalOpen })).toBeNull()
    expect(within(await row('aaaaaaaa-0000-4000-8000-000000000006')).queryByRole('button', { name: T.reversalOpen }))
      .toBeNull()
    const done = await row(reversed().id)
    expect(within(done).queryByRole('button', { name: T.reversalOpen })).toBeNull()
    expect(done.textContent).toContain(OPENING_BALANCE_REVERSAL_STATUS.Approved)
    await user.click(within(await row(approved().id)).getByRole('button', { name: T.reversalOpen }))
    const reversal = form('reversal-propose')
    await user.click(within(reversal).getByRole('button', { name: T.reversalSubmit }))
    expect(await within(reversal).findByText(T.reversalReasonRequired)).not.toBeNull()
    expect(posts(calls)).toHaveLength(0)
    await user.type(within(reversal).getByLabelText(T.reversalReason), '  SENTETIK ters kayıt gerekçesi  ')
    await user.click(within(reversal).getByRole('button', { name: T.reversalSubmit }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS['reversal-propose'])).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(new RegExp(`/finance/opening-balances/${approved().id}/reversal$`))
    expect(post.body).toEqual({ expectedVersion: '2', reason: 'SENTETIK ters kayıt gerekçesi' })
    expect(post.key).toMatch(/^[0-9a-f]{32}$/)
  })

  it('approves another person\'s reversal with the reversal version', async () => {
    const user = userEvent.setup()
    const calls = serve({ list: () => jsonResponse(listPage([approvedWithReversal()])) },
      () => jsonResponse(succeeded(reversed({ id: approved().id }))))
    renderPage(false, true)
    const target = await row(approved().id)
    expect(target.getAttribute('data-reversal')).toBe('Proposed')
    await user.click(within(target).getByRole('button', { name: T.reversalApprove }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS['reversal-approve'])).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(new RegExp(`/finance/opening-balances/${approved().id}/reversal/approve$`))
    expect(post.body).toEqual({ expectedVersion: '1' })
  })

  it('rejects a reversal with a reason and the reversal version', async () => {
    const user = userEvent.setup()
    const calls = serve({ list: () => jsonResponse(listPage([approvedWithReversal({ version: '4' })])) },
      () => jsonResponse(succeeded(approvedWithReversal({
        status: 'Rejected', decidedAtUtc: '2026-11-15T11:00:00+00:00', rejectionReason: 'SENTETIK red', version: '5',
      }))))
    renderPage(false, true)
    await user.click(within(await row(approved().id)).getByRole('button', { name: T.reversalRejectOpen }))
    const reject = form('reversal-reject')
    await user.type(within(reject).getByLabelText(T.rejectReason), 'SENTETIK red')
    await user.click(within(reject).getByRole('button', { name: T.rejectSubmit }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS['reversal-reject'])).not.toBeNull()
    const [post] = posts(calls)
    expect(post.url).toMatch(new RegExp(`/finance/opening-balances/${approved().id}/reversal/reject$`))
    expect(post.body).toEqual({ expectedVersion: '4', reason: 'SENTETIK red' })
  })

  it('offers no decision on the caller\'s own reversal', async () => {
    serve({ list: () => jsonResponse(listPage([approvedWithReversal({ isOwnProposal: true })])) })
    renderPage(false, true)
    const own = await row(approved().id)
    expect(own.querySelector('[data-own-reversal="true"]')).not.toBeNull()
    expect(within(own).queryByRole('button', { name: T.reversalApprove })).toBeNull()
    expect(within(own).queryByRole('button', { name: T.reversalRejectOpen })).toBeNull()
  })

  it('shows the server refusing a second live reversal by its code', async () => {
    const user = userEvent.setup()
    serve({ list: () => jsonResponse(listPage([approved()])) },
      () => jsonResponse(refusal('ValidationFailed', [{ field: '', code: 'opening_balance_reversal_exists' }]), 422))
    renderPage(true, false)
    await user.click(within(await row(approved().id)).getByRole('button', { name: T.reversalOpen }))
    const reversal = form('reversal-propose')
    await user.type(within(reversal).getByLabelText(T.reversalReason), 'SENTETIK gerekçe')
    await user.click(within(reversal).getByRole('button', { name: T.reversalSubmit }))
    expect(await screen.findByText(openingBalanceIssueText('opening_balance_reversal_exists'))).not.toBeNull()
  })
})

describe('OpeningBalancePage proposal', () => {
  // YOL-D268: "12.500" is never read; the screen stops with the one sentence and sends nothing.
  it('refuses 12.500 with the one sentence and sends nothing', async () => {
    const user = userEvent.setup()
    const calls = serve({})
    renderPage(true)
    const propose = await waitFor(() => form('propose'))
    await within(propose).findByLabelText(T.currency)
    await user.type(within(propose).getByLabelText(T.amount), '12.500')
    await user.click(within(propose).getByRole('button', { name: T.proposeSubmit }))
    expect(within(propose).getByText(`${NUMBER_ENTRY_TEXT.ambiguous} 12 virgül 500 için 12,500 yazın.`)).not.toBeNull()
    expect(posts(calls)).toHaveLength(0)
  })

  it.each([['12500', '12500'], ['12,5', '12.5'], ['843,996', '843.9960']])(
    'sends %s as the system form %s', async (typed, sent) => {
      const user = userEvent.setup()
      const calls = serve({}, () => jsonResponse(succeeded(proposed())))
      renderPage(true)
      const propose = await waitFor(() => form('propose'))
      await user.selectOptions(within(propose).getByLabelText(T.targetKind), 'CashAccount')
      await user.type(within(propose).getByLabelText(T.targetId), OB_CASH)
      await user.selectOptions(await within(propose).findByLabelText(T.currency), OB_CURRENCY)
      await user.type(within(propose).getByLabelText(T.amount), typed)
      await user.type(within(propose).getByLabelText(T.asOfDate), '2026-11-01')
      await user.click(within(propose).getByRole('button', { name: T.proposeSubmit }))
      expect(await screen.findByText(OPENING_BALANCE_SUCCESS.propose)).not.toBeNull()
      expect((posts(calls)[0].body as { amount: string }).amount).toBe(sent)
    })

  it('validates the form and sends nothing while it is invalid', async () => {
    const user = userEvent.setup()
    const calls = serve({})
    renderPage(true)
    const propose = await waitFor(() => form('propose'))
    await within(propose).findByLabelText(T.currency)
    await user.click(within(propose).getByRole('button', { name: T.proposeSubmit }))
    expect(within(propose).getByText(T.targetKindRequired)).not.toBeNull()
    expect(within(propose).getByText(T.currencyRequired)).not.toBeNull()
    expect(within(propose).getByText(T.amountError.required)).not.toBeNull()
    expect(within(propose).getByText(T.asOfDateRequired)).not.toBeNull()
    expect(posts(calls)).toHaveLength(0)
  })

  it('proposes a cash opening without party or direction, the amount as typed', async () => {
    const user = userEvent.setup()
    const calls = serve({}, () => jsonResponse(succeeded(proposed())))
    renderPage(true)
    const propose = await waitFor(() => form('propose'))
    await user.selectOptions(within(propose).getByLabelText(T.targetKind), 'CashAccount')
    await user.type(within(propose).getByLabelText(T.targetId), OB_CASH)
    await user.selectOptions(await within(propose).findByLabelText(T.currency), OB_CURRENCY)
    await user.type(within(propose).getByLabelText(T.amount), '150000,50')
    await user.type(within(propose).getByLabelText(T.asOfDate), '2026-11-01')
    await user.click(within(propose).getByRole('button', { name: T.proposeSubmit }))
    expect(await screen.findByText(OPENING_BALANCE_SUCCESS.propose)).not.toBeNull()
    expect(posts(calls)[0].body).toEqual({ targetKind: 'CashAccount', targetId: OB_CASH, partyId: null,
      currencyId: OB_CURRENCY, direction: null, amount: '150000.50', asOfDate: '2026-11-01' })
    expect(sessionStorage.getItem(openingBalanceAttemptStoreKey(BINDING, 'propose', PROPOSAL_TARGET) as string)).toBeNull()
  })

  it('offers only cash and bank targets and points party openings to the open-item file', async () => {
    serve({})
    renderPage(true)
    const propose = await waitFor(() => form('propose'))
    const kinds = within(propose).getByLabelText(T.targetKind) as HTMLSelectElement
    expect([...kinds.options].map((option) => option.value)).toEqual(['', 'CashAccount', 'BankAccount'])
    expect(within(propose).queryByText(OPENING_BALANCE_TARGET.PartyAccount)).toBeNull()
    expect(within(propose).getByTestId('opening-balance-party-moved').textContent).toContain(T.partyMoved)
    const link = within(propose).getByRole('link', { name: T.partyMovedLink })
    const target = root().querySelector(link.getAttribute('href') as string)
    expect(target?.getAttribute('data-panel')).toBe('open-item-opening')
  })

  it('shows the closed party target refusal by its code', async () => {
    const user = userEvent.setup()
    serve({}, () => jsonResponse(refusal('ValidationFailed',
      [{ field: 'targetKind', code: 'opening_balance_party_target_closed' }]), 422))
    renderPage(true)
    const propose = await waitFor(() => form('propose'))
    await user.selectOptions(within(propose).getByLabelText(T.targetKind), 'CashAccount')
    await user.type(within(propose).getByLabelText(T.targetId), OB_CASH)
    await user.selectOptions(await within(propose).findByLabelText(T.currency), OB_CURRENCY)
    await user.type(within(propose).getByLabelText(T.amount), '10')
    await user.type(within(propose).getByLabelText(T.asOfDate), '2026-11-01')
    await user.click(within(propose).getByRole('button', { name: T.proposeSubmit }))
    const text = openingBalanceIssueText('opening_balance_party_target_closed')
    expect(text).not.toBe(T.outcome.ValidationFailed)
    expect(await screen.findByText(text)).not.toBeNull()
  })

  it('names the missing currency candidates and offers no currency', async () => {
    serve({ currencies: () => jsonResponse(currencyCandidates(OB_COMPANY, [])) })
    renderPage(true)
    expect(await screen.findByText(T.noCurrencies)).not.toBeNull()
    expect(screen.queryByLabelText(T.currency)).toBeNull()
  })

  it('shows a duplicate proposal refusal by its code', async () => {
    const user = userEvent.setup()
    serve({}, () => jsonResponse(refusal('ValidationFailed', [{ field: 'targetId', code: 'opening_balance_exists' }]), 422))
    renderPage(true)
    const propose = await waitFor(() => form('propose'))
    await user.selectOptions(within(propose).getByLabelText(T.targetKind), 'CashAccount')
    await user.type(within(propose).getByLabelText(T.targetId), OB_CASH)
    await user.selectOptions(await within(propose).findByLabelText(T.currency), OB_CURRENCY)
    await user.type(within(propose).getByLabelText(T.amount), '10')
    await user.type(within(propose).getByLabelText(T.asOfDate), '2026-11-01')
    await user.click(within(propose).getByRole('button', { name: T.proposeSubmit }))
    expect(await screen.findByText(openingBalanceIssueText('opening_balance_exists'))).not.toBeNull()
  })
})

describe('OpeningBalancePage open item opening file (P2-e)', () => {
  const panel = () => root().querySelector('[data-panel="open-item-opening"]')

  it('offers the file under the propose answer only while the period is open', async () => {
    const calls = serve({})
    renderPage(true, false)
    await row(proposed().id)
    expect(panel()).not.toBeNull()
    expect(panel()?.querySelector('[data-part="upload"]')).not.toBeNull()
    expect(panel()?.querySelector('[data-part="approvals"]')).toBeNull()
    expect(calls.some((call) => call.url.includes('/open-item-opening-batches'))).toBe(false)
  })

  it('reads the approver queue under the approve answer', async () => {
    const calls = serve({ list: (call) => call.url.endsWith('/open-item-opening-batches/review-queue')
      ? jsonResponse({ items: [] }) : jsonResponse(listPage([proposed()])) })
    renderPage(false, true)
    await row(proposed().id)
    await waitFor(() => expect(panel()?.querySelector('[data-part="approvals"]')).not.toBeNull())
    await waitFor(() => expect(calls.some((call) => call.url.endsWith('/open-item-opening-batches/review-queue'))).toBe(true))
    expect(panel()?.querySelector('[data-part="upload"]')).toBeNull()
  })

  it('is not offered to a reader or while the period is closed', async () => {
    serve({})
    renderPage()
    await row(proposed().id)
    expect(panel()).toBeNull()
    cleanup()
    serve({ period: () => jsonResponse(period('Closed')) })
    renderPage(true, true)
    await screen.findByText(OPENING_PERIOD_NOTICE.Closed)
    expect(panel()).toBeNull()
  })
})

describe('OpeningBalancePage cash / bank opening file (Q-04 B)', () => {
  const panel = () => root().querySelector('[data-panel="treasury-opening"]')

  it('offers the file under the propose answer only while the period is open', async () => {
    const calls = serve({})
    renderPage(true, false)
    await row(proposed().id)
    expect(panel()).not.toBeNull()
    expect(panel()?.querySelector('[data-part="upload"]')).not.toBeNull()
    expect(panel()?.querySelector('[data-part="approvals"]')).toBeNull()
    expect(calls.some((call) => call.url.includes('/treasury-opening-batches'))).toBe(false)
  })

  it('reads the approver queue under the approve answer', async () => {
    const calls = serve({ list: (call) => call.url.endsWith('/treasury-opening-batches/review-queue')
      ? jsonResponse({ items: [] }) : jsonResponse(listPage([proposed()])) })
    renderPage(false, true)
    await row(proposed().id)
    await waitFor(() => expect(panel()?.querySelector('[data-part="approvals"]')).not.toBeNull())
    await waitFor(() => expect(calls.some((call) => call.url.endsWith('/treasury-opening-batches/review-queue'))).toBe(true))
    expect(panel()?.querySelector('[data-part="upload"]')).toBeNull()
  })

  it('is not offered to a reader or while the period is closed', async () => {
    serve({})
    renderPage()
    await row(proposed().id)
    expect(panel()).toBeNull()
    cleanup()
    serve({ period: () => jsonResponse(period('Closed')) })
    renderPage(true, true)
    await screen.findByText(OPENING_PERIOD_NOTICE.Closed)
    expect(panel()).toBeNull()
  })
})

describe('OpeningBalancePage cash / bank opening file across a company switch (Q-04 B)', () => {
  const panel = () => root().querySelector('[data-panel="treasury-opening"]') as HTMLElement | null
  const B_OPENING = obId(2)

  function deferred() {
    let resolve!: (response: Response) => void
    const promise = new Promise<Response>((done) => { resolve = done })
    return { promise, resolve }
  }

  /** `answer` first; else each company's own period, currencies and list (company B's list holds another opening). */
  function serveCompanies(answer: (call: Call) => Response | Promise<Response> | null) {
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
      const answered = answer(call)
      if (answered !== null) return answered
      const company = call.company ?? ''
      if (url.endsWith('/period')) return jsonResponse(period('Open', '7', company))
      if (url.endsWith('/currency-candidates')) return jsonResponse(currencyCandidates(company))
      if (/\/finance\/opening-balances$/.test(url)) {
        return jsonResponse(listPage([company === OB_OTHER_COMPANY ? proposed({ id: B_OPENING, companyId: company }) : proposed()], company))
      }
      return new Response(null, { status: 404 })
    }))
    return calls
  }

  function renderSwitchable(canPropose: boolean, canApprove: boolean) {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
    const tree = () => <QueryClientProvider client={client}>
      <MemoryRouter><OpeningBalancePage canPropose={canPropose} canApprove={canApprove} /></MemoryRouter>
    </QueryClientProvider>
    const view = render(tree())
    return () => view.rerender(tree())
  }

  async function switchToB(rerender: () => void) {
    signIn(OB_OTHER_COMPANY)
    rerender()
    await row(B_OPENING)
  }

  async function settle() {
    for (let turn = 0; turn < 5; turn += 1) await act(async () => { await new Promise((done) => setTimeout(done, 0)) })
  }

  it('does not write company A\'s late preview into company B and sends B\'s preview under B', async () => {
    const late = deferred()
    const calls = serveCompanies((call) => call.method === 'POST' && call.url.endsWith('/treasury-opening-batches/preview')
      ? call.company === OB_COMPANY ? late.promise : tobJson(treasuryPreview({ fileName: 'SENTETIK-sirket-b.csv' }))
      : null)
    const rerender = renderSwitchable(true, false)
    await row(proposed().id)
    await userEvent.upload(within(panel()!).getByLabelText(TT.fileLabel), new File(['SENTETIK\n'], 'SENTETIK-sirket-a.csv', { type: 'text/csv' }))
    await userEvent.click(within(panel()!).getByRole('button', { name: TT.previewAction }))
    await waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.company === OB_COMPANY)).toBe(true))
    expect(within(panel()!).getByRole('button', { name: TT.previewing })).toBeTruthy()

    const atSwitch = calls.length
    await switchToB(rerender)
    late.resolve(tobJson(treasuryPreview({ fileName: 'SENTETIK-sirket-a.csv' })))
    await settle()
    // Company A's answer is not shown on company B's screen: no preview, no A file, the upload is idle.
    expect(screen.queryByText('SENTETIK-sirket-a.csv')).toBeNull()
    expect(screen.queryByText(TT.previewTitle)).toBeNull()
    expect(screen.queryByText('SENTETIK BANKA TL HESABI')).toBeNull()
    expect(within(panel()!).getByRole('button', { name: TT.previewAction })).toBeTruthy()

    await userEvent.upload(within(panel()!).getByLabelText(TT.fileLabel), new File(['SENTETIK\n'], 'SENTETIK-sirket-b.csv', { type: 'text/csv' }))
    await userEvent.click(within(panel()!).getByRole('button', { name: TT.previewAction }))
    expect(await screen.findByText('SENTETIK-sirket-b.csv')).toBeTruthy()
    const afterSwitch = calls.slice(atSwitch)
    expect(afterSwitch.filter((call) => call.method === 'POST').map((call) => [call.url.replace(/^.*\/finance\//, ''), call.company, call.body]))
      .toEqual([['treasury-opening-batches/preview', OB_OTHER_COMPANY, expect.objectContaining({ fileName: 'SENTETIK-sirket-b.csv' })]])
    expect(afterSwitch.length).toBeGreaterThan(1)
    expect(afterSwitch.filter((call) => call.company !== OB_OTHER_COMPANY)).toEqual([])
  })

  it('does not write company A\'s late approval into company B and reads B\'s queue under B', async () => {
    const late = deferred()
    const calls = serveCompanies((call) => {
      if (!call.url.includes('/treasury-opening-batches')) return null
      if (call.method === 'POST') return call.company === OB_COMPANY && call.url.endsWith('/decision') ? late.promise : new Response(null, { status: 503 })
      if (call.url.endsWith('/review-queue')) return tobJson({ items: call.company === OB_COMPANY ? [treasuryView()] : [] })
      if (call.company !== OB_COMPANY) return new Response(null, { status: 404 })
      if (call.url.includes('/review/lines')) return tobJson(treasuryLines())
      if (call.url.endsWith('/review')) return tobJson(treasuryView())
      return new Response(null, { status: 404 })
    })
    const rerender = renderSwitchable(false, true)
    await row(proposed().id)
    await userEvent.click(await within(panel()!).findByRole('button', { name: TT.reviewAction }))
    await userEvent.click(await within(panel()!).findByRole('button', { name: TT.approveAction }))
    await waitFor(() => expect(calls.some((call) => call.url.endsWith('/decision') && call.company === OB_COMPANY)).toBe(true))

    const atSwitch = calls.length
    await switchToB(rerender)
    await waitFor(() => expect(within(panel()!).getByText(TT.queueEmpty)).toBeTruthy())
    late.resolve(tobJson({ batch: approvedTreasuryView(), appliedLines: 2, totalLines: 2 }))
    await settle()
    // Company A's decision answer is not shown on company B's screen, and B's empty queue stays as B read it.
    expect(screen.queryByText(TT.approvedResult(2, 2))).toBeNull()
    expect(panel()!.querySelector('[data-part="review"]')).toBeNull()
    expect(within(panel()!).getByText(TT.queueEmpty)).toBeTruthy()
    const afterSwitch = calls.slice(atSwitch)
    expect(afterSwitch.some((call) => call.url.endsWith('/treasury-opening-batches/review-queue') && call.company === OB_OTHER_COMPANY))
      .toBe(true)
    expect(afterSwitch.filter((call) => call.method === 'POST')).toEqual([])
    // Every request of company B's screen carries B. The unmounted company A screen's own queue refresh after its late
    // decision answer is a read of A's queue under A (A's cache entry, never shown on B's screen); nothing else goes as A.
    for (const call of afterSwitch.filter((each) => each.company !== OB_OTHER_COMPANY)) {
      expect([call.method, call.url.replace(/^.*\/finance\//, ''), call.company])
        .toEqual(['GET', 'treasury-opening-batches/review-queue', OB_COMPANY])
    }
  })
})
