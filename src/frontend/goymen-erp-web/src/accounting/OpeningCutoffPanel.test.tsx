import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ACCOUNTING_CAPABILITY } from './capabilities'
import { OpeningCutoffPanel } from './OpeningCutoffPanel'
import { decodeOpeningCutoff, decodeOpeningCutoffDependence, OPENING_CUTOFF_PATH } from './openingCutoffApi'
import { OPENING_CUTOFF_MAPPED_CODES, OPENING_CUTOFF_TEXT as T, openingCutoffProblemText } from './openingCutoffText'

// Synthetic consumer tests (YOL-D259), NOT_ENV: they prove neither real grants nor a real browser, API or SQL.
const COMPANY = 'aaaaaaaa-0000-4000-8000-000000000001'
const ME = 'a2000000-0000-4000-8000-000000000001'
const OTHER = 'a2000000-0000-4000-8000-000000000002'
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
const shell = vi.hoisted(() => ({ dispatch: vi.fn(), capabilities: [] as string[] }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ routeEntryGeneration: 0, sessionBinding: 'SENTETIK-oturum',
    activeContext: { scopeMode: 'single', companyId: 'aaaaaaaa-0000-4000-8000-000000000001', userId: 'a2000000-0000-4000-8000-000000000001' } }),
  useShellDispatch: () => shell.dispatch,
}))
vi.mock('../shell/shellState', async (original) => ({
  ...await original<typeof import('../shell/shellState')>(),
  contextKey: () => ({}), contextKeyString: () => 'SENTETIK-ns',
  hasCapability: (_state: unknown, id: string) => shell.capabilities.includes(id),
}))

const none = {
  configured: false, cutoffDate: null, status: null, pendingCutoffDate: null, proposedByUserId: null, proposedAtUtc: null,
  approvedByUserId: null, approvedAtUtc: null, approvedProposedByUserId: null, version: '0',
}
const proposed = { ...none, status: 'Proposed', pendingCutoffDate: '2026-12-31', proposedByUserId: OTHER,
  proposedAtUtc: '2026-12-26T08:00:00+00:00', version: '1' }
const approved = { ...none, configured: true, cutoffDate: '2026-12-31', status: 'Approved', proposedByUserId: OTHER,
  proposedAtUtc: '2026-12-26T08:00:00+00:00', approvedByUserId: ME, approvedAtUtc: '2026-12-26T09:00:00+00:00',
  approvedProposedByUserId: OTHER, version: '2' }
const changing = { ...approved, status: 'Proposed', pendingCutoffDate: '2027-01-15', version: '3' }

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
interface Call { readonly url: string; readonly key: string | undefined; readonly body: unknown }
let clients: QueryClient[] = []

/** `reads` and `posts` answer in order; the last one repeats. */
function serve(reads: Array<() => Response>, posts: Array<() => Response | Promise<Response>> = []) {
  const sent: Call[] = []
  let read = 0
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    if (init.method !== 'POST') return reads[Math.min(read++, reads.length - 1)]()
    sent.push({ url, key: (init.headers as Record<string, string>)['Idempotency-Key'], body: JSON.parse(init.body as string) })
    return posts[Math.min(sent.length, posts.length) - 1]()
  }))
  return sent
}
function renderPanel(...capabilities: string[]) {
  shell.capabilities = capabilities
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  return render(<QueryClientProvider client={client}><OpeningCutoffPanel /></QueryClientProvider>)
}
const { normalDraftCreate: CREATE, normalDraftApprove: APPROVE, normalDraftDetail: DETAIL } = ACCOUNTING_CAPABILITY
const click = (name: string) => userEvent.click(screen.getByRole('button', { name }))
async function propose(day: string, action: string = T.proposeAction) {
  fireEvent.change(await screen.findByLabelText(T.dayLabel), { target: { value: day } })
  await click(action)
}
const stateOf = (kind: string) => document.querySelector(`[data-state="${kind}"]`)

beforeEach(() => { boundary.report.mockClear(); shell.dispatch.mockClear(); sessionStorage.clear() })
afterEach(() => {
  cleanup()
  clients.forEach((client) => client.clear())
  clients = []
  vi.unstubAllGlobals()
})

