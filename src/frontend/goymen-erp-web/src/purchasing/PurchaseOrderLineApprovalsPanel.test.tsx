import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { PurchaseOrderLine, PurchaseOrderStatus } from './contract'
import { NO_OTHER_APPROVER_TEXT, ORDER_LINE_APPROVAL_PROBLEM_TEXT, ORDER_LINE_APPROVAL_TEXT as T } from './orderLineApprovalText'
import { PurchaseOrderLineApprovalsPanel, type PurchaseOrderLineApprovalsPanelProps } from './PurchaseOrderLineApprovalsPanel'

// SENTETIK: synthetic identities and texts only.
const scenario = vi.hoisted(() => ({ report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => {
  const boundary = { capture: () => ({ token: 1 }), report: scenario.report }
  return { useAuthBoundary: () => boundary }
})

const COMPANY = '22222222-2222-4222-8222-222222222222'
const ACTOR = '33333333-3333-4333-8333-333333333333'
const ORDER = '11111111-1111-4111-8111-111111111111'
const STOCK_LINE = '77777777-7777-4777-8777-777777777771'
const EXPENSE_LINE = '77777777-7777-4777-8777-777777777772'
const BOUND_LINE = '77777777-7777-4777-8777-777777777773'
const SERVICE_ORDER = '55555555-5555-4555-8555-555555555555'
const DEPARTMENT = '66666666-6666-4666-8666-666666666666'
const UNKNOWN_DEPARTMENT = '66666666-6666-4666-8666-666666666667'
const NO_OTHER = 'purchasing_order_line_no_other_approver'

function orderLine(lineId: string, lineNo: number): PurchaseOrderLine {
  return {
    lineId, lineNo, kind: 'General', parentLineId: null, sourceRequestLineId: null, productId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb',
    productVersion: '1', unitId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', ordered: '10', technical: '0', committed: '0', accepted: '0', remaining: '0',
  }
}
function orderOf(version = '5', status: PurchaseOrderStatus = 'Draft') {
  return {
    id: ORDER, companyId: COMPANY, status, version, supplierPartyId: '44444444-4444-4444-8444-444444444444',
    companyAccountId: '55555555-5555-4555-8555-555555555556', sourceRequestId: null, effectiveOn: '2026-12-23',
    createdAtUtc: '2026-12-23T08:00:00Z', updatedAtUtc: '2026-12-23T08:00:00Z', lineCount: 0,
  }
}
const decision = (over: object = {}) => ({
  orderVersion: '4', step: 'Owner', approved: true, decidedBy: 'SENTETIK-onayci', decidedAtUtc: '2026-12-22T21:30:00+00:00', reason: null, current: true, ...over,
})
const stock = (over: object = {}) => ({
  lineId: STOCK_LINE, kind: 'Stock', departmentId: null, status: 'Waiting', nextStep: 'Owner', blockedBy: null, decisions: [] as object[], ...over,
})
const expense = (over: object = {}) => ({ ...stock(), lineId: EXPENSE_LINE, kind: 'Department', departmentId: DEPARTMENT, ...over })
const unclassified = () => expense({ kind: null, departmentId: null, status: 'Blocked', nextStep: null, blockedBy: 'purchasing_line_approval_kind_required' })
const view = (lines: object[], over: object = {}) => ({
  companyId: COMPANY, orderId: ORDER, orderVersion: '5', enabled: true, lines, departments: [{ departmentId: DEPARTMENT, name: 'SENTETIK Bakım' }], ...over,
})
const off = (lines: object[]) => ({ companyId: COMPANY, orderId: ORDER, orderVersion: '5', enabled: false, lines })
const commandBody = (isReplay = false) => ({ detail: { order: orderOf('6'), lines: [] }, isReplay, originalCorrelationId: 'corr-1' })

type Answer = Response | Error | Promise<Response>
const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
const refusal = (status: number, code?: string) => json(code === undefined ? { status } : { status, code }, status)

let reads: (() => Answer)[]
let posts: Answer[]
let sent: { url: string; key: string | null; company: string | null; body: unknown }[]
let readCount: number

beforeEach(() => {
  scenario.report.mockReset()
  sessionStorage.clear()
  reads = []; posts = []; sent = []; readCount = 0
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    let answer: Answer
    if (init?.method === 'POST') {
      const headers = new Headers(init.headers)
      sent.push({ url, key: headers.get('Idempotency-Key'), company: headers.get('X-Company-Id'), body: JSON.parse(init.body as string) })
      answer = posts.shift() ?? new Error('no answer')
    } else {
      expect(url).toMatch(new RegExp(`/purchasing/orders/${ORDER}/line-approvals$`))
      // The last answer repeats.
      answer = reads[Math.min(readCount, reads.length - 1)]()
      readCount += 1
    }
    if (answer instanceof Error) throw answer
    return answer
  }))
})
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

