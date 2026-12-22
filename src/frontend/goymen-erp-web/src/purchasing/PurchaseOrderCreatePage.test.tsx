import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { PurchaseOrderCreatePage } from './PurchaseOrderCreatePage'

const COMPANY = '22222222-2222-4222-8222-222222222222'
const ACTOR = '33333333-3333-4333-8333-333333333333'
const PARTY = '44444444-4444-4444-8444-444444444444'
const ACCOUNT = '55555555-5555-4555-8555-555555555555'
const PRODUCT = '66666666-6666-4666-8666-666666666666'
const PRODUCT_B = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const UNIT = '77777777-7777-4777-8777-777777777777'
const ORDER = '88888888-8888-4888-8888-888888888888'

const CURRENCY = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb'

const api = vi.hoisted(() => ({ create: vi.fn(), suppliers: vi.fn(), products: vi.fn(), currencies: vi.fn() }))

vi.mock('./api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./api')>()
  return {
    ...actual, createPurchaseOrder: api.create, fetchPurchasingSupplierOptions: api.suppliers, fetchPurchasingProductCandidates: api.products,
    fetchPurchasingCurrencyCandidates: api.currencies,
  }
})
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1, activeContext: { userId: ACTOR, companyId: COMPANY, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({ contextKey: () => ['fixture'], contextKeyString: () => 'fixture', hasCapability: () => true }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }) }))

function applied() {
  return { type: 'applied' as const, replayed: false, response: { detail: { order: { id: ORDER, companyId: COMPANY, status: 'Draft' as const, version: '1', supplierPartyId: PARTY, companyAccountId: ACCOUNT, sourceRequestId: null, effectiveOn: '2026-09-23', createdAtUtc: '2026-09-23T10:00:00Z', updatedAtUtc: '2026-09-23T10:00:00Z', lineCount: 1 }, lines: [] }, isReplay: false, originalCorrelationId: 'corr-1' } }
}

async function fillDraft(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByRole('option', { name: 'CAR-42 — Tedarikçi AŞ' })
  await user.selectOptions(screen.getByLabelText('Tedarikçi cari hesabı'), `${PARTY}|${ACCOUNT}`)
  await user.type(screen.getByLabelText('İş tarihi'), '2026-09-23')
  await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
  await screen.findByRole('option', { name: 'PRD-7 — Bant · kg' })
  await user.selectOptions(screen.getByLabelText('Ürün ve alış birimi'), PRODUCT)
  await user.type(screen.getByLabelText('Miktar'), '12,5')
}

async function fillAndSubmit(user: ReturnType<typeof userEvent.setup>) {
  await fillDraft(user)
  await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
}

