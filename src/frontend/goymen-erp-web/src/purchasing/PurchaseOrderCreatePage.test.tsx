import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { PurchaseOrderCreatePage } from './PurchaseOrderCreatePage'
import { ORDER_CREATE_TEXT as T, ORDER_PRICE_TEXT as P } from './purchasingText'

const COMPANY = '22222222-2222-4222-8222-222222222222'
const ACTOR = '33333333-3333-4333-8333-333333333333'
const PARTY = '44444444-4444-4444-8444-444444444444'
const ACCOUNT = '55555555-5555-4555-8555-555555555555'
const PRODUCT = '66666666-6666-4666-8666-666666666666'
const PRODUCT_B = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const UNIT = '77777777-7777-4777-8777-777777777777'
const ORDER = '88888888-8888-4888-8888-888888888888'

const CURRENCY = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb'

const dispatch = vi.hoisted(() => vi.fn())
const api = vi.hoisted(() => ({ create: vi.fn(), suppliers: vi.fn(), products: vi.fn(), currencies: vi.fn() }))

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual, createPurchaseOrder: api.create, fetchPurchasingSupplierOptions: api.suppliers, fetchPurchasingProductCandidates: api.products,
    fetchPurchasingCurrencyCandidates: api.currencies,
  }
})
vi.mock('../shell/shellContext', () => ({
  useShellDispatch: () => dispatch,
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1, activeContext: { userId: ACTOR, companyId: COMPANY, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({ contextKey: () => ['fixture'], contextKeyString: () => 'fixture', hasCapability: () => true }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }) }))

function applied() {
  return { type: 'applied' as const, replayed: false, response: { detail: { order: { id: ORDER, companyId: COMPANY, status: 'Draft' as const, version: '1', supplierPartyId: PARTY, companyAccountId: ACCOUNT, sourceRequestId: null, effectiveOn: '2026-09-23', createdAtUtc: '2026-09-23T10:00:00Z', updatedAtUtc: '2026-09-23T10:00:00Z', lineCount: 1 }, lines: [] }, isReplay: false, originalCorrelationId: 'corr-1' } }
}

async function fillDraft(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
  await user.selectOptions(screen.getByLabelText('Tedarikçi'), `${PARTY}|${ACCOUNT}`)
  await user.type(screen.getByLabelText('Sipariş tarihi'), '2026-09-23')
  await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
  await screen.findByRole('option', { name: 'PRD-7 — Bant · kg' })
  await user.selectOptions(screen.getByLabelText('Ürün'), PRODUCT)
  await user.type(screen.getByLabelText(/^Miktar/), '12,5')
}

async function fillAndSubmit(user: ReturnType<typeof userEvent.setup>) {
  await fillDraft(user)
  await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
}

// ASSUMPTION-ALSD18-1: a line goes out without a price only by the explicit choice.
async function choosePriceLater(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('checkbox', { name: 'Fiyatı sonra gireceğim' }))
}

async function fillAndSubmitUnpriced(user: ReturnType<typeof userEvent.setup>) {
  await fillDraft(user)
  await choosePriceLater(user)
  await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
}

beforeEach(() => {
  sessionStorage.clear()
  dispatch.mockReset()
  api.create.mockReset()
  api.suppliers.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ supplierPartyId: PARTY, companyAccountId: ACCOUNT, label: 'CAR-42 — Tedarikçi AŞ' }], nextCursor: null } })
  api.products.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ productId: PRODUCT, productVersion: '7', code: 'PRD-7', name: 'Bant', unitId: UNIT, unitCode: 'kg', profileId: '99999999-9999-4999-8999-999999999999', profileVersion: '3' }], searchWindowFull: false } })
  api.currencies.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ currencyId: CURRENCY, code: 'TRY', displayLabel: 'TRY' }] } })
})