const ALL = { stock: true, department: true, generalManager: true, secondManager: true }
function mount(body: object | null, over: Partial<PurchaseOrderLineApprovalsPanelProps> = {}) {
  if (body !== null) reads = [() => json(body)]
  const onSettled = vi.fn(async () => undefined)
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  const element = (more: Partial<PurchaseOrderLineApprovalsPanelProps> = {}) => <QueryClientProvider client={client}><MemoryRouter>
    <PurchaseOrderLineApprovalsPanel sessionEpoch={1} fenceKey="SENTETIK-a::1" actorId={ACTOR} companyId={COMPANY} order={orderOf()}
      lines={[orderLine(STOCK_LINE, 1), orderLine(EXPENSE_LINE, 2)]} canClassify canDecide={ALL} canOpenServiceOrder onGoToApproval={null}
      onSettled={onSettled} {...over} {...more} />
  </MemoryRouter></QueryClientProvider>
  const rendered = render(element())
  return { onSettled, rerender: (more: Partial<PurchaseOrderLineApprovalsPanelProps>) => rendered.rerender(element(more)), container: rendered.container }
}
const button = (name: string) => screen.findByRole('button', { name })
const panelText = () => screen.getByTestId('purchase-order-line-approvals').textContent ?? ''
const row = async (index: number) => within(await screen.findByRole('table', { name: T.tableLabel })).getAllByRole('row')[index]

