import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { decodeOpeningLateLedgerDecision, decodeOpeningLateLedgerView } from './OpeningLateLedgerContract'
import { openingLateLedgerKeyStoreKey } from './OpeningLateLedgerHttp'
import { OpeningLateLedgerPanel } from './OpeningLateLedgerPanel'
import {
  OPENING_LATE_LEDGER_MAPPED_CODES,
  OPENING_LATE_LEDGER_TEXT as T,
  OPENING_LEDGER_WAITING_TEXT,
  openingLateLedgerDeadlineText,
  openingLateLedgerIstanbulDay,
  openingLateLedgerProblemText,
} from './OpeningLateLedgerText'
import { openItemOpeningIssueText } from './OpenItemOpeningBatchText'
import { instrumentOpeningIssueText } from './InstrumentOpeningBatchText'

// Synthetic consumer tests (FNS-D310), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0 }),
}))

const COMPANY = '11111111-2222-4333-8444-555555555555'
const BATCH = '9d1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d'
const DECISION = 'ab2c3d4e-5f6a-4b7c-8d9e-1f2a3b4c5d6e'
const SHA = 'b'.repeat(64)
const ACTOR = 'SENTETIK-onaylayan'
const BINDING = { sessionBinding: 'SENTETIK-oturum', actorId: ACTOR, companyId: COMPANY }
const PATH = '/api/v1/finance/opening-late-ledger-days'

const line = (lineNumber: number, overrides: Record<string, unknown> = {}) => ({
  lineNumber, documentNumber: `SNT-${lineNumber}`, partyCode: 'CAR-000971', partyName: 'SENTETIK KAPSAM', amount: '1250.75',
  currencyCode: 'TRY', reasonCode: 'opening_ledger_decision_required', ...overrides,
})
const decision = (overrides: Record<string, unknown> = {}) => ({
  id: DECISION, batchKind: 'openItems', batchId: BATCH, sequence: 1, ledgerOn: '2027-01-05', reason: 'SENTETIK gec satir',
  notInOpening: true, status: 'Proposed', proposedBy: 'SENTETIK-oneren', proposedAtUtc: '2027-01-06T08:00:00+00:00',
  decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedLastDay: '2027-01-15', appliedLastDayVersion: 7,
  lineNumber: 3, contentSha256: SHA, batchVersion: 4, ...overrides,
})
const settled = (status: 'Approved' | 'Rejected', overrides: Record<string, unknown> = {}) => decision({ status, version: 2,
  decidedBy: ACTOR, decidedAtUtc: '2027-01-06T09:00:00+00:00', decisionReason: status === 'Rejected' ? 'SENTETIK ret' : null, ...overrides })
const view = (overrides: Record<string, unknown> = {}) => ({
  batchKind: 'openItems', batchId: BATCH, batchVersion: 4, contentSha256: SHA, items: [], deadlineState: 'Open',
  lastDay: '2027-01-15', waitingLines: [line(2), line(3)], waitingTotal: 2, ...overrides,
})

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })

interface Call { readonly url: string; readonly method: string; readonly key: string | undefined; readonly body: unknown }

function serve(answer: (call: Call) => Response | Promise<Response>) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    const call: Call = { url, method: init.method ?? 'GET', key: ((init.headers ?? {}) as Record<string, string>)['Idempotency-Key'],
      body: typeof init.body === 'string' ? JSON.parse(init.body) : null }
    calls.push(call)
    return answer(call)
  }))
  return calls
}
const posts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST')
const stateOf = (kind: string) => document.querySelector(`[data-state="${kind}"]`)

let clients: QueryClient[] = []
const onDecided = vi.fn()

function renderPanel(canPropose: boolean, canDecide: boolean, actorId = ACTOR) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  return render(<QueryClientProvider client={client}>
    <OpeningLateLedgerPanel binding={{ ...BINDING, actorId }} namespace="SENTETIK-ns" batchKind="openItems" batchId={BATCH}
      canPropose={canPropose} canDecide={canDecide} onDecided={onDecided} />
  </QueryClientProvider>)
}

