/**
 * SAT-D538 (Soru 12) on S-04: "Peşine çevir" is offered only to whoever may edit the order (the header-edit control,
 * `sales.orders.header.write`) on an approved order, a reader sees the record alone; the reason is required (a blank one is never sent); the command carries the expected version and the reason;
 * the server's "araç yolda" 409 is shown in Turkish and the order is read again; a converted order shows its record and offers
 * no command (no way back). Component evidence, NOT_ENV: the API answers are the harness's, the cash-conversion routes are
 * answered by a wrapper in front of it and read through the real decoder.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import detailResponseRaw from './examples/detail-response.json?raw'
import { decodeCashConversion } from './contract'
import { SALES_HEADER_WRITE_CAPABILITY } from './capabilities'
import { CASH_CONVERSION_TEXT as T, PROBLEM_CODE_TEXT } from './salesText'
import { ALL_SALES, COMPANY_A, installFetch, json, renderSalesApp } from './testHarness'

const DRAFT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
const WITH_CASH = [...ALL_SALES, SALES_HEADER_WRITE_CAPABILITY]

type Body = Record<string, any>

function detail(version = '4'): Body {
  const body = JSON.parse(detailResponseRaw) as Body
  body.draft.approvalState = 'Approved'
  body.draft.state = 'Draft'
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

const RECORD = {
  cashConversion: { revision: 'Rev.0', convertedBy: 'satis-uzman', convertedAtUtc: '2026-12-23T10:00:00Z', reason: 'Ödeme gecikti' },
}

type Call = { readonly url: string; readonly method: string; readonly body: string | null; readonly key: string | null; readonly company: string | null }

/** The harness, with the two cash-conversion routes answered in front of it. */
function install(onPost: (call: Call) => Response, converted: () => boolean, details?: () => void,
  capabilities: readonly string[] = WITH_CASH, shape?: (body: Body) => void) {
  const harness = installFetch({
    capabilities,
    onDetail: () => {
      details?.()
      const body = detail(converted() ? '5' : '4')
      shape?.(body)
      return json(body)
    },
  })
  const inner = globalThis.fetch
  const posts: Call[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input.toString()
    if (url.endsWith('/cash-conversion')) {
      const headers = (init?.headers ?? {}) as Record<string, string>
      const call: Call = {
        url, method: (init?.method ?? 'GET').toUpperCase(), body: typeof init?.body === 'string' ? init.body : null,
        key: headers['Idempotency-Key'] ?? null, company: headers['X-Company-Id'] ?? null,
      }
      if (call.method === 'POST') {
        posts.push(call)
        return onPost(call)
      }
      return json(converted() ? RECORD : { cashConversion: null })
    }
    return inner(input, init)
  })
  return { harness, posts }
}

afterEach(() => {
  cleanup()
  try {
    window.localStorage.clear()
  } catch {
    // no storage here
  }
  vi.unstubAllGlobals()
})

