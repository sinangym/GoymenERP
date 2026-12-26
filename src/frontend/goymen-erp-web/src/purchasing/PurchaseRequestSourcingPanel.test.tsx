import { cleanup, render, screen, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { PurchaseRequestSourcingPanel } from './PurchaseRequestSourcingPanel'
import { decodeRequestSourcing } from './requestSourcingContract'
import { REQUEST_SOURCING_TEXT as T } from './requestSourcingText'

const scenario = vi.hoisted(() => ({ canOpenOrder: true, report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ routeEntryGeneration: 1 }) }))
vi.mock('../shell/shellState', () => ({ hasCapability: (_: unknown, capability: string) => capability === 'purchasing.orders.detail' && scenario.canOpenOrder }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({}), report: scenario.report }) }))

/** SENTETIK data only. */
const COMPANY = '22222222-2222-4222-8222-222222222222'
const REQUEST = '66666666-6666-4666-8666-666666666666'
const LINE_1 = 'aaaaaaaa-0000-4000-8000-000000000001'
const LINE_2 = 'aaaaaaaa-0000-4000-8000-000000000002'
const ORDER = '11111111-1111-4111-8111-111111111111'
const share = (overrides: Record<string, unknown> = {}) => ({ orderId: ORDER, documentNumber: 'SA-2026-0001', orderStatus: 'Approved',
  orderLineId: 'bbbbbbbb-0000-4000-8000-000000000001', quantity: '600', ...overrides })
const line = (overrides: Record<string, unknown> = {}) => ({ lineId: LINE_1, lineNo: 1, productId: 'cccccccc-0000-4000-8000-0000000000c1',
  unitId: 'dddddddd-0000-4000-8000-0000000000d1', requestedQuantity: '1000', orderedQuantity: '600', draftQuantity: '150',
  remainingQuantity: '400', orders: [share()], productCode: 'SENTETIK-URUN', productName: 'SENTETIK Bant', purchasableProductVersion: '3',
  productUnavailableReason: null, ...overrides })
const sourcing = (lines: unknown[] = [line()]) => ({ requestId: REQUEST, requestStatus: 'Approved', requestVersion: '3', lines })

let answer: () => Response
beforeEach(() => {
  scenario.canOpenOrder = true
  answer = () => new Response(JSON.stringify(sourcing()), { status: 200, headers: { 'Content-Type': 'application/json' } })
  vi.stubGlobal('fetch', vi.fn(async () => answer()))
})
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <PurchaseRequestSourcingPanel namespace="SENTETIK" companyId={COMPANY} requestId={REQUEST} requestVersion="3" />
  </MemoryRouter></QueryClientProvider>)
}

describe('AG-010 request sourcing decoder', () => {
  it('accepts the exact contract of the request asked for only', () => {
    expect(decodeRequestSourcing(sourcing(), REQUEST)?.lines[0]?.remainingQuantity).toBe('400')
    expect(decodeRequestSourcing(sourcing(), '77777777-7777-4777-8777-777777777777')).toBeNull()
    expect(decodeRequestSourcing({ ...sourcing(), extra: 1 }, REQUEST)).toBeNull()
    expect(decodeRequestSourcing(sourcing([line({ extra: 1 })]), REQUEST)).toBeNull()
    expect(decodeRequestSourcing(sourcing([line({ orders: [share({ orderStatus: 'Closed' })] })]), REQUEST)).toBeNull()
    expect(decodeRequestSourcing(sourcing([line({ requestedQuantity: 1000 })]), REQUEST)).toBeNull()
    expect(decodeRequestSourcing(sourcing([line(), line()]), REQUEST)).toBeNull()
    // A cancelled order can have taken more than the line asked: the server's negative remaining is shown as it is.
    expect(decodeRequestSourcing(sourcing([line({ remainingQuantity: '-50' })]), REQUEST)?.lines[0]?.remainingQuantity).toBe('-50')
    expect(decodeRequestSourcing(sourcing([line({ orderedQuantity: '-1' })]), REQUEST)).toBeNull()
  })
})

/**
 * K-46 parity: the wire body of A2's PurchaseRequestLineSourcingViewV1 (11d89896) as the API's System.Text.Json writes it — camelCase,
 * properties in record order, null values written (the record carries no JsonIgnore). Typed from the C# record, not captured from a
 * running server (no .NET in this container); the train's trial run re-checks it against the live answer.
 */
const SERVER_LINE_JSON = `{"lineId":"aaaaaaaa-0000-4000-8000-000000000001","lineNo":1,"productId":"cccccccc-0000-4000-8000-0000000000c1",
"unitId":"dddddddd-0000-4000-8000-0000000000d1","requestedQuantity":"1000","orderedQuantity":"600","draftQuantity":"150",
"remainingQuantity":"400","orders":[],"productCode":null,"productName":null,"purchasableProductVersion":null,
"productUnavailableReason":"product_display_unavailable"}`

