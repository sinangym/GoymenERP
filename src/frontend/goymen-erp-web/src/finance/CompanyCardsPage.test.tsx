import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CompanyCardsPage } from './CompanyCardsPage'
import { decodeCardDetail, decodeCardWorkspace, decodeCompanyCard } from './companyCardContract'
import { CARD_TEXT as T } from './companyCardText'

// SENTETIK data only.
const Company = 'cc201111-1111-4111-8111-111111111111'
const Card = 'cc202222-2222-4222-8222-222222222222'
const Bank = 'cc203333-3333-4333-8333-333333333333'
const BankAccount = 'cc204444-4444-4444-8444-444444444444'
const PayAccount = 'cc205555-5555-4555-8555-555555555555'
const Currency = 'cc206666-6666-4666-8666-666666666666'
const Proposal = 'cc207777-7777-4777-8777-777777777777'
const Spend = 'cc208888-8888-4888-8888-888888888888'
const Statement = 'cc209999-9999-4999-8999-999999999999'
const Item = 'cc20aaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const StatementItem = 'cc20bbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb'
const Payable = 'cc20cccc-cccc-4ccc-8ccc-cccccccccccc'
const Supplier = 'cc20dddd-dddd-4ddd-8ddd-dddddddddddd'
const Payment = 'cc20eeee-eeee-4eee-8eee-eeeeeeeeeeee'

const card = (patch: Record<string, unknown> = {}) => ({ id: Card, companyId: Company, bankPartyId: Bank, bankCompanyAccountId: BankAccount,
  paymentBankAccountId: PayAccount, label: 'SENTETIK kart', lastFour: '4321', currencyId: Currency, limitAmount: '1000',
  usedAmount: '1100', remainingAmount: '-100', exceedsLimit: true, status: 'Active', version: '2', ...patch })
const proposal = (patch: Record<string, unknown> = {}) => ({ id: Proposal, companyId: Company, cardId: Card, kind: 'ChangeLimit',
  bankPartyId: Bank, bankCompanyAccountId: BankAccount, paymentBankAccountId: PayAccount, label: 'SENTETIK kart', lastFour: '4321',
  currencyId: Currency, limitAmount: '2000', cardExpectedVersion: '2', reason: 'SENTETIK artış', status: 'Proposed',
  isOwnProposal: false, proposedAtUtc: '2026-12-19T10:00:00Z', decidedAtUtc: null, decisionReason: null, version: '1', ...patch })
const spend = (patch: Record<string, unknown> = {}) => ({ id: Spend, companyId: Company, cardId: Card, spentOn: '2026-12-18', amount: '100',
  documentReference: 'SENTETIK-FIS', spenderUserId: 'SENTETIK-kisi', expenseItemId: Item, payableOpenItemId: null, description: null,
  statementId: null, status: 'Recorded', cancelReason: null, version: '1', ...patch })
const statement = (patch: Record<string, unknown> = {}) => ({ id: Statement, companyId: Company, cardId: Card, statementDate: '2026-12-15',
  dueDate: '2026-12-25', reference: null, totalAmount: '1000', paidAmount: '0', openAmount: '1000', isPaid: false, payments: [],
  version: '1', ...patch })
const workspace = (patch: Record<string, unknown> = {}) => ({ cards: [card()], pendingProposals: [proposal()],
  currencies: [{ currencyId: Currency, code: 'TRY', displayLabel: 'Türk lirası' }],
  paymentAccounts: [{ bankAccountId: PayAccount, currencyId: Currency, displayName: 'SENTETIK vadesiz' }],
  partyDisplays: [{ partyId: Bank, code: 'B-001', legalName: 'SENTETIK Banka A.Ş.', tradeName: null }], ...patch })
const detail = (patch: Record<string, unknown> = {}) => ({ card: card(), spends: [spend()], statements: [statement()], proposals: [],
  expenseItems: [{ expenseItemId: Item, code: 'YOL', displayName: 'Yol', isCardStatementPayment: false },
    { expenseItemId: StatementItem, code: 'KKO', displayName: 'Kart ekstresi ödemesi', isCardStatementPayment: true }],
  payableItems: [{ openItemId: Payable, partyId: Supplier, companyAccountId: BankAccount, outstandingAmount: '600.00',
    economicDate: '2026-12-10', dueOn: null, version: '3' }],
  statementPayments: [{ expensePaymentId: Payment, amount: '1000', occurredOn: '2026-12-20', recordedAtUtc: '2026-12-20T09:00:00Z', reference: null }],
  candidatesTruncated: false, partyDisplays: [], ...patch })