describe('S-04 conversion of an approved credit order to cash (SAT-D538)', () => {
  it('refuses a blank reason on screen, sends the version and the reason, and shows the record with no way back', async () => {
    let converted = false
    const { posts } = install(() => {
      converted = true
      return json({ detail: detail('5'), isReplay: false, originalCorrelationId: 'c-1' })
    }, () => converted)
    renderSalesApp(`/satis/siparisler/${DRAFT}`)

    const submit = (await screen.findByTestId('sales-cash-conversion-submit')) as HTMLButtonElement
    expect(screen.getByRole('heading', { name: T.heading })).toBeTruthy()
    fireEvent.click(submit)
    expect((await screen.findByRole('alert')).textContent).toBe(T.reasonRequired)
    expect(posts).toHaveLength(0)

    fireEvent.change(screen.getByLabelText(T.reasonLabel), { target: { value: 'Ödeme gecikti' } })
    fireEvent.click(submit)

    await screen.findByTestId('sales-cash-conversion-record')
    const [sent] = posts
    expect(sent.company).toBe(COMPANY_A)
    expect(sent.key).toMatch(/.+/)
    expect(JSON.parse(sent.body as string)).toEqual({ expectedVersion: '4', reason: 'Ödeme gecikti' })
    await waitFor(() => expect(screen.getByTestId('sales-cash-conversion-by').textContent).toBe('satis-uzman'))
    expect(screen.getByTestId('sales-cash-conversion-reason-text').textContent).toBe('Ödeme gecikti')
    expect(screen.queryByTestId('sales-cash-conversion-submit')).toBeNull()
  })

  it('shows the server\'s "araç yolda" 409 in Turkish, converts nothing and reads the order again', async () => {
    let details = 0
    const { posts } = install(() => json({
      status: 409, code: 'sales_cash_conversion_vehicle_in_transit',
      errors: [{ field: 'vehicle', code: 'sales_cash_conversion_vehicle_in_transit' }],
    }, 409), () => false, () => { details += 1 })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)

    fireEvent.change(await screen.findByLabelText(T.reasonLabel), { target: { value: 'neden' } })
    fireEvent.click(screen.getByTestId('sales-cash-conversion-submit'))

    await waitFor(() => expect(screen.getByTestId('sales-cash-conversion-notice').textContent)
      .toContain(PROBLEM_CODE_TEXT.sales_cash_conversion_vehicle_in_transit))
    expect(screen.getByTestId('sales-cash-conversion-notice').getAttribute('role')).toBe('alert')
    expect(screen.getByTestId('sales-cash-conversion-notice').textContent).toContain(T.conflict)
    await waitFor(() => expect(details).toBeGreaterThanOrEqual(2))
    expect(posts).toHaveLength(1)
    expect(screen.queryByTestId('sales-cash-conversion-record')).toBeNull()
  })

  it('a converted order shows its record to a reader and offers no command; a reader of an unconverted order sees nothing', async () => {
    install(() => { throw new Error('no command expected') }, () => true, undefined, ALL_SALES)
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await screen.findByTestId('sales-cash-conversion-record')
    expect(screen.getByRole('heading', { name: T.recordHeading })).toBeTruthy()
    expect(screen.queryByTestId('sales-cash-conversion-submit')).toBeNull()
    cleanup()
    vi.unstubAllGlobals()

    const { posts } = install(() => { throw new Error('no command expected') }, () => false, undefined, ALL_SALES)
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await screen.findByTestId('sales-draft-lifecycle-state')
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByTestId('sales-cash-conversion')).toBeNull()
    expect(screen.queryByTestId('sales-cash-conversion-submit')).toBeNull()
    expect(posts).toHaveLength(0)
  })

  it('inceleme: a converted order that is closed still shows its record, even to the editor, and offers no command', async () => {
    const { posts } = install(() => { throw new Error('no command expected') }, () => true, undefined, WITH_CASH,
      (body) => { body.draft.state = 'Closed' })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    expect(await screen.findByTestId('sales-cash-conversion-record')).toBeTruthy()
    expect(screen.queryByTestId('sales-cash-conversion-submit')).toBeNull()
    cleanup()
    vi.unstubAllGlobals()

    // Not converted and closed: the editor is offered nothing (the command is for a live approved order only).
    install(() => { throw new Error('no command expected') }, () => false, undefined, WITH_CASH,
      (body) => { body.draft.state = 'Closed' })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await screen.findByTestId('sales-draft-lifecycle-state')
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByTestId('sales-cash-conversion-submit')).toBeNull()
    expect(posts).toHaveLength(0)
  })

  it('SAT-D550: an order whose later change was rejected is offered the command; a rejected order never approved is not', async () => {
    install(() => { throw new Error('no command expected') }, () => false, undefined, WITH_CASH,
      (body) => { body.draft.approvalState = 'Rejected'; body.draft.revision = 'Rev.1' })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    expect(await screen.findByTestId('sales-cash-conversion-submit')).toBeTruthy()
    cleanup()
    vi.unstubAllGlobals()

    install(() => { throw new Error('no command expected') }, () => false, undefined, WITH_CASH,
      (body) => { body.draft.approvalState = 'Rejected'; body.draft.revision = 'Rev.0' })
    renderSalesApp(`/satis/siparisler/${DRAFT}`)
    await screen.findByTestId('sales-draft-lifecycle-state')
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByTestId('sales-cash-conversion-submit')).toBeNull()
  })

  it('the decoder reads the record exactly and refuses a blank reason or an extra key', () => {
    expect(decodeCashConversion(RECORD)).toEqual(RECORD)
    expect(decodeCashConversion({ cashConversion: null })).toEqual({ cashConversion: null })
    expect(decodeCashConversion({ cashConversion: { ...RECORD.cashConversion, reason: ' ' } })).toBeNull()
    expect(decodeCashConversion({ cashConversion: { ...RECORD.cashConversion, extra: 1 } })).toBeNull()
    expect(decodeCashConversion({ cashConversion: null, extra: 1 })).toBeNull()
  })
})