beforeEach(() => {
  sessionStorage.clear()
  api.create.mockReset()
  api.suppliers.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ supplierPartyId: PARTY, companyAccountId: ACCOUNT, label: 'CAR-42 — Tedarikçi AŞ' }], nextCursor: null } })
  api.products.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ productId: PRODUCT, productVersion: '7', code: 'PRD-7', name: 'Bant', unitId: UNIT, unitCode: 'kg', profileId: '99999999-9999-4999-8999-999999999999', profileVersion: '3' }], searchWindowFull: false } })
  api.currencies.mockReset().mockResolvedValue({ type: 'ok-single', data: { items: [{ currencyId: CURRENCY, code: 'TRY', displayLabel: 'TRY' }] } })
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
    await user.type(screen.getByLabelText('Birim fiyat'), '0')
    await user.click(screen.getByRole('button', { name: 'Satırı siparişe ekle' }))
    expect((screen.getByLabelText('İş tarihi') as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByLabelText('Para birimi') as HTMLSelectElement).disabled).toBe(true)
    await user.selectOptions(screen.getByLabelText('Ürün ve alış birimi'), PRODUCT_B)
    await user.type(screen.getByLabelText('Miktar'), '3')
    await user.type(screen.getByLabelText('Birim fiyat'), '21,75')
    await user.click(screen.getByRole('button', { name: 'Satırı siparişe ekle' }))
    await user.selectOptions(screen.getByLabelText('Ürün ve alış birimi'), PRODUCT)
    await user.type(screen.getByLabelText('Miktar'), '5')
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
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
    await user.click(screen.getByRole('button', { name: 'Satırı siparişe ekle' }))
    await user.type(screen.getByLabelText('Miktar'), '2')
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
    expect(api.create).not.toHaveBeenCalled()
    await user.clear(screen.getByLabelText('Miktar'))
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    expect(api.create.mock.calls[0][0].lines).toHaveLength(1)
  })

  it('removing a queued line restores the editable date and sends no removed product', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillDraft(user)
    await user.click(screen.getByRole('button', { name: 'Satırı siparişe ekle' }))
    await user.click(screen.getByRole('button', { name: '1. sipariş satırını kaldır' }))
    expect((screen.getByLabelText('İş tarihi') as HTMLInputElement).disabled).toBe(false)
    expect(screen.queryByRole('table')).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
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
    const effectiveOn = screen.getByLabelText('İş tarihi')
    await user.type(effectiveOn, '2026-09-23')
    await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
    await user.clear(effectiveOn)
    await user.type(effectiveOn, '2026-09-24')
    await act(async () => {
      resolveOld({ type: 'ok-single', data: { items: [{ productId: PRODUCT, productVersion: '7', code: 'PRD-7', name: 'Eski Bant', unitId: UNIT, unitCode: 'kg', profileId: '99999999-9999-4999-8999-999999999999', profileVersion: '3' }], searchWindowFull: false } })
      await oldResponse
    })
    expect(screen.queryByRole('option', { name: 'PRD-7 — Eski Bant · kg' })).toBeNull()
    expect((screen.getByLabelText('Ürün ve alış birimi') as HTMLSelectElement).value).toBe('')
    await user.click(screen.getAllByRole('button', { name: 'Ara' })[1])
    await screen.findByRole('option', { name: 'PRD-8 — Yeni Bant · kg' })
    expect(screen.getByRole('option', { name: 'PRD-8 — Yeni Bant · kg' })).toBeTruthy()
  })

  it('selects owner references, saves one line and exposes the same record reopen link', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmit(user)
    expect(await screen.findByRole('heading', { name: 'Satın alma siparişi kaydedildi' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Aynı kaydı aç' }).getAttribute('href')).toBe(`/satinalma/siparisler/${ORDER}`)
    const [payload] = api.create.mock.calls[0]
    expect(payload).toMatchObject({ supplierPartyId: PARTY, companyAccountId: ACCOUNT, effectiveOn: '2026-09-23' })
    expect(payload.lines[0]).toMatchObject({ productId: PRODUCT, expectedProductVersion: '7', unitId: UNIT, quantity: '12.5' })
  })

  it('A2a-1: an unpriced order sends neither a currency nor a price ("fiyat bekliyor", ALS-D18)', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Satın alma siparişi kaydedildi' })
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
    await user.type(screen.getByLabelText('Birim fiyat'), '41,25')
    await user.selectOptions(screen.getByLabelText('İskonto'), 'percent')
    await user.type(screen.getByLabelText('İskonto değeri'), '2,5')
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Satın alma siparişi kaydedildi' })
    const [payload] = api.create.mock.calls[0]
    expect(payload.currencyId).toBe(CURRENCY)
    expect(payload.lines[0].price).toEqual({ unitPrice: '41.25', discountPercent: '2.5' })
    expect(screen.queryByText(/Net birim fiyat|Satır tutarı/)).toBeNull()
  })

  it('A2a-1: shows the price unit as the selected line unit and refuses a price without a currency before sending', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect(await screen.findByText('Fiyat birimi: ürün seçilince satırın giriş birimi')).toBeTruthy()
    await user.type(screen.getByLabelText('Birim fiyat'), '10')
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
    await user.type(screen.getByLabelText('Birim fiyat'), '0')
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Satın alma siparişi kaydedildi' })
    expect(api.create.mock.calls[0][0].lines[0].price).toEqual({ unitPrice: '0' })
  })

  it('A2a-1: an ambiguous separator, a percent over 100 (compared as text) and a discount without a price are refused on the form', async () => {
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText('Birim fiyat'), '1.250')
    await fillAndSubmit(user)
    expect(screen.getByText(/bin ayırıcısı mı ondalık mı belirsiz/)).toBeTruthy()
    await user.clear(screen.getByLabelText('Birim fiyat'))
    await user.type(screen.getByLabelText('Birim fiyat'), '5')
    await user.selectOptions(screen.getByLabelText('İskonto'), 'percent')
    await user.type(screen.getByLabelText('İskonto değeri'), '100,0000001')
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
    expect(screen.getByText('İskonto değeri geçerli bir sayı olmalıdır; yüzde 0 ile 100 arasındadır.')).toBeTruthy()
    await user.clear(screen.getByLabelText('İskonto değeri'))
    await user.type(screen.getByLabelText('İskonto değeri'), '101')
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
    expect(screen.getByText('İskonto değeri geçerli bir sayı olmalıdır; yüzde 0 ile 100 arasındadır.')).toBeTruthy()
    await user.clear(screen.getByLabelText('Birim fiyat'))
    await user.click(screen.getByRole('button', { name: 'Taslak siparişi kaydet' }))
    expect(screen.getByText('İskonto yalnız birim fiyatla birlikte verilebilir.')).toBeTruthy()
    expect(api.create).not.toHaveBeenCalled()
  })

  it('A2a-1: without purchasing currencies (Settings has no profile) the form still opens an unpriced order', async () => {
    api.currencies.mockReset().mockResolvedValue({ type: 'http', status: 503, body: null })
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    expect(await screen.findByText('Para birimi seçenekleri şu an alınamıyor (hizmet kullanılamıyor). Fiyat girilemez; sipariş fiyatsız açılabilir.')).toBeTruthy()
    expect(screen.queryByLabelText('Para birimi')).toBeNull()
    // #944 review P3: no currency to choose → the price and discount inputs are off.
    expect((screen.getByLabelText('Birim fiyat') as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByLabelText('İskonto') as HTMLSelectElement).disabled).toBe(true)
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Satın alma siparişi kaydedildi' })
    expect('currencyId' in api.create.mock.calls[0][0]).toBe(false)
  })

  it('A2a-1: a price typed before the currency list turns unavailable is cleared and said so, never silently dropped', async () => {
    api.create.mockResolvedValue(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText('Birim fiyat'), '41,25')
    api.currencies.mockResolvedValueOnce({ type: 'http', status: 503, body: null })
    await user.click(screen.getByRole('button', { name: 'Para birimlerini yenile' }))
    expect((await screen.findByTestId('purchase-order-price-cleared')).textContent)
      .toBe('Para birimi artık seçilemediği için girilen fiyat ve iskonto temizlendi; sipariş fiyatsız kaydedilir.')
    expect((screen.getByLabelText('Birim fiyat') as HTMLInputElement).value).toBe('')
    expect((screen.getByLabelText('Birim fiyat') as HTMLInputElement).disabled).toBe(true)
    await fillAndSubmit(user)
    await screen.findByRole('heading', { name: 'Satın alma siparişi kaydedildi' })
    expect('price' in api.create.mock.calls[0][0].lines[0]).toBe(false)
  })

  it('A2a-1: a refused price names the server rule in Turkish', async () => {
    api.create.mockResolvedValue({ type: 'failed', status: 422, code: 'validation_failed', replayed: false, priceCode: 'purchasing_price_scale_exceeded' })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await screen.findByRole('option', { name: 'TRY' })
    await user.selectOptions(screen.getByLabelText('Para birimi'), CURRENCY)
    await user.type(screen.getByLabelText('Birim fiyat'), '10,123')
    await fillAndSubmit(user)
    expect(await screen.findByText('Fiyat kabul edilmedi (para profilinin izin verdiğinden fazla ondalık; yuvarlanmaz).')).toBeTruthy()
  })

  it('says where to record the missing document number format', async () => {
    api.create.mockResolvedValue({ type: 'failed', status: 409, code: 'settings_number_series_format_missing', replayed: false })
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmit(user)
    expect(await screen.findByText("Bu şirketin belge numara biçimi girilmemiş; Ayarlar > Belge numara serileri'nden girilmeli. Sipariş kaydedilmedi.")).toBeTruthy()
  })

  it('retries an unknown result with the same key and payload', async () => {
    api.create.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' }).mockResolvedValueOnce(applied())
    const user = userEvent.setup()
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    await fillAndSubmit(user)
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
    await fillAndSubmit(user)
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
    await fillAndSubmit(user)
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    expect(screen.queryByRole('button', { name: 'Bu denemeyi bırak' })).toBeNull()
    expect((screen.getByRole('button', { name: 'Taslak siparişi kaydet' }) as HTMLButtonElement).disabled).toBe(true)
    expect(api.create).toHaveBeenCalledTimes(1)
  })
})

