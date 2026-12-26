import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { ShellHome } from '../shell/ShellHome'
import { COMPANY_A, installFetch, json, problem } from '../settings/testHarness'
import { workRoutes } from './workRoutes'
import { WORK_CAPABILITY } from './capabilities'
import { STUCK_DELIVERIES_TEXT as T } from './outboxStuckDeliveriesText'
import { decodeRequeuedDelivery, decodeStuckDeliveryPage, groupByEvent } from './outboxStuckDeliveriesContract'

/** SENTETIK data only. */
const MESSAGE = 'dddddddd-0000-4000-8000-0000000000a1'
const MESSAGE_2 = 'dddddddd-0000-4000-8000-0000000000a2'
const CAP = WORK_CAPABILITY.outboxStuckDeliveries
const delivery = (overrides: Record<string, unknown> = {}) => ({
  sourceName: 'finance', consumerName: 'accounting.sentetik-consumer', messageId: MESSAGE, eventType: 'finance.sentetik-event.v1',
  schemaVersion: 1, state: 'Poisoned', version: '5', firstAttemptAtUtc: '2026-12-20T06:00:00+00:00',
  lastAttemptAtUtc: '2026-12-20T07:00:00+00:00', lastErrorCode: 'sentetik_failure', requeuedAtUtc: null, ...overrides,
})
const waiting = (overrides: Record<string, unknown> = {}) => ({
  sourceName: 'identity', eventType: 'identity.sentetik-event.v1', schemaVersion: 1, waitingCount: 3, isPartial: false,
  oldestOccurredAtUtc: '2026-12-19T05:00:00+00:00', ...overrides,
})
const page = (overrides: Record<string, unknown> = {}) => ({
  companyId: COMPANY_A, total: 1, skip: 0, items: [delivery()], unsubscribedEvents: [], dispatcherState: 'On', ...overrides,
})

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks(); sessionStorage.clear(); localStorage.clear() })

function mount(path = '/takilan-teslimler') {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: [{ index: true, element: <ShellHome /> }, ...workRoutes] }],
    { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, staleTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
}

const isList = (url: string) => url.includes('/work/outbox/stuck-deliveries?')
const isRequeue = (url: string) => url.endsWith('/work/outbox/stuck-deliveries/requeue')

