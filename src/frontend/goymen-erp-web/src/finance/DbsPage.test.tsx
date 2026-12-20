import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DbsPage } from './DbsPage'
import { decodeDbsLine, decodeDbsLineDetail, decodeDbsWorkspace } from './dbsContract'
import { sendDbs } from './dbsHttp'
import { DBS_TEXT as T } from './dbsText'

// SENTETIK data only.
const Company = 'db201111-1111-4111-8111-111111111111'
const Line = 'db202222-2222-4222-8222-222222222222'
const Bank = 'db203333-3333-4333-8333-333333333333'
const BankAccount = 'db204444-4444-4444-8444-444444444444'
const Customer = 'db205555-5555-4555-8555-555555555555'
const CustomerAccount = 'db206666-6666-4666-8666-666666666666'
const Currency = 'db207777-7777-4777-8777-777777777777'
const Proposal = 'db208888-8888-4888-8888-888888888888'
const Assignment = 'db209999-9999-4999-8999-999999999999'
const Item = 'db20aaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const Allocation = 'db20bbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb'

const line = (patch: Record<string, unknown> = {}) => ({ id: Line, companyId: Company, direction: 'Collection', bankPartyId: Bank,
  bankCompanyAccountId: BankAccount, counterpartyPartyId: Customer, counterpartyCompanyAccountId: CustomerAccount, currencyId: Currency,
  limitAmount: '1000', usedAmount: '1200', remainingAmount: '-200', exceedsLimit: true, openAssignmentCount: 1,
  nextDueDate: '2027-01-15', status: 'Active', version: '3', ...patch })
const proposal = (patch: Record<string, unknown> = {}) => ({ id: Proposal, companyId: Company, lineId: Line, kind: 'ChangeLimit',
  direction: 'Collection', bankPartyId: Bank, bankCompanyAccountId: BankAccount, counterpartyPartyId: Customer,
  counterpartyCompanyAccountId: CustomerAccount, currencyId: Currency, limitAmount: '2000', lineExpectedVersion: '3',
  reason: 'SENTETIK artış', status: 'Proposed', isOwnProposal: false, proposedAtUtc: '2026-12-19T10:00:00Z', decidedAtUtc: null,
  decisionReason: null, version: '1', ...patch })
const assignment = (patch: Record<string, unknown> = {}) => ({ id: Assignment, companyId: Company, lineId: Line, openItemId: Item,
  amount: '1200', dueDate: '2027-01-15', reference: 'SENTETIK-REF', status: 'Open', settlementAllocationId: null, cancelReason: null,
  createdAtUtc: '2026-12-19T11:00:00Z', closedAtUtc: null, version: '1', ...patch })
const workspace = (patch: Record<string, unknown> = {}) => ({ lines: [line()], pendingProposals: [proposal()],
  currencies: [{ currencyId: Currency, code: 'TRY', displayLabel: 'Türk lirası' }],
  partyDisplays: [{ partyId: Bank, code: 'B-001', legalName: 'SENTETIK Banka A.Ş.', tradeName: null }], ...patch })
const detail = (patch: Record<string, unknown> = {}) => ({ line: line(), assignments: [assignment()], proposals: [proposal()],
  assignableItems: [{ openItemId: 'db20cccc-cccc-4ccc-8ccc-cccccccccccc', partyId: Customer, companyAccountId: CustomerAccount,
    outstandingAmount: '300', dueOn: '2027-01-01', economicDate: '2026-12-01', version: '4' }],
  settlementCandidates: [{ assignmentId: Assignment, allocationId: Allocation, amount: '1200', allocatedAtUtc: '2026-12-19T12:00:00Z' }],
  candidatesTruncated: false, partyDisplays: [{ partyId: Bank, code: 'B-001', legalName: 'SENTETIK Banka A.Ş.', tradeName: null }],
  usingAssignmentIds: [Assignment], ...patch })
const result = (patch: Record<string, unknown> = {}) => ({ outcome: 'Succeeded', code: null, proposal: null, line: null, assignment: null,
  replayed: false, originalCorrelationId: 'SENTETIK-correlation', ...patch })

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({})), report: vi.fn() }))
const shell = vi.hoisted(() => ({ generation: 0, capabilities: ['finance.dbs.workspace', 'finance.dbs.propose', 'finance.dbs.approve'],
  state: { activeContext: { companyId: 'db201111-1111-4111-8111-111111111111', scopeMode: 'single', userId: 'SENTETIK-user' }, routeEntryGeneration: 0 } }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell.state }))
vi.mock('../shell/shellState', async original => ({ ...await original<typeof import('../shell/shellState')>(),
  contextKey: () => ['SENTETIK', String(shell.generation)], contextKeyString: (value: readonly string[]) => value.join(':'),
  hasCapability: (_state: unknown, capability: string) => shell.capabilities.includes(capability),
}))
const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
const mount = () => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })}>
  <DbsPage /></QueryClientProvider>)