const result = (patch: Record<string, unknown> = {}) => ({ outcome: 'Succeeded', code: null, proposal: null, card: null, spend: null,
  statement: null, replayed: false, originalCorrelationId: 'SENTETIK-correlation', ...patch })

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({})), report: vi.fn() }))
const shell = vi.hoisted(() => ({ generation: 0, capabilities: [] as string[],
  state: { activeContext: { companyId: 'cc201111-1111-4111-8111-111111111111', scopeMode: 'single', userId: 'SENTETIK-user' }, routeEntryGeneration: 0 } }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell.state }))
vi.mock('../shell/shellState', async original => ({ ...await original<typeof import('../shell/shellState')>(),
  contextKey: () => ['SENTETIK', String(shell.generation)], contextKeyString: (value: readonly string[]) => value.join(':'),
  hasCapability: (_state: unknown, capability: string) => shell.capabilities.includes(capability),
}))
const ALL = ['finance.company-cards.workspace', 'finance.company-cards.propose', 'finance.company-cards.approve', 'finance.company-cards.record']
const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
const mount = () => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })}>
  <CompanyCardsPage /></QueryClientProvider>)
type Call = [string, RequestInit | undefined]
const route = (routes: (url: string, init?: RequestInit) => Response) => {
  const fetch = vi.fn(async (url: string, init?: RequestInit) => routes(url, init)); vi.stubGlobal('fetch', fetch); return fetch
}
const posts = (fetch: ReturnType<typeof route>) => (fetch.mock.calls as Call[]).filter(([, init]) => init?.method === 'POST')
const body = (call: Call) => JSON.parse(String(call[1]!.body)) as Record<string, unknown>
const openCard = async () => fireEvent.click(await screen.findByRole('button', { name: `${T.select}: ${T.masked('SENTETIK kart', '4321')}` }))
beforeEach(() => { shell.generation++; boundary.report.mockClear(); shell.capabilities = [...ALL] })
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('company card decoders', () => {
  it('keeps the server figures as text and refuses another company, a long card number or both spend targets', () => {
    expect(decodeCompanyCard(card(), Company)?.remainingAmount).toBe('-100')
    expect(decodeCompanyCard(card({ companyId: Card }), Company)).toBeNull()
    expect(decodeCompanyCard(card({ lastFour: '4111111111111111' }), Company)).toBeNull()
    expect(decodeCompanyCard(card({ usedAmount: 1100 }), Company)).toBeNull()
    expect(decodeCardDetail(detail({ spends: [spend({ payableOpenItemId: Payable })] }), Company, Card)).toBeNull()
    expect(decodeCardDetail(detail({ spends: [spend({ expenseItemId: null, payableOpenItemId: Payable })] }), Company, Card)).not.toBeNull()
    expect(decodeCardDetail(detail(), Company, Proposal)).toBeNull()
    const { paymentAccounts: _removed, ...missing } = workspace()
    expect(decodeCardWorkspace(missing, Company)).toBeNull()
  })
})

describe('company card workspace', () => {
  it('shows the masked card, the payment account name and the server usage with the limit warning', async () => {
    route(() => json(workspace()))
    mount()
    const table = await screen.findByRole('table', { name: T.cards })
    expect(within(table).getByText(T.masked('SENTETIK kart', '4321'))).toBeTruthy()
    expect(within(table).getByText('SENTETIK vadesiz')).toBeTruthy()
    expect(within(table).getByText(`· ${T.exceeds}`, { exact: false })).toBeTruthy()
    expect(document.body.textContent).not.toContain(PayAccount.slice(0, 8))
  })
  it('reports 401 and 403 and never offers self approval or proposal controls without the capability', async () => {
    route(() => json(null, 403)); mount()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, expect.anything()))
    cleanup(); shell.generation++
    route(() => json(workspace({ pendingProposals: [proposal({ isOwnProposal: true })] }))); mount()
    expect(await screen.findByText(T.own)).toBeTruthy()
    cleanup(); shell.generation++; shell.capabilities = ['finance.company-cards.workspace']
    route(() => json(workspace())); mount()
    await screen.findByRole('table', { name: T.pending })
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(screen.queryByRole('button', { name: T.newCard })).toBeNull()
  })
  it('keeps the same key for an unknown approval and shows the refusal text of a version conflict', async () => {
    const answers = [new Response('', { status: 503 }), json(result({ outcome: 'VersionConflict', code: 'version_conflict' }), 409)]
    const fetch = route((_url, init) => init?.method === 'POST' ? answers.shift()! : json(workspace()))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: T.resend }))
    expect(await screen.findByText(`${T.refused} ${T.codes.version_conflict}`)).toBeTruthy()
    const sent = posts(fetch)
    const key = (call: Call) => (call[1]!.headers as Record<string, string>)['Idempotency-Key']
    expect(key(sent[0]!)).toBe(key(sent[1]!))
  })
})

