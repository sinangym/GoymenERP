import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  CUSTOMER_RECEIPT_RECORD_CAPABILITY,
  CUSTOMER_RECEIPT_REVERSE_CAPABILITY,
  CUSTOMER_RECEIPT_ROUTE,
  customerArrivalReceiptPath,
  customerReceiptPath,
  INVENTORY_STOCK_POSITIONS_CAPABILITY,
} from './capabilities'
import { CustomerGoodsArrivalPage } from './CustomerGoodsArrivalPage'
import { CustomerGoodsReceiptCreatePage } from './CustomerGoodsReceiptCreatePage'
import { CustomerGoodsReceiptDetailPage } from './CustomerGoodsReceiptDetailPage'
import { CustomerGoodsReceiptListPage } from './CustomerGoodsReceiptListPage'
import { decodeCustomerArrivalList, decodeCustomerReceipt, decodeCustomerReceiptList, isCustomerReceiptRequest } from './customerGoodsReceiptContract'
import { CUSTOMER_RECEIPT_TEXT as T } from './customerGoodsReceiptText'

// SENTETIK data only.
const COMPANY = '22222222-2222-4222-8222-222222222222'
const RECEIPT = '11111111-1111-4111-8111-111111111111'
const OWNER = '33333333-3333-4333-8333-333333333333'
const ACCOUNT = '44444444-4444-4444-8444-444444444444'
const LOCATION = '55555555-5555-4555-8555-555555555555'
const PRODUCT = '66666666-6666-4666-8666-666666666666'
const LINE = '77777777-7777-4777-8777-777777777777'
const LABEL = '88888888-8888-4888-8888-888888888888'
const OTHER = '99999999-9999-4999-8999-999999999999'

const context = vi.hoisted(() => ({ capabilities: [] as string[], report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1,
    activeContext: { userId: 'actor-a', companyId: '22222222-2222-4222-8222-222222222222', scopeMode: 'single' } }),
}))
vi.mock('../shell/shellState', () => ({ contextKey: () => ['fixture'], contextKeyString: () => 'fixture',
  hasCapability: (_: unknown, capability: string) => context.capabilities.includes(capability) }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: context.report }) }))
vi.mock('../cari/PartyPicker', () => ({
  PartyPicker: ({ label, onChange }: { label: string; onChange: (choice: unknown) => void }) => <button type="button"
    onClick={() => onChange({ partyId: '33333333-3333-4333-8333-333333333333', companyAccountId: '44444444-4444-4444-8444-444444444444', label: 'M-1' })}>{label}</button>,
}))

const line = { lineId: LINE, labelId: LABEL, labelCode: 'MM-1', labelVersion: '1', productId: PRODUCT, productCode: 'RULO-1',
  productName: 'SENTETIK rulo', heatNumber: 'D-1', coilNumber: null, quantityKg: '1250.5', pieceCount: 12, reversal: null }
const receipt = { receiptId: RECEIPT, companyId: COMPANY, ownerPartyId: OWNER, ownerCompanyAccountId: ACCOUNT, ownerCode: 'M-1',
  ownerName: 'SENTETIK Müşteri', locationId: LOCATION, locationCode: 'A-01', locationName: 'Ana depo', receivedOn: '2026-12-22',
  documentNumber: 'IRS-1', documentDate: '2026-12-21', weighingTicketNumber: 'T-9', note: null,
  recordedAtUtc: '2026-12-22T08:00:00+00:00', totalKg: '1250.5', lines: [line] }
const undone = { ...receipt, lines: [{ ...line, reversal: { movementId: OTHER, reason: 'Yanlış müşteri', reversedAtUtc: '2026-12-22T09:00:00+00:00' } }] }
const summary = { receiptId: RECEIPT, ownerPartyId: OWNER, ownerCode: 'M-1', ownerName: 'SENTETIK Müşteri', receivedOn: '2026-12-22',
  documentNumber: 'IRS-1', lineCount: 2, reversedLineCount: 1, totalKg: '1250.5', recordedAtUtc: '2026-12-22T08:00:00+00:00' }