describe('AG-031 "Satır onayları" read', () => {
  it('shows each line with its number, kind, department name, status in words and awaited step', async () => {
    mount(view([stock(), expense({ nextStep: 'GeneralManager' }), expense({ lineId: BOUND_LINE, departmentId: UNKNOWN_DEPARTMENT, status: 'Rejected', nextStep: null, serviceOrderId: SERVICE_ORDER })]))
    expect((await row(1)).textContent).toBe(['Satır 1', 'Stok', '—', 'Bekliyor', 'İlk onay'].join(''))
    expect((await row(2)).textContent).toBe(['Satır 2', 'Bölüm', 'SENTETIK Bakım', 'Bekliyor', 'Genel müdür onayı'].join(''))
    const bound = await row(3)
    expect(bound.textContent).toBe(['Hizmet satırı 1', T.boundService, 'Bölüm', T.departmentUnknown, 'Reddedildi', '—'].join(''))
    expect(within(bound).getByRole('link').getAttribute('href')).toBe(`/satinalma/hizmet-siparisleri/${SERVICE_ORDER}`)
    expect(panelText()).not.toContain(UNKNOWN_DEPARTMENT)
  })

  it('warns before a refusal on a bound service line only, and links to the document only with its capability', async () => {
    const { rerender } = mount(view([stock(), expense({ lineId: BOUND_LINE, serviceOrderId: SERVICE_ORDER })]), { canOpenServiceOrder: false })
    expect(within(await row(2)).queryByRole('link')).toBeNull()
    expect(within(screen.getByTestId(`purchase-order-line-approval-${BOUND_LINE}`)).getByText(T.wholeDocumentHint)).toBeTruthy()
    expect(within(screen.getByTestId(`purchase-order-line-approval-${STOCK_LINE}`)).queryByText(T.wholeDocumentHint)).toBeNull()
    rerender({ canOpenServiceOrder: true })
    expect(within(await row(2)).getByRole('link')).toBeTruthy()
  })

  it('shows the decision history with result, person, UTC time, reason, validity and the dropped document', async () => {
    mount(view([stock({ status: 'Rejected', nextStep: null, decisions: [decision({ current: false }),
      decision({ orderVersion: '5', approved: false, reason: 'SENTETIK fiyat yüksek', droppedWholeDocument: true })] })]))
    const history = await screen.findByRole('table', { name: T.historyLabel('Satır 1') })
    const [, first, second] = within(history).getAllByRole('row')
    expect(first.textContent).toBe(['İlk onay', T.approved, 'SENTETIK-onayci', '22.12.2026 21:30', '—', T.voided].join(''))
    expect(second.textContent).toBe(['İlk onay', T.wholeDocumentDropped, 'SENTETIK-onayci', '22.12.2026 21:30', 'SENTETIK fiyat yüksek', T.current].join(''))
  })

  it('shows nothing while the setting is off and no decision is recorded', async () => {
    const { container } = mount(off([]))
    await waitFor(() => expect(container.textContent).toBe(''))
  })

  it('shows only recorded history while the setting is off: no status, no control', async () => {
    mount(off([stock({ status: 'Approved', nextStep: null, decisions: [decision()] })]))
    expect(await screen.findByText(T.historyOnlyNote)).toBeTruthy()
    expect(screen.getByRole('table', { name: T.historyLabel('Satır 1') })).toBeTruthy()
    expect(screen.queryByRole('table', { name: T.tableLabel })).toBeNull()
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('shows a wait without an independent approver as a wait, with the exact text and no control', async () => {
    mount(view([stock({ blockedBy: NO_OTHER })]))
    const text = (await row(1)).textContent
    expect(text).toContain('Bekliyor')
    expect(text).toContain('Bu adımı onaylayacak bağımsız yetkili yok; kayıt bekliyor.')
    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.queryByRole('button')).toBeNull()
    expect(panelText()).not.toContain(NO_OTHER)
  })

  it.each([
    ['purchasing_line_approval_kind_required', ORDER_LINE_APPROVAL_PROBLEM_TEXT.purchasing_line_approval_kind_required],
    ['purchasing_line_approval_limit_missing', ORDER_LINE_APPROVAL_PROBLEM_TEXT.purchasing_line_approval_limit_missing],
    ['purchasing_line_approval_amount_unknown', ORDER_LINE_APPROVAL_PROBLEM_TEXT.purchasing_line_approval_amount_unknown],
    ['purchasing_order_line_approver_undefined', ORDER_LINE_APPROVAL_PROBLEM_TEXT.purchasing_order_line_approver_undefined],
    ['purchasing_something_new', T.unknownBlock],
  ])('names why a line stopped (%s) without its code and offers no decision', async (code, text) => {
    mount(view([expense({ status: 'Blocked', blockedBy: code })]), { canClassify: false })
    expect((await row(1)).textContent).toContain(`Durdu${text}`)
    expect(panelText()).not.toContain(code)
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('says when every line is decided and takes the user to the order approval only where the page has one', async () => {
    const onGoToApproval = vi.fn()
    const ready = view([stock({ status: 'Approved', nextStep: null })], { readyToComplete: true })
    const { rerender } = mount(ready, { onGoToApproval })
    expect(await screen.findByText('Bütün satırlar karara bağlandı. Siparişi hazırlayan dışında, sipariş onaylama yetkisi olan biri siparişi tamamlamalı.')).toBeTruthy()
    await userEvent.click(await button(T.goToApproval))
    expect(onGoToApproval).toHaveBeenCalledTimes(1)
    rerender({ onGoToApproval: null })
    expect(screen.queryByRole('button', { name: T.goToApproval })).toBeNull()
  })

  it('shows loading, then the empty state of an order without lines', async () => {
    let release!: (response: Response) => void
    reads = [() => new Promise<Response>((resolve) => { release = resolve })]
    const { container } = mount(null)
    expect(container.querySelector('[data-state="initial-loading"]')).toBeTruthy()
    await waitFor(() => expect(release).toBeTypeOf('function'))
    release(json(view([])))
    await waitFor(() => expect(container.querySelector('[data-state="empty-no-data"]')).toBeTruthy())
  })

  it.each([
    [401, 'unauthenticated', true], [403, 'forbidden', true], [404, 'not-found', false], [409, 'conflict', false], [503, 'service-unavailable', false],
  ])('shows a %i read as its own state and reports only 401 and 403', async (status, kind, reported) => {
    reads = [() => refusal(status)]
    const { container } = mount(null)
    await waitFor(() => expect(container.querySelector(`[data-state="${kind}"]`)).toBeTruthy())
    expect(scenario.report.mock.calls).toEqual(reported ? [[status, { token: 1 }]] : [])
  })

  it('reads again after a 503 on request', async () => {
    reads = [() => refusal(503, 'purchasing_order_line_approval_policy_unavailable'), () => json(view([stock()]))]
    mount(null)
    await userEvent.click(await button('Tekrar dene'))
    expect((await row(1)).textContent).toContain('Satır 1')
  })

  it.each([['network-error', true], ['offline', false]])('shows %s when no answer came', async (kind, onLine) => {
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(onLine)
    reads = [() => new Error('SENTETIK')]
    const { container } = mount(null)
    await waitFor(() => expect(container.querySelector(`[data-state="${kind}"]`)).toBeTruthy())
  })

  it.each([
    ['an unknown key', view([stock({ extra: 1 })])],
    ['another company', view([stock()], { companyId: '22222222-2222-4222-8222-222222222223' })],
    ['another order', view([stock()], { orderId: '11111111-1111-4111-8111-111111111112' })],
  ])('refuses %s as a malformed response', async (_name, body) => {
    const { container } = mount(body)
    await waitFor(() => expect(container.querySelector('[data-state="malformed-response"]')).toBeTruthy())
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('decides nothing while the two reads met different versions of the order, and offers to read again', async () => {
    const { onSettled } = mount(view([stock()], { orderVersion: '6' }))
    expect(await screen.findByText(T.changed)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    await userEvent.click(await button(T.reload))
    await waitFor(() => expect(onSettled).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(readCount).toBe(2))
  })
})

describe('AG-031 choosing a line\'s kind', () => {
  it('sends the department with the version seen, then reads the order and the approvals again', async () => {
    posts = [json(commandBody())]
    const { onSettled } = mount(view([unclassified()]))
    expect((await row(1)).textContent).toContain(T.kindMissing)
    await userEvent.selectOptions(screen.getByLabelText(T.classifySelect), 'Department')
    await userEvent.click(await button(T.classify))
    expect(screen.getByText(T.departmentRequired)).toBeTruthy()
    expect(sent).toEqual([])
    await userEvent.selectOptions(screen.getByLabelText(T.departmentSelect), 'SENTETIK Bakım')
    await userEvent.click(await button(T.classify))
    const done = await screen.findByText(T.classified)
    expect(done.getAttribute('role')).toBe('status')
    expect(done.parentElement).toBe(document.activeElement)
    expect(sent).toHaveLength(1)
    expect(sent[0].url).toMatch(new RegExp(`/purchasing/orders/${ORDER}/lines/${EXPENSE_LINE}/approval-kind$`))
    expect(sent[0].company).toBe(COMPANY)
    expect(sent[0].key).toMatch(/^[0-9a-f-]{36}$/)
    expect(sent[0].body).toEqual({ expectedVersion: '5', kind: 'Department', departmentId: DEPARTMENT })
    await waitFor(() => expect(readCount).toBe(2))
    expect(onSettled).toHaveBeenCalledTimes(1)
    expect(sessionStorage.length).toBe(0)
  })

  it('sends an investment without a department and asks for a kind first', async () => {
    posts = [json(commandBody())]
    mount(view([unclassified()]))
    await userEvent.click(await button(T.classify))
    expect(screen.getByText(T.kindRequired)).toBeTruthy()
    await userEvent.selectOptions(screen.getByLabelText(T.classifySelect), 'Investment')
    await userEvent.click(await button(T.classify))
    await screen.findByText(T.classified)
    expect(sent.map((item) => item.body)).toEqual([{ expectedVersion: '5', kind: 'Investment', departmentId: null }])
  })

  it('is offered only on a service or expense line of a draft, with the order create capability', async () => {
    const { rerender } = mount(view([stock(), expense()]))
    await row(1)
    expect(screen.getAllByRole('button', { name: T.classify })).toHaveLength(1)
    rerender({ canClassify: false })
    expect(screen.queryByRole('button', { name: T.classify })).toBeNull()
    rerender({ order: orderOf('5', 'Approved') })
    expect(screen.queryByRole('button')).toBeNull()
  })
})

describe('AG-031 deciding one step', () => {
  it('approves with exactly the version, kind and step on the screen', async () => {
    posts = [json(commandBody())]
    const { onSettled } = mount(view([stock()]))
    await userEvent.click(await button(T.approve))
    await screen.findByText(T.lineApproved)
    expect(sent[0].url).toMatch(new RegExp(`/purchasing/orders/${ORDER}/lines/${STOCK_LINE}/decision$`))
    expect(sent[0].body).toEqual({ expectedVersion: '5', kind: 'Stock', step: 'Owner', approved: true, reason: null })
    await waitFor(() => expect(readCount).toBe(2))
    expect(onSettled).toHaveBeenCalledTimes(1)
  })

  it('refuses only with a reason of at most 4000 characters', async () => {
    posts = [json(commandBody())]
    mount(view([expense({ nextStep: 'GeneralManager' })]))
    const reason = await screen.findByLabelText(T.reasonLabel)
    await userEvent.type(reason, '   ')
    await userEvent.click(await button(T.reject))
    expect(screen.getByText(T.reasonRequired)).toBeTruthy()
    expect(reason.getAttribute('aria-invalid')).toBe('true')
    await userEvent.clear(reason)
    await userEvent.click(reason)
    await userEvent.paste('x'.repeat(4001))
    await userEvent.click(await button(T.reject))
    expect(screen.getByText(T.reasonTooLong)).toBeTruthy()
    expect(sent).toEqual([])
    await userEvent.clear(reason)
    await userEvent.type(reason, 'SENTETIK gerekçe')
    await userEvent.click(await button(T.reject))
    await screen.findByText(T.lineRejected)
    expect(sent[0].body).toEqual({ expectedVersion: '5', kind: 'Department', step: 'GeneralManager', approved: false, reason: 'SENTETIK gerekçe' })
  })

  it.each([
    ['stock', stock()], ['department', expense()], ['generalManager', expense({ nextStep: 'GeneralManager' })],
    ['secondManager', expense({ kind: 'Investment', departmentId: null, nextStep: 'SecondManager' })],
  ])('offers the %s step only behind its own capability', async (name, line) => {
    const { rerender } = mount(view([line]), { canDecide: { ...ALL, [name]: false } })
    await row(1)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    rerender({ canDecide: { stock: false, department: false, generalManager: false, secondManager: false, [name]: true } })
    expect(screen.getByRole('button', { name: T.approve })).toBeTruthy()
  })

  it('keeps the same key and body after an unknown outcome, also across a remount', async () => {
    posts = [refusal(503, 'purchasing_order_line_approval_policy_unavailable'), new Error('SENTETIK'),
      json(commandBody(true), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-1' })]
    mount(view([stock(), expense()]))
    await userEvent.click((await screen.findAllByRole('button', { name: T.approve }))[1])
    expect((await screen.findByRole('alert')).textContent).toBe(`${T.unknownReason['service-unavailable']} ${T.unknown}`)
    // Nothing else may start while the result is unknown.
    expect(screen.getAllByRole('button').map((item) => item.textContent)).toEqual([T.retry])
    await userEvent.click(await button(T.retry))
    expect(await screen.findByText(T.unknownReason['network-error'], { exact: false })).toBeTruthy()
    cleanup()
    mount(view([stock(), expense()]))
    await userEvent.click(await button(T.retry))
    await screen.findByText(T.replayed)
    expect(sent).toHaveLength(3)
    expect(sent[1]).toEqual(sent[0])
    expect(sent[2]).toEqual(sent[0])
    expect(sessionStorage.length).toBe(0)
    // The next command is a new one.
    posts = [json(commandBody())]
    await userEvent.click((await screen.findAllByRole('button', { name: T.approve }))[1])
    await screen.findByText(T.lineApproved)
    expect(sent[3].key).not.toBe(sent[0].key)
  })

  it.each([
    ['a replay without its header', () => json(commandBody(true))],
    ['a header without a replay', () => json(commandBody(), 200, { 'Idempotency-Replayed': 'true' })],
    ['another correlation', () => json(commandBody(true), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'other' })],
    ['another order', () => json({ ...commandBody(), detail: { order: { ...orderOf('6'), id: BOUND_LINE }, lines: [] } })],
  ])('does not take %s as success', async (_name, answer) => {
    posts = [answer()]
    const { onSettled } = mount(view([stock()]))
    await userEvent.click(await button(T.approve))
    expect(await screen.findByText(T.unknownReason.undecodable, { exact: false })).toBeTruthy()
    expect(onSettled).not.toHaveBeenCalled()
    expect(sessionStorage.length).toBe(1)
  })

  it.each([...Object.entries(ORDER_LINE_APPROVAL_PROBLEM_TEXT).filter(([code]) => code !== NO_OTHER), ['purchasing_something_new', T.unknownProblem]])(
    'answers %s in words, never with the code, and offers to read again', async (code, text) => {
      posts = [refusal(409, code)]
      const { onSettled } = mount(view([stock()]))
      await userEvent.click(await button(T.approve))
      expect((await screen.findByRole('alert')).textContent).toBe(`${T.notSaved} ${text}`)
      expect(panelText()).not.toContain(code)
      expect(onSettled).not.toHaveBeenCalled()
      expect(sessionStorage.length).toBe(0)
      await userEvent.click(await button(T.reload))
      expect(screen.queryByRole('alert')).toBeNull()
      await waitFor(() => expect(onSettled).toHaveBeenCalledTimes(1))
      await waitFor(() => expect(readCount).toBe(2))
    })

  it('shows the refusal for want of an independent approver as a wait, not an error', async () => {
    posts = [refusal(409, NO_OTHER)]
    mount(view([stock()]))
    await userEvent.click(await button(T.approve))
    expect((await screen.findByText(NO_OTHER_APPROVER_TEXT)).getAttribute('role')).toBe('status')
    expect(screen.queryByRole('alert')).toBeNull()
    expect(panelText()).not.toContain(T.notSaved)
  })

  it.each([[401, true], [403, true], [404, false]])('answers a %i in words and reports only 401 and 403', async (status, reported) => {
    posts = [refusal(status, status === 403 ? 'forbidden' : undefined)]
    mount(view([stock()]))
    await userEvent.click(await button(T.approve))
    const text = (await screen.findByRole('alert')).textContent
    expect(text).not.toContain(T.unknownProblem)
    expect(text).not.toMatch(/forbidden|\d/)
    expect(scenario.report.mock.calls).toEqual(reported ? [[status, { token: 1 }]] : [])
  })

  it('sends once while an answer is awaited and drops an answer from a left context', async () => {
    let release!: (response: Response) => void
    posts = [new Promise<Response>((resolve) => { release = resolve })]
    const { onSettled, rerender } = mount(view([stock()]))
    await userEvent.click(await button(T.approve))
    expect((await button(T.sending) as HTMLButtonElement).disabled).toBe(true)
    rerender({ fenceKey: 'SENTETIK-b::2' })
    release(json(commandBody()))
    await new Promise((resolve) => { setTimeout(resolve, 20) })
    expect(screen.queryByText(T.lineApproved)).toBeNull()
    expect(onSettled).not.toHaveBeenCalled()
    expect(sent).toHaveLength(1)
  })
})