describe('P-04 words a person without the manual understands (Paket 1 e)', () => {
  it('names the form "Alış siparişi" with its status, and the fields in everyday words', async () => {
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Alış siparişi')
    expect(document.querySelector('header [data-tone]')?.textContent).toBe('Taslak')
    await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
    for (const label of ['Tedarikçi', 'Sipariş tarihi', 'Ürün', 'Miktar', 'Birim fiyat']) expect(screen.getByLabelText(label)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Ürün ekle' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Taslağı kaydet' })).toBeTruthy()
    expect(screen.queryByText(/İş tarihi|cari hesabı|Satırı siparişe ekle/)).toBeNull()
  })

  it('takes the units next to quantity and price from the chosen product and currency, never a fixed kg or TL', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    expect(screen.getByLabelText('Miktar (kg)')).toBeTruthy()
    expect(screen.getByLabelText('Birim fiyat')).toBeTruthy()
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    expect(screen.getByLabelText('Birim fiyat (TRY/kg)')).toBeTruthy()
  })

  it('keeps the HTTP status out of a read failure and folds it under the support detail', async () => {
    api.suppliers.mockReset().mockResolvedValue({ type: 'http', status: 503, body: null })
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect((await screen.findByText(T.supplierSourceUnavailable)).textContent).not.toMatch(/503/)
    expect(screen.getByTestId('support-detail').querySelector('code')?.textContent).toBe('503')
  })

  it('shows a person without the card permission no refusal on opening; an empty search shows the way to a new card', async () => {
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
    const quick = screen.getByRole('button', { name: 'Quick test create' })
    expect([quick.getAttribute('data-open-label'), quick.getAttribute('data-denied-path')]).toEqual(['Yeni tedarikçi', 'false'])
    expect(screen.queryByTestId('purchase-order-supplier-empty')).toBeNull()
  })

  it('after an empty supplier search says so and shows the way to a new card', async () => {
    api.suppliers.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [], nextCursor: null } })
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect((await screen.findByTestId('purchase-order-supplier-empty')).textContent).toBe(T.supplierSearchEmpty)
    expect(screen.getByRole('button', { name: 'Quick test create' }).getAttribute('data-denied-path')).toBe('true')
  })
})

describe('P-04 a form problem points at its field (Paket 1 f)', () => {
  it('moves the focus to the first missing field and marks it, not only by colour', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    const supplier = screen.getByLabelText('Tedarikçi')
    expect(document.activeElement).toBe(supplier)
    expect(supplier.getAttribute('aria-invalid')).toBe('true')
    expect(supplier.getAttribute('aria-describedby')).toBe(screen.getByRole('alert').id)
    expect(screen.getByRole('alert').textContent).toBe(T.fieldsRequired)
  })

  it('names the quantity when only the quantity is missing', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.clear(screen.getByLabelText(/^Miktar/))
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    expect(document.activeElement).toBe(screen.getByLabelText(/^Miktar/))
    expect(screen.getByLabelText('Tedarikçi').getAttribute('aria-invalid')).toBeNull()
  })

  it('sends the focus to the price choice when the price box is switched off (no currency offered)', async () => {
    api.currencies.mockReset().mockResolvedValue({ type: 'http', status: 503, body: null })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    // The currency read's own alert stays; the form problem is the one tied to the focused choice.
    expect(document.getElementById('purchase-order-form-error')?.textContent).toBe(P.laterRequiredNoCurrency)
    expect(document.activeElement).toBe(screen.getByRole('checkbox', { name: 'Fiyatı sonra gireceğim' }))
  })

  it('keeps every field’s name on screen while typing (labels, not placeholders)', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    for (const field of [screen.getByLabelText(/^Miktar/), screen.getByLabelText('Sipariş tarihi')]) {
      expect((field as HTMLInputElement).labels?.length).toBe(1)
      expect((field as HTMLInputElement).value).not.toBe('')
    }
  })
})

describe('P-04 explicit "Fiyatı sonra gireceğim" (ASSUMPTION-ALSD18-1; ALS-D18)', () => {
  it('refuses an empty price without the choice, on the line and on save, and sends nothing', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    expect(screen.getByRole('alert').textContent).toBe(P.priceOrLaterRequired)
    expect(screen.queryByRole('table')).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(screen.getByRole('alert').textContent).toBe(P.priceOrLaterRequired)
    expect(api.create).not.toHaveBeenCalled()
  })

  it('refuses a typed price together with the choice instead of guessing which one was meant', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '41,25')
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(screen.getByRole('alert').textContent).toBe(P.priceAndLater)
    expect(api.create).not.toHaveBeenCalled()
    expect((screen.getByLabelText(/^Birim fiyat/) as HTMLInputElement).value).toBe('41,25')
  })

  it('asks again for every line: the next line starts without the choice', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    expect(within(screen.getByRole('table')).getByText(T.pricePending)).toBeTruthy()
    expect((screen.getByRole('checkbox', { name: 'Fiyatı sonra gireceğim' }) as HTMLInputElement).checked).toBe(false)
  })

  it('warns in words about an explicit 0,00 price and still sends it as a price', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    expect(screen.queryByTestId('purchase-order-zero-price')).toBeNull()
    await user.type(screen.getByLabelText(/^Birim fiyat/), '0,00')
    expect(screen.getByTestId('purchase-order-zero-price').textContent).toBe(P.zeroPrice)
    expect(P.zeroPrice.startsWith('Birim fiyatı 0,00 girdiniz')).toBe(true)
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0].lines[0].price).toEqual({ unitPrice: '0' })
  })

  it('says after saving how many lines wait for a price (6.000 kg priced, 4.000 kg later)', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.clear(screen.getByLabelText(/^Miktar/))
    await user.type(screen.getByLabelText(/^Miktar/), '6000')
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '41,25')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await user.selectOptions(screen.getByLabelText('Ürün'), PRODUCT)
    await user.type(screen.getByLabelText(/^Miktar/), '4000')
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect((await screen.findByTestId('purchase-order-price-pending-count')).textContent).toBe('1 satır fiyat bekliyor.')
    expect(api.create.mock.calls[0][0].lines.map((line: { quantity: string; price?: unknown }) => [line.quantity, line.price !== undefined]))
      .toEqual([['6000', true], ['4000', false]])
  })

  it('says nothing about waiting prices when every line is priced', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '41,25')
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })
    expect(screen.queryByTestId('purchase-order-price-pending-count')).toBeNull()
  })
})