const arrival = { arrivalId: OTHER, companyId: COMPANY, ownerPartyId: OWNER, ownerCompanyAccountId: ACCOUNT, ownerCode: 'M-1',
  ownerName: 'SENTETIK Bekleyen', locationId: LOCATION, locationCode: 'A-01', locationName: 'Ana depo', arrivedAtUtc: '2026-12-22T08:00:00+00:00',
  temporaryReference: 'GEC-1', documentMissing: true, weighingMissing: false, responsiblePerson: 'SENTETIK Sorumlu', declaredKg: '5000',
  note: null, recordedAtUtc: '2026-12-22T08:05:00+00:00', receiptId: null }
const waiting = (...items: object[]): Answer => ({ status: 200, body: { companyId: COMPANY, items, windowFull: false } })

type Answer = { status: number; body?: unknown; headers?: Record<string, string> } | 'lost'
let answers: Record<string, Answer[]>
let sent: { path: string; key: string | null; body: Record<string, unknown> }[]

function answer(method: string, path: string, ...next: Answer[]) { answers[`${method} ${path}`] = next }

const clients: QueryClient[] = []
function mount(path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  clients.push(client)
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[path]}><Routes>
    <Route path={CUSTOMER_RECEIPT_ROUTE.list} element={<CustomerGoodsReceiptListPage />} />
    <Route path={CUSTOMER_RECEIPT_ROUTE.create} element={<CustomerGoodsReceiptCreatePage />} />
    <Route path={CUSTOMER_RECEIPT_ROUTE.arrival} element={<CustomerGoodsArrivalPage />} />
    <Route path={CUSTOMER_RECEIPT_ROUTE.detail} element={<CustomerGoodsReceiptDetailPage />} />
  </Routes></MemoryRouter></QueryClientProvider>)
}

const ROOT = '/api/v1/inventory/customer-goods-receipts'
const ARRIVALS = `${ROOT}/arrivals`
beforeEach(() => {
  sessionStorage.clear()
  context.report.mockReset()
  context.capabilities = [CUSTOMER_RECEIPT_RECORD_CAPABILITY, CUSTOMER_RECEIPT_REVERSE_CAPABILITY, INVENTORY_STOCK_POSITIONS_CAPABILITY]
  answers = {}
  sent = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const path = url.split('?')[0]
    const method = init?.method ?? 'GET'
    const headers = init?.headers as Record<string, string>
    if (method === 'POST') sent.push({ path, key: headers['Idempotency-Key'] ?? null, body: JSON.parse(String(init?.body)) as Record<string, unknown> })
    const queue = answers[`${method} ${path}`]
    const next = queue === undefined ? { status: 404 } : queue.length > 1 ? queue.shift()! : queue[0]
    if (next === 'lost') throw new TypeError('lost')
    return new Response(JSON.stringify(next.body ?? {}), { status: next.status, headers: next.headers })
  }))
  answer('GET', ROOT, { status: 200, body: { companyId: COMPANY, items: [summary], windowFull: false } })
  answer('GET', ARRIVALS, waiting())
  answer('GET', `${ROOT}/${RECEIPT}`, { status: 200, body: receipt })
  answer('GET', `${ROOT}/references/locations`, { status: 200, body: { items: [{ locationId: LOCATION, locationCode: 'A-01',
    locationName: 'Ana depo', siteId: OTHER, siteCode: 'T-1', siteName: 'Merkez' }], searchWindowFull: false } })
  answer('GET', `${ROOT}/references/products`, { status: 200, body: { items: [{ productId: PRODUCT, productVersion: '7', code: 'RULO-1',
    name: 'SENTETIK rulo', stockUnitId: OTHER, stockUnitCode: 'kg', profileId: OTHER, profileVersion: '3' }], searchWindowFull: false } })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); vi.unstubAllGlobals() })

const refused = (status: number, code: string, extra: object = {}): Answer => ({ status, body: { code, ...extra } })