describe('AG-064 stuck delivery decoder', () => {
  it('accepts exact keys only, for this company and this page', () => {
    expect(decodeStuckDeliveryPage(page(), COMPANY_A, 0)?.items[0]?.messageId).toBe(MESSAGE)
    expect(decodeStuckDeliveryPage({ ...page(), extra: 1 }, COMPANY_A, 0)).toBeNull()
    expect(decodeStuckDeliveryPage(page({ items: [{ ...delivery(), extra: 1 }] }), COMPANY_A, 0)).toBeNull()
    expect(decodeStuckDeliveryPage(page({ companyId: 'bbbbbbbb-0000-4000-8000-000000000002' }), COMPANY_A, 0)).toBeNull()
    expect(decodeStuckDeliveryPage(page(), COMPANY_A, 50)).toBeNull()
    expect(decodeStuckDeliveryPage(page({ total: 0 }), COMPANY_A, 0)).toBeNull()
    expect(decodeStuckDeliveryPage(page({ items: [delivery({ version: '05' })] }), COMPANY_A, 0)).toBeNull()
    expect(decodeStuckDeliveryPage(page({ items: [delivery(), delivery()], total: 2 }), COMPANY_A, 0)).toBeNull()
  })

  it('keeps an unknown state as unknown and an unread count as null, never as zero', () => {
    const decoded = decodeStuckDeliveryPage(page({ dispatcherState: 'Paused', items: [delivery({ state: 'Archived' })],
      unsubscribedEvents: [waiting({ waitingCount: null, oldestOccurredAtUtc: null })] }), COMPANY_A, 0)
    expect(decoded?.dispatcherState).toBe('unknown')
    expect(decoded?.items[0]?.state).toBe('unknown')
    expect(decoded?.unsubscribedEvents[0]?.waitingCount).toBeNull()
    expect(decodeStuckDeliveryPage(page({ unsubscribedEvents: [waiting({ waitingCount: null, isPartial: true })] }), COMPANY_A, 0)).toBeNull()
    expect(decodeStuckDeliveryPage(page({ unsubscribedEvents: [waiting({ waitingCount: -1 })] }), COMPANY_A, 0)).toBeNull()
  })

  it('accepts only the very requeued delivery as the answer', () => {
    const body = { consumerName: 'accounting.sentetik-consumer', messageId: MESSAGE, expectedVersion: '5', reason: 'SENTETIK gerekçe' }
    const requeued = delivery({ state: 'Requeued', requeuedAtUtc: '2026-12-20T08:00:00+00:00' })
    expect(decodeRequeuedDelivery(requeued, body)?.state).toBe('Requeued')
    expect(decodeRequeuedDelivery({ ...requeued, messageId: MESSAGE_2 }, body)).toBeNull()
    // The fixture row is Poisoned without a requeue time: before inceleme it was refused, now it is the "failed again" answer.
    expect(decodeRequeuedDelivery(delivery(), body)?.state).toBe('Poisoned')
    // inceleme: the dispatcher may finish the row before the answer is read — delivered, or failed again to poison — and the
    // server then sends no requeue time. Only those two states may carry none.
    expect(decodeRequeuedDelivery(delivery({ state: 'Delivered', requeuedAtUtc: null }), body)?.state).toBe('Delivered')
    expect(decodeRequeuedDelivery(delivery({ state: 'Poisoned', requeuedAtUtc: null }), body)?.state).toBe('Poisoned')
    expect(decodeRequeuedDelivery(delivery({ state: 'Requeued', requeuedAtUtc: null }), body)).toBeNull()
    expect(decodeRequeuedDelivery(delivery({ state: 'Failing', requeuedAtUtc: null }), body)).toBeNull()
    expect(decodeRequeuedDelivery(delivery({ state: 'SomethingNew', requeuedAtUtc: null }), body)).toBeNull()
  })

  it('groups a page by event with the oldest first attempt', () => {
    expect(groupByEvent([delivery({ firstAttemptAtUtc: '2026-12-20T09:00:00+00:00' }) as never,
      delivery({ messageId: MESSAGE_2, firstAttemptAtUtc: '2026-12-20T06:00:00+00:00' }) as never]))
      .toEqual([{ eventType: 'finance.sentetik-event.v1', schemaVersion: 1, count: 2, oldestAtUtc: '2026-12-20T06:00:00+00:00' }])
  })
})

