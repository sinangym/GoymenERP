/** AG-020 / KIM-D128 (KLN-D119): counted pieces of a kilogram line — receipt, bulk list, undo and correction. SENTETIK, NOT_ENV. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { PurchaseOrderDetail } from './contract'
import { fetchGoodsReceiptOptions, fetchGoodsReceiptQuantityComparison, fetchGoodsReceipts, recordGoodsReceipt } from './goodsReceiptApi'
import { resetReceiptAttemptsForTests } from './goodsReceiptAttempt'
import { decodeGoodsReceiptBatch, decodeGoodsReceiptBatchResponse, type SubmitGoodsReceiptBatchRequest } from './goodsReceiptBatchContract'
import { goodsReceiptBatchProblemMessages, GOODS_RECEIPT_BATCH_PROBLEM_TEXT } from './goodsReceiptBatchText'
import { decodeGoodsReceipt, decodeGoodsReceiptOptions, decodeGoodsReceiptResponse, type GoodsReceipt, type GoodsReceiptOptions,
  type GoodsReceiptRequest } from './goodsReceiptContract'
import { GoodsReceiptPanel } from './GoodsReceiptPanel'
import { GOODS_RECEIPT_PROBLEM_TEXT, GOODS_RECEIPT_TEXT as R } from './goodsReceiptText'
import { ReceiptAdjustmentBatchPanel } from './ReceiptAdjustmentBatchPanel'
import { reverseReceiptBatch } from './receiptAdjustmentBatchApi'
import { RECEIPT_BATCH_ADJUSTMENT_TEXT as B } from './receiptAdjustmentBatchText'
import { ReceiptAdjustmentWorkspace } from './ReceiptAdjustmentWorkspace'
import { createSupplierReturn, reverseReceipt } from './receiptAdjustmentApi'
import { RECEIPT_ADJUSTMENT_PIECE_PROBLEM_TEXT as P, RECEIPT_ADJUSTMENT_TEXT as T } from './receiptAdjustmentText'
import { fetchSupplierReturnCostSources } from './supplierReturnSourceApi'
import { overdeliveryBatchRequest } from './useOverdeliverySubmission'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'

vi.mock('./goodsReceiptApi', () => ({ fetchGoodsReceipts: vi.fn(), fetchGoodsReceiptOptions: vi.fn(), recordGoodsReceipt: vi.fn(),
  fetchGoodsReceiptQuantityComparison: vi.fn() }))
vi.mock('./supplierReturnSourceApi', () => ({ fetchSupplierReturnCostSources: vi.fn() }))
vi.mock('./receiptAdjustmentApi', () => ({ reverseReceipt: vi.fn(), createSupplierReturn: vi.fn(), decideSupplierReturn: vi.fn() }))
vi.mock('./receiptAdjustmentBatchApi', () => ({ reverseReceiptBatch: vi.fn() }))
const boundary = vi.hoisted(() => ({ capture: () => ({ token: 1 }), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))

const id = (n: number) => `${n.toString().padStart(8, '0')}-1111-4111-8111-111111111111`
const detail: PurchaseOrderDetail = { order: { id: id(2), companyId: id(1), status: 'Approved', version: '4', supplierPartyId: id(8),
  companyAccountId: id(9), sourceRequestId: null, effectiveOn: '2026-12-22', createdAtUtc: '2026-12-22T00:00:00Z',
  updatedAtUtc: '2026-12-22T00:00:00Z', lineCount: 1 },
  lines: [{ lineId: id(3), lineNo: 1, kind: 'General', parentLineId: null, sourceRequestLineId: null, productId: id(4), productVersion: '7',
    unitId: id(5), ordered: '1200', technical: '0', committed: '1200', accepted: '0', remaining: '1200' }], acceptances: [] }
const receipt: GoodsReceipt = { companyId: id(1), acceptanceId: id(10), purchaseOrderId: id(2), purchaseOrderLineId: id(3), purchaseOrderVersion: '5',
  productId: id(4), productVersion: '7', unitId: id(5), acceptedQuantity: '1200', remainingQuantity: '0', lotId: id(11), labelId: id(12),
  labelCode: 'SENTETIK-BORU-1', labelVersion: '1', movementId: id(13), locationId: id(6), measuredQuantityKg: '1200', initialBlock: 'Free',
  occurredAtUtc: '2026-12-22T01:00:00Z', pieceCount: 100 }
const { pieceCount: _none, ...uncounted } = receipt
const optionsOf = (pieceCountRequired?: boolean): GoodsReceiptOptions => ({
  source: { companyId: id(1), purchaseOrderId: id(2), purchaseOrderLineId: id(3), purchaseOrderVersion: '4', productId: id(4), productVersion: '7',
    unitId: id(5), effectiveOn: '2026-12-22' },
  locations: [{ locationId: id(6), locationCode: 'D-01', locationName: 'Mal Kabul', siteName: 'Fabrika' }], searchWindowFull: false,
  futureSupply: { companyId: id(1), purchaseOrderId: id(2), purchaseOrderGeneralLineId: id(3), unitId: id(5), activeAllocatedQuantity: '0' },
  lineUnitKind: 'Kilogram', ...(pieceCountRequired === undefined ? {} : { pieceCountRequired }) })
const sent = (over: Partial<GoodsReceiptRequest> = {}): GoodsReceiptRequest => ({ expectedPurchaseOrderVersion: '4', expectedProductVersion: '7',
  acceptanceId: id(10), acceptedQuantity: '1200', measuredQuantityKg: '1200', locationId: id(6), lotId: id(11), labelId: id(12),
  labelCode: 'SENTETIK-BORU-1', heatNumber: null, coilNumber: null, movementId: id(13), occurredAtUtc: '2026-12-22T01:00:00Z', pieceCount: 100, ...over })
const comparison = { pieceCount: 100, kilogramsPerUnit: '12', theoreticalQuantityKg: '1200', measuredQuantityKg: '1200', differenceKg: '0',
  varianceOutcome: 'Exact', tolerancePercent: '1' }

function client() { return new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }) }
function mountReceipt() {
  return render(<QueryClientProvider client={client()}><GoodsReceiptPanel enabled binding="read-1" attemptBinding="SENTETIK-actor-company"
    detail={detail} onRecorded={vi.fn()} /></QueryClientProvider>)
}
async function mountUndo(item: GoodsReceipt) {
  vi.mocked(fetchGoodsReceipts).mockResolvedValue({ type: 'ok-single', data: { items: [item], searchWindowFull: false } })
  render(<QueryClientProvider client={client()}><ReceiptAdjustmentWorkspace detail={detail} binding="read-1" attemptBinding="SENTETIK-actor-company"
    canAdjust canReturn canDecide={false} onSettled={vi.fn()} /></QueryClientProvider>)
  await userEvent.click(screen.getByRole('button', { name: T.show }))
  await screen.findByRole('heading', { name: item.labelCode })
  await userEvent.type(screen.getByLabelText(T.purchaseQuantity), '1200')
  await userEvent.type(screen.getByLabelText(T.measuredKg), '1200')
  await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK sayım düzeltmesi')
}

beforeEach(() => {
  vi.mocked(fetchGoodsReceipts).mockResolvedValue({ type: 'ok-single', data: { items: [], searchWindowFull: false } })
  vi.mocked(fetchGoodsReceiptOptions).mockResolvedValue({ type: 'ok-single', data: optionsOf(true) })
  vi.mocked(fetchGoodsReceiptQuantityComparison).mockResolvedValue({ type: 'http', status: 503, body: null })
  vi.mocked(fetchSupplierReturnCostSources).mockResolvedValue({ type: 'http', status: 503, body: null })
  vi.mocked(recordGoodsReceipt).mockResolvedValue({ type: 'unknown' })
  vi.mocked(reverseReceipt).mockResolvedValue({ type: 'unknown', reason: 'network-error' })
  vi.mocked(reverseReceiptBatch).mockResolvedValue({ type: 'unknown', reason: 'network-error' })
})
afterEach(() => { cleanup(); resetReceiptAttemptsForTests(); resetAdjustmentAttemptsForTests(); vi.resetAllMocks() })

describe('counted pieces in the contracts', () => {
  it('reads an optional whole count on a receipt and refuses a malformed one', () => {
    expect(decodeGoodsReceipt(receipt, detail)?.pieceCount).toBe(100)
    expect(decodeGoodsReceipt(uncounted, detail)).toEqual(uncounted)
    for (const pieceCount of [0, 1.5, '100', null]) expect(decodeGoodsReceipt({ ...receipt, pieceCount }, detail)).toBeNull()
  })

  it('reads whether the count is needed only as a true boolean fact', () => {
    expect(decodeGoodsReceiptOptions(optionsOf(true), detail, detail.lines[0])?.pieceCountRequired).toBe(true)
    expect(decodeGoodsReceiptOptions(optionsOf(), detail, detail.lines[0])?.pieceCountRequired).toBeUndefined()
    expect(decodeGoodsReceiptOptions({ ...optionsOf(), pieceCountRequired: 'true' }, detail, detail.lines[0])).toBeNull()
  })

  it('accepts only an answer about the count that was sent', () => {
    const body = { receipt, isReplay: false, originalCorrelationId: 'SENTETIK', pieceKilograms: comparison }
    expect(decodeGoodsReceiptResponse(body, detail, id(3), sent(), false)?.pieceKilograms).toEqual(comparison)
    expect(decodeGoodsReceiptResponse(body, detail, id(3), sent({ pieceCount: 98 }), false)).toBeNull()
    expect(decodeGoodsReceiptResponse({ ...body, receipt: uncounted }, detail, id(3), sent(), false)).toBeNull()
    expect(decodeGoodsReceiptResponse({ ...body, pieceKilograms: { ...comparison, pieceCount: 99 } }, detail, id(3), sent(), false)).toBeNull()
  })

  it('carries the count of a refused overdelivery into its one-label bulk receipt and checks the answer', () => {
    const request: SubmitGoodsReceiptBatchRequest = overdeliveryBatchRequest(sent(), 'Kilogram', false)
    expect(request.labels[0]).toMatchObject({ measuredQuantityKg: '1200', pieceCount: 100 })
    expect(request.labels[0]).not.toHaveProperty('acceptedQuantity')
    expect(overdeliveryBatchRequest(sent({ pieceCount: undefined }), 'Kilogram', false).labels[0]).not.toHaveProperty('pieceCount')

    const asked = request.labels[0]
    const batch = { companyId: id(1), batchId: request.batchId, purchaseOrderId: id(2), purchaseOrderLineId: id(3), status: 'Posted', version: '1',
      expectedQuantityKg: '1200', receivedQuantityKg: '1200', differenceKg: '0', varianceOutcome: 'Exact', tolerancePercent: '1',
      varianceAcknowledged: false, locationId: id(6), occurredAtUtc: '2026-12-22T01:00:00Z', preparedBy: 'SENTETIK-hazirlayan',
      preparedAtUtc: '2026-12-22T01:00:00Z', decidedBy: null, decidedAtUtc: null, decisionReason: null,
      labels: [{ lineNo: 1, acceptanceId: asked.acceptanceId, lotId: asked.lotId, labelId: asked.labelId, movementId: asked.movementId,
        labelCode: 'SENTETIK-BORU-1', labelCodeSource: 'Entered', supplierLabelNumber: null, measuredQuantityKg: '1200', heatNumber: null,
        coilNumber: null, pieceCount: 100 }] }
    const answer = { batch, isReplay: false, originalCorrelationId: 'SENTETIK', pieceKilograms: comparison }
    expect(decodeGoodsReceiptBatch(batch, id(1), id(2))?.labels[0].pieceCount).toBe(100)
    expect(decodeGoodsReceiptBatchResponse(answer, id(1), id(2), id(3), request, false)).not.toBeNull()
    expect(decodeGoodsReceiptBatchResponse({ ...answer, isReplay: true }, id(1), id(2), id(3), request, true)).toBeNull()
    expect(decodeGoodsReceiptBatchResponse(answer, id(1), id(2), id(3),
      { ...request, labels: [{ ...asked, pieceCount: 98 }] }, false)).toBeNull()
  })

  it('names the refusals in user words', () => {
    expect(GOODS_RECEIPT_PROBLEM_TEXT.purchasing_receipt_piece_count_required).toContain('adet')
    expect(goodsReceiptBatchProblemMessages(400, 'purchasing_receipt_piece_count_required',
      [{ field: 'labels[1].pieceCount', code: 'purchasing_receipt_piece_count_required' }]))
      .toEqual([`Etiket 2: ${GOODS_RECEIPT_BATCH_PROBLEM_TEXT.purchasing_receipt_piece_count_required}`])
  })
})

describe('counted pieces in the receipt form', () => {
  async function fill() {
    await screen.findByRole('option', { name: 'Fabrika / D-01 Mal Kabul' })
    await userEvent.selectOptions(screen.getByLabelText(R.location), id(6))
    await userEvent.type(screen.getByLabelText(R.accepted), '1200')
    await userEvent.type(screen.getByLabelText(R.measured), '1200')
    await userEvent.type(screen.getByLabelText(R.label), 'SENTETIK-BORU-1')
  }

  it('asks for the count, never fills it in, and sends it as a number', async () => {
    mountReceipt(); await fill()
    const field = screen.getByLabelText(R.countedPieces) as HTMLInputElement
    expect(field.value).toBe('')
    await userEvent.click(screen.getByRole('button', { name: R.save }))
    expect(screen.getByText(R.countedPiecesRequired)).toBeTruthy()
    expect(recordGoodsReceipt).not.toHaveBeenCalled()
    await userEvent.type(field, '100')
    await userEvent.click(screen.getByRole('button', { name: R.save }))
    await waitFor(() => expect(recordGoodsReceipt).toHaveBeenCalledOnce())
    expect(vi.mocked(recordGoodsReceipt).mock.calls[0][2]).toMatchObject({ acceptedQuantity: '1200', pieceCount: 100 })
  })

  it('keeps the kilogram-only form for a card without the unit', async () => {
    vi.mocked(fetchGoodsReceiptOptions).mockResolvedValue({ type: 'ok-single', data: optionsOf(false) })
    mountReceipt(); await fill()
    expect(screen.queryByLabelText(R.countedPieces)).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: R.save }))
    await waitFor(() => expect(recordGoodsReceipt).toHaveBeenCalledOnce())
    expect(vi.mocked(recordGoodsReceipt).mock.calls[0][2]).not.toHaveProperty('pieceCount')
  })
})

describe('counted pieces in an undo and a correction', () => {
  it('needs the pieces of a counted label and sends them', async () => {
    await mountUndo(receipt)
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    expect(screen.getByText(T.invalidPieces)).toBeTruthy()
    expect(reverseReceipt).not.toHaveBeenCalled()
    await userEvent.type(screen.getByLabelText(T.undoPieces), '100')
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    await waitFor(() => expect(reverseReceipt).toHaveBeenCalledOnce())
    expect(vi.mocked(reverseReceipt).mock.calls[0][3]).toMatchObject({ undoQuantity: '1200', pieceCount: 100, replacementReceipt: null })
  })

  it('undoes an older label without a count in kilograms alone', async () => {
    await mountUndo(uncounted)
    expect(screen.queryByLabelText(T.undoPieces)).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    await waitFor(() => expect(reverseReceipt).toHaveBeenCalledOnce())
    expect(vi.mocked(reverseReceipt).mock.calls[0][3]).not.toHaveProperty('pieceCount')
  })

  it('corrects 100 pieces to 98 with both counts', async () => {
    await mountUndo(receipt)
    await userEvent.selectOptions(screen.getByLabelText(T.mode), 'correction')
    await userEvent.type(await screen.findByLabelText(T.newPieces), '98')
    await userEvent.type(screen.getByLabelText(T.undoPieces), '100')
    await userEvent.type(screen.getByLabelText(T.newQuantity), '1176')
    await userEvent.type(screen.getByLabelText(T.newKg), '1176')
    await userEvent.type(screen.getByLabelText(T.newLabel), 'SENTETIK-BORU-2')
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    await waitFor(() => expect(reverseReceipt).toHaveBeenCalledOnce())
    expect(vi.mocked(reverseReceipt).mock.calls[0][3]).toMatchObject({ pieceCount: 100, replacementReceipt: { acceptedQuantity: '1176', pieceCount: 98 } })
  })

  it('says plainly that a counted kilogram label cannot be returned to its supplier yet', async () => {
    await mountUndo(receipt)
    await userEvent.selectOptions(screen.getByLabelText(T.mode), 'return')
    expect(screen.getByText(P.purchasing_supplier_return_kilogram_line_pieces_unsupported)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.save }) as HTMLButtonElement).disabled).toBe(true)
    expect(createSupplierReturn).not.toHaveBeenCalled()
  })

  it('shows the server piece refusal in user words', async () => {
    vi.mocked(reverseReceipt).mockResolvedValue({ type: 'failed', status: 422, code: 'purchasing_receipt_adjustment_piece_count_mismatch' })
    await mountUndo(receipt)
    await userEvent.type(screen.getByLabelText(T.undoPieces), '99')
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(P.purchasing_receipt_adjustment_piece_count_mismatch)).toBeTruthy()
  })

  it('carries the pieces in a joint correction', async () => {
    render(<ReceiptAdjustmentBatchPanel detail={detail} receipts={[receipt]} binding="read-1" attemptBinding="SENTETIK-actor-company" onSettled={vi.fn()} />)
    await userEvent.click(screen.getByLabelText(B.choose))
    await userEvent.type(screen.getByLabelText(B.quantity), '1200'); await userEvent.type(screen.getByLabelText(B.kg), '1200')
    await userEvent.type(screen.getByLabelText(B.reason), 'SENTETIK birlikte')
    await userEvent.click(screen.getByRole('button', { name: B.save }))
    expect(screen.getByText(B.invalidPieces)).toBeTruthy()
    await userEvent.type(screen.getByLabelText(B.pieces), '100')
    await userEvent.click(screen.getByRole('button', { name: B.save }))
    await waitFor(() => expect(reverseReceiptBatch).toHaveBeenCalledOnce())
    expect(vi.mocked(reverseReceiptBatch).mock.calls[0][2].lines[0]).toMatchObject({ undoQuantity: '1200', pieceCount: 100 })
  })
})