describe('customer goods receipt contract', () => {
  it('accepts the exact receipt and refuses a missing, extra or mistyped member', () => {
    expect(decodeCustomerReceipt(receipt)).toEqual(receipt)
    expect(decodeCustomerReceipt(undone)).toEqual(undone)
    const { note: _note, ...missing } = receipt
    for (const bad of [missing, { ...receipt, price: '1' }, { ...receipt, totalKg: 1250.5 }, { ...receipt, lines: [] },
      { ...receipt, lines: [line, line] }, { ...receipt, lines: [{ ...line, pieceCount: 0 }] }]) {
      expect(decodeCustomerReceipt(bad)).toBeNull()
    }
  })

  it('refuses a list row with more undone lines than lines', () => {
    expect(decodeCustomerReceiptList({ companyId: COMPANY, windowFull: false, items: [{ ...summary, reversedLineCount: 3 }] })).toBeNull()
  })
})

describe('customer goods receipt list', () => {
  it('shows the owner, the document and how many pieces were undone', async () => {
    mount(CUSTOMER_RECEIPT_ROUTE.list)
    const row = (await screen.findByText('SENTETIK Müşteri')).closest('tr')!
    expect(within(row).getByText('2 (1 geri alındı)')).toBeTruthy()
    expect(within(row).getByRole('link').getAttribute('href')).toBe(customerReceiptPath(RECEIPT))
    expect(screen.getByRole('link', { name: T.newReceipt })).toBeTruthy()
  })

  it('offers no new receipt without the record grant and says when there is none yet', async () => {
    context.capabilities = []
    answer('GET', ROOT, { status: 200, body: { companyId: COMPANY, items: [], windowFull: false } })
    mount(CUSTOMER_RECEIPT_ROUTE.list)
    await screen.findByText(T.empty)
    expect(screen.queryByRole('link', { name: T.newReceipt })).toBeNull()
  })

  it('treats another company\'s list as malformed and reports a lost authority', async () => {
    answer('GET', ROOT, { status: 200, body: { companyId: OTHER, items: [summary], windowFull: false } })
    mount(CUSTOMER_RECEIPT_ROUTE.list)
    await waitFor(() => expect(screen.queryByText(/yükleniyor/i)).toBeNull())
    expect(screen.queryByText('SENTETIK Müşteri')).toBeNull()
    cleanup()
    answer('GET', ROOT, { status: 403 })
    mount(CUSTOMER_RECEIPT_ROUTE.list)
    await waitFor(() => expect(context.report).toHaveBeenCalledWith(403, expect.anything()))
  })
})

async function fill(user: ReturnType<typeof userEvent.setup>, skipTicket = false) {
  await user.click(screen.getByRole('button', { name: T.owner }))
  await user.type(screen.getByLabelText(T.receivedOn), '2026-12-22')
  await user.type(screen.getByLabelText(T.documentNumber), 'IRS-1')
  await user.type(screen.getByLabelText(T.documentDate), '2026-12-21')
  if (!skipTicket) await user.type(screen.getByLabelText(T.weighingTicket), 'T-9')
  await user.click(screen.getByRole('button', { name: T.locationFetch }))
  await screen.findByRole('option', { name: /Ana depo/ })
  await user.selectOptions(screen.getByLabelText(T.location), LOCATION)
  await user.click(screen.getByRole('button', { name: T.productFetch }))
  await screen.findByRole('option', { name: /SENTETIK rulo/ })
  await user.selectOptions(screen.getByLabelText(T.product), PRODUCT)
  await user.type(screen.getByLabelText(T.labelCode), 'MM-1')
  await user.type(screen.getByLabelText(T.weighedKg), '1250,5')
  await user.type(screen.getByLabelText(T.pieceCount), '12')
  await user.click(screen.getByRole('button', { name: T.save }))
}