describe('açılış kesim günü sözleşmesi', () => {
  it('decodes each state and refuses missing, extra, mistyped and contradictory fields', () => {
    for (const good of [none, proposed, approved, changing]) expect(decodeOpeningCutoff(good)).toEqual({ ...good, version: Number(good.version) })
    const { version: _omitted, ...missing } = none
    for (const bad of [null, [], missing, { ...none, extra: 1 }, { ...none, version: 0 }, { ...none, version: '01' }, { ...none, version: '1' },
      { ...none, cutoffDate: '2026-12-31' }, { ...none, configured: true }, { ...proposed, pendingCutoffDate: null },
      { ...proposed, proposedByUserId: null }, { ...proposed, pendingCutoffDate: '2026-02-30' }, { ...proposed, version: '0' },
      { ...approved, cutoffDate: null }, { ...approved, configured: false }, { ...approved, approvedByUserId: null },
      { ...approved, approvedAtUtc: '2026-12-26' }, { ...approved, pendingCutoffDate: '2027-01-15' }, { ...approved, status: 'Closed' },
      { ...approved, version: '9007199254740993' }]) expect(decodeOpeningCutoff(bad)).toBeNull()
  })

  it('reads the figures of a refusal only when they are whole', () => {
    expect(decodeOpeningCutoffDependence({ count: 3, earliestDocumentDate: '2027-01-04', latestDocumentDate: '2027-01-20' })).not.toBeNull()
    expect(decodeOpeningCutoffDependence({ count: 3, earliestDocumentDate: null, latestDocumentDate: null })).not.toBeNull()
    for (const bad of [undefined, null, { count: 0, earliestDocumentDate: null, latestDocumentDate: null },
      { count: 3, earliestDocumentDate: '2027-01-04', latestDocumentDate: null }, { count: 3 }]) expect(decodeOpeningCutoffDependence(bad)).toBeNull()
  })

  it('has words for every refusal and invents no figure', () => {
    for (const code of OPENING_CUTOFF_MAPPED_CODES) {
      const text = openingCutoffProblemText(409, code, null)
      expect(text).not.toBe(openingCutoffProblemText(409, 'baska_kod', null))
      expect(text).not.toMatch(/\d|null|undefined/)
    }
    const figures = { count: 3, earliestDocumentDate: '2027-01-04', latestDocumentDate: '2027-01-20' }
    expect(openingCutoffProblemText(409, 'accounting_opening_cutoff_finance_acceptances_depend', figures))
      .toContain('3 fatura var. Belge tarihleri: 04.01.2027 – 20.01.2027.')
    expect(openingCutoffProblemText(409, 'finance_opening_cutoff_change_dated_records', figures))
      .toContain('3 finans kaydı var. En eski kayıt 04.01.2027, en yeni kayıt 20.01.2027.')
    expect(openingCutoffProblemText(409, 'finance_opening_cutoff_change_approved_openings', figures)).toContain('3 açılış kaydı')
  })
})

