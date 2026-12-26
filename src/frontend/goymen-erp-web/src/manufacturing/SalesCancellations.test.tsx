import { afterEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MANUFACTURING_CAPABILITY } from './capabilities'
import { lifecycleFailureText } from './planText'
import { decodeUndecidedSalesCancellations } from './salesCancellationApi'
import { SALES_CANCELLATION_TEXT as T, SALES_CANCELLATION_UNDECIDED_TEXT } from './salesCancellationText'
import { SALES_ORDER_LINK_TEXT } from './salesOrderLinkText'
import { APPROVER, ORDER, PLAN, PLAN_LIST_CAPABILITIES, installFetch, json, plan, planList, planSummary, problem, renderAt, requestsFor } from './testHarness'

// URT-D113 over SYNTHETIC answers: the planner sees what waits and which existing command answers it.
const SALES_ORDER = 'd1000000-0000-4000-8000-000000000001'
const waiting = (overrides: Record<string, unknown> = {}) => ({
  planId: PLAN, orderId: null, productionStarted: false, salesOrderId: SALES_ORDER,
  salesOrderLineId: 'd1000000-0000-4000-8000-000000000002', cancelledAtUtc: '2026-12-26T06:00:00+00:00', ...overrides,
})
const answer = (items: readonly unknown[], hasMore = false) => ({ items, hasMore })
const linked = (overrides: Record<string, unknown> = {}) => plan({
  salesOrderLink: {
    salesOrderId: SALES_ORDER, salesOrderLineId: 'd1000000-0000-4000-8000-000000000002',
    customerPartyId: 'd1000000-0000-4000-8000-000000000003', customerAccountId: 'd1000000-0000-4000-8000-000000000004',
    productId: 'd1000000-0000-4000-8000-000000000005', lineRevision: 0, linkedBy: APPROVER, linkedAtUtc: '2026-12-22T09:00:00Z',
  },
  salesOrderLinkRevision: 1, ...overrides,
})
const UNDECIDED = '/manufacturing/sales-cancellations/undecided'

afterEach(() => { vi.unstubAllGlobals() })

describe('URT-D113 production of a cancelled sales order', () => {
  const list = (read: () => Response) => installFetch({
    capabilities: PLAN_LIST_CAPABILITIES,
    respond: (url) => url.includes(UNDECIDED) ? read() : /\/manufacturing\/plans(\?|$)/.test(url) ? json(planList([planSummary()])) : undefined,
  })

  it('lists what waits above the plans, started and not started apart', async () => {
    list(() => json(answer([waiting(), waiting({ planId: 'd0000000-0000-4000-8000-00000000000c', orderId: ORDER, productionStarted: true })], true)))
    renderAt('/uretim/planlar')
    const section = await screen.findByRole('region', { name: T.heading })
    expect(within(section).getByText(T.notStarted)).toBeTruthy()
    expect(within(section).getByText(T.started)).toBeTruthy()
    expect(within(section).getAllByRole('link')[0].getAttribute('href')).toBe(`/uretim/plan/${PLAN}`)
    expect(within(section).getByText(T.more)).toBeTruthy()
  })

  it('draws nothing while none waits, and says so when the answer cannot be read', async () => {
    list(() => json(answer([])))
    const first = renderAt('/uretim/planlar')
    await screen.findByTestId('plan-list')
    expect(screen.queryByText(T.heading)).toBeNull()
    first.view.unmount()
    list(() => json({ items: [waiting({ extra: 1 })], hasMore: false }))
    renderAt('/uretim/planlar')
    await waitFor(() => expect(document.body.textContent).toContain(T.subject))
    expect(screen.queryByText(T.heading)).toBeNull()
  })

  it.each([
    ['not started without an order', {}, T.noticeNotStarted, T.release],
    ['not started with an open order', { orderId: ORDER }, T.noticeNotStarted, T.releaseOpenOrder],
    ['started', { orderId: ORDER, productionStarted: true }, T.noticeStarted, T.releaseStarted],
  ])('names the three ways out on the plan: %s', async (_, overrides, note, release) => {
    const recorded = installFetch({
      capabilities: [MANUFACTURING_CAPABILITY.planDetail, MANUFACTURING_CAPABILITY.planEdit],
      respond: (url) => url.includes(UNDECIDED) ? json(answer([waiting(overrides)])) : url.endsWith(`/manufacturing/plans/${PLAN}`) ? json(linked()) : undefined,
    })
    renderAt(`/uretim/plan/${PLAN}`)
    const notice = await screen.findByRole('status', { name: T.noticeHeading })
    for (const text of [note, T.transfer, T.keep, release]) expect(within(notice).getByText(text)).toBeTruthy()
    expect(recorded.some((request) => request.url.endsWith(`${UNDECIDED}?planId=${PLAN}`))).toBe(true)
  })

  it('reads the notice again after the plan leaves the cancelled order', async () => {
    let stored = linked()
    const recorded = installFetch({
      capabilities: [MANUFACTURING_CAPABILITY.planDetail, MANUFACTURING_CAPABILITY.planEdit],
      respond: (url, init) => {
        if (url.includes(UNDECIDED)) return json(answer([waiting()]))
        if (url.endsWith('/sales-order-link') && init?.method === 'POST') { stored = plan({ salesOrderLinkRevision: 2 }); return json(stored) }
        return url.endsWith(`/manufacturing/plans/${PLAN}`) ? json(stored) : undefined
      },
    })
    const user = userEvent.setup()
    renderAt(`/uretim/plan/${PLAN}`)
    await screen.findByRole('status', { name: T.noticeHeading })
    await user.click(screen.getByRole('button', { name: SALES_ORDER_LINK_TEXT.remove }))
    await waitFor(() => expect(screen.queryByText(T.noticeHeading)).toBeNull())
    expect(requestsFor(recorded, `/manufacturing/plans/${PLAN}/sales-order-link`, 'POST')).toHaveLength(1)
  })

  it('asks nothing for a plan without a sales order', async () => {
    const recorded = installFetch({
      capabilities: [MANUFACTURING_CAPABILITY.planDetail],
      respond: (url) => url.includes(UNDECIDED) ? problem(503) : url.endsWith(`/manufacturing/plans/${PLAN}`) ? json(plan()) : undefined,
    })
    renderAt(`/uretim/plan/${PLAN}`)
    await screen.findByRole('heading', { level: 1 })
    await waitFor(() => expect(recorded.some((request) => request.url.endsWith(`/manufacturing/plans/${PLAN}`))).toBe(true))
    expect(recorded.some((request) => request.url.includes(UNDECIDED))).toBe(false)
  })

  it('refuses another shape, a repeated plan and a start without an order', () => {
    expect(decodeUndecidedSalesCancellations(answer([waiting()]))).not.toBeNull()
    for (const bad of [answer([waiting(), waiting()]), answer([waiting({ productionStarted: true })]), answer([waiting({ cancelledAtUtc: 'dün' })]),
      { items: [] }, answer([waiting({ planId: null })])]) expect(decodeUndecidedSalesCancellations(bad)).toBeNull()
    expect(lifecycleFailureText('create-order', 422, 'manufacturing_plan_sales_cancellation_undecided')).toContain(SALES_CANCELLATION_UNDECIDED_TEXT)
  })
})