/** The server's receipt of what the form sent. */
function stored(status: 200 | 201): Answer {
  return { status, get body() { return { ...receipt, receiptId: sent.at(-1)!.body.receiptId } },
    headers: status === 200 ? { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr' } : {} }
}

describe('customer goods receipt form', () => {
  it('sends the owner, the papers and the weighed piece exactly as typed', async () => {
    answer('POST', ROOT, stored(201))
    mount(CUSTOMER_RECEIPT_ROUTE.create)
    await fill(userEvent.setup())
    await waitFor(() => expect(sent).toHaveLength(1))
    expect(isCustomerReceiptRequest(sent[0].body)).toBe(true)
    expect(sent[0].body).toMatchObject({ ownerPartyId: OWNER, ownerCompanyAccountId: ACCOUNT, locationId: LOCATION, receivedOn: '2026-12-22',
      documentNumber: 'IRS-1', documentDate: '2026-12-21', weighingTicketNumber: 'T-9',
      lines: [{ labelCode: 'MM-1', productId: PRODUCT, productVersion: '7', quantityKg: '1250.5', pieceCount: 12, heatNumber: null, coilNumber: null }] })
    await waitFor(() => expect(sessionStorage.length).toBe(0))
  })

  it('does not send without the weighing ticket', async () => {
    mount(CUSTOMER_RECEIPT_ROUTE.create)
    await fill(userEvent.setup(), true)
    expect(screen.getByRole('alert').textContent).toBe(T.headerRequired)
    expect(sent).toHaveLength(0)
  })

  it('resends a lost answer with the same key and payload', async () => {
    answer('POST', ROOT, 'lost', stored(200))
    mount(CUSTOMER_RECEIPT_ROUTE.create)
    const user = userEvent.setup()
    await fill(user)
    await user.click(await screen.findByRole('button', { name: T.resend }))
    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1]).toEqual(sent[0])
    await waitFor(() => expect(sessionStorage.length).toBe(0))
  })

  it('names the refusal and the piece to correct, and lets the form be sent again with a new key', async () => {
    answer('POST', ROOT, refused(422, 'inventory_product_ineligible', { issues: [{ field: 'lines[0].productId', code: 'x' }] }), stored(201))
    mount(CUSTOMER_RECEIPT_ROUTE.create)
    const user = userEvent.setup()
    await fill(user)
    expect((await screen.findByRole('alert')).textContent).toContain('Düzeltilecek: parça 1.')
    await user.click(screen.getByRole('button', { name: T.save }))
    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1].key).not.toBe(sent[0].key)
  })

  it('is closed without the record grant', () => {
    context.capabilities = []
    mount(CUSTOMER_RECEIPT_ROUTE.create)
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
  })
})

