import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InventoryLabelDetailPage } from './InventoryLabelDetailPage'
import type { InventoryLabelDetailWithMovementTimeline } from './labelDetailContract'
import type { StockCountDecisionRequest, StockCountRequest, StockCountView } from './stockCountContract'

const COMPANY = '11111111-1111-1111-1111-111111111111'
const LABEL = '22222222-2222-2222-2222-222222222222'
const PRODUCT = '33333333-3333-3333-3333-333333333333'
const LOT = '44444444-4444-4444-4444-444444444444'
const PARTY = '55555555-5555-5555-5555-555555555555'
const LOCATION = '66666666-6666-6666-6666-666666666666'
const COUNT = '77777777-7777-7777-7777-777777777777'
const MOVEMENT = '88888888-8888-8888-8888-888888888888'
const clients: QueryClient[] = []
const api = vi.hoisted(() => ({ detail: vi.fn(), record: vi.fn(), decide: vi.fn(), counts: vi.fn() }))
const scenario = vi.hoisted(() => ({
  canRecord: true, canApprove: false, report: vi.fn(), namespace: 'SENTETIK-a', userId: 'actor-a', routeEntry: 1,
}))
vi.mock('./labelDetailApi', () => ({ fetchInventoryLabelDetail: api.detail }))
vi.mock('./stockCountApi', () => ({
  recordStockCount: api.record, decideStockCount: api.decide, fetchLabelStockCounts: api.counts,
}))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: scenario.routeEntry,
    activeContext: { userId: scenario.userId, companyId: COMPANY, scopeMode: 'single', capabilities: [] } }),
}))
vi.mock('../shell/shellState', () => ({
  contextKey: () => [scenario.namespace],
  contextKeyString: (key: readonly string[]) => key[0],
  hasCapability: (_shell: unknown, capability: string) =>
    capability === 'inventory.stock-positions.list' ||
    (capability === 'inventory.stock-count.record' && scenario.canRecord) ||
    (capability === 'inventory.stock-count.approve' && scenario.canApprove),
}))
vi.mock('../shell/useAuthBoundary', () => ({
  useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: scenario.report }),
}))

function detail(): InventoryLabelDetailWithMovementTimeline {
  return {
    labelVersion: '3',
    identity: {
      labelId: LABEL, companyId: COMPANY, code: 'LBL-100', productId: PRODUCT, lotId: LOT,
      heatNumber: null, coilNumber: 'COIL-9', classification: null, documentStatus: 'Complete', requiredDocuments: [],
      documents: [], prints: [], lot: { id: LOT, heatNumber: 'HEAT-1', coilNumber: null },
    },
    balances: {
      labelId: LABEL, physicalKg: '1250.5', freeKg: '1250.5', blockedKg: '0',
      positions: [{ ownerKind: 'Company', ownerId: PARTY, custodianKind: 'Company', custodianId: PARTY,
        locationId: LOCATION, productId: PRODUCT, block: 'Free', quantityKg: '1250.5' }],
    },
    genealogy: { labelId: LABEL, labelCode: 'LBL-100', windowFull: false, edges: [] },
    movementTimeline: { labelId: LABEL, windowFull: false, entries: [] },
  }
}

function view(overrides: Partial<StockCountView> = {}): StockCountView {
  return {
    countId: COUNT, companyId: COMPANY, labelId: LABEL, labelVersion: '3', ownerKind: 'Company', ownerId: PARTY,
    custodianKind: 'Company', custodianId: PARTY, locationId: LOCATION, productId: PRODUCT, block: 'Free',
    bookKg: '1250.5', countedKg: '1248', differenceKg: '-2.5', countedAtUtc: '2026-09-27T08:00:00Z',
    reason: 'Rulo tartıldı', recordedAtUtc: '2026-09-27T08:00:01Z', status: 'PendingApproval', decision: null,
    ...overrides,
  }
}

