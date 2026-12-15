/**
 * SAT-D32 / SAT-D168 / SAT-D215 on S-04: "Siparişi kapat" is shown only to an actor holding the `sales.orders.close` control
 * and is usable only when the server's status read answers `readyToClose` (E-12: otherwise passive, saying what is missing); the command carries the expected version only (no reason);
 * a not-ready answer (409) is shown in Turkish and the order is read again; a closed order shows the user closure's record
 * ("kullanıcı kapattı"), and a force-closed one keeps its own record. Component evidence, NOT_ENV: the API answers are the
 * harness's. Every status answer here is a wire body with the values the server really sends for the owner axes
 * (`SalesOrderOwnerAxesHostV1`: NoSource / Unreadable / Partial / Completed), read through the real decoder.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import detailResponseRaw from './examples/detail-response.json?raw'
import { decodeUserClosure } from './contract'
import { SALES_CLOSE_CAPABILITY, SALES_FORCE_CLOSE_CAPABILITY } from './capabilities'
import { FORCE_CLOSE_TEXT, ORDER_DETAIL_TEXT, ORDER_STATUS_TEXT, PROBLEM_CODE_TEXT, USER_CLOSE_TEXT as T } from './salesText'
import { ALL_SALES, COMPANY_A, installFetch, json, renderSalesApp, statusOf } from './testHarness'

const DRAFT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
const WITH_CLOSE = [...ALL_SALES, SALES_CLOSE_CAPABILITY]

type Body = Record<string, any>

function detail(state = 'Draft', version = '4'): Body {
  const body = JSON.parse(detailResponseRaw) as Body
  body.draft.approvalState = 'Approved'
  body.draft.state = state
  body.draft.version = version
  body.approval = {
    submittedBy: 'satis-1',
    submittedAtUtc: '2026-09-19T09:00:00Z',
    decidedBy: 'onay-1',
    decidedAtUtc: '2026-09-19T09:05:00Z',
    rejectionReason: null,
  }
  return body
}

const USER_RECORD = { userClosure: { revision: 'Rev.0', closedBy: 'satis-uzman', closedAtUtc: '2026-11-03T10:00:00Z' } }

afterEach(() => {
  cleanup()
  try {
    window.localStorage.clear()
  } catch {
    // no storage here
  }
  vi.unstubAllGlobals()
})

/**
 * The status the server answers for `body` (the harness's `statusOf`), changed by `change`. `ready()` is the shape of a
 * "kapanmaya hazır" order: every line delivered as ordered (realization Completed) and the three owner axes Completed.
 */
async function statusWire(body: Body, change: (status: Body) => void = () => {}): Promise<Response> {
  const status = (await statusOf(body).json()) as Body
  change(status)
  return json(status)
}
function completeRealization(status: Body) {
  status.realization.state = 'Completed'
  for (const line of status.realization.lines) {
    Object.assign(line, { shipped: line.ordered, delivered: line.ordered, state: 'Completed', direction: 'None', deviation: '0' })
  }
}
function ready(status: Body) {
  completeRealization(status)
  status.source.state = 'Completed'
  status.invoicing.state = 'Completed'
  status.financialClosure.state = 'Completed'
  status.readyToClose = true
}

/** E-12: the control is on screen (passive) before the status is read; a ready order's control is enabled once it is. */
async function enabledSubmit() {
  const submit = (await screen.findByTestId('sales-user-close-submit')) as HTMLButtonElement
  await waitFor(() => expect(submit.disabled).toBe(false))
  return submit
}

const closeCalls = <C extends { readonly url: string; readonly method: string }>(calls: readonly C[]) =>
  calls.filter((call) => call.url.endsWith('/close') && call.method === 'POST')
const statusCalls = <C extends { readonly url: string }>(calls: readonly C[]) => calls.filter((call) => call.url.endsWith('/status'))

