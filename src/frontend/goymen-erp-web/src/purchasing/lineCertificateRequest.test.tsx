import { cleanup, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import hostRaw from './examples/line-certificate-host.json?raw'
import { decodePurchaseOrderCommandResponse, decodePurchaseRequestCommandResponse } from './contract'
import { PurchaseOrderCreatePage } from './PurchaseOrderCreatePage'
import { PurchaseRequestCreatePage } from './PurchaseRequestCreatePage'
import { CERTIFICATE_REQUEST_LABEL } from '../ui/certificateRequest'

/** ALS-D169. The host file is the body `PurchasingHttpAcceptanceTests.CertificateRequests.cs` compares with. SENTETIK. */
const COMPANY = '22222222-2222-4222-8222-222222222222'
const ACTOR = '33333333-3333-4333-8333-333333333333'
const PARTY = '44444444-4444-4444-8444-444444444444'
const ACCOUNT = '55555555-5555-4555-8555-555555555555'
const PRODUCT = '66666666-6666-4666-8666-666666666666'
const UNIT = '77777777-7777-4777-8777-777777777777'

const api = vi.hoisted(() => ({ order: vi.fn(), request: vi.fn(), suppliers: vi.fn(), products: vi.fn(), currencies: vi.fn() }))
const { dispatch } = vi.hoisted(() => ({ dispatch: vi.fn() }))
vi.mock('./api', async (importOriginal) => ({
  ...await importOriginal<typeof import('./api')>(), createPurchaseOrder: api.order, createPurchaseRequest: api.request,
  fetchPurchasingSupplierOptions: api.suppliers, fetchPurchasingProductCandidates: api.products, fetchPurchasingCurrencyCandidates: api.currencies,
}))
vi.mock('../shell/shellContext', () => ({
  useShellDispatch: () => dispatch,
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1, activeContext: { userId: ACTOR, companyId: COMPANY, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({ contextKey: () => ['fixture'], contextKeyString: () => 'fixture', hasCapability: () => true }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }) }))
vi.mock('../cari/CariQuickCreate', () => ({ CariQuickCreate: () => null }))

type Json = Record<string, unknown>
const host = () => JSON.parse(hostRaw) as { order: { detail: { lines: Json[] } }; request: { detail: { lines: Json[] } } }

beforeEach(() => {
  sessionStorage.clear()
  api.order.mockReset().mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  api.request.mockReset().mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  api.suppliers.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ supplierPartyId: PARTY, companyAccountId: ACCOUNT, label: 'SENTETIK tedarikçi' }], nextCursor: null } })
  api.products.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ productId: PRODUCT, productVersion: '7', code: 'PRD-7', name: 'Bant', unitId: UNIT, unitCode: 'kg' }], searchWindowFull: false } })
  api.currencies.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [] } })
})
afterEach(cleanup)

describe('ALS-D169 decoders', () => {
  it('reads the host answers of a created order and request', () => {
    const body = host()
    expect(decodePurchaseOrderCommandResponse(body.order)?.detail.lines.map((line) => line.certificateRequest))
      .toEqual(['NotSpecified', 'NotRequired', 'Type31', 'Type32'])
    expect(decodePurchaseRequestCommandResponse(body.request)?.detail.lines[0].certificateRequest).toBe('Type32')
  })

  it.each(['3.1', 'type31', '', null, 31])('refuses the body with the code %j instead of showing "Belirtilmedi"', (code) => {
    const body = host()
    body.order.detail.lines[0].certificateRequest = code
    body.request.detail.lines[0].certificateRequest = code
    expect(decodePurchaseOrderCommandResponse(body.order)).toBeNull()
    expect(decodePurchaseRequestCommandResponse(body.request)).toBeNull()
  })

  it('reads that a choice came from the request line, and refuses the mark where it cannot be true', () => {
    const body = host(), line = body.order.detail.lines[2]
    const decoded = () => decodePurchaseOrderCommandResponse(body.order)?.detail.lines[2]
    expect(decoded()?.certificateFromRequest).toBe(true)
    line.certificateFromRequest = false; expect(decoded()).toBeUndefined()
    line.certificateFromRequest = true; line.sourceRequestLineId = null; expect(decoded()).toBeUndefined()
    line.sourceRequestLineId = PRODUCT; expect(decoded()?.certificateFromRequest).toBe(true)
    line.certificateRequest = 'NotSpecified'; expect(decoded()).toBeUndefined()
  })

  it('leaves the value unknown in a body from before the field', () => {
    const body = host()
    for (const line of [...body.order.detail.lines, ...body.request.detail.lines]) { delete line.certificateRequest; delete line.certificateFromRequest }
    expect(decodePurchaseOrderCommandResponse(body.order)?.detail.lines[0]).not.toHaveProperty('certificateRequest', expect.anything())
    expect(decodePurchaseRequestCommandResponse(body.request)?.detail.lines[0].certificateRequest).toBeUndefined()
  })
})