describe('company card detail', () => {
  it('records a card-paid supplier invoice with its version and links the statement payment', async () => {
    const fetch = route((url, init) => {
      if (init?.method === 'POST' && url.endsWith('/payable-spends'))
        return json(result({ spend: spend({ id: body([url, init]).spendId, expenseItemId: null, payableOpenItemId: Payable, amount: '600.00' }) }))
      if (init?.method === 'POST' && url.endsWith('/statement-payments'))
        return json(result({ statement: statement({ paidAmount: '1000', openAmount: '0', isPaid: true, version: '2',
          payments: [{ expensePaymentId: Payment, amount: '1000', effective: true, linkedAtUtc: '2026-12-20T10:00:00Z' }] }) }))
      return url.includes(`/company-cards/${Card}`) ? json(detail()) : json(workspace({ pendingProposals: [] }))
    })
    mount(); await openCard()
    const kind = await screen.findByRole('combobox', { name: T.spendKind })
    expect(within(await screen.findByRole('combobox', { name: T.expenseItem })).queryByText('Kart ekstresi ödemesi')).toBeNull()
    fireEvent.change(kind, { target: { value: 'payable' } })
    fireEvent.change(screen.getByRole('combobox', { name: T.payable }), { target: { value: Payable } })
    expect((screen.getByRole('textbox', { name: T.amount }) as HTMLInputElement).value).toBe('600.00')
    fireEvent.change(screen.getByLabelText(T.spentOn), { target: { value: '2026-12-19' } })
    fireEvent.change(screen.getByRole('textbox', { name: T.document }), { target: { value: 'SENTETIK-SLIP' } })
    fireEvent.change(screen.getByRole('textbox', { name: T.spender }), { target: { value: 'SENTETIK-kisi' } })
    fireEvent.click(screen.getByRole('button', { name: T.record }))
    expect(await screen.findByText(T.done)).toBeTruthy()
    const payment = await screen.findByRole('combobox', { name: T.payment })
    fireEvent.change(payment, { target: { value: Payment } })
    fireEvent.click(screen.getByRole('button', { name: T.link }))
    await waitFor(() => expect(posts(fetch)).toHaveLength(2))
    expect(body(posts(fetch)[0]!)).toMatchObject({ cardId: Card, payableOpenItemId: Payable, payableExpectedVersion: '3', amount: '600.00',
      spentOn: '2026-12-19', documentReference: 'SENTETIK-SLIP', spenderUserId: 'SENTETIK-kisi', description: null })
    expect(body(posts(fetch)[1]!)).toEqual({ statementId: Statement, statementExpectedVersion: '1', expensePaymentId: Payment })
  })
  it('offers the card-paid supplier invoice only with the card approval capability (KK-1c)', async () => {
    shell.capabilities = ['finance.company-cards.workspace', 'finance.company-cards.record']
    route(url => url.includes(`/company-cards/${Card}`) ? json(detail()) : json(workspace({ pendingProposals: [] })))
    mount(); await openCard()
    const kind = await screen.findByRole('combobox', { name: T.spendKind })
    expect(within(kind).queryByRole('option', { name: T.spendKinds.payable })).toBeNull()
    expect(within(kind).getByRole('option', { name: T.spendKinds.expense })).toBeTruthy()
  })
  it('treats a success that names another spend as unknown and hides record controls without the record capability', async () => {
    route((url, init) => {
      if (init?.method === 'POST') return json(result({ spend: spend({ id: Proposal, status: 'Cancelled', cancelReason: 'x' }) }))
      return url.includes(`/company-cards/${Card}`) ? json(detail({ statementPayments: [] })) : json(workspace({ pendingProposals: [] }))
    })
    mount(); await openCard()
    fireEvent.change(await screen.findByRole('textbox', { name: T.cancelReason }), { target: { value: 'SENTETIK iptal' } })
    fireEvent.click(screen.getByRole('button', { name: T.cancel }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    cleanup(); shell.generation++; shell.capabilities = ['finance.company-cards.workspace']
    route(url => url.includes(`/company-cards/${Card}`) ? json(detail()) : json(workspace({ pendingProposals: [] })))
    mount(); await openCard()
    await screen.findByRole('table', { name: T.statements })
    expect(screen.queryByRole('button', { name: T.record })).toBeNull()
    expect(screen.queryByRole('button', { name: T.link })).toBeNull()
  })
})