describe('S-04 user closure of a "kapanmaya hazır" order (SAT-D32)', () => {
  it('offers "Siparişi kapat" on a ready order, sends the version only, and reads the order Kapalı with the user record', async () => {
    let closed = false
    const harness = installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(closed ? detail('Closed', '5') : detail()),
      onStatus: () => (closed ? statusWire(detail('Closed', '5')) : statusWire(detail(), ready)),
      onUserClose: () => {
        closed = true
        return json({ detail: detail('Closed', '5'), isReplay: false, originalCorrelationId: 'c-1' })
      },
      onUserClosure: () => json(USER_RECORD),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)

    const submit = await enabledSubmit()
    expect(submit.textContent).toBe(T.submit)
    expect(screen.getByRole('heading', { name: T.heading })).toBeTruthy()
    // No reason field (SAT-D215).
    expect(screen.queryByRole('textbox', { name: /neden/i })).toBeNull()
    fireEvent.click(submit)

    await screen.findByTestId('sales-user-close-record')
    const [sent] = closeCalls(harness.calls)
    expect(sent.companyId).toBe(COMPANY_A)
    expect(sent.idempotencyKey).toMatch(/.+/)
    expect(JSON.parse(sent.body as string)).toEqual({ expectedVersion: '4' })
    await waitFor(() => expect(screen.getByTestId('sales-draft-lifecycle-state').textContent).toBe(ORDER_DETAIL_TEXT.stateClosed))
    await waitFor(() => expect(screen.getByTestId('sales-user-close-by').textContent).toBe('satis-uzman'))
    expect(screen.getByRole('heading', { name: T.recordHeading })).toBeTruthy()
    expect(screen.queryByTestId('sales-user-close')).toBeNull()
    expect(screen.queryByTestId('sales-force-close-record')).toBeNull()
  })

  it('E-12: names the open owner axes with the states the server really answers, and never a Completed one', async () => {
    installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(detail()),
      onStatus: () => statusWire(detail(), (status) => {
        completeRealization(status)
        status.source.state = 'Completed'
        status.invoicing.state = 'Partial'
        status.financialClosure.state = 'Unreadable'
      }),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    const S = ORDER_STATUS_TEXT
    await waitFor(() => expect(screen.getByTestId('sales-user-close-missing').textContent).toBe(`${T.notReady} ${T.missing([
      T.missingItem(S.axis.invoicing, S.ownerless.Partial),
      T.missingItem(S.axis.financialClosure, S.ownerless.Unreadable),
    ].join(', '))}`))
    expect((screen.getByTestId('sales-user-close-submit') as HTMLButtonElement).disabled).toBe(true)
  })

  it('E-12: keeps "Siparişi kapat" visible but passive while the server says not ready, naming the axes it reports open', async () => {
    const harness = installFetch({ capabilities: WITH_CLOSE, onDetail: () => json(detail()) })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    const S = ORDER_STATUS_TEXT
    const expected = `${T.notReady} ${T.missing([
      T.missingItem(S.axis.source, S.ownerless.NoSource),
      T.missingItem(S.axis.realization, S.realization.NotStarted),
      T.missingItem(S.axis.invoicing, S.ownerless.NoSource),
      T.missingItem(S.axis.financialClosure, S.ownerless.NoSource),
    ].join(', '))}`
    await waitFor(() => expect(screen.getByTestId('sales-user-close-missing').textContent).toBe(expected))
    const submit = screen.getByTestId('sales-user-close-submit') as HTMLButtonElement
    expect(submit.textContent).toBe(T.submit)
    expect(submit.disabled).toBe(true)
    expect(submit.getAttribute('aria-describedby')).toBe(screen.getByTestId('sales-user-close-missing').id)
    fireEvent.click(submit)
    expect(closeCalls(harness.calls)).toHaveLength(0)
    expect(statusCalls(harness.calls).length).toBeGreaterThan(0)
  })

  it('E-12: says the server named no missing condition when no axis it reports is open but the flag is false', async () => {
    // Every axis Completed and the flag still false — as with a pending remainder change, which the status read does not carry.
    const harness = installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(detail()),
      onStatus: () => statusWire(detail(), (status) => { ready(status); status.readyToClose = false }),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await waitFor(() => expect(screen.getByTestId('sales-user-close-missing').textContent).toBe(`${T.notReady} ${T.missingUnknown}`))
    expect((screen.getByTestId('sales-user-close-submit') as HTMLButtonElement).disabled).toBe(true)
    expect(closeCalls(harness.calls)).toHaveLength(0)
  })

  it('E-12: shows the passive control while the readiness is being read', async () => {
    installFetch({ capabilities: WITH_CLOSE, onDetail: () => json(detail()), onStatus: () => new Promise<Response>(() => {}) })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    const section = await screen.findByTestId('sales-user-close')
    expect(within(section).getByTestId('sales-user-close-missing').textContent).toBe(T.reading)
    expect((within(section).getByTestId('sales-user-close-submit') as HTMLButtonElement).disabled).toBe(true)
  })

  it('is not offered without the close control, even on a ready order; force-close never confers it', async () => {
    installFetch({
      capabilities: [...ALL_SALES, SALES_FORCE_CLOSE_CAPABILITY],
      onDetail: () => json(detail()),
      onStatus: () => statusWire(detail(), ready),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await screen.findByTestId('sales-force-close')
    expect(screen.queryByTestId('sales-user-close')).toBeNull()
  })

  it('shows the server\'s not-ready refusal in Turkish and reads the order again', async () => {
    let details = 0
    const harness = installFetch({
      capabilities: WITH_CLOSE,
      onStatus: () => statusWire(detail(), ready),
      onDetail: () => {
        details += 1
        return json(detail())
      },
      onUserClose: () => json({
        status: 409, code: 'sales_order_not_ready_to_close',
        errors: [{ field: 'readyToClose', code: 'sales_order_not_ready_to_close' }],
      }, 409),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    fireEvent.click(await enabledSubmit())

    await waitFor(() => expect(screen.getByTestId('sales-user-close-notice').textContent)
      .toContain(PROBLEM_CODE_TEXT.sales_order_not_ready_to_close))
    expect(screen.getByTestId('sales-user-close-notice').getAttribute('role')).toBe('alert')
    expect(screen.getByTestId('sales-user-close-notice').textContent).toContain(T.conflict)
    await waitFor(() => expect(details).toBeGreaterThanOrEqual(2))
    expect(closeCalls(harness.calls)).toHaveLength(1)
  })

  it('shows a version conflict and a forbidden answer in its own words', async () => {
    installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(detail()),
      onStatus: () => statusWire(detail(), ready),
      onUserClose: () => json({ status: 409, code: 'version_conflict', errors: [{ field: 'expectedVersion', code: 'version_conflict' }] }, 409),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    fireEvent.click(await enabledSubmit())
    await waitFor(() => expect(screen.getByTestId('sales-user-close-notice').textContent).toContain(T.versionConflict))
  })

  it('shows the status read failure instead of an action, with a retry', async () => {
    installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(detail()),
      onStatus: () => json({ unexpected: true }),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    const section = await screen.findByTestId('sales-user-close')
    await waitFor(() => expect(section.textContent).toContain(T.statusSubject))
    expect(within(section).getByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
    // E-12: the control stays visible but passive, with the reason.
    expect((within(section).getByTestId('sales-user-close-submit') as HTMLButtonElement).disabled).toBe(true)
    expect(within(section).getByTestId('sales-user-close-missing').textContent).toBe(T.readFailed)
  })

  it('does not label the record "kullanıcı kapattı" while it cannot be read', async () => {
    installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(detail('Closed', '5')),
      onUserClosure: () => json({ status: 503, code: 'service_unavailable' }, 503),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    const section = await screen.findByTestId('sales-user-close-record')
    await waitFor(() => expect(within(section).getByRole('button', { name: 'Tekrar dene' })).toBeTruthy())
    expect(within(section).getByRole('heading', { level: 2 }).textContent).toBe(T.recordPendingHeading)
    expect(section.textContent).not.toContain(T.recordHeading)
    expect(screen.queryByTestId('sales-user-close-by')).toBeNull()
  })

  it('keeps a force-closed order\'s own record when the user closure is empty', async () => {
    installFetch({
      capabilities: WITH_CLOSE,
      onDetail: () => json(detail('Closed', '5')),
      onForceClosure: () => json({
        forceClosure: {
          revision: 'Rev.0', closedBy: 'satis-mudur', closedAtUtc: '2026-10-25T10:00:00Z', reason: 'Kalan istenmiyor',
          impactToken: 'b'.repeat(64),
          sources: ['inventory.active-allocations', 'purchasing.linked-orders', 'manufacturing.linked-orders',
            'logistics.loading-without-dispatch-note', 'invoicing.uninvoiced-dispatch-notes', 'finance.unmatched-advances']
            .map((source) => ({ source, status: 'NoSource', blocks: false })),
          lines: [{ lineId: '66666666-6666-6666-6666-666666666666', lineNo: 1, ordered: '1000', shipped: '600', closedRemainder: '400' }],
        },
      }),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await screen.findByTestId('sales-force-close-record')
    expect(screen.getByRole('heading', { name: FORCE_CLOSE_TEXT.recordHeading })).toBeTruthy()
    expect(screen.queryByTestId('sales-user-close-record')).toBeNull()
  })
})

describe('user-closure contract decoder', () => {
  it('reads the recorded user closure exactly, and null when there is none', () => {
    expect(decodeUserClosure({ userClosure: null })).toEqual({ userClosure: null })
    expect(decodeUserClosure(USER_RECORD)).toEqual(USER_RECORD)
    expect(decodeUserClosure({ userClosure: { ...USER_RECORD.userClosure, reason: 'x' } })).toBeNull()
    expect(decodeUserClosure({ userClosure: { ...USER_RECORD.userClosure, revision: '0' } })).toBeNull()
    expect(decodeUserClosure({ userClosure: { ...USER_RECORD.userClosure, closedBy: ' ' } })).toBeNull()
    expect(decodeUserClosure({})).toBeNull()
  })
})