async function openOrder(user: ReturnType<typeof userEvent.setup>) {
  render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
  await screen.findByRole('option', { name: 'SENTETIK tedarikçi' })
  await user.selectOptions(screen.getByLabelText('Tedarikçi'), `${PARTY}|${ACCOUNT}`)
  await user.type(screen.getByLabelText('Sipariş tarihi'), '2026-12-24')
  await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
  await screen.findByRole('option', { name: 'PRD-7 — Bant · kg' })
}
async function orderLine(user: ReturnType<typeof userEvent.setup>, quantity: string, certificate?: string) {
  await user.selectOptions(screen.getByLabelText('Ürün'), PRODUCT)
  await user.type(screen.getByLabelText(/^Miktar/), quantity)
  // ASSUMPTION-ALSD18-1: a line goes out without a price only by the explicit choice.
  const priceLater = screen.getByRole('checkbox', { name: 'Fiyatı sonra gireceğim' }) as HTMLInputElement
  if (!priceLater.checked) await user.click(priceLater)
  if (certificate !== undefined) await user.selectOptions(screen.getByLabelText(CERTIFICATE_REQUEST_LABEL), certificate)
}

describe('ALS-D169 purchase order form', () => {
  it('keeps each line its own choice, starts the next line unchosen and recalls every line with the same key after reopening', async () => {
    const user = userEvent.setup()
    await openOrder(user)
    await orderLine(user, '5', '3.1')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    expect((screen.getByLabelText(CERTIFICATE_REQUEST_LABEL) as HTMLSelectElement).value).toBe('NotSpecified')
    await orderLine(user, '6')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await orderLine(user, '7', 'İstenmiyor')
    const rows = within(screen.getByRole('table')).getAllByRole('row').slice(1)
    expect(rows.map((row) => within(row).getAllByRole('cell')[2].textContent)).toEqual(['3.1', 'Belirtilmedi'])
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    const [payload, options] = api.order.mock.calls[0]
    expect(payload.lines.map((line: Json) => line.certificateRequest)).toEqual(['Type31', undefined, 'NotRequired'])
    expect(payload.lines[1]).not.toHaveProperty('certificateRequest')

    // The unknown result of a multi-line order survives closing and reopening the form, under the same key.
    cleanup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await user.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(api.order.mock.calls[1][0]).toEqual(payload)
    expect(api.order.mock.calls[1][1].idempotencyKey).toBe(options.idempotencyKey)
  })

  it('never silently drops a certificate chosen for a line that is not finished', async () => {
    const user = userEvent.setup()
    await openOrder(user)
    await orderLine(user, '5')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await user.selectOptions(screen.getByLabelText(CERTIFICATE_REQUEST_LABEL), '3.2')
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(screen.getByRole('alert').textContent).not.toBe('')
    expect(api.order).not.toHaveBeenCalled()
  })

  it.each([
    ['a repeated line', (lines: Json[]) => { lines[1].lineId = lines[0].lineId }],
    ['an unknown certificate code', (lines: Json[]) => { lines[1].certificateRequest = '3.1' }],
    ['no line', (lines: Json[]) => { lines.length = 0 }],
  ])('does not recall a stored order with %s', async (_name, damage) => {
    const user = userEvent.setup()
    await openOrder(user)
    await orderLine(user, '5', '3.1')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await orderLine(user, '6', '3.2')
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    const key = sessionStorage.key(0)!
    const stored = JSON.parse(sessionStorage.getItem(key)!) as { payload: { lines: Json[] } }
    damage(stored.payload.lines)
    sessionStorage.setItem(key, JSON.stringify(stored))
    cleanup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'SENTETIK tedarikçi' })
    expect(screen.queryByRole('button', { name: 'Aynı isteği yeniden gönder' })).toBeNull()
  })
})

describe('ALS-D169 purchase request form', () => {
  it('sends the choice of its own line only and recalls it with the same key', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseRequestCreatePage /></MemoryRouter>)
    await user.type(screen.getByLabelText('Talep tarihi'), '2026-12-24')
    await user.click(screen.getByRole('button', { name: 'Ara' }))
    await screen.findByRole('option', { name: 'PRD-7 — Bant · kg' })
    await user.click(screen.getByRole('button', { name: /satır ekle/i }))
    for (const [index, quantity] of ['5', '6'].entries()) {
      await user.selectOptions(screen.getByLabelText(`Ürün ${index + 1}`), PRODUCT)
      await user.type(screen.getAllByLabelText('Miktar')[index], quantity)
    }
    await user.selectOptions(screen.getAllByLabelText(CERTIFICATE_REQUEST_LABEL)[1], '3.2')
    await user.click(screen.getByRole('button', { name: 'Taslak talebi kaydet' }))
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    const [payload, options] = api.request.mock.calls[0]
    expect(payload.lines[0]).not.toHaveProperty('certificateRequest')
    expect(payload.lines[1].certificateRequest).toBe('Type32')
    cleanup()
    render(<MemoryRouter><PurchaseRequestCreatePage /></MemoryRouter>)
    await user.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    expect(api.request.mock.calls[1][0]).toEqual(payload)
    expect(api.request.mock.calls[1][1].idempotencyKey).toBe(options.idempotencyKey)
  })
})
