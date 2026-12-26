import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { SupplierAdvancesPage } from './SupplierAdvancesPage'
import { decodeSupplierAdvanceCommandResult, decodeSupplierAdvanceOffset, decodeSupplierAdvancePendingPage } from './supplierAdvanceContract'
import { sendSupplierAdvance } from './supplierAdvanceHttp'
import { SUPPLIER_ADVANCE_TEXT as T } from './supplierAdvanceText'

// SENTETIK data only.
const Company = 'a0431111-1111-4111-8111-111111111111'
const Proposal = 'a0432222-2222-4222-8222-222222222222'
const Payment = 'a0433333-3333-4333-8333-333333333333'
const Item = 'a0434444-4444-4444-8444-444444444444'
const Invoice = 'a0435555-5555-4555-8555-555555555555'
const Order = 'a0436666-6666-4666-8666-666666666666'
const Party = 'a0437777-7777-4777-8777-777777777777'
const Account = 'a0438888-8888-4888-8888-888888888888'
const Currency = 'a0439999-9999-4999-8999-999999999999'
const Allocation = 'a043aaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const ALL = ['finance.supplier-advances.workspace', 'finance.supplier-advances.link', 'finance.supplier-advance-offsets.approve']

const offset = (patch: Record<string, unknown> = {}) => ({ id: Proposal, companyId: Company, paymentId: Payment, openItemId: Item,
  invoiceId: Invoice, purchaseOrderId: Order, partyId: Party, companyAccountId: Account, currencyId: Currency,
  proposedAmount: '50000', status: 'Pending', approvedAmount: null, allocationId: null, proposedBy: 'SENTETIK-maker',
  proposedAtUtc: '2026-12-22T10:00:00Z', decidedBy: null, decidedAtUtc: null, decisionReason: null, version: '1', ...patch })
const approved = (patch: Record<string, unknown> = {}) => offset({ status: 'Approved', approvedAmount: '20000', allocationId: Allocation,
  decidedBy: 'SENTETIK-checker', decidedAtUtc: '2026-12-22T11:00:00Z', version: '2', ...patch })
const link = (patch: Record<string, unknown> = {}) => ({ companyId: Company, paymentId: Payment, purchaseOrderId: Order,
  purchaseOrderVersion: '3', proformaDocumentId: null, partyId: Party, companyAccountId: Account, currencyId: Currency,
  linkedBy: 'SENTETIK-maker', linkedAtUtc: '2026-12-22T09:00:00Z', version: '1', ...patch })
const result = (patch: Record<string, unknown> = {}) => ({ outcome: 'Succeeded', link: null, offset: null, code: null, replayed: false,
  correlationId: 'SENTETIK-correlation', ...patch })

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({})), report: vi.fn() }))
const shell = vi.hoisted(() => ({ generation: 0, capabilities: [] as string[],
  state: { activeContext: { companyId: 'a0431111-1111-4111-8111-111111111111', scopeMode: 'single', userId: 'SENTETIK-user' }, routeEntryGeneration: 0 } }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell.state }))
vi.mock('../shell/shellState', async original => ({ ...await original<typeof import('../shell/shellState')>(),
  contextKey: () => ['SENTETIK', String(shell.generation)], contextKeyString: (value: readonly string[]) => value.join(':'),
  hasCapability: (_state: unknown, capability: string) => shell.capabilities.includes(capability),
}))
const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
const mount = () => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })}>
  <SupplierAdvancesPage /></QueryClientProvider>)
type Call = [string, RequestInit | undefined]
const route = (routes: (url: string, init?: RequestInit) => Response | Promise<Response>) => {
  const fetch = vi.fn(async (url: string, init?: RequestInit) => routes(url, init)); vi.stubGlobal('fetch', fetch); return fetch
}
const posts = (fetch: ReturnType<typeof route>) => (fetch.mock.calls as Call[]).filter(([, init]) => init?.method === 'POST')
const key = (call: Call) => (call[1]!.headers as Record<string, string>)['Idempotency-Key']
const remount = () => { cleanup(); shell.generation++ }
beforeEach(() => { shell.generation++; boundary.report.mockClear(); shell.capabilities = [...ALL] })
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('supplier advance decoders', () => {
  it('keeps the server amounts as text and refuses another company, a numeric amount, an extra key or an inconsistent decision', () => {
    expect(decodeSupplierAdvanceOffset(offset(), Company)?.proposedAmount).toBe('50000')
    expect(decodeSupplierAdvanceOffset(approved(), Company)?.allocationId).toBe(Allocation)
    expect(decodeSupplierAdvanceOffset(offset({ companyId: Party }), Company)).toBeNull()
    expect(decodeSupplierAdvanceOffset(offset({ proposedAmount: 50000 }), Company)).toBeNull()
    expect(decodeSupplierAdvanceOffset({ ...offset(), extra: true }, Company)).toBeNull()
    expect(decodeSupplierAdvanceOffset(approved({ allocationId: null }), Company)).toBeNull()
    expect(decodeSupplierAdvanceOffset(offset({ status: 'Rejected', decidedBy: 'SENTETIK-checker', decidedAtUtc: '2026-12-22T11:00:00Z' }), Company)).toBeNull()
    const { version: _removed, ...missing } = offset()
    expect(decodeSupplierAdvanceOffset(missing, Company)).toBeNull()
  })
  it('accepts only pending, unique items on the pending page and checks the command result shape', () => {
    expect(decodeSupplierAdvancePendingPage({ items: [offset()] }, Company)).toHaveLength(1)
    expect(decodeSupplierAdvancePendingPage({ items: [approved()] }, Company)).toBeNull()
    expect(decodeSupplierAdvancePendingPage({ items: [offset(), offset()] }, Company)).toBeNull()
    expect(decodeSupplierAdvancePendingPage({ items: [], next: null }, Company)).toBeNull()
    expect(decodeSupplierAdvanceCommandResult(result({ link: link() }), Company)?.link?.purchaseOrderId).toBe(Order)
    expect(decodeSupplierAdvanceCommandResult(result({ link: link({ companyId: Party }) }), Company)).toBeNull()
    expect(decodeSupplierAdvanceCommandResult({ ...result(), originalCorrelationId: null }, Company)).toBeNull()
  })
})

