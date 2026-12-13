/**
 * W1-A Work inbox ("Benden karar bekleyen") in the REAL shell (router, CapabilityRoute, ShellProvider, auth boundary) over
 * a stubbed fetch playing `GET /api/v1/work/inbox`, `POST /api/v1/work/inbox/events` and the B-25 `GET /api/v1/work/queue`.
 * Component evidence only: authority, maker ≠ checker and the due time are the server's (WorkInboxReadQueryV1 tests).
 * Synthetic data (SENTETIK).
 */

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { shellRoutes } from '../shell/router'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { CAPABILITY } from '../shell/capabilities'
import { FINANCE_CAPABILITY } from '../finance/capabilities'
import { LOGISTICS_CAPABILITY } from '../logistics/capabilities'
import { COMPANY } from './approvalInboxFixtures'
import { WORK_INBOX_TEXT as T, INBOX_FILTER_PARAM } from './workInboxText'

const USER = '11111111-1111-1111-1111-111111111111'
const DIRECTORY = [{ id: COMPANY, code: 'GDC', legalName: 'Göymen A', isPlaceholder: false }]
const INBOX_CAP = CAPABILITY.financePartyCreditLimitWorkDecision
const LEGACY_CAP = CAPABILITY.financeOfficialInvoiceImportWorkDecision

const LIMIT_KIND = 'finance.party-credit-limit.v1'
const PAYMENT_KIND = 'finance.manual-bank-payment.v1'
const DISPATCH_KIND = 'logistics.dispatch-note.v1'
const PLAN_KIND = 'logistics.plan-excess.v1'
const LIMIT_ID = 'd1000000-0000-4000-8000-000000000001'
const PAYMENT_ID = 'd1000000-0000-4000-8000-000000000002'
const DISPATCH_ID = 'd1000000-0000-4000-8000-000000000003'
const PLAN_ID = 'd1000000-0000-4000-8000-000000000004'
const PARTY_ID = 'e1000000-0000-4000-8000-000000000001'

/** WP1: the YOL-D18 default rule version of a kind. */
const RV = (kind: string) => `work.approval-rule:${kind}:0`
const none = (durationClass: string, state: string) =>
  ({ class: durationClass, state, limit: null, dueAtUtc: null, isOverdue: null, policyVersion: null, holidayCalendar: null })
const definedDays = (isOverdue: boolean, holidayCalendar = 'Defined') => ({
  class: 'BusinessDays', state: 'Defined', limit: 2, dueAtUtc: '2026-11-04T07:00:00+00:00', isOverdue,
  policyVersion: 'work.approval-duration-business-days:1', holidayCalendar,
})

const limitItem = {
  module: 'finance', kind: LIMIT_KIND, itemId: LIMIT_ID, documentLabel: 'LIM-0001', link: `/onaylarim/${LIMIT_KIND}/${LIMIT_ID}`,
  waitingSinceUtc: '2026-11-01T07:00:00+00:00', awaitingPermission: 'finance.credit-limits.approve', duration: definedDays(true),
  ruleVersion: RV(LIMIT_KIND),
  explanation: {
    rules: [
      { ruleCode: 'finance.credit-limit-change', threshold: '1000000.5', actual: '1250000', deviation: '249999.5', unit: 'TRY' },
      { ruleCode: 'finance.future-rule', threshold: null, actual: null, deviation: null, unit: null },
    ],
    references: [
      { role: 'party', label: 'SENTETIK Cari A.Ş.', recordId: PARTY_ID, link: `/cari/${PARTY_ID}` },
      { role: 'currency', label: 'TRY', recordId: null, link: null },
      { role: 'future-role', label: 'SENTETIK kayıt', recordId: null, link: null },
    ],
  },
}
const paymentItem = {
  module: 'finance', kind: PAYMENT_KIND, itemId: PAYMENT_ID, documentLabel: PAYMENT_ID, link: `/finans/elle-banka-odemeleri/${PAYMENT_ID}`,
  waitingSinceUtc: '2026-11-02T07:00:00+00:00', awaitingPermission: 'finance.manual-bank-payment.approve', duration: definedDays(false, 'Undefined'),
  ruleVersion: RV(PAYMENT_KIND),
  explanation: { rules: [{ ruleCode: 'finance.manual-bank-payment-approval-required', threshold: null, actual: null, deviation: null, unit: null }], references: [] },
}
const dispatchItem = {
  module: 'logistics', kind: DISPATCH_KIND, itemId: DISPATCH_ID, documentLabel: 'IRS-TASLAK-1', link: `/onaylarim/${DISPATCH_KIND}/${DISPATCH_ID}`,
  waitingSinceUtc: '2026-11-03T07:00:00+00:00', awaitingPermission: 'logistics.dispatch-notes.approve', duration: none('Hours', 'Undefined'),
  ruleVersion: RV(DISPATCH_KIND),
  explanation: { rules: [{ ruleCode: 'logistics.dispatch-note-draft', threshold: null, actual: null, deviation: null, unit: null }], references: [] },
}
const planItem = {
  module: 'logistics', kind: PLAN_KIND, itemId: PLAN_ID, documentLabel: 'PLN-7', link: `/lojistik/plan-ustu-sevk-onay?id=${PLAN_ID}`,
  waitingSinceUtc: '2026-11-04T07:00:00+00:00', awaitingPermission: 'logistics.shipments.plan-excess.approve', duration: none('Hours', 'Unavailable'),
  ruleVersion: RV(PLAN_KIND),
  explanation: { rules: [{ ruleCode: 'logistics.plan-excess-quantity', threshold: '10', actual: '12.5', deviation: '2.5', unit: 'kg' }], references: [] },
}
const src = (module: string, kind: string, awaitingPermission: string, durationClass: string, state = 'Ready', hasMore = false) =>
  ({ module, kind, awaitingPermission, durationClass, ruleVersion: RV(kind), state, hasMore })
const SOURCES = [
  src('finance', LIMIT_KIND, 'finance.credit-limits.approve', 'BusinessDays'),
  src('finance', PAYMENT_KIND, 'finance.manual-bank-payment.approve', 'BusinessDays'),
  src('logistics', DISPATCH_KIND, 'logistics.dispatch-notes.approve', 'Hours'),
  src('logistics', PLAN_KIND, 'logistics.shipments.plan-excess.approve', 'Hours'),
]
const inbox = (overrides: Record<string, unknown> = {}) => ({
  companyId: COMPANY, view: 'awaiting-my-decision', generatedAtUtc: '2026-11-05T07:00:00+00:00',
  items: [limitItem, paymentItem, dispatchItem, planItem], sources: SOURCES, ...overrides,
})
const LEGACY_KIND = 'finance.official-invoice-import.v1'
const LEGACY_ID = 'c6000000-0000-4000-8000-000000000001'
const legacyQueue = {
  companyId: COMPANY,
  items: [{ module: 'finance', itemId: LEGACY_ID, kind: LEGACY_KIND, createdAtUtc: '2026-11-01T07:00:00+00:00', link: `/onaylarim/${LEGACY_KIND}/${LEGACY_ID}` }],
  sources: [{ module: 'finance', kind: LEGACY_KIND, state: 'Ready', hasMore: false }],
}

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

interface Call { readonly url: string; readonly method: string; readonly companyId: string | null; readonly body: unknown }

function installFetch(options: {
  readonly granted: readonly string[]
  readonly inbox?: () => Response | Promise<Response>
  readonly queue?: () => Response | Promise<Response>
  readonly event?: () => Response | Promise<Response>
}) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const headers = (init?.headers ?? {}) as Record<string, string>
    calls.push({
      url, method: init?.method ?? 'GET', companyId: headers['X-Company-Id'] ?? null,
      body: typeof init?.body === 'string' ? JSON.parse(init.body) : null,
    })
    if (url.includes('/identity/me')) return json({ userId: USER, displayName: 'Onaycı', email: null, allowedCompanyIds: [COMPANY], mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: null })
    if (url.includes('/organization/companies')) return json(DIRECTORY)
    if (url.includes('/shell/capabilities')) return json({ contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION, generation: 'gen-1', capabilities: options.granted })
    if (url.includes('/work/inbox/events')) {
      if (options.event !== undefined) return options.event()
      const body = JSON.parse(String(init?.body)) as { clientEventId: string }
      return json({ clientEventId: body.clientEventId, replayed: false })
    }
    if (url.includes('/work/inbox')) return (options.inbox ?? (() => json(inbox())))()
    if (url.includes('/work/queue')) return (options.queue ?? (() => json(legacyQueue)))()
    return json({ code: 'unavailable' }, 503)
  }))
  return {
    inboxReads: () => calls.filter((call) => call.url.includes('/work/inbox') && !call.url.includes('/events')),
    events: () => calls.filter((call) => call.url.includes('/work/inbox/events')),
    queueReads: () => calls.filter((call) => call.url.includes('/work/queue')),
  }
}