function recorded(request: StockCountRequest) {
  return {
    type: 'applied', replayed: false,
    response: view({ countId: request.countId, countedKg: request.countedKg, reason: request.reason,
      countedAtUtc: request.countedAtUtc }),
  }
}

function mount(client = newClient()) {
  return render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[`/stok/etiket/${LABEL}`]}>
    <Routes><Route path="/stok/etiket/:labelId" element={<InventoryLabelDetailPage />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
}

function newClient() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  clients.push(client)
  return client
}

const panel = () => screen.findByRole('heading', { name: 'Sayım ve fark' })

beforeEach(() => {
  scenario.canRecord = true; scenario.canApprove = false; scenario.report.mockReset()
  scenario.namespace = 'SENTETIK-a'; scenario.userId = 'actor-a'; scenario.routeEntry = 1
  api.detail.mockReset().mockResolvedValue({ type: 'ok-single', data: detail() })
  api.counts.mockReset().mockResolvedValue({ type: 'ok-single', data: { labelId: LABEL, items: [], windowFull: false } })
  api.record.mockReset().mockImplementation(async (request: StockCountRequest) => recorded(request))
  api.decide.mockReset()
})
afterEach(() => {
  cleanup(); clients.splice(0).forEach((client) => client.clear())
  try { sessionStorage.clear() } catch { /* no storage */ }
})