type Call = [string, RequestInit | undefined]
const route = (routes: (url: string, init?: RequestInit) => Response | Promise<Response>) => {
  const fetch = vi.fn(async (url: string, init?: RequestInit) => routes(url, init)); vi.stubGlobal('fetch', fetch); return fetch
}
beforeEach(() => { shell.generation++; boundary.report.mockClear()
  shell.capabilities = ['finance.dbs.workspace', 'finance.dbs.propose', 'finance.dbs.approve'] })
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('DBS decoders', () => {
  it('keeps the server amounts as text and refuses another company, a numeric amount or an extra key', () => {
    expect(decodeDbsLine(line(), Company)?.remainingAmount).toBe('-200')
    expect(decodeDbsLine(line({ companyId: Line }), Company)).toBeNull()
    expect(decodeDbsLine(line({ limitAmount: 1000 }), Company)).toBeNull()
    expect(decodeDbsLine({ ...line(), extra: true }, Company)).toBeNull()
    expect(decodeDbsLine(line({ counterpartyPartyId: null, counterpartyCompanyAccountId: null }), Company)).toBeNull()
    expect(decodeDbsLine(line({ direction: 'Payment', counterpartyPartyId: null, counterpartyCompanyAccountId: null }), Company)).not.toBeNull()
    expect(decodeDbsWorkspace(workspace({ pendingProposals: [proposal({ status: 'Approved', decidedAtUtc: '2026-12-19T12:00:00Z' })] }), Company)).toBeNull()
    const { partyDisplays: _removed, ...missing } = workspace()
    expect(decodeDbsWorkspace(missing, Company)).toBeNull()
  })
  it('refuses a detail for another line or a settlement candidate of an unknown assignment', () => {
    expect(decodeDbsLineDetail(detail(), Company, Line)).not.toBeNull()
    expect(decodeDbsLineDetail(detail(), Company, Proposal)).toBeNull()
    expect(decodeDbsLineDetail(detail({ settlementCandidates: [{ assignmentId: Proposal, allocationId: Allocation, amount: '1200',
      allocatedAtUtc: '2026-12-19T12:00:00Z' }] }), Company, Line)).toBeNull()
    expect(decodeDbsLineDetail(detail({ assignments: [assignment({ status: 'Settled' })] }), Company, Line)).toBeNull()
  })
})

describe('DBS workspace', () => {
  it('shows the server usage with the limit warning and names a party Cari hides without an id fragment', async () => {
    route(() => json(workspace()))
    mount()
    const table = await screen.findByRole('table', { name: T.lines })
    expect(within(table).getByText('SENTETIK Banka A.Ş.', { exact: false })).toBeTruthy()
    expect(within(table).getByText(T.hiddenParty(1))).toBeTruthy()
    expect(within(table).getByText('-200', { exact: false })).toBeTruthy()
    expect(within(table).getByText(`· ${T.exceeds}`, { exact: false })).toBeTruthy()
    expect(document.body.textContent).not.toContain(Customer.slice(0, 8))
  })
  it('shows empty, reports 401 and 403 to the boundary and offers retry for a malformed answer', async () => {
    route(() => json(workspace({ lines: [], pendingProposals: [] })))
    mount(); expect(await screen.findByText(T.empty)).toBeTruthy(); expect(screen.getByText(T.noPending)).toBeTruthy()
    cleanup(); shell.generation++
    route(() => json(null, 401)); mount()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(401, expect.anything()))
    cleanup(); shell.generation++
    route(() => json(null, 403)); mount()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, expect.anything()))
    cleanup(); shell.generation++
    route(() => json({ lines: [] })); mount()
    expect(await screen.findByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
  })
  it('never offers self approval and hides the decision controls without the approve capability', async () => {
    route(() => json(workspace({ pendingProposals: [proposal({ isOwnProposal: true })] })))
    mount(); expect(await screen.findByText(T.own)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    cleanup(); shell.generation++; shell.capabilities = ['finance.dbs.workspace']
    route(() => json(workspace())); mount()
    await screen.findByRole('table', { name: T.pending })
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(screen.queryByRole('button', { name: T.newLine })).toBeNull()
  })
  it('keeps the same key when the replay headers disagree with the body, then shows the replayed answer', async () => {
    const answers = [json(result({ replayed: true, proposal: proposal({ status: 'Approved', decidedAtUtc: '2026-12-19T12:00:00Z' }) })),
      json(result({ replayed: true, originalCorrelationId: 'SENTETIK-first', proposal: proposal({ status: 'Approved', decidedAtUtc: '2026-12-19T12:00:00Z' }) }),
        200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-first' })]
    const fetch = route((_url, init) => init?.method === 'POST' ? answers.shift()! : json(workspace()))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: T.resend }))
    expect(await screen.findByText(T.replayed)).toBeTruthy()
    const posts = (fetch.mock.calls as Call[]).filter(([, init]) => init?.method === 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[0]![0]).toContain(`/finance/dbs/proposals/${Proposal}/approval`)
    const key = (call: Call) => (call[1]!.headers as Record<string, string>)['Idempotency-Key']
    expect(key(posts[0]!)).toBe(key(posts[1]!))
    expect(JSON.parse(String(posts[0]![1]!.body))).toEqual({ expectedVersion: '1', reason: null })
  })
  it('shows the server refusal code text for a version conflict', async () => {
    route((_url, init) => init?.method === 'POST' ? json(result({ outcome: 'VersionConflict', code: 'version_conflict' }), 409) : json(workspace()))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(`${T.refused} ${T.codes.version_conflict}`)).toBeTruthy()
  })
})

