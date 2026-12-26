/** AG-177 (ALS-D94, ALS-D114, ALS-D116): slice choice, overdelivery warning, sending for approval, the separate decision. SENTETIK, NOT_ENV. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { GoodsReceiptBatchPanel } from './GoodsReceiptBatchPanel'
import { GoodsReceiptPanel } from './GoodsReceiptPanel'
import { resetReceiptAttemptsForTests } from './goodsReceiptAttempt'
import type { SubmitGoodsReceiptBatchRequest } from './goodsReceiptBatchContract'
import { GOODS_RECEIPT_BATCH_TEXT } from './goodsReceiptBatchText'
import type { GoodsReceiptRequest } from './goodsReceiptContract'
import { GOODS_RECEIPT_TEXT as T } from './goodsReceiptText'
import { COST_CLASS_UNAVAILABLE, COST_CLASS_UNAVAILABLE_AT_APPROVAL_TEXT, COST_CLASS_UNAVAILABLE_TEXT } from './receiptCostClass'
import { RECEIPT_OVERDELIVERY_PROBLEM_TEXT, RECEIPT_OVERDELIVERY_TEXT as O } from './receiptOverdeliveryText'
import { COMPANY, ORDER, LOCATION, SLICE1, SLICE2, BATCH, APPROVAL_REQUIRED, detail, json, slice, options, policy, receipt,
  batch, submitted, overdeliveryGiven, without } from './receiptOverdelivery.fixtures'

vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }) }))

interface Post { readonly url: string; readonly key: string; readonly body: Record<string, unknown> }
function server(respond: (post: Post, index: number) => Response | Promise<Response>, reads: { options?: unknown; batches?: () => unknown[] } = {}) {
  const posts: Post[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') {
      const post = { url, key: (init.headers as Record<string, string>)['Idempotency-Key'], body: JSON.parse(init.body as string) as Record<string, unknown> }
      posts.push(post)
      return respond(post, posts.length)
    }
    if (url.endsWith('goods-receipt-options')) return json(reads.options ?? options())
    if (url.endsWith('goods-receipt-batches')) return json({ items: reads.batches?.() ?? [], searchWindowFull: false })
    return json({ items: [], searchWindowFull: false })
  }))
  return posts
}
const client = () => new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
const mountReceipt = () => render(<QueryClientProvider client={client()}><GoodsReceiptPanel enabled binding="actor:gen-1" attemptBinding="actor"
  detail={detail} onRecorded={vi.fn()} /></QueryClientProvider>)
async function record(quantity: string, choose?: string) {
  await screen.findByRole('option', { name: 'Fabrika / D-01 Mal Kabul' })
  await userEvent.selectOptions(screen.getByLabelText(T.location), LOCATION)
  if (choose !== undefined) await userEvent.selectOptions(screen.getByLabelText(O.slice), choose)
  await userEvent.type(screen.getByLabelText(T.accepted), quantity)
  await userEvent.type(screen.getByLabelText(T.measured), quantity)
  await userEvent.type(screen.getByLabelText(T.label), 'SENTETIK-1')
  await userEvent.click(screen.getByRole('button', { name: T.save }))
}
async function mountBatches(gate: { canDecide: boolean; actorId: string }, onDecided = vi.fn()) {
  const view = render(<QueryClientProvider client={client()}><GoodsReceiptBatchPanel fenceKey="fence" companyId={COMPANY} orderId={ORDER}
    orderVersion="3" decision={{ ...gate, sessionEpoch: 1 }} onDecided={onDecided} /></QueryClientProvider>)
  await userEvent.click(screen.getByRole('button', { name: GOODS_RECEIPT_BATCH_TEXT.show }))
  await screen.findByTestId('purchase-order-goods-receipt-batch-1')
  return view
}
const decisionCard = () => screen.getByTestId('purchase-order-goods-receipt-batch-1-overdelivery-decision')

afterEach(() => { cleanup(); resetReceiptAttemptsForTests(); vi.unstubAllGlobals() })

describe('AG-177 receipt form', () => {
  it('takes the only open slice by itself and sends it with its schedule version', async () => {
    const posts = server(() => json({ code: 'purchasing_goods_receipt_slice_stale' }, 409),
      { options: options({ deliverySlices: [slice(SLICE1, 1, { linkedReceivedQuantity: '500', remainingQuantity: '0' }), slice(SLICE2, 2)] }) })
    mountReceipt()
    await record('100')
    expect(posts[0].body).toMatchObject({ deliverySliceId: SLICE2, deliveryScheduleVersion: '4' })
    expect(await screen.findByText(RECEIPT_OVERDELIVERY_PROBLEM_TEXT.purchasing_goods_receipt_slice_stale)).toBeTruthy()
  })

  it('never guesses between open slices: nothing is sent until the user chooses', async () => {
    const posts = server(() => json({ code: 'x' }, 409), { options: options({ deliverySlices: [slice(SLICE1, 1), slice(SLICE2, 2)] }) })
    mountReceipt()
    await record('100')
    expect(screen.getByText(O.sliceRequired)).toBeTruthy()
    expect(posts).toHaveLength(0)
    await userEvent.selectOptions(screen.getByLabelText(O.slice), SLICE1)
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0].body).toMatchObject({ deliverySliceId: SLICE1, deliveryScheduleVersion: '4' })
  })

  it('leaves the slice members out on a line without a schedule and shows the warning with the server\'s figures', async () => {
    const judged = { outcome: 'Warning', basis: 'OrderLine', expectedQuantity: '1000', excessQuantity: '30', orderLineExcessQuantity: '30', ...policy }
    const posts = server((post) => json({ receipt: receipt(post.body as unknown as GoodsReceiptRequest), isReplay: false, originalCorrelationId: 'c', overdelivery: judged }, 201))
    mountReceipt()
    expect(screen.queryByLabelText(O.slice)).toBeNull()
    await record('1030')
    expect(await screen.findByText(O.warning)).toBeTruthy()
    expect(Object.keys(posts[0].body).some((name) => name.startsWith('delivery'))).toBe(false)
    const figures = within(screen.getByTestId('goods-receipt-line-1-overdelivery'))
    for (const text of ['1000', '1030', '%2 / %5']) expect(figures.getByText(text)).toBeTruthy()
    expect(figures.getByText(/^30 — /)).toBeTruthy()
  })

  it('sends a delivery over the threshold on for approval as one label, only when the user asks', async () => {
    const posts = server((post) => post.url.endsWith('/goods-receipts') ? json({ code: APPROVAL_REQUIRED }, 409)
      : json({ batch: submitted(post.body as unknown as SubmitGoodsReceiptBatchRequest), isReplay: false, originalCorrelationId: 'c', futureSupplyReleases: [] }, 201))
    mountReceipt()
    await record('1100')
    const card = await screen.findByTestId('goods-receipt-line-1-overdelivery-request')
    expect(within(card).getByText(O.requestNote)).toBeTruthy()
    expect(posts).toHaveLength(1)
    await userEvent.click(within(card).getByRole('button', { name: O.send }))
    expect(await screen.findByText(O.sentPending)).toBeTruthy()
    expect(posts).toHaveLength(2)
    const sent = posts[1].body as unknown as SubmitGoodsReceiptBatchRequest
    expect(sent.labels).toHaveLength(1)
    expect(sent.labels[0]).toMatchObject({ labelCode: 'SENTETIK-1', measuredQuantityKg: '1100' })
    expect(Object.hasOwn(sent.labels[0], 'acceptedQuantity')).toBe(false)
    expect(sent.varianceAcknowledged).toBe(false)
  })

  it('asks for the kg warning before resending, and resends an unknown answer with the same key and body', async () => {
    const posts = server((post, index) => index === 1 ? json({ code: APPROVAL_REQUIRED }, 409)
      : index === 2 ? json({ code: 'purchasing_goods_receipt_batch_variance_acknowledgement_required' }, 409)
        : index === 3 ? json({}, 503)
          : json({ batch: submitted(post.body as unknown as SubmitGoodsReceiptBatchRequest, { varianceOutcome: 'WithinTolerance', tolerancePercent: '10',
            varianceAcknowledged: true, pendingDecisions: ['Overdelivery'] }), isReplay: true, originalCorrelationId: 'c', futureSupplyReleases: [] }, 201, true))
    mountReceipt()
    await record('1100')
    await userEvent.click(await screen.findByRole('button', { name: O.send }))
    await userEvent.click(await screen.findByRole('button', { name: O.sendAcknowledged }))
    const retry = await screen.findByRole('button', { name: O.retry })
    // No second receipt may start while the first answer is unknown.
    expect(screen.getByRole<HTMLButtonElement>('button', { name: T.save }).matches(':disabled')).toBe(true)
    await userEvent.click(retry)
    expect(await screen.findByText(O.sentPending)).toBeTruthy()
    expect((posts[2].body as { varianceAcknowledged: boolean }).varianceAcknowledged).toBe(true)
    expect(posts[2].key).not.toBe(posts[1].key)
    expect([posts[3].key, posts[3].body]).toEqual([posts[2].key, posts[2].body])
  })

  it('offers no approval for a line that is neither kilogram nor piece', async () => {
    server(() => json({ code: APPROVAL_REQUIRED }, 409), { options: options({ lineUnitKind: 'Measure' }) })
    mountReceipt()
    await record('1100')
    expect(await screen.findByText(O.requestMeasure)).toBeTruthy()
    expect(screen.queryByRole('button', { name: O.send })).toBeNull()
  })
})

describe('AG-177 separate overdelivery decision', () => {
  it('shows no button without the permission, only that it is needed', async () => {
    server(() => json({}, 500), { batches: () => [batch()] })
    await mountBatches({ canDecide: false, actorId: 'SENTETIK-diger' })
    expect(within(decisionCard()).getByText(O.permissionNeeded)).toBeTruthy()
    expect(within(decisionCard()).queryAllByRole('button')).toHaveLength(0)
    expect(screen.getByText(`${O.pendingKind.Variance}, ${O.pendingKind.Overdelivery}`)).toBeTruthy()
  })

  it('never offers the decision to the preparer', async () => {
    server(() => json({}, 500), { batches: () => [batch()] })
    await mountBatches({ canDecide: true, actorId: 'SENTETIK-hazirlayan' })
    expect(within(decisionCard()).getByText(O.ownReceipt)).toBeTruthy()
    expect(within(decisionCard()).queryAllByRole('button')).toHaveLength(0)
  })

  it('approves once on a double click, on the overdelivery endpoint, and says that the kg variance still waits', async () => {
    let current = batch()
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => { release = resolve })
    const posts = server(async () => {
      await gate
      current = batch({ ...overdeliveryGiven(), version: '2', pendingDecisions: ['Variance'] })
      return json({ batch: current, isReplay: false, originalCorrelationId: 'c', futureSupplyReleases: [] })
    }, { batches: () => [current] })
    const onDecided = vi.fn()
    await mountBatches({ canDecide: true, actorId: 'SENTETIK-fazla' }, onDecided)
    await userEvent.dblClick(screen.getByRole('button', { name: O.approve }))
    release()
    expect(await screen.findByText(O.approvedPending)).toBeTruthy()
    expect(posts).toHaveLength(1)
    expect(posts[0].url.endsWith(`/goods-receipt-batches/${BATCH}/overdelivery-approval`)).toBe(true)
    expect(posts[0].body).toEqual({ expectedVersion: '1', reason: null })
    expect(onDecided).toHaveBeenCalledTimes(1)
    await waitFor(() => expect(screen.queryByTestId('purchase-order-goods-receipt-batch-1-overdelivery-decision')).toBeNull())
  })

  it('rejects only with a reason', async () => {
    let current = batch()
    const posts = server((post) => {
      current = without(batch({ ...overdeliveryGiven(post.body.reason as string), status: 'Rejected', version: '2' }), 'pendingDecisions') as ReturnType<typeof batch>
      return json({ batch: current, isReplay: false, originalCorrelationId: 'c' })
    }, { batches: () => [current] })
    await mountBatches({ canDecide: true, actorId: 'SENTETIK-fazla' })
    await userEvent.click(screen.getByRole('button', { name: O.reject }))
    expect(screen.getByText(O.reasonRequired)).toBeTruthy()
    expect(posts).toHaveLength(0)
    await userEvent.type(screen.getByLabelText(O.reason), 'SENTETIK fazla kabul edilmez')
    await userEvent.click(screen.getByRole('button', { name: O.reject }))
    expect(await screen.findByText(O.rejected)).toBeTruthy()
    expect(posts[0].url.endsWith('/overdelivery-rejection')).toBe(true)
    expect(posts[0].body).toEqual({ expectedVersion: '1', reason: 'SENTETIK fazla kabul edilmez' })
  })

  it.each([['version_conflict', 409], ['purchasing_goods_receipt_overdelivery_changed', 409]])('explains %s and reads the batch again', async (code, status) => {
    let reads = 0
    server(() => json({ code }, status), { batches: () => { reads += 1; return [batch()] } })
    await mountBatches({ canDecide: true, actorId: 'SENTETIK-fazla' })
    const before = reads
    await userEvent.click(screen.getByRole('button', { name: O.approve }))
    expect(await screen.findByText(RECEIPT_OVERDELIVERY_PROBLEM_TEXT[code])).toBeTruthy()
    await waitFor(() => expect(reads).toBeGreaterThan(before))
  })

  it('tells the approver, not the enterer, what to do with a class that cannot be stored yet', async () => {
    server(() => json({ code: COST_CLASS_UNAVAILABLE }, 422), { batches: () => [batch()] })
    await mountBatches({ canDecide: true, actorId: 'SENTETIK-fazla' })
    await userEvent.click(screen.getByRole('button', { name: O.approve }))
    expect(await screen.findByText(COST_CLASS_UNAVAILABLE_AT_APPROVAL_TEXT)).toBeTruthy()
    expect(screen.queryByText(COST_CLASS_UNAVAILABLE_TEXT)).toBeNull()
  })

  it('keeps a decision whose answer is unknown across a remount and resends the same key and body', async () => {
    const posts = server((_, index) => index === 1 ? json({}, 503)
      : json({ batch: batch({ ...overdeliveryGiven(), version: '2', pendingDecisions: ['Variance'] }), isReplay: true, originalCorrelationId: 'c' }, 200, true),
    { batches: () => [batch()] })
    const first = await mountBatches({ canDecide: true, actorId: 'SENTETIK-fazla' })
    await userEvent.click(screen.getByRole('button', { name: O.approve }))
    expect(await screen.findByText(O.decisionUnknown)).toBeTruthy()
    first.unmount()
    await mountBatches({ canDecide: true, actorId: 'SENTETIK-fazla' })
    expect(screen.queryByRole('button', { name: O.approve })).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: O.decisionRetry }))
    expect(await screen.findByText(O.approvedPending)).toBeTruthy()
    expect([posts[1].key, posts[1].body]).toEqual([posts[0].key, posts[0].body])
  })
})