describe('açılış kesim günü ekranı', () => {
  it('proposes the first day at version 0 and then shows it waiting for another person', async () => {
    const mine = { ...proposed, proposedByUserId: ME }
    const sent = serve([() => json(none), () => json(mine)], [() => json(mine)])
    renderPanel(CREATE, APPROVE)
    expect(await screen.findByText(T.notSet)).toBeTruthy()
    await propose('2026-12-31')
    expect(await screen.findByText(T.proposedResult)).toBeTruthy()
    expect(sent).toEqual([{ url: `${OPENING_CUTOFF_PATH}/proposals`, key: expect.stringMatching(/^[0-9a-f-]{36}$/),
      body: { cutoffDate: '2026-12-31', expectedVersion: 0 } }])
    // Also with both permissions the own proposal has no approval.
    expect(await screen.findByText(T.ownProposal)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approveAction('31.12.2026') })).toBeNull()
    expect(sessionStorage.length).toBe(0)
  })

  it('approves another person’s day only after a second question, at the version read', async () => {
    const sent = serve([() => json(proposed), () => json(approved)], [() => json(approved)])
    renderPanel(APPROVE)
    await userEvent.click(await screen.findByRole('button', { name: T.approveAction('31.12.2026') }))
    expect(sent).toEqual([])
    await click(T.cancel)
    await click(T.approveAction('31.12.2026'))
    expect(screen.getByText(T.approveConfirmText('31.12.2026'))).toBeTruthy()
    await click(T.approveConfirm)
    expect(await screen.findByText(T.approvedResult)).toBeTruthy()
    expect(sent.map(({ url, body }) => ({ url, body }))).toEqual([{ url: `${OPENING_CUTOFF_PATH}/approval`, body: { expectedVersion: 1 } }])
    // Without the propose permission there is no form.
    expect(screen.queryByLabelText(T.dayLabel)).toBeNull()
  })

  it('keeps showing the old day while a change waits and lets the proposal be replaced', async () => {
    const replaced = { ...changing, pendingCutoffDate: '2027-01-20', proposedByUserId: ME, version: '4' }
    const sent = serve([() => json(changing), () => json(replaced)], [() => json(replaced)])
    renderPanel(CREATE)
    expect(await screen.findByText('31.12.2026')).toBeTruthy()
    expect(screen.getByText('15.01.2027')).toBeTruthy()
    expect(screen.getByText(T.changeWaits)).toBeTruthy()
    expect(screen.getByText(T.waitsForApprover)).toBeTruthy()
    await propose('2027-01-20', T.replaceAction)
    expect(await screen.findByText('20.01.2027')).toBeTruthy()
    expect(sent[0].body).toEqual({ cutoffDate: '2027-01-20', expectedVersion: 3 })
  })

  it('sends nothing without a day', async () => {
    const sent = serve([() => json(none)])
    renderPanel(CREATE)
    await screen.findByLabelText(T.dayLabel)
    await click(T.proposeAction)
    expect(screen.getByRole('alert').textContent).toBe(T.dayRequired)
    expect(sent).toEqual([])
  })

  it('says why a change was refused and reads the day again', async () => {
    serve([() => json(approved)], [() => json({ code: 'accounting_opening_cutoff_finance_acceptances_depend',
      openingCutoffDependence: { count: 2, earliestDocumentDate: null, latestDocumentDate: null } }, 409)])
    renderPanel(CREATE)
    await propose('2027-01-15', T.changeAction)
    expect((await screen.findByRole('alert')).textContent).toContain('kabul edilmiş 2 fatura var.')
    await waitFor(() => expect(vi.mocked(fetch)).toHaveBeenCalledTimes(3))
    expect(screen.getByText('31.12.2026')).toBeTruthy()
  })

  it.each([
    ['a lost answer', () => { throw new TypeError('SENTETIK') }],
    ['a 503', () => json({ code: 'service_unavailable' }, 503)],
    ['an unreadable body', () => json({ ...proposed, extra: 1 })],
    ['another day than the one sent', () => json({ ...proposed, pendingCutoffDate: '2026-12-30' })],
    ['replay headers that do not agree', () => json(proposed, 200, { 'Idempotency-Replayed': 'true' })],
  ])('re-sends the same request with the same key after %s', async (_name, first) => {
    const sent = serve([() => json(none), () => json(proposed)], [first, () => json(proposed, 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-ilk' })])
    renderPanel(CREATE)
    await propose('2026-12-31')
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    expect(shell.dispatch).toHaveBeenCalledWith({ type: 'DIRTY_SET', scope: 'accounting.opening-cutoff' })
    expect((screen.getByRole('button', { name: T.proposeAction }) as HTMLButtonElement).disabled).toBe(true)
    await click(T.resendAction)
    expect(await screen.findByText(T.replayed)).toBeTruthy()
    expect(sent).toHaveLength(2)
    expect(sent[1]).toEqual(sent[0])
    expect(sessionStorage.length).toBe(0)
  })

  it('keeps the key of an unanswered request when the screen is opened again', async () => {
    const sent = serve([() => json(none)], [() => json({}, 503)])
    renderPanel(CREATE)
    await propose('2026-12-31')
    await screen.findByText(T.unknownOutcome)
    cleanup()
    renderPanel(CREATE)
    await propose('2026-12-31')
    await screen.findByText(T.unknownOutcome)
    expect(sent[1].key).toBe(sent[0].key)
  })

  it.each([[401, 'unauthenticated'], [403, 'forbidden'], [503, 'service-unavailable'], [409, 'conflict']] as const)(
    'shows %s as its own state', async (status, kind) => {
      serve([() => json({}, status)])
      renderPanel(CREATE)
      await waitFor(() => expect(stateOf(kind)).not.toBeNull())
      expect(boundary.report).toHaveBeenCalledTimes(status === 401 || status === 403 ? 1 : 0)
      expect(screen.queryByText(T.notSet)).toBeNull()
    })

  it('shows an unreadable answer as unreadable and an unfinished company set-up in words', async () => {
    serve([() => json({ ...none, version: 0 })])
    renderPanel(CREATE)
    await waitFor(() => expect(stateOf('malformed-response')).not.toBeNull())
    cleanup()
    serve([() => json({ code: 'organization.company.setup_pending' }, 409)])
    renderPanel(CREATE)
    expect(await screen.findByText(T.setupPending)).toBeTruthy()
  })

  it('is absent and reads nothing without one of the two permissions', () => {
    serve([() => json(none)])
    renderPanel(DETAIL)
    expect(screen.queryByText(T.title)).toBeNull()
    expect(fetch).not.toHaveBeenCalled()
  })

  it('names the company in every request', async () => {
    serve([() => json(none)])
    renderPanel(CREATE)
    await screen.findByText(T.notSet)
    expect(vi.mocked(fetch).mock.calls[0][1]?.headers).toMatchObject({ 'X-Company-Id': COMPANY })
  })
})