// Native Cari form/attempt behavior is covered by CariQuickCreate.test; these cases exercise the caller's owner read.
vi.mock('../cari/CariQuickCreate', () => ({ CariQuickCreate: ({ initialRoles, onCreated }: { initialRoles: number; onCreated: (record: import('../cari/mutationContract').CounterpartyMutationResult, signal: AbortSignal) => Promise<boolean> }) =>
  <button type="button" onClick={() => void onCreated({
    id: 'aaaabbbb-1111-4111-8111-111111111111', code: 'CAR-NEW', kind: 1, legalName: 'Yeni Cari', tradeName: null, isActive: true, version: '1',
    account: { id: 'aaaabbbb-2222-4222-8222-222222222222', companyId: COMPANY, roles: initialRoles, isActive: true, version: '1' },
  }, new AbortController().signal)}>Quick test create</button> }))

describe('inline supplier creation owner selection', () => {
  it('selects only the exact eligible supplier from later owner pages while retaining typed order values', async () => {
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    const user = userEvent.setup()
    await fillDraft(user)
    api.suppliers.mockResolvedValueOnce({ type: 'ok-single', data: { items: [], nextCursor: 'next' } }).mockResolvedValueOnce({ type: 'ok-single', data: { items: [{ supplierPartyId: 'aaaabbbb-1111-4111-8111-111111111111', companyAccountId: 'aaaabbbb-2222-4222-8222-222222222222', label: 'Yeni tedarikçi' }], nextCursor: null } })
    await user.click(screen.getByRole('button', { name: 'Quick test create' }))
    await waitFor(() => expect((screen.getByLabelText('Tedarikçi cari hesabı') as HTMLSelectElement).value).toBe('aaaabbbb-1111-4111-8111-111111111111|aaaabbbb-2222-4222-8222-222222222222'))
    expect(api.suppliers.mock.calls.at(-1)?.[1]).toEqual({ q: 'CAR-NEW', cursor: 'next' })
    expect((screen.getByLabelText('Miktar') as HTMLInputElement).value).toBe('12,5')
    expect((screen.getByLabelText('İş tarihi') as HTMLInputElement).value).toBe('2026-09-23')
    expect(api.create).not.toHaveBeenCalled()
  })
  it('does not inject the mutation account when the supplier owner refuses or returns another account', async () => {
    render(<MemoryRouter><PurchaseOrderCreatePage /></MemoryRouter>)
    const user = userEvent.setup()
    await fillDraft(user)
    api.suppliers.mockResolvedValue({ type: 'ok-single', data: { items: [], nextCursor: null } })
    await user.click(screen.getByRole('button', { name: 'Quick test create' }))
    await waitFor(() => expect(api.suppliers.mock.calls.at(-1)?.[1]).toEqual({ q: 'CAR-NEW', cursor: undefined }))
    expect((screen.getByLabelText('Tedarikçi cari hesabı') as HTMLSelectElement).value).toBe(`${PARTY}|${ACCOUNT}`)
    expect(screen.queryByRole('option', { name: 'Yeni tedarikçi' })).toBeNull()
  })
})