describe('StockCountPanel on the label detail', () => {
  it('KLN-D119: a piece-tracking label requires the counted pieces and sends them; a kg-only label never shows the field', async () => {
    const pieceDetail = detail()
    api.detail.mockResolvedValue({ type: 'ok-single', data: { ...pieceDetail, balances: { ...pieceDetail.balances, physicalPieces: 10, freePieces: 10,
      blockedPieces: 0, positions: [{ ...pieceDetail.balances.positions[0], pieceCount: 10 }] } } })
    api.record.mockImplementation(async (request: StockCountRequest) => ({ type: 'applied', replayed: false,
      response: view({ countId: request.countId, countedKg: request.countedKg, reason: request.reason, countedAtUtc: request.countedAtUtc,
        bookPieceCount: 10, countedPieceCount: request.countedPieceCount }) }))
    const user = userEvent.setup(); mount(); await panel()
    expect(await screen.findByText(/Defter: 1250.5 kg · 10 adet/)).toBeTruthy()
    await user.type(screen.getByLabelText('Sayılan kg'), '1248')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Rulo tartıldı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    expect(await screen.findByText('Sayılan adet zorunludur: 0 veya pozitif tam sayı.')).toBeTruthy()
    expect(api.record).not.toHaveBeenCalled()
    expect(screen.getByLabelText('Sayılan adet').getAttribute('aria-required')).toBe('true')
    await user.type(screen.getByLabelText('Sayılan adet'), '9')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await screen.findByText(/fark -2.5 kg, başka bir yetkilinin onayını bekliyor/)
    expect(api.record.mock.calls[0][0]).toMatchObject({ countedKg: '1248', countedPieceCount: 9 })
  })

  it('KLN-D119: a kg-only label count carries no piece member', async () => {
    const user = userEvent.setup(); mount(); await panel()
    expect(screen.queryByLabelText('Sayılan adet')).toBeNull()
    await user.type(screen.getByLabelText('Sayılan kg'), '1248')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Rulo tartıldı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await screen.findByText(/fark -2.5 kg, başka bir yetkilinin onayını bekliyor/)
    expect(api.record.mock.calls[0][0]).not.toHaveProperty('countedPieceCount')
  })

  it('shows the recorded uncalculated surplus warning without showing a price or amount', async () => {
    api.counts.mockResolvedValue({ type: 'ok-single', data: { labelId: LABEL, windowFull: false, items: [view({
      countedKg: '1251.5', differenceKg: '1', status: 'Approved', decision: {
        decision: 'Approved', decidedAtUtc: '2026-09-27T09:00:00Z', reason: 'Uygun',
        adjustmentMovementId: MOVEMENT, costStatus: 'NotCalculated',
      },
    })] } })
    mount(); await panel()
    expect(await screen.findByText('Sayım fazlası kaydedildi; ortalama maliyet hesaplanamadı.')).toBeTruthy()
    expect(screen.queryByText(/birim maliyet|TL\/kg/i)).toBeNull()
  })

  it('is absent without either server-advertised count capability', async () => {
    scenario.canRecord = false; mount()
    await screen.findByRole('heading', { name: 'LBL-100' })
    expect(screen.queryByRole('heading', { name: 'Sayım ve fark' })).toBeNull()
    expect(api.counts).not.toHaveBeenCalled()
  })

  it('records a count with its reason against the version it showed, then rereads counts and the label', async () => {
    const user = userEvent.setup(); mount(); await panel()
    await user.type(screen.getByLabelText('Sayılan kg'), '1248')
    expect(screen.getByText('Fark: -2.5 kg')).toBeTruthy()
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Rulo tartıldı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))

    await screen.findByText(/fark -2.5 kg, başka bir yetkilinin onayını bekliyor/)
    const [request, context] = api.record.mock.calls[0] as [StockCountRequest, { companyId: string; idempotencyKey: string }]
    expect(request).toMatchObject({ labelId: LABEL, expectedLabelVersion: '3', countedKg: '1248', reason: 'Rulo tartıldı' })
    expect(context.companyId).toBe(COMPANY)
    await waitFor(() => expect(api.detail).toHaveBeenCalledTimes(2))
    expect(api.counts.mock.calls.length).toBeGreaterThanOrEqual(2)
  })

  it('accepts a zero count and refuses a count without a reason before sending', async () => {
    const user = userEvent.setup(); mount(); await panel()
    await user.type(screen.getByLabelText('Sayılan kg'), '0')
    expect(screen.getByText('Fark: -1250.5 kg')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    expect(await screen.findByText(/Fark gerekçesi zorunludur/)).toBeTruthy()
    expect(api.record).not.toHaveBeenCalled()
  })

  it('keeps an unknown outcome and resends the same key and payload', async () => {
    const user = userEvent.setup(); mount(); await panel()
    api.record.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
    await user.type(screen.getByLabelText('Sayılan kg'), '1250,5')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Kontrol sayımı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await user.click(await screen.findByRole('button', { name: 'Yeniden gönder' }))

    await waitFor(() => expect(api.record).toHaveBeenCalledTimes(2))
    expect(api.record.mock.calls[1]).toEqual(api.record.mock.calls[0])
  })

  it('stores one record when the saved answer is lost and the resend meets a coded 503', async () => {
    const user = userEvent.setup(); mount(); await panel()
    // The server as it is: the first send is saved, its answer is lost; one record per key.
    const saved = new Map<string, string>()
    const keep = (request: { readonly countId: string }, context: { readonly idempotencyKey: string }) => {
      if (!saved.has(context.idempotencyKey)) saved.set(context.idempotencyKey, request.countId)
    }
    api.record
      .mockImplementationOnce(async (request, context) => { keep(request, context); return { type: 'unknown', reason: 'network-error' } })
      .mockImplementationOnce(async () => ({ type: 'unknown', reason: 'service-unavailable', code: 'inventory_stock_count_unavailable' }))
      .mockImplementationOnce(async (request, context) => { keep(request, context); return { type: 'unknown', reason: 'network-error' } })
    await user.type(screen.getByLabelText('Sayılan kg'), '1250,5')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Kontrol sayımı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await user.click(await screen.findByRole('button', { name: 'Yeniden gönder' }))
    expect(await screen.findByText('Sayımın kayıtlı durumu okunamadı.')).toBeTruthy()
    expect(screen.getByText(/sonucu belirsiz; kaydı açıp kontrol edin/)).toBeTruthy()
    expect(screen.queryByText(/hiçbir şey kaydedilmedi/)).toBeNull()
    expect((screen.getByLabelText('Sayılan kg') as HTMLInputElement).matches(':disabled')).toBe(true)
    await user.click(screen.getByRole('button', { name: 'Yeniden gönder' }))
    await waitFor(() => expect(api.record).toHaveBeenCalledTimes(3))
    expect(saved.size).toBe(1)
  })

  it.each([401, 403])('keeps the key of an unknown outcome when the resend is answered %s, also after a new sign-in', async (status) => {
    const user = userEvent.setup(); const first = mount(); await panel()
    api.record.mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'failed', status, code: null })
    await user.type(screen.getByLabelText('Sayılan kg'), '1250,5')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Kontrol sayımı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await user.click(await screen.findByRole('button', { name: 'Yeniden gönder' }))
    await waitFor(() => expect(scenario.report).toHaveBeenCalledWith(status, expect.anything()))
    expect(await screen.findByText(/sonucu belirsiz/)).toBeTruthy()

    // Somebody else at the same screen is not offered it; the same person is, with the same key and content.
    first.unmount(); scenario.userId = 'actor-b'
    const other = mount(); await panel()
    expect(screen.queryByText(/sonucu belirsiz/)).toBeNull()
    other.unmount(); scenario.userId = 'actor-a'
    mount(); await panel()
    await user.click(screen.getByRole('button', { name: 'Yeniden gönder' }))
    await waitFor(() => expect(api.record).toHaveBeenCalledTimes(3))
    expect(api.record.mock.calls[2]).toEqual(api.record.mock.calls[0])
    await waitFor(() => expect(screen.queryByText(/sonucu belirsiz/)).toBeNull())
    expect(Object.keys(sessionStorage).filter((key) => key.includes('pending-command'))).toEqual([])
  })

  it.each([401, 403])('opens the form again when the first send is answered %s', async (status) => {
    const user = userEvent.setup(); mount(); await panel()
    api.record.mockResolvedValueOnce({ type: 'failed', status, code: null })
    await user.type(screen.getByLabelText('Sayılan kg'), '1250,5')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Kontrol sayımı')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await waitFor(() => expect(scenario.report).toHaveBeenCalledWith(status, expect.anything()))
    expect(screen.queryByRole('button', { name: 'Yeniden gönder' })).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    await waitFor(() => expect(api.record).toHaveBeenCalledTimes(2))
    expect(api.record.mock.calls[1][1].idempotencyKey).not.toBe(api.record.mock.calls[0][1].idempotencyKey)
  })

  it('lets an approver approve a pending difference with a note and a refusal leaves the decision open for a new attempt', async () => {
    scenario.canRecord = false; scenario.canApprove = true
    api.counts.mockResolvedValue({ type: 'ok-single', data: { labelId: LABEL, items: [view()], windowFull: false } })
    api.decide.mockResolvedValueOnce({ type: 'failed', status: 409, code: 'inventory_stock_count_stale' })
      .mockImplementationOnce(async (countId: string, request: StockCountDecisionRequest) => ({
        type: 'applied', replayed: false,
        response: view({ countId, status: 'Approved', decision: { decision: 'Approved',
          decidedAtUtc: '2026-09-27T09:00:00Z', reason: request.reason, adjustmentMovementId: MOVEMENT } }),
      }))
    const user = userEvent.setup(); mount(); await panel()
    expect(screen.queryByRole('button', { name: 'Sayımı kaydet' })).toBeNull()
    await user.type(await screen.findByLabelText('Karar notu'), 'Tartım fişi uygun')
    await user.click(screen.getByRole('button', { name: 'Farkı onayla' }))
    expect(await screen.findByText(/Sayımdan sonra etiketin stoğu değişti/)).toBeTruthy()

    await user.click(screen.getByRole('button', { name: 'Farkı onayla' }))
    await screen.findByText(/Sayım farkı onaylandı ve stoğa işlendi: -2.5 kg/)
    expect(api.decide.mock.calls[1].slice(0, 2)).toEqual([COUNT, { decision: 'Approve', reason: 'Tartım fişi uygun' }])
    expect(api.decide.mock.calls[0][2].idempotencyKey).not.toBe(api.decide.mock.calls[1][2].idempotencyKey)
  })

  it('shows the count history with its status and decision', async () => {
    api.counts.mockResolvedValue({ type: 'ok-single', data: { labelId: LABEL, windowFull: false, items: [view({
      status: 'Approved', decision: { decision: 'Approved', decidedAtUtc: '2026-09-27T09:00:00Z', reason: 'Uygun',
        adjustmentMovementId: MOVEMENT } })] } })
    mount(); await panel()
    expect(await screen.findByText('Onaylandı (stoğa işlendi)')).toBeTruthy()
    expect(screen.getByText('Rulo tartıldı')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Farkı onayla' })).toBeNull()
  })

  it('hides the decision on a pending count the viewer recorded, across a reopen, but not for another actor', async () => {
    scenario.canApprove = true
    let stored: StockCountRequest | null = null
    api.record.mockImplementation(async (request: StockCountRequest) => { stored = request; return recorded(request) })
    api.counts.mockImplementation(async () => ({ type: 'ok-single', data: { labelId: LABEL, windowFull: false,
      items: stored === null ? [] : [view({ countId: stored.countId })] } }))
    const user = userEvent.setup(); const first = mount(); await panel()
    await user.type(screen.getByLabelText('Sayılan kg'), '1248')
    await user.type(screen.getByLabelText('Fark gerekçesi'), 'Kontrol')
    await user.click(screen.getByRole('button', { name: 'Sayımı kaydet' }))
    expect(await screen.findByText(/Bu sayımı siz kaydettiniz/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Farkı onayla' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
    first.unmount()

    scenario.routeEntry = 2; const second = mount(); await panel()
    expect(await screen.findByText(/Bu sayımı siz kaydettiniz/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Farkı onayla' })).toBeNull()
    second.unmount()

    scenario.namespace = 'SENTETIK-b'; scenario.userId = 'actor-b'; scenario.routeEntry = 3; mount(); await panel()
    expect(await screen.findByRole('button', { name: 'Farkı onayla' })).toBeTruthy()
    expect(screen.queryByText(/Bu sayımı siz kaydettiniz/)).toBeNull()
  })

  it('stops offering a decision the server refused as self-approval; the 409 stays authoritative', async () => {
    scenario.canRecord = false; scenario.canApprove = true
    api.counts.mockResolvedValue({ type: 'ok-single', data: { labelId: LABEL, items: [view()], windowFull: false } })
    api.decide.mockResolvedValueOnce({ type: 'failed', status: 409, code: 'inventory_stock_count_self_approval' })
    const user = userEvent.setup(); mount(); await panel()
    await user.type(await screen.findByLabelText('Karar notu'), 'Kendim onaylıyorum')
    await user.click(screen.getByRole('button', { name: 'Farkı onayla' }))
    expect(await screen.findByText(/Kendi girdiğiniz sayım farkını onaylayamaz/)).toBeTruthy()
    expect(await screen.findByText(/Bu sayımı siz kaydettiniz/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Farkı onayla' })).toBeNull()
    expect(api.decide).toHaveBeenCalledTimes(1)
  })

  it.each([
    ['a new route entry', () => { scenario.routeEntry = 2 }],
    ['another actor', () => { scenario.namespace = 'SENTETIK-b'; scenario.userId = 'actor-b' }],
  ])('never shows the cached list of another entry on reopen: %s', async (_name, change) => {
    api.counts.mockResolvedValueOnce({ type: 'ok-single', data: { labelId: LABEL, items: [view()], windowFull: false } })
    const client = newClient(); const first = mount(client); await panel()
    expect(await screen.findByText('Rulo tartıldı')).toBeTruthy()
    first.unmount()

    change()
    api.counts.mockImplementation(() => new Promise(() => { /* the new entry's read is still in flight */ }))
    mount(client); await panel()
    expect(screen.getByText('Sayımlar yükleniyor…')).toBeTruthy()
    expect(screen.queryByText('Rulo tartıldı')).toBeNull()
  })
})