describe('K-46 product fields of a sourcing line (A2 11d89896 / a383e183)', () => {
  it('reads the server body as the C# record writes it, nulls included', () => {
    const decoded = decodeRequestSourcing(sourcing([JSON.parse(SERVER_LINE_JSON)]), REQUEST)
    expect(decoded?.lines[0]).toMatchObject({ productCode: null, productName: null, purchasableProductVersion: null,
      productUnavailableReason: 'product_display_unavailable' })
    expect(Object.keys(JSON.parse(SERVER_LINE_JSON))).toEqual(['lineId', 'lineNo', 'productId', 'unitId', 'requestedQuantity', 'orderedQuantity',
      'draftQuantity', 'remainingQuantity', 'orders', 'productCode', 'productName', 'purchasableProductVersion', 'productUnavailableReason'])
  })

  it('keeps a named product that cannot be bought now (owner refusal code) and a purchasable one with its version', () => {
    expect(decodeRequestSourcing(sourcing([line({ purchasableProductVersion: null, productUnavailableReason: 'not_purchasable' })]), REQUEST)
      ?.lines[0]).toMatchObject({ productCode: 'SENTETIK-URUN', productUnavailableReason: 'not_purchasable' })
    expect(decodeRequestSourcing(sourcing(), REQUEST)?.lines[0]?.purchasableProductVersion).toBe('3')
  })

  it.each([
    ['a body without the four fields (server before K-46)', (l: Record<string, unknown>) => {
      delete l.productCode; delete l.productName; delete l.purchasableProductVersion; delete l.productUnavailableReason }],
    ['a missing field', (l: Record<string, unknown>) => { delete l.productName }],
    ['a version and a reason together', (l: Record<string, unknown>) => { l.productUnavailableReason = 'not_purchasable' }],
    ['neither a version nor a reason', (l: Record<string, unknown>) => { l.purchasableProductVersion = null }],
    ['a reason that is free text', (l: Record<string, unknown>) => { l.purchasableProductVersion = null; l.productUnavailableReason = 'Ürün kapalı' }],
    ['a version that is not a version', (l: Record<string, unknown>) => { l.purchasableProductVersion = 'v3' }],
    ['an empty code', (l: Record<string, unknown>) => { l.productCode = '' }],
  ])('refuses %s', (_, mutate) => {
    const body = line()
    mutate(body)
    expect(decodeRequestSourcing(sourcing([body]), REQUEST)).toBeNull()
  })

  it('names each product and says in words why one cannot be bought now; an unread name is said, not guessed', async () => {
    answer = () => new Response(JSON.stringify(sourcing([
      line(),
      line({ lineId: LINE_2, lineNo: 2, purchasableProductVersion: null, productUnavailableReason: 'not_purchasable' }),
      line({ lineId: 'aaaaaaaa-0000-4000-8000-000000000003', lineNo: 3, productCode: null, productName: null, purchasableProductVersion: null,
        productUnavailableReason: 'product_display_unavailable' }),
      line({ lineId: 'aaaaaaaa-0000-4000-8000-000000000004', lineNo: 4, purchasableProductVersion: null, productUnavailableReason: 'some_new_rule' }),
    ])), { status: 200 })
    mount()
    expect((await screen.findByTestId('sourcing-product-1')).textContent).toBe('SENTETIK-URUN — SENTETIK Bant')
    expect(screen.getByTestId('sourcing-product-2').textContent).toBe('SENTETIK-URUN — SENTETIK BantSatın alınamaz: ürün satın almaya kapalı')
    expect(screen.getByTestId('sourcing-product-3').textContent).toBe(`${T.productUnreadable}Satın alınamaz: ürün bilgisi şu an okunamıyor`)
    expect(screen.getByTestId('sourcing-product-4').textContent).toBe(`SENTETIK-URUN — SENTETIK BantSatın alınamaz: ${T.unavailableOther}`)
    expect(screen.getByTestId('sourcing-product-4').textContent).not.toContain('some_new_rule')
    // No product id fragment is shown any more in place of a name.
    expect(screen.getByRole('table').textContent).not.toContain('…')
  })
})

describe('AG-010 "Siparişe bağlanma" panel', () => {
  it('shows each line\'s requested, ordered, draft and remaining quantity with its bound orders', async () => {
    answer = () => new Response(JSON.stringify(sourcing([line(), line({ lineId: LINE_2, lineNo: 2, requestedQuantity: '12000.5',
      orderedQuantity: '12000.5', draftQuantity: '0', remainingQuantity: '0', orders: [share({ orderLineId: 'bbbbbbbb-0000-4000-8000-000000000002',
        documentNumber: null, orderStatus: 'Cancelled', quantity: '12000.5' })] })])), { status: 200 })
    mount()
    const table = await screen.findByRole('table')
    const rows = within(table).getAllByRole('row').slice(1)
    expect(within(rows[0]!).getAllByRole('cell').map((cell) => cell.textContent).slice(2, 6)).toEqual(['1.000', '600', '150', '400'])
    expect(within(rows[0]!).getByRole('link', { name: 'SA-2026-0001' }).getAttribute('href')).toBe(`/satinalma/siparisler/${ORDER}`)
    expect(screen.getByTestId('sourcing-remaining-2').textContent).toBe(`0 ${T.closed}`)
    expect(rows[1]!.textContent).toContain('12.000,5')
    expect(rows[1]!.textContent).toContain(T.orderWithoutNumber)
    expect(rows[1]!.textContent).toContain('Kalanı iptal edildi')
    const [url, init] = vi.mocked(fetch).mock.calls[0]!
    expect(String(url)).toMatch(new RegExp(`/purchasing/requests/${REQUEST}/sourcing$`))
    expect((init as RequestInit).headers).toMatchObject({ 'X-Company-Id': COMPANY })
  })

  it('names an over-sourced line and draws no order link without the order detail', async () => {
    scenario.canOpenOrder = false
    answer = () => new Response(JSON.stringify(sourcing([line({ remainingQuantity: '-50' })])), { status: 200 })
    mount()
    expect((await screen.findByTestId('sourcing-remaining-1')).textContent).toBe(`-50 ${T.overSourced}`)
    expect(screen.queryByRole('link')).toBeNull()
    expect(screen.getByRole('table').textContent).toContain('SA-2026-0001')
  })

  it('shows a failed or malformed read as a state, never as an empty table', async () => {
    answer = () => new Response(JSON.stringify({ ...sourcing(), requestId: '77777777-7777-4777-8777-777777777777' }), { status: 200 })
    mount()
    expect(await screen.findByText('Beklenmeyen yanıt', { exact: false })).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })
})