async function renderAt(path: string) {
  const router = createMemoryRouter(shellRoutes, { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
  await screen.findByText('Onaycı', undefined, { timeout: 5000 })
  return router
}

const inboxSection = () => screen.getByTestId('work-inbox')
const inboxState = (kind: string) => inboxSection().querySelector(`[data-state="${kind}"]`)
const cards = () => within(screen.getByTestId('work-inbox-list')).getAllByTestId('work-inbox-item')
const cardOf = (kind: string) => cards().find((card) => card.getAttribute('data-kind') === kind) as HTMLElement

beforeEach(() => {
  try {
    window.localStorage.clear()
    window.sessionStorage.clear()
  } catch {
    // no storage here
  }
  vi.stubGlobal('navigator', { onLine: true })
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('/onaylarim/kuyruk — Benden karar bekleyen', () => {
  it('shows the item cards oldest first, with who, since when, duration and the owner link — and no decision control', async () => {
    const api = installFetch({ granted: [INBOX_CAP] })
    await renderAt('/onaylarim/kuyruk')
    expect(await screen.findByRole('heading', { level: 1, name: T.heading })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: T.viewAwaitingMyDecision })).toBeTruthy()
    const views = screen.getByTestId('work-inbox-views')
    expect(within(views).getByText(T.viewAwaitingMyDecision).getAttribute('aria-current')).toBe('page')
    expect(within(views).getAllByText(`(${T.soon})`)).toHaveLength(3)

    await screen.findByTestId('work-inbox-list')
    expect(cards().map((card) => card.getAttribute('data-kind'))).toEqual([LIMIT_KIND, PAYMENT_KIND, DISPATCH_KIND, PLAN_KIND])
    const limit = cardOf(LIMIT_KIND)
    expect(within(limit).getByRole('heading', { level: 3, name: 'Cari kredi limiti teklifi' })).toBeTruthy()
    expect(within(limit).getByText('Finans')).toBeTruthy()
    expect(within(limit).getByText('LIM-0001')).toBeTruthy()
    expect(within(limit).getByTestId('work-inbox-awaiting').textContent).toBe(T.awaitingText('Cari kredi limiti onayı'))
    const owner = within(limit).getByRole('link', { name: T.openOwnerLabel('Cari kredi limiti teklifi', 'LIM-0001') })
    expect(owner.getAttribute('href')).toBe(`/onaylarim/${LIMIT_KIND}/${LIMIT_ID}`)
    expect(owner.textContent).toBe(T.openOwner)
    // A bare GUID label is shortened; the full value stays in the title.
    const shortened = within(cardOf(PAYMENT_KIND)).getByText(`…${PAYMENT_ID.slice(-8)}`)
    expect(shortened.getAttribute('title')).toBe(PAYMENT_ID)

    // K-4: the phone rules of Work.module.css size this page's targets only through its `queuePage` hook.
    expect(screen.getByTestId('work-queue').className).toMatch(/queuePage/)
    // Read only: no approve / reject control anywhere.
    expect(screen.queryByRole('button', { name: /onayla|reddet/i })).toBeNull()
    expect(api.inboxReads()).toEqual([{ url: '/api/v1/work/inbox?view=awaiting-my-decision', method: 'GET', companyId: COMPANY, body: null }])
    // Holding no B-25 source capability: the queue is neither read nor drawn.
    expect(api.queueReads()).toEqual([])
    expect(screen.queryByTestId('work-queue-legacy')).toBeNull()
    expect(api.events()).toEqual([])
  })

  it('draws the duration indicator for Defined (overdue and not), Undefined and Unavailable', async () => {
    installFetch({ granted: [INBOX_CAP] })
    await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    const duration = (kind: string) => within(cardOf(kind)).getByTestId('work-inbox-duration')
    expect(duration(LIMIT_KIND).getAttribute('data-state')).toBe('Defined')
    expect(duration(LIMIT_KIND).textContent).toContain('Son: ')
    expect(duration(LIMIT_KIND).textContent).toContain('2 iş günü')
    expect(within(duration(LIMIT_KIND)).getByText(T.overdue)).toBeTruthy()
    expect(within(duration(PAYMENT_KIND)).queryByText(T.overdue)).toBeNull()
    expect(duration(PAYMENT_KIND).querySelector('time')?.getAttribute('dateTime')).toBe('2026-11-04T07:00:00+00:00')
    expect(duration(DISPATCH_KIND).textContent).toBe(T.durationUndefined)
    expect(duration(PLAN_KIND).textContent).toBe(T.durationUnavailable)
    // YOL-D22: the holiday calendar behind a business-day due time; never on the hour class.
    expect(within(duration(LIMIT_KIND)).getByTestId('work-inbox-holiday-calendar').textContent).toContain(T.holidaysDeducted)
    expect(within(duration(PAYMENT_KIND)).getByTestId('work-inbox-holiday-calendar').textContent).toBe(T.holidayCalendarUndefined)
    expect(within(duration(DISPATCH_KIND)).queryByTestId('work-inbox-holiday-calendar')).toBeNull()
  })

  it('warns when the holiday calendar could not be read (only weekends deducted)', async () => {
    installFetch({ granted: [INBOX_CAP], inbox: () => json(inbox({ items: [{ ...limitItem, duration: definedDays(false, 'Unavailable') }] })) })
    await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    const note = within(cardOf(LIMIT_KIND)).getByTestId('work-inbox-holiday-calendar')
    expect(note.textContent).toBe(T.holidayCalendarUnavailable)
    expect(note.getAttribute('role')).toBe('note')
  })

  it('opens the explanation card with rules, numbers and references, and counts the opening once', async () => {
    const api = installFetch({ granted: [INBOX_CAP] })
    await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    const limit = cardOf(LIMIT_KIND)
    const toggle = within(limit).getByRole('button', { name: T.explanationToggle })
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
    const panel = within(limit).getByTestId('work-inbox-explanation')
    expect(panel.hidden).toBe(true)
    const user = userEvent.setup()
    await user.click(toggle)
    expect(toggle.getAttribute('aria-expanded')).toBe('true')
    expect(toggle.getAttribute('aria-controls')).toBe(panel.id)
    expect(panel.hidden).toBe(false)
    expect(within(panel).getByRole('heading', { level: 4, name: T.rulesHeading })).toBeTruthy()
    const rules = within(panel).getAllByTestId('work-inbox-rule')
    expect(within(rules[0]).getByText('Limit değişikliği önerisi')).toBeTruthy()
    expect(rules[0].textContent).toContain(`${T.threshold}1.000.000,5 TRY`)
    expect(rules[0].textContent).toContain(`${T.actual}1.250.000 TRY`)
    expect(rules[0].textContent).toContain(`${T.deviation}249.999,5 TRY`)
    // Unknown rule code: fail-closed generic text with its code.
    expect(rules[1].textContent).toBe(`${T.ruleUnknown} finance.future-rule`)
    expect(within(rules[1]).getByText('finance.future-rule').tagName).toBe('CODE')
    expect(within(panel).getByRole('heading', { level: 4, name: T.referencesHeading })).toBeTruthy()
    const references = within(panel).getAllByTestId('work-inbox-reference')
    expect(within(references[0]).getByRole('link', { name: 'SENTETIK Cari A.Ş.' }).getAttribute('href')).toBe(`/cari/${PARTY_ID}`)
    expect(references[0].textContent).toBe('Cari: SENTETIK Cari A.Ş.')
    expect(references[1].textContent).toBe('Para birimi: TRY')
    expect(within(references[1]).queryByRole('link')).toBeNull()
    expect(references[2].textContent).toBe(`${T.roleUnknown} future-role: SENTETIK kayıt`)
    expect(within(panel).getByText(T.explanationNote)).toBeTruthy()

    await waitFor(() => expect(api.events()).toHaveLength(1))
    const event = api.events()[0]
    expect(event.method).toBe('POST')
    expect(event.companyId).toBe(COMPANY)
    expect(event.body).toEqual({
      clientEventId: (event.body as { clientEventId: string }).clientEventId,
      kind: LIMIT_KIND, itemId: LIMIT_ID, waitingSinceUtc: limitItem.waitingSinceUtc, eventType: 'Opened',
    })
    expect((event.body as { clientEventId: string }).clientEventId).toMatch(/^[0-9a-f-]{36}$/)
    // Closing and reopening the same card does not count again.
    await user.click(toggle)
    await user.click(toggle)
    expect(api.events()).toHaveLength(1)
  })

  it('shows numbers with a percent or kg unit in Turkish digits', async () => {
    installFetch({ granted: [INBOX_CAP] })
    await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    const plan = cardOf(PLAN_KIND)
    await userEvent.setup().click(within(plan).getByRole('button', { name: T.explanationToggle }))
    const rule = within(plan).getByTestId('work-inbox-rule')
    expect(rule.textContent).toContain('Talimat miktarının üzerinde sevk önerildi')
    expect(rule.textContent).toContain(`${T.actual}12,5 kg`)
    expect(within(plan).getByText(T.noReferences)).toBeTruthy()
  })

  it('counts the owner-link click and navigates; a failing count is never shown and never blocks', async () => {
    const api = installFetch({ granted: [INBOX_CAP], event: () => json({ status: 503 }, 503) })
    const router = await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    await userEvent.setup().click(within(cardOf(LIMIT_KIND)).getByRole('link', { name: T.openOwnerLabel('Cari kredi limiti teklifi', 'LIM-0001') }))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/onaylarim/${LIMIT_KIND}/${LIMIT_ID}`))
    expect(router.state.location.search).toBe('')
    await waitFor(() => expect(api.events()).toHaveLength(1))
    expect((api.events()[0].body as { eventType: string }).eventType).toBe('OwnerScreenOpened')
    expect((api.events()[0].body as { itemId: string }).itemId).toBe(LIMIT_ID)
  })

  it('ignores a measurement call that throws: the explanation still opens and nothing is announced', async () => {
    const api = installFetch({ granted: [INBOX_CAP], event: () => { throw new TypeError('failed to fetch') } })
    await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    const limit = cardOf(LIMIT_KIND)
    await userEvent.setup().click(within(limit).getByRole('button', { name: T.explanationToggle }))
    await waitFor(() => expect(api.events()).toHaveLength(1))
    expect(within(limit).getByTestId('work-inbox-explanation').hidden).toBe(false)
    expect(within(inboxSection()).queryByRole('alert')).toBeNull()
  })

  it('filters by kind, module and overdue, keeps the filter in the address, and has a filtered-empty state', async () => {
    installFetch({ granted: [INBOX_CAP] })
    const router = await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    const user = userEvent.setup()
    const filters = screen.getByTestId('work-inbox-filters')
    const kindSelect = within(filters).getByLabelText(T.filterKind)
    // The kind options are the kinds the server listed as sources.
    expect(within(kindSelect).getAllByRole('option').map((option) => option.textContent))
      .toEqual([T.filterAll, 'Cari kredi limiti teklifi', 'Elle banka ödemesi', 'İrsaliye onayı', 'Plan üstü sevk'])
    await user.selectOptions(kindSelect, PAYMENT_KIND)
    expect(cards().map((card) => card.getAttribute('data-kind'))).toEqual([PAYMENT_KIND])
    expect(new URLSearchParams(router.state.location.search).get(INBOX_FILTER_PARAM.kind)).toBe(PAYMENT_KIND)

    await user.selectOptions(kindSelect, '')
    await user.selectOptions(within(filters).getByLabelText(T.filterModule), 'logistics')
    expect(cards().map((card) => card.getAttribute('data-kind'))).toEqual([DISPATCH_KIND, PLAN_KIND])

    await user.click(within(filters).getByLabelText(T.filterOverdue))
    expect(new URLSearchParams(router.state.location.search).get(INBOX_FILTER_PARAM.overdue)).toBe('1')
    // No logistics item is overdue: the filtered-empty state, not the no-data one.
    expect(inboxState('empty-filtered')).not.toBeNull()
    expect(inboxState('empty-no-data')).toBeNull()

    await user.click(within(filters).getByRole('button', { name: T.clearFilters }))
    expect(cards()).toHaveLength(4)
    expect(router.state.location.search).toBe('')
  })

  it('reads the filter from the address on entry', async () => {
    installFetch({ granted: [INBOX_CAP] })
    await renderAt(`/onaylarim/kuyruk?${INBOX_FILTER_PARAM.overdue}=1`)
    await screen.findByTestId('work-inbox-list')
    expect(cards().map((card) => card.getAttribute('data-kind'))).toEqual([LIMIT_KIND])
    expect((within(screen.getByTestId('work-inbox-filters')).getByLabelText(T.filterOverdue) as HTMLInputElement).checked).toBe(true)
  })

  it('shows the loading state while the inbox is read', async () => {
    installFetch({ granted: [INBOX_CAP], inbox: () => new Promise<Response>(() => {}) })
    await renderAt('/onaylarim/kuyruk')
    await waitFor(() => expect(inboxState('initial-loading')).not.toBeNull())
  })

  it('an empty inbox is the no-data state', async () => {
    installFetch({ granted: [INBOX_CAP], inbox: () => json(inbox({ items: [] })) })
    await renderAt('/onaylarim/kuyruk')
    await waitFor(() => expect(inboxState('empty-no-data')).not.toBeNull())
    expect(screen.queryByTestId('work-inbox-filters')).toBeNull()
  })

  it('names an unavailable source and a source with more records, still listing the others', async () => {
    installFetch({ granted: [INBOX_CAP], inbox: () => json(inbox({
      items: [limitItem],
      sources: [
        src('finance', LIMIT_KIND, 'finance.credit-limits.approve', 'BusinessDays', 'Ready', true),
        src('finance', PAYMENT_KIND, 'finance.manual-bank-payment.approve', 'BusinessDays', 'Unavailable'),
      ],
    })) })
    await renderAt('/onaylarim/kuyruk')
    expect((await screen.findByTestId('work-inbox-unavailable')).textContent).toBe(T.unavailable(['Elle banka ödemesi']))
    expect(screen.getByTestId('work-inbox-has-more').textContent).toBe(T.hasMore(['Cari kredi limiti teklifi']))
    expect(cards()).toHaveLength(1)
  })

  it('empty with an unreadable source says only the readable ones are empty', async () => {
    installFetch({ granted: [INBOX_CAP], inbox: () => json(inbox({
      items: [], sources: [src('finance', PAYMENT_KIND, 'finance.manual-bank-payment.approve', 'BusinessDays', 'Unavailable')],
    })) })
    await renderAt('/onaylarim/kuyruk')
    expect(await screen.findByTestId('work-inbox-empty-readable')).toBeTruthy()
    expect(inboxState('empty-no-data')).toBeNull()
  })

  it.each([
    ['forbidden', () => json({ status: 403 }, 403)],
    ['service-unavailable', () => json({ status: 503 }, 503)],
    ['malformed-response', () => json({ ...inbox(), extra: true })],
    ['malformed-response', () => json(inbox({ companyId: '10000000-0000-0000-0000-000000000009' }))],
  ])('shows the %s state and no card', async (kind, served) => {
    installFetch({ granted: [INBOX_CAP], inbox: served })
    await renderAt('/onaylarim/kuyruk')
    // A 403 goes through the auth boundary, which closes the gated route until a fresh snapshot: either block is fine.
    await waitFor(() => expect(document.querySelector(`[data-state="${kind}"], [data-state="not-found"]`)).not.toBeNull())
    expect(screen.queryByTestId('work-inbox-list')).toBeNull()
  })

  it('a 503 inbox is retryable and no second list is read in its place (WP1 D5: one box)', async () => {
    let failing = true
    const api = installFetch({ granted: [INBOX_CAP, LEGACY_CAP], inbox: () => failing ? json({ status: 503 }, 503) : json(inbox()) })
    await renderAt('/onaylarim/kuyruk')
    await waitFor(() => expect(inboxState('service-unavailable')).not.toBeNull())
    expect(screen.queryByTestId('work-queue-legacy')).toBeNull()
    expect(api.queueReads()).toEqual([])
    failing = false
    await userEvent.setup().click(within(inboxSection()).getByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByTestId('work-inbox-list')).toBeTruthy()
    expect(api.inboxReads()).toHaveLength(2)
  })

  it('WP1 D5: a native kind is a card of the same list, with its rule version, and the B-25 queue is never read', async () => {
    const nativeItem = {
      module: 'finance', kind: LEGACY_KIND, itemId: LEGACY_ID, documentLabel: `…${LEGACY_ID.slice(-12)}`,
      link: `/onaylarim/${LEGACY_KIND}/${LEGACY_ID}`, waitingSinceUtc: '2026-10-31T07:00:00+00:00',
      awaitingPermission: 'finance.official-invoice-import.approve', duration: definedDays(false), ruleVersion: RV(LEGACY_KIND),
      explanation: { rules: [{ ruleCode: 'finance.official-invoice-import-approval', threshold: null, actual: null, deviation: null, unit: null }], references: [] },
    }
    const api = installFetch({
      granted: [INBOX_CAP, LEGACY_CAP],
      inbox: () => json(inbox({
        items: [nativeItem, limitItem],
        sources: [src('finance', LIMIT_KIND, 'finance.credit-limits.approve', 'BusinessDays'),
          src('finance', LEGACY_KIND, 'finance.official-invoice-import.approve', 'BusinessDays')],
      })),
    })
    await renderAt('/onaylarim/kuyruk')
    await screen.findByTestId('work-inbox-list')
    expect(cards().map((card) => card.getAttribute('data-kind'))).toEqual([LEGACY_KIND, LIMIT_KIND])
    const native = cardOf(LEGACY_KIND)
    expect(within(native).getByRole('heading', { level: 3, name: 'Resmî fatura içe alma onayı' })).toBeTruthy()
    expect(within(native).getByTestId('work-inbox-awaiting').textContent).toBe(T.awaitingText('Resmî fatura içe alma onayı'))
    expect(within(native).getByRole('link', { name: T.openOwnerLabel('Resmî fatura içe alma onayı', `…${LEGACY_ID.slice(-12)}`) })
      .getAttribute('href')).toBe(`/onaylarim/${LEGACY_KIND}/${LEGACY_ID}`)
    expect(screen.queryByTestId('work-queue-legacy')).toBeNull()
    expect(api.queueReads()).toEqual([])
  })

  it('WP1 D5: a holder of only a native "Onaylarım" capability reads the one inbox (no second list)', async () => {
    const api = installFetch({ granted: [LEGACY_CAP] })
    await renderAt('/onaylarim/kuyruk')
    expect(await screen.findByTestId('work-inbox-list')).toBeTruthy()
    expect(screen.queryByTestId('work-inbox-no-authority')).toBeNull()
    expect(api.inboxReads()).toHaveLength(1)
    expect(api.queueReads()).toEqual([])
  })

  it('opens for another inbox kind\'s existing approve capability', async () => {
    installFetch({ granted: [CAPABILITY.logisticsPlanExcessWorkDecision] })
    await renderAt('/onaylarim/kuyruk')
    expect(await screen.findByTestId('work-inbox-list')).toBeTruthy()
  })

  it.each(['inventory.stock-transfer.overage-approve', LOGISTICS_CAPABILITY.planExcessApprove])('keeps native-only capability %s separate from Work inbox admission', async native => {
    const api = installFetch({ granted: [native] })
    await renderAt('/onaylarim/kuyruk')
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(api.inboxReads()).toEqual([])
    expect(api.queueReads()).toEqual([])
  })

  it('an actor with no inbox or queue capability gets the neutral not-found page and nothing is read', async () => {
    const api = installFetch({ granted: [CAPABILITY.cariPartiesList] })
    await renderAt('/onaylarim/kuyruk')
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(api.inboxReads()).toEqual([])
    expect(api.queueReads()).toEqual([])
  })

  it('the native credit-limit browse control alone does not replace the dedicated decision capability', async () => {
    const api = installFetch({ granted: [FINANCE_CAPABILITY.creditLimitsApprove] })
    await renderAt('/onaylarim/kuyruk')
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(api.inboxReads()).toEqual([])
    expect(api.queueReads()).toEqual([])
  })
})

it('opens the request inbox for the approve-only purpose capability and follows the owner purpose link', async () => {
  const kind='purchasing.request.v1',permission='purchasing.requests.approve',id='cccccccc-0000-4000-8000-0000000000f1'
  const link=`/onaylarim/${kind}/${id}`
  const item={...limitItem,module:'purchasing',kind,itemId:id,documentLabel:'SENTETIK talep',link,awaitingPermission:permission,ruleVersion:RV(kind),
    explanation:{rules:[{ruleCode:'purchasing.request-approval-required',threshold:null,actual:null,deviation:null,unit:null}],references:[]}}
  const api=installFetch({granted:[CAPABILITY.purchasingRequestWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
    sources:[{module:'purchasing',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
  await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
  const card=cardOf(kind)
  expect(within(card).getByRole('link',{name:T.openOwnerLabel('Satın alma talebi onayı','SENTETIK talep')}).getAttribute('href')).toBe(link)
  expect(api.inboxReads()).toHaveLength(1)
  expect(api.inboxReads()[0].companyId).toBe(COMPANY)
  expect(api.queueReads()).toHaveLength(0)
})

it('opens the order inbox for the approve-only purpose capability and follows the owner purpose link', async () => {
  const kind='purchasing.order.v1',permission='purchasing.orders.approve',id='cccccccc-0000-4000-8000-0000000000f1'
  const link=`/onaylarim/${kind}/${id}`
  const item={...limitItem,module:'purchasing',kind,itemId:id,documentLabel:'SENTETIK talep',link,awaitingPermission:permission,ruleVersion:RV(kind),
    explanation:{rules:[{ruleCode:'purchasing.order-approval-required',threshold:null,actual:null,deviation:null,unit:null}],references:[]}}
  const api=installFetch({granted:[CAPABILITY.purchasingOrderWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
    sources:[{module:'purchasing',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
  await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
  const card=cardOf(kind)
  expect(within(card).getByRole('link',{name:T.openOwnerLabel('Alış siparişi onayı','SENTETIK talep')}).getAttribute('href')).toBe(link)
  expect(api.inboxReads()).toHaveLength(1)
  expect(api.inboxReads()[0].companyId).toBe(COMPANY)
  expect(api.queueReads()).toHaveLength(0)
})

it('opens the goods receipt batch inbox for the approve-only purpose capability and follows the owner purpose link', async () => {
  const kind='purchasing.goods-receipt-batch.v1',permission='purchasing.goods-receipts.approve-variance',id='cccccccc-0000-4000-8000-0000000000f1'
  const link=`/onaylarim/${kind}/${id}`
  const item={...limitItem,module:'purchasing',kind,itemId:id,documentLabel:'SENTETIK talep',link,awaitingPermission:permission,ruleVersion:RV(kind),
    explanation:{rules:[{ruleCode:'purchasing.goods-receipt-batch-approval-required',threshold:null,actual:null,deviation:null,unit:null}],references:[]}}
  const api=installFetch({granted:[CAPABILITY.purchasingGoodsReceiptBatchWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
    sources:[{module:'purchasing',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
  await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
  const card=cardOf(kind)
  expect(within(card).getByRole('link',{name:T.openOwnerLabel('Mal kabul partisi','SENTETIK talep')}).getAttribute('href')).toBe(link)
  expect(api.inboxReads()).toHaveLength(1)
  expect(api.inboxReads()[0].companyId).toBe(COMPANY)
  expect(api.queueReads()).toHaveLength(0)
})

it('opens the invoice variance inbox for the approve-only purpose capability and follows the owner purpose link', async () => {
  const kind='purchasing.incoming-invoice-variance.v1',permission='purchasing.invoices.approve-variance',id='cccccccc-0000-4000-8000-0000000000f1'
  const link=`/onaylarim/${kind}/${id}`
  const item={...limitItem,module:'purchasing',kind,itemId:id,documentLabel:'SENTETIK talep',link,awaitingPermission:permission,ruleVersion:RV(kind),
    explanation:{rules:[{ruleCode:'purchasing.invoice-price-variance',threshold:null,actual:null,deviation:null,unit:null}],references:[]}}
  const api=installFetch({granted:[CAPABILITY.purchasingInvoiceVarianceWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
    sources:[{module:'purchasing',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
  await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
  const card=cardOf(kind)
  expect(within(card).getByRole('link',{name:T.openOwnerLabel('Gelen fatura farkı','SENTETIK talep')}).getAttribute('href')).toBe(link)
  expect(api.inboxReads()).toHaveLength(1)
  expect(api.inboxReads()[0].companyId).toBe(COMPANY)
  expect(api.queueReads()).toHaveLength(0)
})

it('opens the service order inbox for the approve-only purpose capability and follows the owner purpose link', async () => {
  const kind='purchasing.service-order.v1',permission='purchasing.orders.approve',id='cccccccc-0000-4000-8000-0000000000f1'
  const link=`/onaylarim/${kind}/${id}`
  const item={...limitItem,module:'purchasing',kind,itemId:id,documentLabel:'SENTETIK talep',link,awaitingPermission:permission,ruleVersion:RV(kind),
    explanation:{rules:[{ruleCode:'purchasing.service-order-approval-required',threshold:null,actual:null,deviation:null,unit:null}],references:[]}}
  const api=installFetch({granted:[CAPABILITY.purchasingServiceOrderWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
    sources:[{module:'purchasing',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
  await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
  const card=cardOf(kind)
  expect(within(card).getByRole('link',{name:T.openOwnerLabel('Hizmet / fason alış siparişi onayı','SENTETIK talep')}).getAttribute('href')).toBe(link)
  expect(api.inboxReads()).toHaveLength(1)
  expect(api.inboxReads()[0].companyId).toBe(COMPANY)
  expect(api.queueReads()).toHaveLength(0)
})

it('opens the credit inbox under the narrow purpose capability and retains the owner decision link', async () => {
 const kind='finance.credit-account.v1',permission='finance.credits.approve',id='cccccccc-0000-4000-8000-0000000000f2'
 const link=`/onaylarim/${kind}/${id}`
 const item={...limitItem,module:'finance',kind,itemId:id,documentLabel:'SENTETIK kredi',link,awaitingPermission:permission,ruleVersion:RV(kind),
  explanation:{rules:[{ruleCode:'finance.credit-account-approval-required',threshold:null,actual:'1000',deviation:null,unit:null}],references:[]}}
 const api=installFetch({granted:[CAPABILITY.financeCreditAccountWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
  sources:[{module:'finance',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
 expect(within(cardOf(kind)).getByRole('link',{name:T.openOwnerLabel('Kredi hesabı','SENTETIK kredi')}).getAttribute('href')).toBe(link)
 expect(api.inboxReads()).toHaveLength(1);expect(api.inboxReads()[0].companyId).toBe(COMPANY);expect(api.queueReads()).toHaveLength(0)
})


it('opens loss inbox under the exact Work purpose capability and follows its separate owner purpose link', async () => {
 const kind='inventory.transfer-loss.v1',permission='inventory.stock-transfer.loss-approve',id='cccccccc-0000-4000-8000-0000000000f3'
 const link=`/onaylarim/${kind}/${id}`
 const item={...limitItem,module:'inventory',kind,itemId:id,documentLabel:'SENTETIK kayıp',link,awaitingPermission:permission,ruleVersion:RV(kind),
  explanation:{rules:[{ruleCode:'inventory.transfer-loss-request',threshold:null,actual:'10',deviation:null,unit:'kg'}],references:[]}}
 const api=installFetch({granted:[CAPABILITY.inventoryTransferLossWorkDecision],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
  sources:[{module:'inventory',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
 expect(within(cardOf(kind)).getByRole('link',{name:T.openOwnerLabel('Transfer yolda kayıp onayı','SENTETIK kayıp')}).getAttribute('href')).toBe(link)
 expect(api.inboxReads()).toHaveLength(1)
 expect(api.inboxReads()[0].companyId).toBe(COMPANY)
 expect(api.queueReads()).toHaveLength(0)
})

it.each([
 ['counterparty.tax-identity-change.v1',CAPABILITY.cariTaxIdentityWorkDecision,'counterparty.parties.tax-identity.approve','counterparty.tax-identity-change-approval-required'],
 ['counterparty.legal-name-change.v1',CAPABILITY.cariLegalNameWorkDecision,'counterparties.legal_name.approve','counterparty.legal-name-change-approval-required'],
])('opens %s inbox only through its exact Cari purpose and follows the owner purpose link', async(kind,capability,permission,ruleCode)=>{
 const id='cccccccc-0000-4000-8000-0000000000f4',link=`/onaylarim/${kind}/${id}`
 const item={...limitItem,module:'counterparty',kind,itemId:id,documentLabel:'CAR-000001',link,awaitingPermission:permission,ruleVersion:RV(kind),
  explanation:{rules:[{ruleCode,threshold:null,actual:null,deviation:null,unit:null}],references:[]}}
 const api=installFetch({granted:[capability],inbox:()=>json({companyId:COMPANY,view:'awaiting-my-decision',generatedAtUtc:'2026-11-26T08:00:00Z',items:[item],
  sources:[{module:'counterparty',kind,awaitingPermission:permission,durationClass:'BusinessDays',ruleVersion:RV(kind),state:'Ready',hasMore:false}]})})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
 expect(within(cardOf(kind)).getByRole('link').getAttribute('href')).toBe(link)
 expect(api.inboxReads()).toHaveLength(1);expect(api.inboxReads()[0].companyId).toBe(COMPANY)
 expect(api.queueReads()).toHaveLength(0)
})

it('opens dispatch inbox through the exact purpose capability and follows its owner-produced Work link',async()=>{
 const api=installFetch({granted:[CAPABILITY.logisticsDispatchNoteWorkDecision],inbox:()=>json(inbox({items:[dispatchItem],sources:[SOURCES[2]]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
 expect(within(cardOf(DISPATCH_KIND)).getByRole('link').getAttribute('href')).toBe(`/onaylarim/${DISPATCH_KIND}/${DISPATCH_ID}`)
 expect(api.inboxReads()).toHaveLength(1);expect(api.inboxReads()[0].companyId).toBe(COMPANY);expect(api.queueReads()).toHaveLength(0)
})
it.each([['logistics.dispatch-notes.approve'],[LOGISTICS_CAPABILITY.instructionsDetail]])('does not open dispatch Work inbox through native-only capability %s',async native=>{
 const api=installFetch({granted:[native],inbox:()=>json(inbox({items:[dispatchItem],sources:[SOURCES[2]]}))})
 await renderAt('/onaylarim/kuyruk');await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0);expect(screen.queryByTestId('work-inbox-list')).toBeNull()
})

const returnKind='logistics.customer-return.v1',returnPermission='logistics.customer-returns.decision',returnId='d1000000-0000-4000-8000-000000000005'
const returnLink=`/onaylarim/${returnKind}/${returnId}`
const returnItem={...dispatchItem,kind:returnKind,itemId:returnId,documentLabel:'SENTETIK iade',link:returnLink,awaitingPermission:returnPermission,duration:none('BusinessDays','Undefined'),ruleVersion:RV(returnKind),
 explanation:{rules:[{ruleCode:'logistics.customer-return-request',threshold:'2',actual:'1',deviation:null,unit:'kg'}],references:[{role:'loading-instruction',label:'SENTETIK talimat',recordId:PARTY_ID,link:`/lojistik/yukleme-talimatlari/${PARTY_ID}`}]}}
const returnSource={module:'logistics',kind:returnKind,awaitingPermission:returnPermission,durationClass:'BusinessDays',ruleVersion:RV(returnKind),state:'Ready',hasMore:false}
it('opens customer return inbox only through its Work purpose and preserves its native instruction reference',async()=>{
 const api=installFetch({granted:[CAPABILITY.logisticsCustomerReturnWorkDecision],inbox:()=>json(inbox({items:[returnItem],sources:[returnSource]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-list')
 expect(within(cardOf(returnKind)).getByRole('link',{name:T.openOwnerLabel('Müşteri iadesi kabul kararı','SENTETIK iade')}).getAttribute('href')).toBe(returnLink)
 await userEvent.setup().click(within(cardOf(returnKind)).getByRole('button',{name:T.explanationToggle}))
 expect(within(cardOf(returnKind)).getByRole('link',{name:'SENTETIK talimat'}).getAttribute('href')).toBe(`/lojistik/yukleme-talimatlari/${PARTY_ID}`)
 expect(api.inboxReads()).toHaveLength(1);expect(api.inboxReads()[0].companyId).toBe(COMPANY);expect(api.queueReads()).toHaveLength(0)
})
it.each(['logistics.customer-returns.decision','logistics.customer-returns.approve',LOGISTICS_CAPABILITY.instructionsDetail])('does not read the Work return inbox through native-only capability %s',async native=>{
 const api=installFetch({granted:[native],inbox:()=>json(inbox({items:[returnItem],sources:[returnSource]}))})
 await renderAt('/onaylarim/kuyruk');await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0);expect(screen.queryByTestId('work-inbox-list')).toBeNull()
})

it.each([{granted:['finance.manual-bank-payment.work-decision'],visible:true},{granted:[],visible:false},
 {granted:[FINANCE_CAPABILITY.manualBankPaymentsApprove],visible:false}])('uses the manual payment purpose capability for its owner-produced Work link %j',async({granted,visible})=>{
 const link=`/onaylarim/${PAYMENT_KIND}/${PAYMENT_ID}`
 const api=installFetch({granted,inbox:()=>json(inbox({items:[{...paymentItem,link}],sources:[src('finance',PAYMENT_KIND,'finance.manual-bank-payment.approve','BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk')
 if(visible){await waitFor(()=>expect(screen.getByTestId('work-inbox-item')).toBeTruthy());const card=cardOf(PAYMENT_KIND)
  expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
  expect(card.getAttribute('data-kind')).toBe(PAYMENT_KIND)
 }else{expect(screen.queryByTestId('work-inbox-item')).toBeNull();expect(api.inboxReads()).toHaveLength(0)}
})


it.each([{granted:['finance.bank-account-iban-change.work-decision'],visible:true},{granted:[],visible:false},
 {granted:[FINANCE_CAPABILITY.bankAccountsApprove],visible:false}])('uses only the standalone IBAN purpose capability for its safe inbox item %j',async({granted,visible})=>{
 const kind='finance.bank-account-iban-change.v1',permission='finance.bank-account.approve',link=`/onaylarim/${kind}/${PAYMENT_ID}`
 const item={...paymentItem,kind,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{rules:[{ruleCode:'finance.bank-account-iban-change-approval-required',threshold:null,actual:null,deviation:null,unit:null}],references:[{role:'bank-account',label:'SENTETIK banka hesabı',recordId:PAYMENT_ID,link:null}]}}
 const api=installFetch({granted,inbox:()=>json(inbox({items:[item],sources:[src('finance',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk')
 if(visible){await screen.findByTestId('work-inbox-item');expect(within(cardOf(kind)).getByRole('link').getAttribute('href')).toBe(link);expect(api.inboxReads()).toHaveLength(1)}
 else{await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull());expect(api.inboxReads()).toHaveLength(0)}
})

it.each([{granted:['price-lists.package-standard-version.work-decision'],visible:true},{granted:[],visible:false},
 {granted:['product.items.detail'],visible:false},{granted:['price-lists.publish'],visible:false}])('opens the package standard Work link only for its exact standalone approval capability %j',async({granted,visible})=>{
 const kind='product.package-standard-version.v1',permission='product.package-standards.approve',link=`/onaylarim/${kind}/${PAYMENT_ID}`
 const item={...paymentItem,module:'product',kind,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{rules:[{ruleCode:'product.package-standard-approval-required',threshold:null,actual:null,deviation:null,unit:null}],references:[{role:'product',label:'SENTETIK ürün',recordId:PARTY_ID,link:`/urun/${PARTY_ID}`}]}}
 const api=installFetch({granted,inbox:()=>json(inbox({items:[item],sources:[src('product',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk')
 if(visible){await screen.findByTestId('work-inbox-item');expect(within(cardOf(kind)).getAllByRole('link').map(anchor=>anchor.getAttribute('href'))).toContain(link)
  await userEvent.setup().click(within(cardOf(kind)).getByRole('button',{name:T.explanationToggle}))
  expect(within(cardOf(kind)).getByRole('link',{name:'SENTETIK ürün'}).getAttribute('href')).toBe(`/urun/${PARTY_ID}`)
 }else{expect(api.inboxReads()).toHaveLength(0);expect(screen.queryByTestId('work-inbox-item')).toBeNull()}
})

it('does not expose official import cards through the native general approval screen capability alone',async()=>{
 const api=installFetch({granted:[CAPABILITY.financeOfficialInvoiceImportApprove]})
 await renderAt('/onaylarim/kuyruk')
 await screen.findByTestId('work-inbox-no-authority')
 expect(screen.queryByTestId('work-inbox-list')).toBeNull();expect(api.inboxReads()).toEqual([]);expect(screen.queryByRole('link',{name:/Resmî fatura içe alma onayı/})).toBeNull()
})


it.each([{granted:['finance.official-sales-invoice.work-decision'],visible:true},{granted:[FINANCE_CAPABILITY.officialInvoicesApprove],visible:false}])('uses the exact official sales invoice purpose for the native owner link %j',async({granted,visible})=>{
 const kind='finance.official-sales-invoice.v1',link=`/onaylarim/${kind}/${LEGACY_ID}`
 const item={...limitItem,kind,itemId:LEGACY_ID,documentLabel:'SENTETIK RESMI',link,awaitingPermission:'finance.official-sales-invoices.approve',ruleVersion:RV(kind),explanation:{rules:[{ruleCode:'finance.official-sales-invoice-approval-required',threshold:null,actual:'123.45',deviation:null,unit:null}],references:[]}}
 const api=installFetch({granted,inbox:()=>json(inbox({items:[item],sources:[src('finance',kind,'finance.official-sales-invoices.approve','BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk')
 if(visible){await screen.findByTestId('work-inbox-item');expect(within(cardOf(kind)).getByRole('link',{name:T.openOwnerLabel('Resmî satış faturası onayı','SENTETIK RESMI')}).getAttribute('href')).toBe(link)}
 else{await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull());expect(api.inboxReads()).toHaveLength(0)}
})

it.each(['finance.manual-bank-payment-reversal.v1','finance.manual-receipt-reversal.v1'])('opens the reversal purpose and keeps its native original-record reference: %s',async kind=>{
 const payment=kind==='finance.manual-bank-payment-reversal.v1',permission=payment?'finance.manual-bank-payment.reverse.approve':'finance.manual-receipt.reverse.approve',link=`/onaylarim/${kind}/${LEGACY_ID}`,nativeLink=(payment?'/finans/odemeler/':'/finans/tahsilatlar/')+PAYMENT_ID
 const item={...limitItem,kind,itemId:LEGACY_ID,documentLabel:'SENTETIK reversal',link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{rules:[{ruleCode:payment?'finance.manual-bank-payment-reversal-approval-required':'finance.manual-receipt-reversal-approval-required',threshold:null,actual:'123.45',deviation:null,unit:null}],references:[{role:payment?'manual-bank-payment':'manual-receipt',label:'SENTETIK original record',recordId:PAYMENT_ID,link:nativeLink}]}}
 const api=installFetch({granted:[kind.replace('.v1','.work-decision')],inbox:()=>json(inbox({items:[item],sources:[src('finance',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind)
 expect(within(card).getByRole('link').getAttribute('href')).toBe(link);await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}))
 expect(within(card).getByRole('link',{name:'SENTETIK original record'}).getAttribute('href')).toBe(nativeLink);expect(api.inboxReads()).toHaveLength(1)
})
it.each(['finance.manual-bank-payment.reverse.approve','finance.manual-receipt.reverse.approve'])('does not grant Work inbox reads from native reversal-only control: %s',async native=>{
 const api=installFetch({granted:[native]});await renderAt('/onaylarim/kuyruk');await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull());expect(api.inboxReads()).toHaveLength(0)
})

it.each([{granted:['finance.expense-payment.work-decision'],visible:true},{granted:[],visible:false},{granted:[FINANCE_CAPABILITY.expensePaymentsApprove],visible:false}])('uses only expense Work purpose authority for the primary link %j',async({granted,visible})=>{
 const kind='finance.expense-payment.v1',permission='finance.expense-payment.approve',link=`/onaylarim/${kind}/${LEGACY_ID}`
 const item={...limitItem,kind,itemId:LEGACY_ID,documentLabel:'SENTETIK expense',link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{rules:[{ruleCode:'finance.expense-payment-approval-required',threshold:null,actual:'123.45',deviation:null,unit:null}],references:[{role:'bank-account',recordId:PAYMENT_ID,label:'SENTETIK expense bank',link:null},{role:'expense-item',recordId:PARTY_ID,label:'SENTETIK item',link:null},{role:'currency',recordId:PARTY_ID,label:'SENTETIK currency',link:null}]}}
 const api=installFetch({granted,inbox:()=>json(inbox({items:[item],sources:[src('finance',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk')
 if(visible){await screen.findByTestId('work-inbox-item');const card=cardOf(kind);expect(within(card).getByRole('link').getAttribute('href')).toBe(link);await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}));expect(within(card).getByText('SENTETIK expense bank')).toBeTruthy();expect(api.inboxReads()).toHaveLength(1)}
 else{await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull());expect(api.inboxReads()).toHaveLength(0)}
})


it.each(['finance.bank-credit-limit.v1','finance.opening-balance.v1','finance.opening-balance-reversal.v1'])('opens %s from its purpose card while retaining native related record identities',async kind=>{
 const capability=kind.replace('.v1','.work-decision'),permission=kind==='finance.bank-credit-limit.v1'?'finance.credits.approve':'finance.opening-balances.approve'
 const link=`/onaylarim/${kind}/${LEGACY_ID}`
 const item={...limitItem,kind,itemId:LEGACY_ID,documentLabel:'SENTETIK native Finance decision',link,awaitingPermission:permission,ruleVersion:RV(kind),
  explanation:{rules:[{ruleCode:kind==='finance.bank-credit-limit.v1'?'finance.bank-credit-limit-approval-required':kind==='finance.opening-balance.v1'?'finance.opening-balance-approval-required':'finance.opening-balance-reversal-approval-required',threshold:null,actual:'1250.5',deviation:null,unit:null}],
   references:[{role:kind==='finance.bank-credit-limit.v1'?'credit-account':'company-account',recordId:PAYMENT_ID,label:'SENTETIK native related record',link:null}]}}
 const api=installFetch({granted:[capability],inbox:()=>json(inbox({items:[item],sources:[src('finance',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind)
 expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
 await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}))
 expect(within(card).getByText('SENTETIK native related record')).toBeTruthy();expect(within(card).getAllByRole('link')).toHaveLength(1)
 expect(api.inboxReads()).toHaveLength(1)
})
it.each(['finance.bank-credit-limit.v1','finance.opening-balance.v1','finance.opening-balance-reversal.v1'])('does not open the decision for %s through only its native control capability',async kind=>{
 const permission=kind==='finance.bank-credit-limit.v1'?'finance.credits.approve':'finance.opening-balances.approve'
 const api=installFetch({granted:[kind==='finance.bank-credit-limit.v1'?FINANCE_CAPABILITY.creditsApprove:FINANCE_CAPABILITY.openingBalancesApprove],
  inbox:()=>json(inbox({items:[{...limitItem,kind,itemId:LEGACY_ID,link:`/onaylarim/${kind}/${LEGACY_ID}`,awaitingPermission:permission,ruleVersion:RV(kind)}],sources:[src('finance',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk')
 // Credit movement now has its own purpose too; native controls grant no Work inbox route.
 await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0)
 expect(vi.mocked(globalThis.fetch).mock.calls.some(([url])=>String(url).includes(`/work/decisions/${kind}/`))).toBe(false)
})


it.each([
 ['finance.credit-movement.v1','finance.credit-movement.work-decision','finance.credits.approve'],
 ['finance.cash-exchange-book-value.v1','finance.cash-exchange-book-value.work-decision','accounting.normal-journal.draft.approve'],
])('opens the exact %s purpose card and preserves native related-record references',async(kind,capability,permission)=>{
 const link=`/onaylarim/${kind}/${LEGACY_ID}`,book=kind==='finance.cash-exchange-book-value.v1'
 const item={...limitItem,kind,itemId:LEGACY_ID,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{
  rules:book?[{ruleCode:'finance.cash-exchange-source-book-value',threshold:null,actual:'3500',deviation:null,unit:null},
    {ruleCode:'finance.cash-exchange-target-functional-value',threshold:null,actual:'3300',deviation:null,unit:null}]
   :[{ruleCode:'finance.credit-movement-drawdown',threshold:null,actual:'95',deviation:null,unit:null}],
  references:[{role:book?'cash-transfer':'credit-account',recordId:PAYMENT_ID,label:'SENTETIK unchanged native record',link:null}]}}
 const api=installFetch({granted:[capability],inbox:()=>json(inbox({items:[item],sources:[src('finance',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind)
 expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
 await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}))
 expect(within(card).getByText('SENTETIK unchanged native record')).toBeTruthy();expect(within(card).getAllByRole('link')).toHaveLength(1);expect(api.inboxReads()).toHaveLength(1)
})
it.each([
 ['finance.credit-movement.v1',FINANCE_CAPABILITY.creditsApprove],
 ['finance.cash-exchange-book-value.v1',FINANCE_CAPABILITY.exchangeBookValuesApprove],
])('native control alone never fetches the standalone %s decision',async(kind,capability)=>{
 const api=installFetch({granted:[capability]})
 await renderAt(`/onaylarim/${kind}/${LEGACY_ID}`)
 await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0);expect(vi.mocked(globalThis.fetch).mock.calls.some(([url])=>String(url).includes(`/work/decisions/${kind}/`))).toBe(false)
})


it('opens the normal-journal standalone Work card with its exact capability and native source references',async()=>{
 const kind='accounting.normal-journal-draft.v1',capability='accounting.normal-journal-draft.work-decision',permission='accounting.normal-journal.draft.approve'
 const link=`/onaylarim/${kind}/${LEGACY_ID}`
 const item={...limitItem,module:'accounting',kind,itemId:LEGACY_ID,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{
  rules:[{ruleCode:'accounting.normal-journal-draft-approval-required',threshold:null,actual:null,deviation:null,unit:null}],
  references:[{role:'source-record',recordId:PAYMENT_ID,label:'SENTETIK unchanged source',link:null},{role:'currency',recordId:LIMIT_ID,label:'SENTETIK currency',link:null}]}}
 const api=installFetch({granted:[capability],inbox:()=>json(inbox({items:[item],sources:[src('accounting',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind)
 expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
 await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}))
 expect(within(card).getByText('SENTETIK unchanged source')).toBeTruthy();expect(within(card).getAllByRole('link')).toHaveLength(1);expect(api.inboxReads()).toHaveLength(1)
})
it.each(['accounting.normal-journal-drafts.approve','accounting.normal-journal-drafts.detail'])('does not read the standalone normal-journal decision with only legacy capability %s',async capability=>{
 const kind='accounting.normal-journal-draft.v1',api=installFetch({granted:[capability]})
 await renderAt(`/onaylarim/${kind}/${LEGACY_ID}`)
 await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0);expect(vi.mocked(globalThis.fetch).mock.calls.some(([url])=>String(url).includes(`/work/decisions/${kind}/`))).toBe(false)
})

it.each([
 ['accounting.period-opening.v1','accounting.period-opening.work-decision','accounting.periods.approve','accounting.period-opening-approval-required'],
 ['accounting.period-reopening.v1','accounting.period-reopening.work-decision','accounting.periods.reopen','accounting.period-reopening-requested'],
])('opens the paired %s Work card while preserving native period references',(async(kind,capability,permission,rule)=>{
 const link=`/onaylarim/${kind}/${LEGACY_ID}`,nativeLink='/muhasebe/donemler'
 const item={...limitItem,module:'accounting',kind,itemId:LEGACY_ID,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{
  rules:[{ruleCode:rule,threshold:null,actual:null,deviation:null,unit:null}],
  references:[{role:'period',recordId:PAYMENT_ID,label:'SENTETIK native period',link:nativeLink}]}}
 const api=installFetch({granted:[capability],inbox:()=>json(inbox({items:[item],sources:[src('accounting',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind)
 expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
 await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}))
 expect(within(card).getByText('SENTETIK native period')).toBeTruthy()
 expect(item.explanation.references[0]!.link).toBe(nativeLink);expect(api.inboxReads()).toHaveLength(1)
}))
it.each([
 ['accounting.period-opening.v1','accounting.periods.approve'],['accounting.period-opening.v1','accounting.periods.list'],
 ['accounting.period-reopening.v1','accounting.periods.reopen'],['accounting.period-reopening.v1','accounting.periods.list'],
])('does not read the standalone %s decision with only native %s',async(kind,capability)=>{
 const api=installFetch({granted:[capability]});await renderAt(`/onaylarim/${kind}/${LEGACY_ID}`)
 await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0);expect(vi.mocked(globalThis.fetch).mock.calls.some(([url])=>String(url).includes(`/work/decisions/${kind}/`))).toBe(false)
})

it('opens the journal reversal Work card while keeping its source journal and period references native',async()=>{
 const kind='accounting.journal-reversal.v1',capability='accounting.journal-reversal.work-decision',permission='accounting.journal.reverse.approve'
 const link=`/onaylarim/${kind}/${LEGACY_ID}`,sourceLink=`/muhasebe/fisler/${PAYMENT_ID}`
 const item={...limitItem,module:'accounting',kind,itemId:LEGACY_ID,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{
  rules:[{ruleCode:'accounting.journal-reversal-approval-required',threshold:null,actual:null,deviation:null,unit:null}],
  references:[{role:'journal',recordId:PAYMENT_ID,label:'SENTETIK asıl fiş',link:sourceLink},{role:'period',recordId:LIMIT_ID,label:'SENTETIK dönem',link:null}]}}
 const api=installFetch({granted:[capability],inbox:()=>json(inbox({items:[item],sources:[src('accounting',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind)
 expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
 await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}))
 expect(within(card).getByText('SENTETIK asıl fiş')).toBeTruthy();expect(within(card).getByText('SENTETIK dönem')).toBeTruthy()
 expect(item.explanation.references[0]!.link).toBe(sourceLink);expect(item.explanation.references[1]!.link).toBeNull();expect(api.inboxReads()).toHaveLength(1)
})
it.each(['accounting.journal-reversals.approve','accounting.journals.detail'])('does not read the standalone Work journal reversal using only native %s',async capability=>{
 const kind='accounting.journal-reversal.v1',api=installFetch({granted:[capability]})
 await renderAt(`/onaylarim/${kind}/${LEGACY_ID}`);await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
 expect(api.inboxReads()).toHaveLength(0);expect(vi.mocked(globalThis.fetch).mock.calls.some(([url])=>String(url).includes(`/work/decisions/${kind}/`))).toBe(false)
})


it('opens the access grant purpose card while retaining native target-user and role references',async()=>{
 const kind='identity.access-grant-request.v1',capability='identity.access-grant-request.work-decision',permission='identity.access.approve',link=`/onaylarim/${kind}/${LEGACY_ID}`
 const targetLink=`/ayarlar/kullanicilar-ve-yetkiler?kullanici=${PAYMENT_ID}`,roleLink=`/ayarlar/kullanicilar-ve-yetkiler/roller/${LIMIT_ID}`
 const item={...limitItem,module:'identity',kind,itemId:LEGACY_ID,link,awaitingPermission:permission,ruleVersion:RV(kind),explanation:{rules:[{ruleCode:'identity.access-grant-approval-required',threshold:null,actual:null,deviation:null,unit:null}],
  references:[{role:'target-user',recordId:PAYMENT_ID,label:'SENTETIK hedef',link:targetLink},{role:'role',recordId:LIMIT_ID,label:'SENTETIK rol',link:roleLink}]}}
 const api=installFetch({granted:[capability],inbox:()=>json(inbox({items:[item],sources:[src('identity',kind,permission,'BusinessDays')]}))})
 await renderAt('/onaylarim/kuyruk');await screen.findByTestId('work-inbox-item');const card=cardOf(kind);expect(within(card).getByRole('link').getAttribute('href')).toBe(link)
 await userEvent.setup().click(within(card).getByRole('button',{name:T.explanationToggle}));expect(within(card).getByText('SENTETIK hedef')).toBeTruthy();expect(within(card).getByText('SENTETIK rol')).toBeTruthy()
 expect(item.explanation.references[0]!.link).toBe(targetLink);expect(item.explanation.references[1]!.link).toBe(roleLink);expect(api.inboxReads()).toHaveLength(1)
})
it.each(['identity.access.approve','identity.assignments.list','identity.roles.detail'])('does not read the access grant purpose with native capability alone %s',async capability=>{
 const kind='identity.access-grant-request.v1',api=installFetch({granted:[capability]});await renderAt(`/onaylarim/${kind}/${LEGACY_ID}`)
 await waitFor(()=>expect(document.querySelector('[data-state="not-found"]')).not.toBeNull());expect(api.inboxReads()).toHaveLength(0);expect(vi.mocked(globalThis.fetch).mock.calls.some(([url])=>String(url).includes(`/work/decisions/${kind}/`))).toBe(false)
})

it.each([
  { granted: ['accounting.normal-journal-drafts.approve'], visible: true },
  { granted: ['accounting.fiscal-classifications.manage'], visible: false },
])('follows native fiscal-correction approval only with the existing owner approve capability %j', async ({ granted, visible }) => {
  const kind = 'accounting.fiscal-correction.v1', permission = 'accounting.normal-journal.draft.approve'
  const link = `/muhasebe/mali-duzeltme-onay?duzeltme=${LIMIT_ID}`
  const item = { ...limitItem, module: 'accounting', kind, link, documentLabel: 'SENTETIK DÜZELTME', awaitingPermission: permission,
    duration: none('BusinessDays', 'Undefined'), ruleVersion: RV(kind),
    explanation: { rules: [{ ruleCode: 'accounting.fiscal-correction-maker-checker', threshold: null, actual: null, deviation: null, unit: null }],
      references: [{ role: 'journal', label: 'SENTETIK FİŞ', recordId: PARTY_ID, link: null }] } }
  const api = installFetch({ granted, inbox: () => json(inbox({ items: [item], sources: [src('accounting', kind, permission, 'BusinessDays')] })) })
  await renderAt('/onaylarim/kuyruk')
  if (visible) {
    await screen.findByTestId('work-inbox-item')
    const card = cardOf(kind)
    expect(within(card).getByRole('link', { name: T.openOwnerLabel('Kesin fiş mali kullanım düzeltmesi', 'SENTETIK DÜZELTME') }).getAttribute('href')).toBe(link)
    expect(within(card).queryByRole('button', { name: /^(Onayla|Reddet)$/ })).toBeNull()
  } else {
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(api.inboxReads()).toHaveLength(0)
  }
})