describe('P-04 purchase order create form', () => {
  it('sends queued products and the final editor line once, preserving prices, units and unknown-result replay', async () => {
    api.products.mockResolvedValue({ type: 'ok-single', data: { items: [
      { productId: PRODUCT, productVersion: '7', code: 'PRD-7', name: 'Bant', unitId: UNIT, unitCode: 'kg' },
      { productId: PRODUCT_B, productVersion: '8', code: 'PRD-8', name: 'Profil', unitId: '99999999-9999-4999-8999-999999999999', unitCode: 'adet' },
    ], searchWindowFull: false } })
    api.create.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' }).mockResolvedValueOnce(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '0')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    expect((screen.getByLabelText('Sipariş tarihi') as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByLabelText('Para birimi') as HTMLSelectElement).disabled).toBe(true)
    await user.selectOptions(screen.getByLabelText('Ürün'), PRODUCT_B)
    await user.type(screen.getByLabelText(/^Miktar/), '3')
    await user.type(screen.getByLabelText(/^Birim fiyat/), '21,75')
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await user.selectOptions(screen.getByLabelText('Ürün'), PRODUCT)
    await user.type(screen.getByLabelText(/^Miktar/), '5')
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    const first = api.create.mock.calls[0]
    expect(first[0].lines).toHaveLength(3)
    expect(new Set(first[0].lines.map((line: { lineId: string }) => line.lineId)).size).toBe(3)
    expect(first[0].lines[0]).toMatchObject({ productId: PRODUCT, unitId: UNIT, quantity: '12.5', price: { unitPrice: '0' } })
    expect(first[0].lines[1]).toMatchObject({ productId: PRODUCT_B, quantity: '3', price: { unitPrice: '21.75' } })
    expect(first[0].lines[2]).toMatchObject({ productId: PRODUCT, quantity: '5' })
    expect(first[0].lines[2]).not.toHaveProperty('price')
    expect((screen.getByRole('button', { name: '1. sipariş satırını kaldır' }) as HTMLButtonElement).disabled).toBe(true)
    await user.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(2))
    expect(api.create.mock.calls[1]).toEqual(first)
  })

  it('saves queued lines with an empty editor and never silently discards an incomplete extra line', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await user.type(screen.getByLabelText(/^Miktar/), '2')
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(api.create).not.toHaveBeenCalled()
    await user.clear(screen.getByLabelText(/^Miktar/))
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0].lines).toHaveLength(1)
  })

  it('removing a queued line restores the editable date and sends no removed product', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: 'Ürün ekle' }))
    await user.click(screen.getByRole('button', { name: '1. sipariş satırını kaldır' }))
    expect((screen.getByLabelText('Sipariş tarihi') as HTMLInputElement).disabled).toBe(false)
    expect(screen.queryByRole('table')).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(api.create).not.toHaveBeenCalled()
  })

  it('discards a late product response after the effective date changes', async () => {
    let resolveOld!: (value: unknown) => void
    const oldResponse = new Promise((resolve) => { resolveOld = resolve })
    api.products.mockReset()
      .mockReturnValueOnce(oldResponse)
      .mockResolvedValueOnce({ type: 'ok-single', data: { items: [{ productId: PRODUCT_B, productVersion: '8', code: 'PRD-8', name: 'Yeni Bant', unitId: UNIT, unitCode: 'kg', profileId: '99999999-9999-4999-8999-999999999999', profileVersion: '4' }], searchWindowFull: false } })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
    const effectiveOn = screen.getByLabelText('Sipariş tarihi')
    await user.type(effectiveOn, '2026-09-23')
    await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
    await user.clear(effectiveOn)
    await user.type(effectiveOn, '2026-09-24')
    await act(async () => {
      resolveOld({ type: 'ok-single', data: { items: [{ productId: PRODUCT, productVersion: '7', code: 'PRD-7', name: 'Eski Bant', unitId: UNIT, unitCode: 'kg', profileId: '99999999-9999-4999-8999-999999999999', profileVersion: '3' }], searchWindowFull: false } })
      await oldResponse
    })
    expect(screen.queryByRole('option', { name: 'PRD-7 — Eski Bant · kg' })).toBeNull()
    expect((screen.getByLabelText('Ürün') as HTMLSelectElement).value).toBe('')
    await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
    await screen.findByRole('option', { name: 'PRD-8 — Yeni Bant · kg' })
    expect(screen.getByRole('option', { name: 'PRD-8 — Yeni Bant · kg' })).toBeTruthy()
  })

  it('selects owner references, saves one line and exposes the same record reopen link', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmitUnpriced(user)
    expect(await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Aynı kaydı aç' }).getAttribute('href')).toBe(`/satinalma/siparisler/${ORDER}`)
    const [payload] = api.create.mock.calls[0]
    expect(payload).toMatchObject({ supplierPartyId: PARTY, companyAccountId: ACCOUNT, effectiveOn: '2026-09-23' })
    expect(payload.lines[0]).toMatchObject({ productId: PRODUCT, expectedProductVersion: '7', unitId: UNIT, quantity: '12.5' })
  })

  it('A2a-1: an unpriced order sends neither a currency nor a price ("fiyat bekliyor", ALS-D18)', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmitUnpriced(user)
    await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })
    const [payload] = api.create.mock.calls[0]
    expect('currencyId' in payload).toBe(false)
    expect('price' in payload.lines[0]).toBe(false)
  })

  it('A2a-1: sends the manual price, the discount and the currency as exact text; the price unit is the line unit', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '41,25')
    await user.selectOptions(screen.getByLabelText('İskonto'), 'percent')
    await user.type(screen.getByLabelText('İskonto değeri'), '2,5')
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })
    const [payload] = api.create.mock.calls[0]
    expect(payload.currencyId).toBe(CURRENCY)
    expect(payload.lines[0].price).toEqual({ unitPrice: '41.25', discountPercent: '2.5' })
    expect(screen.queryByText(/Net birim fiyat|Satır tutarı/)).toBeNull()
  })

  it('A2a-1: shows the price unit as the selected line unit and refuses a price without a currency before sending', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect(await screen.findByText('Fiyat birimi: ürün seçilince satırın giriş birimi')).toBeTruthy()
    await user.type(screen.getByLabelText(/^Birim fiyat/), '10')
    await fillAndSubmit(user)
    expect(screen.getByText('Fiyat birimi: kg (satırın giriş birimi; birim çevrimi henüz yok)')).toBeTruthy()
    expect((await screen.findByRole('alert')).textContent).toBe('Birim fiyat girildiyse para birimi seçilmelidir.')
    expect(api.create).not.toHaveBeenCalled()
  })

  it('A2a-1: an explicit 0 price is sent as a price (Sinan #66 6704170096), apart from an empty price', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '0')
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })
    expect(api.create.mock.calls[0][0].lines[0].price).toEqual({ unitPrice: '0' })
  })

  it('A2a-1: an ambiguous separator, a percent over 100 (compared as text) and a discount without a price are refused on the form', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '1.250')
    await fillAndSubmit(user)
    expect(screen.getByText(/bin ayırıcısı mı ondalık mı belirsiz/)).toBeTruthy()
    await user.clear(screen.getByLabelText(/^Birim fiyat/))
    await user.type(screen.getByLabelText(/^Birim fiyat/), '5')
    await user.selectOptions(screen.getByLabelText('İskonto'), 'percent')
    await user.type(screen.getByLabelText('İskonto değeri'), '100,0000001')
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(screen.getByText('İskonto değeri geçerli bir sayı olmalıdır; yüzde 0 ile 100 arasındadır.')).toBeTruthy()
    await user.clear(screen.getByLabelText('İskonto değeri'))
    await user.type(screen.getByLabelText('İskonto değeri'), '101')
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(screen.getByText('İskonto değeri geçerli bir sayı olmalıdır; yüzde 0 ile 100 arasındadır.')).toBeTruthy()
    await user.clear(screen.getByLabelText(/^Birim fiyat/))
    await user.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(screen.getByText('İskonto yalnız birim fiyatla birlikte verilebilir.')).toBeTruthy()
    expect(api.create).not.toHaveBeenCalled()
  })

  it('A2a-1: without purchasing currencies (Settings has no profile) the form still opens an unpriced order', async () => {
    api.currencies.mockReset().mockResolvedValue({ type: 'http', status: 503, body: null })
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect(await screen.findByText('Para birimi seçenekleri şu an alınamıyor (hizmet kullanılamıyor). Fiyat girilemez; satırı “Fiyatı sonra gireceğim” ile fiyatsız ekleyebilirsiniz.')).toBeTruthy()
    expect(screen.queryByLabelText('Para birimi')).toBeNull()
    // #944 review P3: no currency to choose → the price and discount inputs are off.
    expect((screen.getByLabelText(/^Birim fiyat/) as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByLabelText('İskonto') as HTMLSelectElement).disabled).toBe(true)
    await fillAndSubmitUnpriced(user)
    await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })
    expect('currencyId' in api.create.mock.calls[0][0]).toBe(false)
  })

  const SAVE = 'Taslağı kaydet'
  const ADD = 'Ürün ekle'
  const REFRESH = 'Para birimlerini yenile'
  const UNVERIFIED = /^Para birimi doğrulanamadı\. Girdiğiniz fiyat duruyor/
  const failing = { type: 'http', status: 503, body: null }
  const priceInput = () => screen.getByLabelText(/^Birim fiyat/) as HTMLInputElement
  const currencySelect = () => screen.getByLabelText('Para birimi') as HTMLSelectElement
  async function fillPriced(user: ReturnType<typeof userEvent.setup>) {
    await fillDraft(user)
    await user.selectOptions(currencySelect(), CURRENCY)
    await user.type(priceInput(), '41,25')
    await user.selectOptions(screen.getByLabelText('İskonto'), 'percent')
    await user.type(screen.getByLabelText('İskonto değeri'), '2,5')
  }

  it('never saves or queues a typed price as "fiyat bekliyor" while the currency list is being read again', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillPriced(user)
    let answer!: (value: unknown) => void
    api.currencies.mockReturnValueOnce(new Promise((resolve) => { answer = resolve }))
    await user.click(screen.getByRole('button', { name: REFRESH }))
    for (const name of [SAVE, ADD]) {
      await user.click(screen.getByRole('button', { name }))
      expect(screen.getByRole('alert').textContent).toBe('Para birimleri yükleniyor. Girdiğiniz fiyat duruyor; liste gelince yeniden kaydedin.')
      expect(screen.queryByRole('table')).toBeNull()
    }
    expect(api.create).not.toHaveBeenCalled()
    expect(priceInput().value).toBe('41,25')
    await act(async () => { answer({ type: 'ok-single', data: { items: [{ currencyId: CURRENCY, code: 'TRY', displayLabel: 'TRY' }] } }) })
    await user.click(screen.getByRole('button', { name: SAVE }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0].currencyId).toBe(CURRENCY)
    expect(api.create.mock.calls[0][0].lines[0].price).toEqual({ unitPrice: '41.25', discountPercent: '2.5' })
  })

  it('keeps a typed price when the currency list cannot be read, refuses to save it, and saves it once the list is back', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillPriced(user)
    api.currencies.mockResolvedValueOnce(failing)
    await user.click(screen.getByRole('button', { name: REFRESH }))
    expect((await screen.findByTestId('purchase-order-price-unverified')).textContent).toMatch(UNVERIFIED)
    expect(priceInput().value).toBe('41,25')
    expect((screen.getByLabelText('İskonto değeri') as HTMLInputElement).value).toBe('2,5')
    await user.click(screen.getByRole('button', { name: SAVE }))
    expect(screen.getAllByRole('alert').map((alert) => alert.textContent)).toContainEqual(expect.stringMatching(UNVERIFIED))
    expect(api.create).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: REFRESH }))
    await screen.findByRole('option', { name: 'TRY' })
    expect(currencySelect().value).toBe(CURRENCY)
    expect(screen.queryByTestId('purchase-order-price-unverified')).toBeNull()
    await user.click(screen.getByRole('button', { name: SAVE }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0].lines[0].price).toEqual({ unitPrice: '41.25', discountPercent: '2.5' })
  })

  it('lets the person empty the price themselves during the outage; only then the order goes out unpriced', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.selectOptions(currencySelect(), CURRENCY)
    await user.type(priceInput(), '41,25')
    api.currencies.mockResolvedValueOnce(failing)
    await user.click(screen.getByRole('button', { name: REFRESH }))
    await screen.findByTestId('purchase-order-price-unverified')
    await user.clear(priceInput())
    await choosePriceLater(user)
    await user.click(screen.getByRole('button', { name: SAVE }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect('price' in api.create.mock.calls[0][0].lines[0]).toBe(false)
  })

  it('saves an order with queued priced lines after an outage, without retyping them', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillPriced(user)
    await user.click(screen.getByRole('button', { name: ADD }))
    api.currencies.mockResolvedValueOnce(failing)
    await user.click(screen.getByRole('button', { name: REFRESH }))
    await screen.findByText(/Para birimi seçenekleri şu an alınamıyor/)
    await user.click(screen.getByRole('button', { name: SAVE }))
    expect(api.create).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: REFRESH }))
    await screen.findByRole('option', { name: 'TRY' })
    await user.click(screen.getByRole('button', { name: SAVE }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0]).toMatchObject({ currencyId: CURRENCY, lines: [{ price: { unitPrice: '41.25', discountPercent: '2.5' } }] })
  })

  it('never carries a typed or queued price into another currency when the chosen one is no longer offered', async () => {
    const OTHER = 'cccccccc-cccc-4ccc-8ccc-cccccccccccc'
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillPriced(user)
    api.currencies.mockResolvedValue({ type: 'ok-single', data: { items: [{ currencyId: OTHER, code: 'USD', displayLabel: 'USD' }] } })
    await user.click(screen.getByRole('button', { name: REFRESH }))
    expect((await screen.findByTestId('purchase-order-currency-dropped')).querySelector('p')?.textContent)
      .toBe('Seçtiğiniz para birimi artık listede yok. Para birimini yeniden seçin ve fiyatı kontrol edin.')
    expect(currencySelect().value).toBe('')
    await user.click(screen.getByRole('button', { name: SAVE }))
    expect(screen.getByRole('alert').textContent).toBe('Birim fiyat girildiyse para birimi seçilmelidir.')
    expect(api.create).not.toHaveBeenCalled()
    await user.selectOptions(currencySelect(), OTHER)
    // C review P3-1: choosing a new currency does not by itself vouch for the price typed in the old one.
    expect(screen.getByTestId('purchase-order-currency-dropped')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: ADD }))
    expect(screen.getByRole('alert').textContent).toBe(P.priceCheckPending)
    expect(screen.queryByRole('table')).toBeNull()
    await user.click(screen.getByRole('button', { name: P.priceConfirm }))
    expect(screen.queryByTestId('purchase-order-currency-dropped')).toBeNull()
    await user.click(screen.getByRole('button', { name: ADD }))
    api.currencies.mockResolvedValue({ type: 'ok-single', data: { items: [{ currencyId: CURRENCY, code: 'TRY', displayLabel: 'TRY' }] } })
    await user.click(screen.getByRole('button', { name: REFRESH }))
    await screen.findByRole('option', { name: 'TRY' })
    await user.click(screen.getByRole('button', { name: SAVE }))
    expect(screen.getByRole('alert').textContent).toMatch(/^Eklenen satırların para birimi artık listede yok/)
    expect(currencySelect().disabled).toBe(true)
    expect(api.create).not.toHaveBeenCalled()
  })

  it('keeps the price check until the price itself changes, and then lets the new price go out (C review P3-1)', async () => {
    const OTHER = 'cccccccc-cccc-4ccc-8ccc-cccccccccccc'
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillPriced(user)
    api.currencies.mockResolvedValue({ type: 'ok-single', data: { items: [{ currencyId: OTHER, code: 'USD', displayLabel: 'USD' }] } })
    await user.click(screen.getByRole('button', { name: REFRESH }))
    await screen.findByTestId('purchase-order-currency-dropped')
    await user.selectOptions(currencySelect(), OTHER)
    await user.click(screen.getByRole('button', { name: SAVE }))
    expect(screen.getByRole('alert').textContent).toBe(P.priceCheckPending)
    expect(api.create).not.toHaveBeenCalled()
    await user.clear(priceInput())
    await user.type(priceInput(), '1,25')
    expect(screen.queryByTestId('purchase-order-currency-dropped')).toBeNull()
    await user.click(screen.getByRole('button', { name: SAVE }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0]).toMatchObject({ currencyId: OTHER, lines: [{ price: { unitPrice: '1.25' } }] })
  })

  it('counts a chosen currency or discount kind as unsaved work (C review P3-3)', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    dispatch.mockClear()
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_SET', scope: 'purchasing.orders.create' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), '')
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_CLEAR', scope: 'purchasing.orders.create' })
    await user.selectOptions(screen.getByLabelText('İskonto'), 'percent')
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_SET', scope: 'purchasing.orders.create' })
  })

  it('searches on Enter in the search boxes and never sends the order from there', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(priceInput(), '41,25')
    await user.click(screen.getByRole('button', { name: ADD }))
    const productReads = api.products.mock.calls.length
    await user.type(screen.getByLabelText('Ürün ara'), 'SNT{Enter}')
    await waitFor(() => expect(api.products.mock.calls.length).toBe(productReads + 1))
    const supplierReads = api.suppliers.mock.calls.length
    await user.type(screen.getByLabelText('Tedarikçi ara'), 'Ltd{Enter}')
    await waitFor(() => expect(api.suppliers.mock.calls.length).toBe(supplierReads + 1))
    expect(api.create).not.toHaveBeenCalled()
  })

  it('names the thousands-dot problem in the quantity instead of the generic message', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.clear(screen.getByLabelText(/^Miktar/))
    await user.type(screen.getByLabelText(/^Miktar/), '6.000')
    await user.click(screen.getByRole('button', { name: ADD }))
    expect(document.getElementById('purchase-order-form-error')?.textContent).toBe(T.quantityAmbiguous)
    expect(document.activeElement).toBe(screen.getByLabelText(/^Miktar/))
  })

  it('marks an unsaved order so a company switch asks first, and clears the mark when it is saved', async () => {
    api.create.mockResolvedValue(applied())
    const scope = 'purchasing.orders.create'
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_CLEAR', scope })
    await user.type(screen.getByLabelText(/^Miktar/), '5')
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_SET', scope })
    await user.clear(screen.getByLabelText(/^Miktar/))
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_CLEAR', scope })
    await fillAndSubmitUnpriced(user)
    await screen.findByRole('heading', { name: 'Alış siparişi kaydedildi' })
    expect(dispatch).toHaveBeenLastCalledWith({ type: 'DIRTY_CLEAR', scope })
  })

  it('A2a-1: a refused price names the server rule in Turkish', async () => {
    api.create.mockResolvedValue({ type: 'failed', status: 422, code: 'validation_failed', replayed: false, priceCode: 'purchasing_price_scale_exceeded' })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText(/^Birim fiyat/), '10,123')
    await fillAndSubmit(user)
    expect(await screen.findByText('Fiyat kabul edilmedi: para profilinin izin verdiğinden fazla ondalık; yuvarlanmaz.')).toBeTruthy()
    // The status and the server code are kept for support, folded, never in the sentence.
    expect(screen.getByTestId('support-detail').querySelector('code')?.textContent).toBe('422 · purchasing_price_scale_exceeded')
    expect(screen.getByRole('alert').textContent).not.toMatch(/422|purchasing_/)
  })

  it('says where to record the missing document number format', async () => {
    api.create.mockResolvedValue({ type: 'failed', status: 409, code: 'settings_number_series_format_missing', replayed: false })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmitUnpriced(user)
    expect(await screen.findByText("Bu şirketin belge numara biçimi girilmemiş; Ayarlar > Belge numara serileri'nden girilmeli. Sipariş kaydedilmedi.")).toBeTruthy()
  })

  it('retries an unknown result with the same key and payload', async () => {
    api.create.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' }).mockResolvedValueOnce(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmitUnpriced(user)
    await user.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(2))
    expect(api.create.mock.calls[1][0]).toEqual(api.create.mock.calls[0][0])
    expect(api.create.mock.calls[1][1].idempotencyKey).toBe(api.create.mock.calls[0][1].idempotencyKey)
  })

  it('keeps the original pending key through a refused retry, close and reopen', async () => {
    api.create.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'failed', status: 403, code: 'forbidden' })
      .mockResolvedValueOnce(applied())
    const user = userEvent.setup()
    const first = render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmitUnpriced(user)
    await user.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await screen.findByText(/Önceki gönderimin sonucu hâlâ bilinmiyor/)
    expect(screen.getByRole('link', { name: 'Formu kapat' })).toBeTruthy()
    first.unmount()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await user.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(3))
    expect(api.create.mock.calls[2][0]).toEqual(api.create.mock.calls[0][0])
    expect(api.create.mock.calls[2][1].idempotencyKey).toBe(api.create.mock.calls[0][1].idempotencyKey)
  })

  it('does not expose abandon or allow a new-key save while the first result is unknown', async () => {
    api.create.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmitUnpriced(user)
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    expect(screen.queryByRole('button', { name: 'Bu denemeyi bırak' })).toBeNull()
    expect((screen.getByRole('button', { name: 'Taslağı kaydet' }) as HTMLButtonElement).disabled).toBe(true)
    expect(api.create).toHaveBeenCalledTimes(1)
  })
})

