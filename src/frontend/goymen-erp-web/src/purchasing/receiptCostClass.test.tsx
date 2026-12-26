/** URT-D128: what the receiver says the goods are for, on the three receipt screens. Synthetic data only (SENTETIK), NOT_ENV. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { GoodsReceiptPanel } from './GoodsReceiptPanel'
import type { PurchaseOrderDetail } from './contract'
import { resetReceiptAttemptsForTests } from './goodsReceiptAttempt'
import { decodeGoodsReceipt, decodeGoodsReceiptResponse, type GoodsReceipt, type GoodsReceiptRequest } from './goodsReceiptContract'
import { GOODS_RECEIPT_TEXT as T } from './goodsReceiptText'
import { COST_CLASS_UNAVAILABLE, COST_CLASS_UNAVAILABLE_TEXT, RECEIPT_COST_CLASSES, RECEIPT_COST_CLASS_AT_RECEIPT, RECEIPT_COST_CLASS_LABEL, RECEIPT_COST_CLASS_NOT_PICKED,
  RECEIPT_COST_CLASS_TEXT, RECEIPT_COST_CLASS_WARNING } from './receiptCostClass'
import { isUnorderedPhysicalRequest } from './unorderedPhysicalReceiptApi'
import { overdeliveryBatchRequest } from './useOverdeliverySubmission'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }

vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }) }))
const id = (n: number) => `${String(n).repeat(8)}-${String(n).repeat(4)}-4${String(n).repeat(3)}-8${String(n).repeat(3)}-${String(n).repeat(12)}`
const COMPANY = id(1), ORDER = id(2), LINE = id(3), PRODUCT = id(4), UNIT = id(5), LOCATION = id(6)
const detail: PurchaseOrderDetail = { order: { id: ORDER, companyId: COMPANY, status: 'Approved', version: '3', supplierPartyId: PRODUCT,
  companyAccountId: UNIT, sourceRequestId: null, effectiveOn: '2026-09-25', createdAtUtc: '2026-09-25T09:00:00Z',
  updatedAtUtc: '2026-09-25T09:00:00Z', lineCount: 1 }, lines: [{ lineId: LINE, lineNo: 1, kind: 'General', parentLineId: null,
    sourceRequestLineId: null, productId: PRODUCT, productVersion: '7', unitId: UNIT, ordered: '100', technical: '0', committed: '100', accepted: '0', remaining: '100' }],
  acceptances: [] }
const request: GoodsReceiptRequest = { expectedPurchaseOrderVersion: '3', expectedProductVersion: '7', acceptanceId: id(7), acceptedQuantity: '40',
  measuredQuantityKg: '40', locationId: LOCATION, lotId: id(8), labelId: id(9), labelCode: 'SENTETIK-1', heatNumber: null, coilNumber: null,
  movementId: id(1), occurredAtUtc: '2026-11-22T10:00:00.000Z' }
const recorded = (sent: GoodsReceiptRequest): GoodsReceipt => ({ companyId: COMPANY, acceptanceId: sent.acceptanceId, purchaseOrderId: ORDER,
  purchaseOrderLineId: LINE, purchaseOrderVersion: '4', productId: PRODUCT, productVersion: '7', unitId: UNIT, acceptedQuantity: sent.acceptedQuantity,
  remainingQuantity: '60', lotId: sent.lotId, labelId: sent.labelId, labelCode: sent.labelCode, labelVersion: '1', movementId: sent.movementId,
  locationId: sent.locationId, measuredQuantityKg: sent.measuredQuantityKg, initialBlock: 'Free', occurredAtUtc: sent.occurredAtUtc,
  ...(sent.costClass === undefined ? {} : { costClass: sent.costClass }) })
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

function mount(history: readonly GoodsReceipt[] = [], failures = 0, refuseClass = false) {
  const posts: { key: string | null; body: GoodsReceiptRequest }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') {
      const body = JSON.parse(init.body as string) as GoodsReceiptRequest
      posts.push({ key: new Headers(init.headers).get('Idempotency-Key'), body })
      if (refuseClass && body.costClass !== undefined) return json({ code: COST_CLASS_UNAVAILABLE }, 422)
      return posts.length <= failures ? json({}, 503) : json({ receipt: recorded(body), isReplay: false, originalCorrelationId: 'SENTETIK-c' }, 201)
    }
    if (url.endsWith('goods-receipt-options')) return json({ source: { companyId: COMPANY, purchaseOrderId: ORDER, purchaseOrderLineId: LINE,
      purchaseOrderVersion: '3', productId: PRODUCT, productVersion: '7', unitId: UNIT, effectiveOn: '2026-09-25' },
    locations: [{ locationId: LOCATION, locationCode: 'D-01', locationName: 'Mal Kabul', siteName: 'Fabrika' }], searchWindowFull: false,
    futureSupply: { companyId: COMPANY, purchaseOrderId: ORDER, purchaseOrderGeneralLineId: LINE, unitId: UNIT, activeAllocatedQuantity: '0' } })
    return json({ items: history, searchWindowFull: false })
  }))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  render(<QueryClientProvider client={client}><GoodsReceiptPanel enabled binding="actor:session:company:gen-1"
    attemptBinding="actor:session:company" detail={detail} onRecorded={vi.fn()} /></QueryClientProvider>)
  return posts
}
async function fill() {
  await screen.findByRole('option', { name: 'Fabrika / D-01 Mal Kabul' })
  await userEvent.selectOptions(screen.getByLabelText(T.location), LOCATION)
  await userEvent.type(screen.getByLabelText(T.accepted), '40')
  await userEvent.type(screen.getByLabelText(T.measured), '40')
  await userEvent.type(screen.getByLabelText(T.label), 'SENTETIK-1')
}
const save = () => userEvent.click(screen.getByRole('button', { name: T.save }))
afterEach(() => { cleanup(); resetReceiptAttemptsForTests(); vi.unstubAllGlobals() })

describe('URT-D128 codes', () => {
  it('are exactly the backend codes', () => {
    const source = fs.readFileSync(`${nodeProcess.cwd()}/../../backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Application/Contracts/PurchaseReceiptCostClassV1.cs`, 'utf8')
    expect([...source.matchAll(/public const string (\w+) = "(\w+)"/g)].map((match) => match[2])).toEqual(RECEIPT_COST_CLASSES)
  })
})

describe('URT-D128 on the goods receipt screen', () => {
  it('starts not picked, says what that means, and sends the receipt without the member', async () => {
    const posts = mount()
    await fill()
    const select = screen.getByLabelText(RECEIPT_COST_CLASS_LABEL) as HTMLSelectElement
    expect([...select.options].map((option) => option.text)).toEqual([RECEIPT_COST_CLASS_NOT_PICKED, ...Object.values(RECEIPT_COST_CLASS_TEXT)])
    expect(select.value).toBe('')
    expect(document.getElementById(select.getAttribute('aria-describedby')!)?.textContent).toBe(RECEIPT_COST_CLASS_WARNING)
    await save()
    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0].body).not.toHaveProperty('costClass')
    await screen.findByText(new RegExp(`SENTETIK-1: ${T.initialFree}\\. ${RECEIPT_COST_CLASS_NOT_PICKED}`))
  })

  it('sends the picked class, drops the warning, and resends the same class under the same key', async () => {
    const posts = mount([], 1)
    await fill()
    await userEvent.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL), RECEIPT_COST_CLASS_TEXT.Production)
    expect(screen.queryByText(RECEIPT_COST_CLASS_WARNING)).toBeNull()
    await save()
    await userEvent.click(await screen.findByRole('button', { name: T.retry }))
    await waitFor(() => expect(posts).toHaveLength(2))
    expect(posts[0].body.costClass).toBe('Production')
    expect(posts[1]).toEqual(posts[0])
    await screen.findByText(new RegExp(`SENTETIK-1: ${T.initialFree}\\. Üretimde kullanmak için`))
  })

  it('brings the picked class back with an unanswered receipt after the screen is reopened', async () => {
    mount([], 1)
    await fill()
    await userEvent.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL), RECEIPT_COST_CLASS_TEXT.Production)
    await save()
    await screen.findByRole('button', { name: T.retry })
    cleanup()
    mount()
    await screen.findByRole('button', { name: T.retry })
    expect((screen.getByLabelText(RECEIPT_COST_CLASS_LABEL) as HTMLSelectElement).value).toBe('Production')
    expect(screen.queryByText(RECEIPT_COST_CLASS_WARNING)).toBeNull()
  })

  it('says a class cannot be stored yet, lets it be cleared, and then takes the receipt under a new key', async () => {
    const posts = mount([], 0, true)
    await fill()
    await userEvent.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL), RECEIPT_COST_CLASS_TEXT.Trade)
    await save()
    expect((await screen.findByRole('alert')).textContent).toBe(COST_CLASS_UNAVAILABLE_TEXT)
    await userEvent.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL), RECEIPT_COST_CLASS_NOT_PICKED)
    await save()
    await screen.findByText(new RegExp(`SENTETIK-1: ${T.initialFree}`))
    expect(posts).toHaveLength(2)
    expect(posts[1].body).not.toHaveProperty('costClass')
    expect(posts[1].key).not.toBe(posts[0].key)
  })

  it('shows the class picked at each recorded receipt, and that none was', async () => {
    mount([recorded({ ...request, costClass: 'Trade' }), recorded({ ...request, acceptanceId: id(8) })])
    expect((await screen.findByTestId(`goods-receipt-${id(7)}`)).textContent).toContain(`${RECEIPT_COST_CLASS_AT_RECEIPT}: Satmak için (ticari mal)`)
    expect(screen.getByTestId(`goods-receipt-${id(8)}`).textContent).toContain(`${RECEIPT_COST_CLASS_AT_RECEIPT}: ${RECEIPT_COST_CLASS_NOT_PICKED}`)
  })
})

describe('URT-D128 on the wire', () => {
  it('takes a known class or none and refuses anything else', () => {
    expect(decodeGoodsReceipt(recorded(request), detail)).not.toBeNull()
    expect(decodeGoodsReceipt(recorded({ ...request, costClass: 'Trade' }), detail)?.costClass).toBe('Trade')
    for (const wrong of [null, '', 'trade', 'SemiFinished', 'Unknown', 153])
      expect(decodeGoodsReceipt({ ...recorded(request), costClass: wrong }, detail)).toBeNull()
  })

  it('refuses an answer about another class than the one sent', () => {
    const answer = (receipt: GoodsReceipt) => ({ receipt, isReplay: false, originalCorrelationId: 'SENTETIK-c' })
    const sent = { ...request, costClass: 'Trade' as const }
    expect(decodeGoodsReceiptResponse(answer(recorded(sent)), detail, LINE, sent, false)).not.toBeNull()
    expect(decodeGoodsReceiptResponse(answer(recorded(request)), detail, LINE, sent, false)).toBeNull()
    expect(decodeGoodsReceiptResponse(answer(recorded(sent)), detail, LINE, request, false)).toBeNull()
  })

  it('goes with a delivery sent on for approval', () => {
    expect(overdeliveryBatchRequest({ ...request, costClass: 'Production' }, 'Kilogram', false).labels[0].costClass).toBe('Production')
    expect(overdeliveryBatchRequest(request, 'Kilogram', false).labels[0]).not.toHaveProperty('costClass')
  })

  it('is taken by an orderless receipt in kilograms only', () => {
    const physical = { receiptId: id(1), expectedAcceptanceVersion: '1', lotId: id(2), labelId: id(3), labelCode: 'SENTETIK', heatNumber: null,
      coilNumber: null, locationId: id(4), movementId: id(5), measuredQuantityKg: '10', pieceCount: null }
    expect(isUnorderedPhysicalRequest(physical)).toBe(true)
    expect(isUnorderedPhysicalRequest({ ...physical, costClass: 'Trade' })).toBe(true)
    for (const wrong of [null, '', 'Unknown', undefined]) expect(isUnorderedPhysicalRequest({ ...physical, costClass: wrong })).toBe(false)
    expect(isUnorderedPhysicalRequest({ ...physical, measuredQuantityKg: null, baseQuantity: '10' })).toBe(true)
    expect(isUnorderedPhysicalRequest({ ...physical, measuredQuantityKg: null, baseQuantity: '10', costClass: 'Trade' })).toBe(false)
  })
})