describe('SupplierAdvancesPage', () => {
  it('shows loading, empty, 403 and 401 to the boundary, 503 with retry and a malformed answer', async () => {
    route(() => new Promise<Response>(() => {})); mount()
    expect(await screen.findByText(/Yükleniyor|yükleniyor/)).toBeTruthy()
    remount(); route(() => json({ items: [] })); mount()
    expect(await screen.findByText(T.noPending)).toBeTruthy()
    remount(); route(() => json(null, 403)); mount()
    expect(await screen.findByText(/Yetkiniz yok/)).toBeTruthy()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, expect.anything()))
    remount(); route(() => json(null, 401)); mount()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(401, expect.anything()))
    remount(); route(() => json(null, 503)); mount()
    expect(await screen.findByText(/Servis geçici olarak kullanılamıyor/)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
    remount(); route(() => json({ items: [approved()] })); mount()
    expect(await screen.findByText(/Beklenmeyen yanıt/)).toBeTruthy()
  })
  it('does not read the pending list without the approve capability and hides the link form without the link capability', async () => {
    shell.capabilities = ['finance.supplier-advances.workspace', 'finance.supplier-advances.link']
    const fetch = route(() => json({ items: [offset()] })); mount()
    expect(await screen.findByText(T.noApprove)).toBeTruthy()
    expect(screen.getByRole('group', { name: T.linkTitle })).toBeTruthy()
    expect(screen.getByRole('note').textContent).toBe(T.cancelledOrderNote)
    expect(fetch).not.toHaveBeenCalled()
    remount(); shell.capabilities = ['finance.supplier-advances.workspace', 'finance.supplier-advance-offsets.approve']
    route(() => json({ items: [offset()] })); mount()
    await screen.findByRole('table', { name: T.pending })
    expect(screen.queryByRole('group', { name: T.linkTitle })).toBeNull()
    expect(screen.queryByRole('button', { name: T.link })).toBeNull()
    expect(screen.getByText(T.noLink)).toBeTruthy()
  })
  it('shows only the reasons, no command button and no read, when neither name is granted', async () => {
    shell.capabilities = ['finance.supplier-advances.workspace']
    const fetch = route(() => json({ items: [offset()] })); mount()
    expect(await screen.findByText(T.noApprove)).toBeTruthy()
    expect(screen.getByText(T.noLink)).toBeTruthy()
    for (const name of [T.link, T.approve, T.reject, T.refresh]) expect(screen.queryByRole('button', { name })).toBeNull()
    expect(fetch).not.toHaveBeenCalled()
  })
  it('links a payment to an order with an idempotency key and refuses a malformed id before sending', async () => {
    const fetch = route((_url, init) => init?.method === 'POST' ? json(result({ link: link() })) : json({ items: [] }))
    mount(); await screen.findByText(T.noPending)
    fireEvent.change(screen.getByLabelText(T.paymentId), { target: { value: 'SENTETIK-not-an-id' } })
    expect(screen.getByText(T.invalidId)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.link }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.change(screen.getByLabelText(T.paymentId), { target: { value: Payment } })
    fireEvent.change(screen.getByLabelText(T.purchaseOrderId), { target: { value: Order } })
    fireEvent.click(screen.getByRole('button', { name: T.link }))
    expect(await screen.findByText(T.linked)).toBeTruthy()
    const [call] = posts(fetch)
    expect(call![0]).toMatch(/\/finance\/supplier-advances$/)
    expect(key(call!)).toMatch(/^[0-9a-f-]{36}$/)
    expect(JSON.parse(String(call![1]!.body))).toEqual({ paymentId: Payment, purchaseOrderId: Order })
  })
  it('approves a partial amount with the expected version, and blocks a non-positive amount', async () => {
    const fetch = route((_url, init) => init?.method === 'POST' ? json(result({ offset: approved() })) : json({ items: [offset()] }))
    mount(); const amount = await screen.findByLabelText(T.amount) as HTMLInputElement
    expect(amount.value).toBe('50000')
    fireEvent.change(amount, { target: { value: '0' } })
    expect(screen.getByText(T.invalidAmount)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.approve }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.change(amount, { target: { value: '20000' } })
    fireEvent.click(screen.getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.done)).toBeTruthy()
    const [call] = posts(fetch)
    expect(call![0]).toContain(`/finance/supplier-advances/offsets/${Proposal}/approval`)
    expect(JSON.parse(String(call![1]!.body))).toEqual({ expectedVersion: '1', amount: '20000' })
  })
  it('rejects only with a reason', async () => {
    const fetch = route((_url, init) => init?.method === 'POST'
      ? json(result({ offset: offset({ status: 'Rejected', decidedBy: 'SENTETIK-checker', decidedAtUtc: '2026-12-22T11:00:00Z',
        decisionReason: 'SENTETIK ret', version: '2' }) }))
      : json({ items: [offset()] }))
    mount(); const reject = await screen.findByRole('button', { name: T.reject }) as HTMLButtonElement
    expect(reject.disabled).toBe(true)
    fireEvent.change(screen.getByLabelText(T.rejectReason), { target: { value: '  SENTETIK ret ' } })
    fireEvent.click(reject)
    expect(await screen.findByText(T.done)).toBeTruthy()
    expect(JSON.parse(String(posts(fetch)[0]![1]!.body))).toEqual({ expectedVersion: '1', reason: 'SENTETIK ret' })
  })
  it.each([
    ['supplier_advance_offset_foreign_currency_open', 'ValidationFailed', 422],
    ['supplier_advance_offset_stale', 'VersionConflict', 409],
    ['supplier_advance_offset_decider_is_preparer', 'ValidationFailed', 422],
    ['supplier_advance_offset_amount_exceeds_proposal', 'ValidationFailed', 422],
    ['finance_payment_exceeds_supplier_return_cap', 'ValidationFailed', 422],
    ['supplier_advance_offset_refund_pending', 'ValidationFailed', 422],
  ])('shows the server refusal %s in Turkish', async (code, outcome, status) => {
    route((_url, init) => init?.method === 'POST' ? json(result({ outcome, code }), status) : json({ items: [offset()] }))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(`${T.refused} ${T.codes[code]}`)).toBeTruthy()
  })
  it('shows the foreign-currency refusal text exactly', () => {
    expect(T.codes.supplier_advance_offset_foreign_currency_open).toBe('Dövizli fatura kaleminde avans mahsubu henüz açılmadı.')
  })
  it('says a draft order is not approved when the link is refused', async () => {
    route((_url, init) => init?.method === 'POST'
      ? json(result({ outcome: 'ValidationFailed', code: 'supplier_advance_order_not_approved' }), 422) : json({ items: [] }))
    mount(); await screen.findByText(T.noPending)
    fireEvent.change(screen.getByLabelText(T.paymentId), { target: { value: Payment } })
    fireEvent.change(screen.getByLabelText(T.purchaseOrderId), { target: { value: Order } })
    fireEvent.click(screen.getByRole('button', { name: T.link }))
    expect(await screen.findByText(`${T.refused} Sipariş onaylı değil.`)).toBeTruthy()
  })
  it('keeps the same key when the replay headers disagree with the body, then shows the replayed answer', async () => {
    const answers = [json(result({ replayed: true, offset: approved() })),
      json(result({ replayed: true, correlationId: 'SENTETIK-first', offset: approved() }), 200,
        { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-first' })]
    const fetch = route((_url, init) => init?.method === 'POST' ? answers.shift()! : json({ items: [offset()] }))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.approve }) as HTMLButtonElement).closest('fieldset')!.disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: T.resend }))
    expect(await screen.findByText(T.replayed)).toBeTruthy()
    const sent = posts(fetch)
    expect(sent).toHaveLength(2)
    expect(key(sent[0]!)).toBe(key(sent[1]!))
  })
  it('reports a 403 command refusal to the boundary and treats a success for another proposal as unknown', async () => {
    route((_url, init) => init?.method === 'POST' ? json(null, 403) : json({ items: [offset()] }))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(`${T.refused} ${T.status403}`)).toBeTruthy()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, expect.anything()))
    route(() => json(result({ offset: approved({ id: Allocation }) })))
    expect(await sendSupplierAdvance(Company, { operation: 'approve', key: 'a043bbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', proposalId: Proposal,
      request: { expectedVersion: '1', amount: null } })).toEqual({ type: 'unknown' })
  })
})
