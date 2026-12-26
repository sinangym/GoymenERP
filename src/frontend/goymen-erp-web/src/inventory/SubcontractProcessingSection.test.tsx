/** URT-D127: a return from a subcontractor as other goods, on the screen. SENTETIK data. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetPendingPoolAttempts } from '../sales/pendingPoolAttempts'
import { decodeProcessing, decodeProcessings } from './subcontractProcessingApi'
import { SubcontractProcessingSection } from './SubcontractProcessingSection'
import { SUBCONTRACT_PROCESSING_TEXT as T } from './subcontractProcessingText'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const ORDER = '22222222-2222-4222-8222-222222222222'
const LABEL = '33333333-3333-4333-8333-333333333333'
const PRODUCT = '44444444-4444-4444-8444-444444444444'
const PLACE = '55555555-5555-4555-8555-555555555555'
const PARTY = '66666666-6666-4666-8666-666666666666'
const RETURN = '77777777-7777-4777-8777-777777777777'
const INVOICE = '88888888-8888-4888-8888-888888888888'
const WRITE = 'inventory.stock-transfer.write'
const APPROVE = 'manufacturing.orders.close-exception-approve'
const ORDERS = 'purchasing.service-orders.list'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
const held = vi.hoisted(() => ({ capabilities: [] as string[] }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('../shell/shellContext', async (original) => {
  const { initialShellState } = await import('../shell/shellState')
  return { ...await original<typeof import('../shell/shellContext')>(),
    useShellState: () => ({ ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
      activeContext: { scopeMode: 'single', companyId: '11111111-1111-4111-8111-111111111111', userId: 'SENTETIK-user', capabilityGeneration: '1', capabilities: held.capabilities } }) }
})
vi.mock('./ProductNameText', () => ({ ProductNameText: () => <>SENTETIK ham sac</> }))
vi.mock('../purchasing/serviceOrderApi', () => ({
  fetchServiceOrders: async () => ({ type: 'ok-single', data: [
    { orderId: ORDER, documentNumber: 'FSN-1', businessDate: '2026-12-01', kind: 'OwnMaterialSubcontract', status: 'Approved' },
    { orderId: PARTY, documentNumber: 'HZM-2', businessDate: '2026-12-01', kind: 'ServicePurchase', status: 'Approved' }] }),
}))
const destination = (custodianKind: string, locationId: string, locationCode: string) => ({ locationId, locationCode, locationName: 'Depo', siteId: PLACE, siteCode: 'MRK',
  siteName: 'Merkez', locationVersion: 1, custodianKind, custodianId: PARTY })
vi.mock('./transferPlanApi', () => ({
  fetchTransferPlanDestinations: async () => ({ type: 'ok-single', data: { items: [destination('Company', PLACE, 'D1'), destination('Counterparty', PARTY, 'FASON')] } }),
}))

const waitingCost = { status: 'WaitingService', materialTl: '300000.00', materialTlPerKg: '30.00', stockTlPerKg: '30.00', service: null, tlPerKg: null }
const recordedCost = { status: 'Recorded', materialTl: '300000.00', materialTlPerKg: '30.00', stockTlPerKg: '30.00',
  service: { tl: '50000.00', tlPerKg: '5.00', split: { inStockTl: '30000.00', soldTl: '20000.00', usedTl: '0.00', otherTl: '0.00' } }, tlPerKg: '35.00' }
const processing = (over: object = {}) => ({ processingId: RETURN, subcontractOrderId: ORDER, subcontractorPartyId: PARTY, documentNumber: 'IRS-1', process: 'Paint',
  status: 'Recorded', receivedOn: '2026-12-20', locationId: PLACE, inputKg: '10000', outputKg: '10000', scrapKg: '0', lossKg: '0', lossPercent: '0', tolerancePercent: '2',
  lossReason: null, isOwnRecord: false, recordedAtUtc: '2026-12-20T08:00:00Z', closingReason: null,
  inputs: [{ labelId: LABEL, labelCode: 'HAM-1', productId: PRODUCT, quantityKg: '10000', pieceCount: null }],
  outputs: [{ outputClass: 'GoodProduct', labelId: PLACE, labelCode: 'KAPLI-1', productId: PRODUCT, productCode: 'K1', productName: 'Kapli', quantityKg: '10000', pieceCount: null }],
  cost: waitingCost, ...over })
const material = { labelId: LABEL, labelCode: 'HAM-1', labelVersion: '7', productId: PRODUCT, subcontractorPartyId: PARTY, quantityKg: '10000', pieceCount: null }
const line = (over: object = {}) => ({ invoiceLineId: INVOICE, invoiceId: PARTY, lineNo: 1, invoiceDate: '2026-12-21', netTl: '50000.00', isShared: false, isLinked: false, ...over })
const view = (over: object = {}) => ({ subcontractOrderId: ORDER, materials: [material], hasOtherGoods: false, processings: [], serviceInvoices: [], ...over })
const json = (body: unknown, status = 200, extra: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...extra } })

let reads: unknown[]
let waiting: unknown[]
let writes: (() => Response | Promise<Response>)[]
let posts: { readonly url: string; readonly body: Record<string, unknown>; readonly key: string | null }[]
const next = (queue: unknown[]) => { const value = queue.length > 1 ? queue.shift() : queue[0]; return value instanceof Response ? value.clone() : json(value) }

beforeEach(() => {
  reads = [view()]; waiting = [{ items: [] }]; writes = []; posts = []; held.capabilities = [WRITE, ORDERS]; auth.report.mockClear()
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    if (init.method === 'POST') {
      posts.push({ url: url.replace(/^.*\/subcontract-processings/, ''), body: JSON.parse(String(init.body)), key: new Headers(init.headers).get('Idempotency-Key') })
      return writes.shift()!()
    }
    if (url.includes('/references/products')) return json({ items: [{ productId: PRODUCT, productVersion: '3', code: 'K1', name: 'Kapli', stockUnitId: PLACE, stockUnitCode: 'kg',
      profileId: PARTY, profileVersion: '1' }], searchWindowFull: false })
    return url.includes('/waiting') ? next(waiting) : next(reads)
  }))
})
afterEach(() => { cleanup(); resetPendingPoolAttempts(); vi.unstubAllGlobals() })

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><SubcontractProcessingSection companyId={COMPANY} namespace="SENTETIK" /></QueryClientProvider>)
}
async function open(user: ReturnType<typeof userEvent.setup>) {
  mount()
  await user.selectOptions(await screen.findByLabelText(T.order), ORDER)
}
async function fill(user: ReturnType<typeof userEvent.setup>, kilograms: string) {
  await user.click(await screen.findByRole('checkbox', { name: T.wasUsed('HAM-1') }))
  await user.type(screen.getByLabelText(T.document), 'IRS-1')
  await user.selectOptions(screen.getByLabelText(T.process), 'Paint')
  fireEvent.change(screen.getByLabelText(T.receivedOn), { target: { value: '2026-12-20' } })
  await user.click(screen.getByRole('combobox', { name: T.location }))
  expect(screen.queryByRole('option', { name: /FASON/ })).toBeNull()
  await user.click(await screen.findByRole('option', { name: 'MRK / D1 - Depo' }))
  await user.click(screen.getByRole('combobox', { name: T.outputProduct }))
  await user.click(await screen.findByRole('option', { name: 'K1 - Kapli' }))
  await user.type(screen.getByLabelText(T.labelCode), 'KAPLI-1')
  await user.type(screen.getByLabelText(T.weighedKg), kilograms)
}
const save = (user: ReturnType<typeof userEvent.setup>) => user.click(screen.getByRole('button', { name: T.save }))

describe('SubcontractProcessingSection', () => {
  it('records a return and shows its material apart while the service is awaited', async () => {
    const user = userEvent.setup()
    reads = [view(), view({ materials: [], processings: [processing()] })]
    writes = [() => json({ ...processing(), processingId: posts[0]!.body.processingId }, 201)]
    await open(user)
    expect((screen.getByLabelText(T.order) as HTMLSelectElement).textContent).not.toContain('HZM-2')
    await fill(user, '10000')
    await save(user)
    expect(await screen.findByText('Dönüş kaydedildi. Mal stoğa girdi.')).toBeTruthy()
    expect(posts[0]!.body).toEqual({ processingId: posts[0]!.body.processingId, subcontractOrderId: ORDER, documentNumber: 'IRS-1', process: 'Paint', receivedOn: '2026-12-20', locationId: PLACE,
      inputs: [{ labelId: LABEL, expectedLabelVersion: '7', quantityKg: '10000', pieceCount: null }],
      outputs: [{ outputClass: 'GoodProduct', productId: PRODUCT, productVersion: '3', labelCode: 'KAPLI-1', quantityKg: '10000', pieceCount: null, heatNumber: null, coilNumber: null, accountClass: null }],
      lossKg: '0', lossReason: null })
    const row = await screen.findByRole('row', { name: /IRS-1/ })
    expect(within(row).getByText('Malzeme: 300.000,00 TL (30,00 TL/kg)')).toBeTruthy()
    expect(within(row).getByText('Fason faturası bekleniyor')).toBeTruthy()
    expect(within(row).getByText('Boya / kaplama')).toBeTruthy()
    expect(within(row).queryByText(/Bilinen toplam/)).toBeNull()
    expect(screen.getByText(T.materialNone)).toBeTruthy()
  })

  it('refuses an ambiguous kilogram and a loss without a reason before anything is sent, and says that the kilograms do not balance', async () => {
    const user = userEvent.setup()
    writes = [() => json({ code: 'inventory_subcontract_processing_kilograms_not_balanced' }, 409)]
    await open(user)
    await fill(user, '9.900')
    await save(user)
    expect(await screen.findByText(T.outputRequired(0))).toBeTruthy()
    await user.clear(screen.getByLabelText(T.weighedKg)); await user.type(screen.getByLabelText(T.weighedKg), '9900')
    await user.clear(screen.getByLabelText(T.loss)); await user.type(screen.getByLabelText(T.loss), '50')
    await save(user)
    expect(await screen.findByText(T.lossRequired)).toBeTruthy()
    expect(posts).toHaveLength(0)
    await user.type(screen.getByLabelText(T.lossReason), 'SENTETIK')
    await save(user)
    expect(await screen.findByText(T.refusal('inventory_subcontract_processing_kilograms_not_balanced')!)).toBeTruthy()
    // What was typed is still there to correct.
    expect((screen.getByLabelText(T.weighedKg) as HTMLInputElement).value).toBe('9900')
  })

  it('keeps the same key when the answer was lost, also after the screen was left', async () => {
    const user = userEvent.setup()
    writes = [() => { throw new TypeError('lost') }, () => json({ ...processing(), processingId: posts[0]!.body.processingId }, 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK' })]
    await open(user)
    await fill(user, '10000')
    await save(user)
    expect(await screen.findByText(T.about('IRS-1'))).toBeTruthy()
    cleanup(); mount()
    await user.click(await screen.findByRole('button', { name: T.retry }))
    await waitFor(() => expect(posts).toHaveLength(2))
    expect(posts[1]).toEqual(posts[0])
    expect(await screen.findByText(/Dönüş kaydedildi\. Mal stoğa girdi\./)).toBeTruthy()
  })

  it('lets another person decide a loss above the tolerance and never the one who recorded it', async () => {
    const user = userEvent.setup()
    held.capabilities = [APPROVE]
    const over = { status: 'Pending', outputKg: '9500', lossKg: '500', lossPercent: '5', lossReason: 'SENTETIK fire', cost: null }
    waiting = [{ items: [processing(over), processing({ ...over, processingId: PARTY, documentNumber: 'IRS-2', isOwnRecord: true })] }, { items: [] }]
    writes = [() => json(processing({ ...over, status: 'Recorded', closingReason: 'uygun' }), 201)]
    mount()
    expect(within(await screen.findByRole('row', { name: /IRS-2/ })).getByText(T.ownRecord)).toBeTruthy()
    const row = screen.getByRole('row', { name: /IRS-1/ })
    expect(within(row).getByText(/500 kg \(%5\)/)).toBeTruthy()
    expect(screen.getByText(T.noOrderRead)).toBeTruthy()
    await user.type(within(row).getByLabelText(`IRS-1 · ${T.reason}`), 'uygun')
    await user.click(within(row).getByRole('button', { name: `IRS-1 · ${T.approve}` }))
    expect(await screen.findByText('Fire onaylandı. Mal stoğa girdi.')).toBeTruthy()
    expect(posts.map(({ url, body }) => [url, body])).toEqual([[`/${RETURN}/decision`, { approve: true, reason: 'uygun' }]])
    expect(await screen.findByText(T.waitingNone)).toBeTruthy()
  })

  it('links the service invoice once and then shows 35 TL per kilogram without a way back', async () => {
    const user = userEvent.setup()
    reads = [view({ materials: [], processings: [processing()], serviceInvoices: [line(), line({ invoiceLineId: PARTY, lineNo: 2, isShared: true })] }),
      view({ materials: [], processings: [processing({ cost: recordedCost })], serviceInvoices: [line({ isLinked: true })] })]
    writes = [() => json({ subcontractOrderId: ORDER, processingIds: [RETURN], isReplay: false, originalCorrelationId: 'SENTETIK' }, 201)]
    await open(user)
    expect(await screen.findByRole('button', { name: `IRS-1 · ${T.reverse}` })).toBeTruthy()
    expect((screen.getByRole('checkbox', { name: /2\. satır/ }) as HTMLInputElement).disabled).toBe(true)
    await user.click(screen.getByRole('checkbox', { name: /1\. satır: 50\.000,00 TL/ }))
    await user.click(screen.getByRole('checkbox', { name: 'IRS-1 (10.000 kg)' }))
    await user.click(screen.getByRole('button', { name: T.link }))
    expect(await screen.findByText('Bilinen toplam: 35,00 TL/kg')).toBeTruthy()
    for (const line of ['Stok maliyeti (yalnız malzeme): 30,00 TL/kg', 'Fason hizmeti: 50.000,00 TL (5,00 TL/kg)', 'Hizmetin stoktaki payı: 30.000,00 TL', 'Hizmetin satılan payı: 20.000,00 TL'])
      expect(screen.getByText(line)).toBeTruthy()
    expect(screen.queryByText(/üretime giren payı/)).toBeNull()
    expect(posts.map(({ url, body }) => [url, body])).toEqual([['/service-costs', { subcontractOrderId: ORDER, invoiceLineIds: [INVOICE], processingIds: [RETURN] }]])
    expect(screen.queryByRole('button', { name: `IRS-1 · ${T.reverse}` })).toBeNull()
    expect(screen.getByText(T.linkNoInvoice)).toBeTruthy()
  })

  it('takes a wrong record back with a reason', async () => {
    const user = userEvent.setup()
    reads = [view({ materials: [], processings: [processing()] }), view({ processings: [processing({ status: 'Reversed', closingReason: 'yanlis', cost: null })] })]
    writes = [() => json(processing({ status: 'Reversed', closingReason: 'yanlis', cost: null }), 201)]
    await open(user)
    await user.type(await screen.findByLabelText(`IRS-1 · ${T.reason}`), 'yanlis')
    await user.click(screen.getByRole('button', { name: `IRS-1 · ${T.reverse}` }))
    expect(await screen.findByText(/Kayıt geri alındı/)).toBeTruthy()
    expect(posts.map(({ url, body }) => [url, body])).toEqual([[`/${RETURN}/reverse`, { reason: 'yanlis' }]])
    expect(await screen.findByLabelText(T.usedOf('HAM-1'))).toBeTruthy()
  })

  it('shows nothing without a permission, and an unreadable or refused answer as itself', async () => {
    held.capabilities = [ORDERS]
    expect(mount().container.textContent).toBe('')
    cleanup(); held.capabilities = [WRITE, ORDERS]
    const user = userEvent.setup()
    reads = [json({}, 503)]
    await open(user)
    await waitFor(() => expect(auth.report).toHaveBeenCalledWith(503, { token: 1 }))
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
  })

  it('decodes only what the contract says', () => {
    expect(decodeProcessings(view({ processings: [processing()], serviceInvoices: null }), ORDER)).not.toBeNull()
    expect(decodeProcessings(view(), COMPANY)).toBeNull()
    expect(decodeProcessings({ ...view(), extra: 1 }, ORDER)).toBeNull()
    expect(decodeProcessing(processing({ status: 'Done' }))).toBeNull()
    expect(decodeProcessing(processing({ inputKg: 10000 }))).toBeNull()
    // A cost per kilogram without the service would pass for a final one.
    expect(decodeProcessing(processing({ cost: { ...waitingCost, tlPerKg: '30.00' } }))).toBeNull()
  })
})