describe('DBS line detail', () => {
  it('settles with the server candidate and assigns an assignable item with its version', async () => {
    const fetch = route((url, init) => {
      if (init?.method === 'POST' && url.endsWith('/settlement'))
        return json(result({ assignment: assignment({ status: 'Settled', settlementAllocationId: Allocation, closedAtUtc: '2026-12-19T13:00:00Z', version: '2' }) }))
      if (init?.method === 'POST') return json(result({ outcome: 'ValidationFailed', code: 'finance_dbs_due_before_item' }), 422)
      return url.includes('/lines/') ? json(detail()) : json(workspace({ pendingProposals: [] }))
    })
    mount(); fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${T.select}:`) }))
    const settle = await screen.findByRole('combobox', { name: T.settlement })
    fireEvent.change(settle, { target: { value: Allocation } })
    fireEvent.click(screen.getByRole('button', { name: T.settle }))
    expect(await screen.findByText(T.done)).toBeTruthy()
    const item = await screen.findByRole('combobox', { name: T.item })
    fireEvent.change(item, { target: { value: 'db20cccc-cccc-4ccc-8ccc-cccccccccccc' } })
    expect((screen.getByRole('textbox', { name: T.amount }) as HTMLInputElement).value).toBe('300')
    fireEvent.change(screen.getByLabelText(T.dueDate), { target: { value: '2026-11-01' } })
    fireEvent.click(screen.getByRole('button', { name: T.assignSend }))
    expect(await screen.findByText(`${T.refused} ${T.codes.finance_dbs_due_before_item}`)).toBeTruthy()
    const posts = (fetch.mock.calls as Call[]).filter(([, init]) => init?.method === 'POST')
    expect(JSON.parse(String(posts[0]![1]!.body))).toEqual({ expectedVersion: '1', allocationId: Allocation })
    const assign = JSON.parse(String(posts[1]![1]!.body))
    expect(assign).toMatchObject({ lineId: Line, openItemId: 'db20cccc-cccc-4ccc-8ccc-cccccccccccc', openItemExpectedVersion: '4',
      amount: '300', dueDate: '2026-11-01', reference: null })
  })
  it('treats a success that names another assignment as unknown', async () => {
    route((url, init) => {
      if (init?.method === 'POST') return json(result({ assignment: assignment({ id: Proposal, status: 'Cancelled', cancelReason: 'x', closedAtUtc: '2026-12-19T13:00:00Z' }) }))
      return url.includes('/lines/') ? json(detail({ settlementCandidates: [] })) : json(workspace({ pendingProposals: [] }))
    })
    mount(); fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${T.select}:`) }))
    fireEvent.change(await screen.findByRole('textbox', { name: T.cancelReason }), { target: { value: 'SENTETIK iptal' } })
    fireEvent.click(screen.getByRole('button', { name: T.cancel }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
  })
  it('lets a settled assignment whose allocation was released be cancelled and says it still uses the limit', async () => {
    // #1494 review B P2-1: no new bank allocation yet, so no settlement candidate; the server still counts it as used.
    const stale = assignment({ status: 'Settled', settlementAllocationId: Allocation, closedAtUtc: '2026-12-19T13:00:00Z', version: '2' })
    route(url => url.includes('/lines/') ? json(detail({ assignments: [stale], settlementCandidates: [] }))
      : json(workspace({ pendingProposals: [] })))
    mount(); fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${T.select}:`) }))
    const table = await screen.findByRole('table', { name: T.assignments })
    expect(within(table).getByText(T.releasedSettlement, { exact: false })).toBeTruthy()
    expect(within(table).getByRole('button', { name: T.cancel })).toBeTruthy()
    expect(decodeDbsLineDetail(detail({ usingAssignmentIds: [Proposal] }), Company, Line)).toBeNull()
  })

  it('reports a missing line as not found', async () => {
    route(url => url.includes('/lines/') ? json(null, 404) : json(workspace({ pendingProposals: [] })))
    mount(); fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${T.select}:`) }))
    expect((await screen.findAllByText(/bulunamadı/i)).length).toBeGreaterThan(0)
    expect(screen.queryByRole('table', { name: T.assignments })).toBeNull()
  })
})

describe('DBS command client', () => {
  it('refuses a 200 whose body is not the command result shape', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ outcome: 'Succeeded' })))
    expect(await sendDbs(Company, { operation: 'cancel', key: 'SENTETIK-key', assignmentId: Assignment,
      request: { expectedVersion: '1', reason: 'x' } })).toEqual({ type: 'unknown' })
  })
})