describe('customer goods waiting for their papers', () => {
  async function wait(user: ReturnType<typeof userEvent.setup>, missing = true) {
    await user.click(screen.getByRole('button', { name: T.owner }))
    await user.type(screen.getByLabelText(T.arrivedAt), '2020-01-02T08:30')
    await user.type(screen.getByLabelText(T.temporaryReference), 'GEC-1')
    if (missing) await user.click(screen.getByLabelText(T.documentMissing))
    await user.type(screen.getByLabelText(T.responsible), 'SENTETIK Sorumlu')
    await user.click(screen.getByRole('button', { name: T.locationFetch }))
    await screen.findByRole('option', { name: /Ana depo/ })
    await user.selectOptions(screen.getByLabelText(T.waitingPlace), LOCATION)
    await user.type(screen.getByLabelText(T.declaredKg), '5000')
    await user.click(screen.getByRole('button', { name: T.saveArrival }))
  }

  it('refuses a waiting row that misses nothing or was already received', () => {
    const list = (row: object) => decodeCustomerArrivalList({ companyId: COMPANY, windowFull: false, items: [row] })
    expect(list(arrival)).not.toBeNull()
    expect(list({ ...arrival, documentMissing: false })).toBeNull()
    expect(list({ ...arrival, receiptId: RECEIPT })).toBeNull()
  })

  it('lists them apart from the receipts and links each to its receipt form', async () => {
    answer('GET', ARRIVALS, waiting(arrival))
    mount(CUSTOMER_RECEIPT_ROUTE.list)
    const row = (await screen.findByText('SENTETIK Bekleyen')).closest('tr')!
    expect(within(row).getByText('Belge')).toBeTruthy()
    expect(within(row).getByRole('link', { name: T.acceptOf('GEC-1') }).getAttribute('href')).toBe(customerArrivalReceiptPath(OTHER))
    expect(screen.getByText(T.waitingIntro)).toBeTruthy()
  })

  it('records the arrival with what is missing and resends a lost answer unchanged', async () => {
    answer('POST', ARRIVALS, 'lost', { status: 200, get body() { return { ...arrival, arrivalId: sent.at(-1)!.body.arrivalId } },
      headers: { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr' } })
    mount(CUSTOMER_RECEIPT_ROUTE.arrival)
    const user = userEvent.setup()
    await wait(user)
    await user.click(await screen.findByRole('button', { name: T.resend }))
    await screen.findByText(T.arrivalRecorded)
    expect(sent[1]).toEqual(sent[0])
    expect(sent[0].body).toMatchObject({ ownerPartyId: OWNER, locationId: LOCATION, temporaryReference: 'GEC-1', documentMissing: true,
      weighingMissing: false, responsiblePerson: 'SENTETIK Sorumlu', declaredKg: '5000', arrivedAtUtc: new Date('2020-01-02T08:30').toISOString() })
    expect(sessionStorage.length).toBe(0)
  })

  it('is not sent while nothing is marked missing', async () => {
    mount(CUSTOMER_RECEIPT_ROUTE.arrival)
    await wait(userEvent.setup(), false)
    expect(screen.getByRole('alert').textContent).toBe(T.arrivalRequired)
    expect(sent).toHaveLength(0)
  })

  it('receives the waiting goods for their own customer and names the record', async () => {
    answer('GET', ARRIVALS, waiting(arrival))
    answer('POST', ROOT, stored(201))
    mount(customerArrivalReceiptPath(OTHER))
    await screen.findByText(T.completing('GEC-1', 'Belge'))
    await fill(userEvent.setup())
    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].body).toMatchObject({ arrivalId: OTHER, ownerPartyId: OWNER, ownerCompanyAccountId: ACCOUNT })
  })

  it('offers no form for goods that no longer wait', async () => {
    mount(customerArrivalReceiptPath(OTHER))
    await screen.findByText(T.arrivalGone)
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
  })
})

describe('customer goods receipt detail', () => {
  const REVERSAL = `${ROOT}/${RECEIPT}/lines/${LINE}/reversal`

  it('links each piece to its label and undoes one with its version and reason', async () => {
    answer('POST', REVERSAL, { status: 201, body: undone })
    answer('GET', `${ROOT}/${RECEIPT}`, { status: 200, body: receipt }, { status: 200, body: undone })
    mount(customerReceiptPath(RECEIPT))
    const user = userEvent.setup()
    expect((await screen.findByRole('link', { name: 'MM-1' })).getAttribute('href')).toContain(LABEL)
    await user.click(screen.getByRole('button', { name: T.undoTitle('MM-1') }))
    await user.click(screen.getByRole('button', { name: T.undoConfirm }))
    expect(screen.getByText(T.reasonRequired)).toBeTruthy()
    await user.type(screen.getByLabelText(T.reason), 'Yanlış müşteri')
    await user.click(screen.getByRole('button', { name: T.undoConfirm }))
    await screen.findByText(T.reversed('Yanlış müşteri'))
    expect(sent).toHaveLength(1)
    expect(sent[0].body).toEqual({ expectedLabelVersion: '1', reason: 'Yanlış müşteri' })
    expect(screen.queryByRole('button', { name: T.undoTitle('MM-1') })).toBeNull()
  })

  it('says why a used piece cannot be undone', async () => {
    answer('POST', REVERSAL, refused(409, 'inventory_customer_receipt_stock_changed'))
    mount(customerReceiptPath(RECEIPT))
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.undoTitle('MM-1') }))
    await user.type(screen.getByLabelText(T.reason), 'Yanlış')
    await user.click(screen.getByRole('button', { name: T.undoConfirm }))
    await screen.findByText(/bu kabul geri alınamaz/)
  })

  it('offers no undo without its own grant', async () => {
    context.capabilities = [CUSTOMER_RECEIPT_RECORD_CAPABILITY]
    mount(customerReceiptPath(RECEIPT))
    await screen.findByText('SENTETIK Müşteri')
    expect(screen.queryByRole('button', { name: T.undoTitle('MM-1') })).toBeNull()
  })
})