// Native Cari form/attempt behavior is covered by CariQuickCreate.test; these cases exercise the caller's owner read.
const quickCompany = vi.hoisted(() => ({ id: null as string | null }))
vi.mock('../cari/CariQuickCreate', () => ({ CariQuickCreate: ({ initialRoles, onCreated, openLabel, deniedPathVisible }: { initialRoles: number; onCreated: (record: import('../cari/mutationContract').CounterpartyMutationResult, signal: AbortSignal) => Promise<boolean>; openLabel?: string; deniedPathVisible?: boolean }) =>
  <button type="button" data-open-label={openLabel} data-denied-path={String(deniedPathVisible)} onClick={() => void onCreated({
    id: 'aaaabbbb-1111-4111-8111-111111111111', code: 'CAR-NEW', kind: 1, legalName: 'Yeni Cari', tradeName: null, isActive: true, version: '1',
    account: { id: 'aaaabbbb-2222-4222-8222-222222222222', companyId: quickCompany.id ?? COMPANY, roles: initialRoles, isActive: true, version: '1' },
  }, new AbortController().signal)}>Quick test create</button> }))

describe('inline supplier creation owner selection', () => {
  it('selects only the exact eligible supplier from later owner pages while retaining typed order values', async () => {
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    const user = userEvent.setup()
    await fillDraft(user)
    api.suppliers.mockResolvedValueOnce({ type: 'ok-single', data: { items: [], nextCursor: 'next' } }).mockResolvedValueOnce({ type: 'ok-single', data: { items: [{ supplierPartyId: 'aaaabbbb-1111-4111-8111-111111111111', companyAccountId: 'aaaabbbb-2222-4222-8222-222222222222', label: 'Yeni tedarikçi' }], nextCursor: null } })
    await user.click(screen.getByRole('button', { name: 'Quick test create' }))
    await waitFor(() => expect((screen.getByLabelText('Tedarikçi') as HTMLSelectElement).value).toBe('aaaabbbb-1111-4111-8111-111111111111|aaaabbbb-2222-4222-8222-222222222222'))
    expect(api.suppliers.mock.calls.at(-1)?.[1]).toEqual({ q: 'CAR-NEW', cursor: 'next' })
    expect((screen.getByLabelText(/^Miktar/) as HTMLInputElement).value).toBe('12,5')
    expect((screen.getByLabelText('Sipariş tarihi') as HTMLInputElement).value).toBe('2026-09-23')
    expect(api.create).not.toHaveBeenCalled()
  })
  it('does not inject the mutation account when the supplier owner refuses or returns another account', async () => {
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    const user = userEvent.setup()
    await fillDraft(user)
    api.suppliers.mockResolvedValue({ type: 'ok-single', data: { items: [], nextCursor: null } })
    await user.click(screen.getByRole('button', { name: 'Quick test create' }))
    await waitFor(() => expect(api.suppliers.mock.calls.at(-1)?.[1]).toEqual({ q: 'CAR-NEW', cursor: undefined }))
    expect((screen.getByLabelText('Tedarikçi') as HTMLSelectElement).value).toBe(`${PARTY}|${ACCOUNT}`)
    expect(screen.queryByRole('option', { name: 'Yeni tedarikçi' })).toBeNull()
  })
  it('never selects or even looks up an account the create answered in another company', async () => {
    quickCompany.id = '99999999-0000-4000-8000-0000000000bb'
    try {
      render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
      const user = userEvent.setup()
      await fillDraft(user)
      const reads = api.suppliers.mock.calls.length
      await user.click(screen.getByRole('button', { name: 'Quick test create' }))
      await new Promise((resolve) => setTimeout(resolve, 50))
      expect(api.suppliers.mock.calls.slice(reads).some((call) => (call[1] as { q?: string }).q === 'CAR-NEW')).toBe(false)
      expect((screen.getByLabelText('Tedarikçi') as HTMLSelectElement).value).toBe(`${PARTY}|${ACCOUNT}`)
    } finally {
      quickCompany.id = null
    }
  })
})