describe('AG-064 "Takılan teslimler" page', () => {
  it('shows a stopped dispatcher, an unread waiting count as unknown and a partial one as a lower bound', async () => {
    installFetch({ capabilities: [CAP], respond: (url) => isList(url) ? json(page({ dispatcherState: 'BlockedMissingConsumer',
      unsubscribedEvents: [waiting({ waitingCount: null, oldestOccurredAtUtc: null }),
        waiting({ eventType: 'identity.sentetik-other.v1', waitingCount: 1000, isPartial: true })] })) : undefined })
    mount()
    expect(await screen.findByText(T.dispatcher.BlockedMissingConsumer)).toBeTruthy()
    const counts = screen.getAllByTestId('work-outbox-waiting-count').map((node) => node.textContent)
    expect(counts).toEqual([T.waitingUnknown, `${T.waitingAtLeast} 1.000`])
    expect(counts).not.toContain('0')
    expect(screen.getByTestId('work-outbox-stuck-total').textContent).toBe('1')
    expect(screen.getAllByTestId('work-outbox-event-group')).toHaveLength(1)
  })

  it('requeues one delivery with a required reason, the shown version and an idempotency key', async () => {
    let requeued = false
    const calls = installFetch({ capabilities: [CAP], respond: (url) => {
      if (isRequeue(url)) { requeued = true; return json(delivery({ state: 'Requeued', requeuedAtUtc: '2026-12-20T08:00:00+00:00' })) }
      if (isList(url)) return json(requeued ? page({ items: [delivery({ state: 'Requeued', requeuedAtUtc: '2026-12-20T08:00:00+00:00' })] }) : page())
      return undefined
    } })
    mount()
    const row = await screen.findByTestId(`work-outbox-delivery-${MESSAGE}`)
    const button = within(row).getByRole('button', { name: T.requeue }) as HTMLButtonElement
    expect(button.disabled).toBe(true)
    const user = userEvent.setup()
    await user.type(within(row).getByLabelText(T.reason), '  SENTETIK gerekçe  ')
    await user.click(button)
    expect(await screen.findByText(T.requeued)).toBeTruthy()
    const posts = calls.filter((call) => call.method === 'POST' && isRequeue(call.url))
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toEqual({ consumerName: 'accounting.sentetik-consumer', messageId: MESSAGE, expectedVersion: '5', reason: 'SENTETIK gerekçe' })
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/\S/)
    expect(posts[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
    await waitFor(() => expect(screen.queryByRole('button', { name: T.requeue })).toBeNull())
  })

  it('names a version conflict and keeps the same key for a retry after an unknown outcome', async () => {
    let answer: Response = problem(409, { code: 'work_outbox_version_conflict', correlationId: 'sentetik' })
    const calls = installFetch({ capabilities: [CAP], respond: (url) => isRequeue(url) ? answer : isList(url) ? json(page()) : undefined })
    mount()
    const user = userEvent.setup()
    const row = await screen.findByTestId(`work-outbox-delivery-${MESSAGE}`)
    await user.type(within(row).getByLabelText(T.reason), 'SENTETIK')
    await user.click(within(row).getByRole('button', { name: T.requeue }))
    expect(await screen.findByText(T.refused.versionConflict)).toBeTruthy()
    cleanup()
    answer = problem(503)
    const retried = installFetch({ capabilities: [CAP], respond: (url) => isRequeue(url) ? answer : isList(url) ? json(page()) : undefined })
    mount()
    const again = await screen.findByTestId(`work-outbox-delivery-${MESSAGE}`)
    await user.type(within(again).getByLabelText(T.reason), 'SENTETIK')
    await user.click(within(again).getByRole('button', { name: T.requeue }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    answer = json(delivery({ state: 'Requeued', requeuedAtUtc: '2026-12-20T08:00:00+00:00' }), 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'sentetik-original' })
    await user.click(screen.getByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.replayed)).toBeTruthy()
    const keys = retried.filter((call) => isRequeue(call.url)).map((call) => call.headers['Idempotency-Key'])
    expect(keys).toHaveLength(2)
    expect(keys[0]).toBe(keys[1])
    expect(calls.length).toBeGreaterThan(0)
  })

  it.each([
    ['delivered before the answer was read', 'Delivered', T.requeuedDelivered],
    ['failed again before the answer was read', 'Poisoned', T.requeuedPoisonedAgain],
  ])('reports a requeue the dispatcher already %s, never as an unknown outcome', async (_, state, text) => {
    let requeued = false
    const calls = installFetch({ capabilities: [CAP], respond: (url) => {
      if (isRequeue(url)) { requeued = true; return json(delivery({ state, requeuedAtUtc: null, version: '6' })) }
      if (isList(url)) return json(requeued && state === 'Delivered' ? page({ total: 0, items: [] }) : page())
      return undefined
    } })
    mount()
    const user = userEvent.setup()
    const row = await screen.findByTestId(`work-outbox-delivery-${MESSAGE}`)
    await user.type(within(row).getByLabelText(T.reason), 'SENTETIK')
    await user.click(within(row).getByRole('button', { name: T.requeue }))
    expect((await screen.findByTestId('work-outbox-notice')).textContent).toBe(text)
    expect(screen.queryByText(T.unknownOutcome)).toBeNull()
    // The list is read again after the answer.
    await waitFor(() => expect(calls.filter((call) => isList(call.url)).length).toBeGreaterThan(1))
    expect(calls.filter((call) => call.method === 'POST' && isRequeue(call.url))).toHaveLength(1)
  })

  it('replays a requeue the dispatcher already delivered with the same key and shows the earlier answer', async () => {
    let answer: Response = problem(503)
    const calls = installFetch({ capabilities: [CAP], respond: (url) => isRequeue(url) ? answer : isList(url) ? json(page()) : undefined })
    mount()
    const user = userEvent.setup()
    const row = await screen.findByTestId(`work-outbox-delivery-${MESSAGE}`)
    await user.type(within(row).getByLabelText(T.reason), 'SENTETIK')
    await user.click(within(row).getByRole('button', { name: T.requeue }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    answer = json(delivery({ state: 'Delivered', requeuedAtUtc: null, version: '6' }), 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'sentetik-original' })
    await user.click(screen.getByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.replayed)).toBeTruthy()
    const keys = calls.filter((call) => isRequeue(call.url)).map((call) => call.headers['Idempotency-Key'])
    expect(keys).toHaveLength(2)
    expect(keys[0]).toBe(keys[1])
  })

  it('a Requeued or Failing answer without a requeue time stays a broken answer, not a success', async () => {
    installFetch({ capabilities: [CAP], respond: (url) => isRequeue(url) ? json(delivery({ state: 'Requeued', requeuedAtUtc: null })) : isList(url) ? json(page()) : undefined })
    mount()
    const user = userEvent.setup()
    const row = await screen.findByTestId(`work-outbox-delivery-${MESSAGE}`)
    await user.type(within(row).getByLabelText(T.reason), 'SENTETIK')
    await user.click(within(row).getByRole('button', { name: T.requeue }))
    await waitFor(() => expect(screen.queryByText(T.requeued)).toBeNull())
    expect(screen.queryByTestId('work-outbox-notice')).toBeNull()
  })

  it('shows a failed read as a state, not as an empty list', async () => {
    installFetch({ capabilities: [CAP], respond: (url) => isList(url) ? problem(503) : undefined })
    mount()
    expect(await screen.findByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
    expect(screen.queryByText(T.stuckNone)).toBeNull()
  })
})

describe('AG-064 menu and home warning', () => {
  it('draws no menu entry, no warning and reads nothing without the capability', async () => {
    const calls = installFetch({ capabilities: [], respond: (url) => isList(url) ? json(page()) : undefined })
    mount('/')
    await waitFor(() => expect(calls.some((call) => call.url.endsWith('/shell/capabilities'))).toBe(true))
    await screen.findByRole('heading', { level: 1 })
    expect(screen.queryByRole('link', { name: 'Takılan teslimler' })).toBeNull()
    expect(screen.queryByTestId('work-outbox-home-warning')).toBeNull()
    expect(calls.some((call) => isList(call.url))).toBe(false)
  })

  it('draws nothing on the home page while the dispatcher runs and nothing waits', async () => {
    const calls = installFetch({ capabilities: [CAP], respond: (url) => isList(url) ? json(page({ total: 0, items: [] })) : undefined })
    mount('/')
    await waitFor(() => expect(calls.some((call) => isList(call.url))).toBe(true))
    expect(await screen.findByRole('link', { name: 'Takılan teslimler' })).toBeTruthy()
    expect(screen.queryByTestId('work-outbox-home-warning')).toBeNull()
    expect(calls.find((call) => isList(call.url))?.url).toContain('skip=0&pageSize=1')
  })

  it('warns on the home page when the dispatcher stopped, and says unknown when the state cannot be read', async () => {
    installFetch({ capabilities: [CAP], respond: (url) => isList(url) ? json(page({ dispatcherState: 'Off', total: 0, items: [] })) : undefined })
    mount('/')
    const warning = await screen.findByTestId('work-outbox-home-warning')
    expect(within(warning).getByText(T.homeStopped)).toBeTruthy()
    // inceleme: the count covers stuck and retried deliveries alike.
    expect(T.homeStuck).toBe('Takılan veya yeniden denenen teslim:')
    expect(within(warning).getByRole('link', { name: T.homeLink }).getAttribute('href')).toBe('/takilan-teslimler')
    cleanup()
    installFetch({ capabilities: [CAP], respond: (url) => isList(url) ? problem(503) : undefined })
    mount('/')
    expect(await within(await screen.findByTestId('work-outbox-home-warning')).findByText(T.homeUnknown)).toBeTruthy()
  })
})