async function fill() {
  await userEvent.click(await screen.findByLabelText(T.selectLine(3)))
  fireEvent.change(screen.getByLabelText(T.ledgerOnLabel), { target: { value: '2027-01-05' } })
  await userEvent.type(screen.getByLabelText(T.reasonLabel), ' SENTETIK gec satir ')
  await userEvent.click(screen.getByLabelText(T.statementLabel))
}
const click = (name: string) => userEvent.click(screen.getByRole('button', { name }))

beforeEach(() => { boundary.report.mockClear(); onDecided.mockClear(); sessionStorage.clear() })
afterEach(() => {
  cleanup()
  clients.forEach((client) => client.clear())
  clients = []
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('geç defter günü sözleşmesi', () => {
  it('decodes the view and refuses missing, extra, mistyped and contradictory fields', () => {
    expect(decodeOpeningLateLedgerView(view({ items: [decision({ lineNumber: 2, sequence: 4 }), settled('Rejected'), decision({ sequence: 2 })] }))).not.toBeNull()
    expect(decodeOpeningLateLedgerView(view({ deadlineState: 'NotConfigured', lastDay: null }))).not.toBeNull()
    const { waitingTotal: _omitted, ...missing } = view()
    for (const bad of [missing, { ...view(), extra: 1 }, view({ batchVersion: '4' }), view({ contentSha256: 'x' }), view({ deadlineState: 'open' }),
      view({ lastDay: null }), view({ deadlineState: 'Unavailable' }), view({ lastDay: '2027-02-30' }), view({ waitingTotal: 3 }),
      view({ waitingLines: [line(3), line(2)] }), view({ waitingLines: [line(2, { amount: 10 }), line(3)] }),
      view({ items: [decision({ batchKind: 'instruments' })] }), view({ items: [settled('Approved', { sequence: 2 }), decision()] }),
      view({ items: [decision(), decision({ lineNumber: 2 })] }), view({ items: [decision(), decision({ sequence: 2 })] }), null, []])
      expect(decodeOpeningLateLedgerView(bad)).toBeNull()
    for (const bad of [decision({ lineNumber: 0 }), decision({ lineNumber: [3] }), decision({ notInOpening: false }),
      decision({ decidedBy: ACTOR }), settled('Approved', { decidedAtUtc: null }), settled('Rejected', { decisionReason: null }),
      decision({ appliedLastDay: null }), decision({ version: 0 }), decision({ appliedLastDayVersion: null }), decision({ appliedLastDayVersion: -1 })])
      expect(decodeOpeningLateLedgerDecision(bad)).toBeNull()
    // The agreed last day that nobody changed has version 0.
    expect(decodeOpeningLateLedgerDecision(decision({ appliedLastDayVersion: 0 }))?.appliedLastDayVersion).toBe(0)
  })

  it('maps every code of the routes and of a waiting line, also in both opening file panels', () => {
    const codes = ['already_decided', 'already_proposed', 'batch_changed', 'day_invalid', 'deadline_not_configured', 'idempotency_conflict',
      'lines_invalid', 'not_found', 'not_needed', 'owner_unavailable', 'period_not_open', 'preparer_decision', 'reason_required',
      'self_decision', 'statement_required', 'validation_failed', 'version_conflict'].map((code) => `opening_late_ledger_${code}`)
    expect([...OPENING_LATE_LEDGER_MAPPED_CODES].sort()).toEqual(codes)
    expect(Object.keys(OPENING_LEDGER_WAITING_TEXT).sort())
      .toEqual(['opening_ledger_day_not_after_cutoff', 'opening_ledger_decision_required', 'opening_ledger_period_not_open'])
    for (const [code, text] of Object.entries(OPENING_LEDGER_WAITING_TEXT))
      expect([openItemOpeningIssueText(code), instrumentOpeningIssueText(code)]).toEqual([text, text])
    // 22:30 UTC is already the next business day in Istanbul.
    expect(openingLateLedgerIstanbulDay('2027-01-15T22:30:00+00:00')).toBe('2027-01-16')
  })
})

describe('geç defter günü ekranı', () => {
  it('shows nothing and reads nothing without either permission', () => {
    const calls = serve(() => json(view()))
    expect(renderPanel(false, false).container.innerHTML).toBe('')
    expect(calls).toHaveLength(0)
  })

  it('asks for each missing answer, then sends one proposal of its own for every chosen line', async () => {
    let stored = view()
    const calls = serve((call) => {
      if (call.method === 'GET') return json(stored)
      const { lineNumber } = call.body as { lineNumber: number }
      if (lineNumber === 3) stored = view({ items: [decision({ lineNumber: 2 }), decision()] })
      return json(decision({ lineNumber }))
    })
    renderPanel(true, false)
    await screen.findByText(openingLateLedgerDeadlineText('Open', '2027-01-15'))
    await click(T.proposeAction)
    expect(screen.getByRole('alert').textContent).toBe(T.linesRequired)
    await fill()
    await userEvent.click(screen.getByLabelText(T.selectLine(2)))
    await userEvent.click(screen.getByLabelText(T.statementLabel))
    await click(T.proposeAction)
    expect(screen.getByRole('alert').textContent).toBe(T.statementRequired)
    expect(posts(calls)).toHaveLength(0)
    await userEvent.click(screen.getByLabelText(T.statementLabel))
    await click(T.proposeAction)
    await screen.findByText(T.proposedResult(2))
    const same = { batchKind: 'openItems', batchId: BATCH, expectedBatchVersion: 4, contentSha256: SHA, ledgerOn: '2027-01-05',
      reason: 'SENTETIK gec satir', notInOpening: true }
    expect(posts(calls).map((call) => [call.url, call.body])).toEqual([2, 3].map((lineNumber) => [PATH, { ...same, lineNumber }]))
    expect(new Set(posts(calls).map((call) => call.key)).size).toBe(2)
    // Both proposals are open: no second one for these lines, and the proposer has no decision buttons.
    await waitFor(() => expect(screen.getAllByText(T.waitingDecision)).toHaveLength(2))
    expect(screen.queryByRole('button', { name: T.proposeAction })).toBeNull()
    expect(screen.queryByRole('button', { name: T.approveAction })).toBeNull()
    expect(calls[0].url).toBe(`${PATH}/openItems/${BATCH}`)
    expect(onDecided).not.toHaveBeenCalled()
  })

  it('stops at the first refused line and says which lines were recorded', async () => {
    const calls = serve((call) => call.method === 'GET' ? json(view({ waitingLines: [line(2), line(3), line(4)], waitingTotal: 3 }))
      : (call.body as { lineNumber: number }).lineNumber === 2 ? json(decision({ lineNumber: 2 }))
        : json({ code: 'opening_late_ledger_lines_invalid' }, 422))
    renderPanel(true, false)
    await fill()
    await userEvent.click(screen.getByLabelText(T.selectAll))
    await click(T.proposeAction)
    await screen.findByText(`${T.stoppedAt(3, 1)} ${openingLateLedgerProblemText(422, 'opening_late_ledger_lines_invalid')}`)
    expect(posts(calls)).toHaveLength(2)
    await waitFor(() => expect(calls.filter((call) => call.method === 'GET')).toHaveLength(2))
  })

  it('sends no further line after the person has left the screen', async () => {
    let answer: (response: Response) => void = () => undefined
    const calls = serve((call) => call.method === 'GET' ? json(view()) : new Promise<Response>((resolve) => { answer = resolve }))
    renderPanel(true, false)
    await fill()
    await userEvent.click(screen.getByLabelText(T.selectLine(2)))
    await click(T.proposeAction)
    await screen.findByText(T.sending(0, 2))
    cleanup()
    answer(json(decision({ lineNumber: 2 })))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(posts(calls)).toHaveLength(1)
  })

  it('selects and clears every waiting line at once and says when the list is cut', async () => {
    const lines = Array.from({ length: 1000 }, (_, index) => line(index + 2))
    expect(decodeOpeningLateLedgerView(view({ waitingLines: lines, waitingTotal: 1200 }))).not.toBeNull()
    serve(() => json(view()))
    renderPanel(true, false)
    const all = await screen.findByLabelText(T.selectAll)
    await userEvent.click(all)
    expect((screen.getByLabelText(T.selectLine(2)) as HTMLInputElement).checked).toBe(true)
    await userEvent.click(all)
    expect((screen.getByLabelText(T.selectLine(3)) as HTMLInputElement).checked).toBe(false)
  })

  it.each([['NotConfigured', null], ['Unavailable', null]] as const)(
    'offers no proposal while the last day is %s, and still lists the lines', async (deadlineState, lastDay) => {
      serve(() => json(view({ deadlineState, lastDay })))
      renderPanel(true, true)
      await screen.findByText(openingLateLedgerDeadlineText(deadlineState, lastDay))
      expect(screen.getByRole('table', { name: T.waitingTitle })).toBeTruthy()
      expect(screen.queryByRole('button', { name: T.proposeAction })).toBeNull()
      expect(screen.queryByLabelText(T.selectAll)).toBeNull()
    })

  it('still takes a proposal after the last day and shows the approver that it came after it', async () => {
    serve(() => json(view({ deadlineState: 'Passed', items: [decision({ proposedAtUtc: '2027-01-15T22:30:00+00:00' })] })))
    renderPanel(true, true)
    await screen.findByText(openingLateLedgerDeadlineText('Passed', '2027-01-15'))
    expect(screen.getByText(T.afterLastDay)).toBeTruthy()
    // Line 3 has its open proposal; only line 2 can be chosen.
    expect(screen.queryByLabelText(T.selectLine(3))).toBeNull()
    expect(screen.getByLabelText(T.selectLine(2))).toBeTruthy()
    expect(screen.getByRole('button', { name: T.proposeAction })).toBeTruthy()
  })

  it('decides the chosen proposal only, one at a time', async () => {
    const other = 'cd3e4f5a-6b7c-4d8e-9f0a-2b3c4d5e6f7a'
    const calls = serve((call) => json(call.method === 'GET'
      ? view({ items: [decision({ lineNumber: 2, id: other }), decision()] }) : settled('Approved')))
    renderPanel(false, true)
    expect(await screen.findByRole('group', { name: T.openLine(2) })).toBeTruthy()
    expect(screen.queryByText(T.afterLastDay)).toBeNull()
    await click(T.reviewAction(3))
    const open = screen.getByRole('group', { name: T.openLine(3) })
    expect(within(open).getByText('SNT-3')).toBeTruthy()
    expect(screen.queryByRole('group', { name: T.openLine(2) })).toBeNull()
    await click(T.approveAction)
    await screen.findByText(T.approvedResult)
    expect(posts(calls).map((call) => call.url)).toEqual([`${PATH}/${DECISION}/decision`])
  })

  it('lets another person approve after reading the review route, and tells how the lines are written', async () => {
    let stored = view({ items: [decision()] })
    const calls = serve((call) => {
      if (call.method === 'GET') return json(stored)
      stored = view({ items: [settled('Approved')], waitingLines: [], waitingTotal: 0 })
      return json(settled('Approved'))
    })
    renderPanel(false, true)
    const open = await screen.findByRole('group', { name: T.openLine(3) })
    expect(within(open).getByText('1250.75 TRY')).toBeTruthy()
    expect(within(open).getByText('15.01.2027')).toBeTruthy()
    await click(T.approveAction)
    await screen.findByText(T.approvedResult)
    expect(posts(calls)[0]).toMatchObject({ url: `${PATH}/${DECISION}/decision`, body: { approve: true, expectedVersion: 1, reason: null } })
    expect(calls[0].url).toBe(`${PATH}/openItems/${BATCH}/review`)
    expect(onDecided).toHaveBeenCalledTimes(1)
    expect(await screen.findByRole('table', { name: T.historyTitle })).toBeTruthy()
    expect(screen.getByText(T.waitingEmpty)).toBeTruthy()
  })

  it('rejects only with a reason; a line that no longer waits can only be rejected; the proposer decides nothing', async () => {
    const calls = serve((call) => json(call.method === 'GET' ? view({ batchVersion: 5, items: [decision({ lineNumber: 4 })] }) : settled('Rejected', { lineNumber: 4 })))
    renderPanel(true, true)
    await screen.findByText(T.lineMoved)
    expect((screen.getByRole('button', { name: T.approveAction }) as HTMLButtonElement).disabled).toBe(true)
    await click(T.rejectAction)
    expect(screen.getByRole('alert').textContent).toBe(T.rejectNeedsReason)
    await userEvent.type(screen.getByLabelText(T.decisionReasonLabel), 'SENTETIK ret')
    await click(T.rejectAction)
    await screen.findByText(T.rejectedResult)
    expect(posts(calls)[0].body).toEqual({ approve: false, expectedVersion: 1, reason: 'SENTETIK ret' })
    cleanup()
    renderPanel(true, true, 'SENTETIK-oneren')
    await screen.findByText(T.ownProposal)
    expect(screen.queryByRole('button', { name: T.rejectAction })).toBeNull()
  })

  it('approves no line whose detail the cut list left out; it can still be rejected', async () => {
    const waitingLines = Array.from({ length: 1000 }, (_, index) => line(index + 2))
    const calls = serve((call) => json(call.method === 'GET'
      ? view({ waitingLines, waitingTotal: 1600, items: [decision({ lineNumber: 1500 })] }) : settled('Rejected', { lineNumber: 1500 })))
    renderPanel(false, true)
    await screen.findByText(T.lineUnread, undefined, { timeout: 10000 })
    expect(screen.queryByText(T.lineMoved)).toBeNull()
    expect((screen.getByRole('button', { name: T.approveAction }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.change(screen.getByLabelText(T.decisionReasonLabel), { target: { value: 'SENTETIK ret' } })
    fireEvent.click(screen.getByRole('button', { name: T.rejectAction }))
    await screen.findByText(T.rejectedResult, undefined, { timeout: 10000 })
    expect(posts(calls).map((call) => call.body)).toEqual([{ approve: false, expectedVersion: 1, reason: 'SENTETIK ret' }])
  }, 30000)

  it('shows a conflict with its reason, reads again and drops the key', async () => {
    const calls = serve((call) => call.method === 'GET' ? json(view({ items: [decision()] }))
      : json({ code: 'opening_late_ledger_preparer_decision' }, 409))
    renderPanel(false, true)
    await screen.findByRole('group', { name: T.openLine(3) })
    await click(T.approveAction)
    await screen.findByText(`${T.stoppedAt(3, 0)} ${openingLateLedgerProblemText(409, 'opening_late_ledger_preparer_decision')}`)
    await waitFor(() => expect(calls.filter((call) => call.method === 'GET')).toHaveLength(2))
    expect(sessionStorage.getItem(openingLateLedgerKeyStoreKey(BINDING, 'decide', DECISION)!)).toBeNull()
    expect(onDecided).not.toHaveBeenCalled()
  })

  it('keeps the same key after an unknown outcome and accepts the replay only with both headers', async () => {
    let attempt = 0
    const calls = serve((call) => {
      if (call.method === 'GET') return json(view())
      attempt += 1
      if (attempt === 1) return new Response(null, { status: 503 })
      return json(decision(), 200, attempt === 2 ? { 'Idempotency-Replayed': 'true' }
        : { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-ilk' })
    })
    renderPanel(true, false)
    await fill()
    await click(T.proposeAction)
    await screen.findByText(T.unknownOutcome)
    expect((screen.getByRole('button', { name: T.proposeAction }) as HTMLButtonElement).disabled).toBe(true)
    await click(T.resendAction)
    await waitFor(() => expect(posts(calls)).toHaveLength(2))
    await screen.findByText(T.unknownOutcome)
    await click(T.resendAction)
    await screen.findByText(new RegExp(T.replayed.replace('.', '\\.')))
    expect(new Set(posts(calls).map((call) => call.key)).size).toBe(1)
    expect(posts(calls)[2].body).toEqual(posts(calls)[0].body)
  })

  it.each([[401, 'unauthenticated', true], [403, 'forbidden', true], [404, 'not-found', false], [503, 'service-unavailable', false]] as const)(
    'shows a read answered %i as its own state', async (status, kind, reported) => {
      serve(() => new Response(null, { status }))
      renderPanel(true, true)
      await waitFor(() => expect(stateOf(kind)).not.toBeNull())
      expect(boundary.report).toHaveBeenCalledTimes(reported ? 1 : 0)
      expect(screen.queryByRole('table')).toBeNull()
    })

  it('shows loading, a lost connection and another batch\'s body as their own states', async () => {
    serve(() => new Promise<Response>(() => undefined))
    renderPanel(true, true)
    expect(stateOf('initial-loading')).not.toBeNull()
    cleanup()
    serve(() => { throw new TypeError('SENTETIK') })
    renderPanel(true, true)
    await waitFor(() => expect(stateOf('network-error')).not.toBeNull())
    cleanup()
    serve(() => json(view({ batchId: DECISION })))
    renderPanel(true, true)
    await waitFor(() => expect(stateOf('malformed-response')).not.toBeNull())
  })
})
