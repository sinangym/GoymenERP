/**
 * KT-16 / YOL-D153 on S-10: an approved return Finance refused for good is closed by the return approver with a required reason;
 * the screen shows Finance's reading and the physical arrival ("Bilinmiyor" while unbound), offers the command only on a
 * permanent refusal, and a closed return shows its record ("Finans reddetti, kapatıldı"). Component evidence, NOT_ENV.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { SALES_CAPABILITY, SALES_CUSTOMER_RETURN_APPROVE_CAPABILITY } from './capabilities'
import { decodeCustomerReturnFinanceClosure } from './customerReturnContract'
import { CUSTOMER_RETURN_FINANCE_CLOSURE_TEXT as T } from './customerReturnText'
import { RETURN_ID, returnView } from './customerReturnTestData'
import { COMPANY_A, installPoolFetch, json, type PoolCall } from './poolFixtures'
import { renderPool } from './poolTestHarness'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const DETAIL_URL = `/api/v1/sales/customer-returns/${RETURN_ID}`
const CLOSURE_URL = `${DETAIL_URL}/finance-refusal-closure`
const APPROVER_CAPS = [SALES_CAPABILITY.customerReturnsList, SALES_CAPABILITY.customerReturnsDetail, SALES_CUSTOMER_RETURN_APPROVE_CAPABILITY]
const READER_CAPS = [SALES_CAPABILITY.customerReturnsList, SALES_CAPABILITY.customerReturnsDetail]

const reading = (financeReading: string, closed = false) => ({
  customerReturnId: RETURN_ID,
  state: closed ? 'FinanceRefusedClosed' : 'Approved',
  version: closed ? '4' : '3',
  closure: closed
    ? { closedBy: 'SENTETIK-finans-kapatan', closedAtUtc: '2026-12-23T10:00:00Z', reason: 'Finans orijinal faturayı iptal etti',
        financeRefusalId: 'f1f1f1f1-f1f1-4f1f-8f1f-f1f1f1f1f1f1', financeRefusalCode: 'finance_original_invoice_cancelled' }
    : null,
  financeReading,
  financeRefusalCode: financeReading.startsWith('Refused') ? 'finance_original_invoice_cancelled' : null,
  physicalReceipt: 'Unknown',
})

function serve(closed: () => boolean, financeReading: string, onPost: (call: PoolCall) => Response, capabilities: readonly string[]) {
  return installPoolFetch((call) => {
    if (call.method === 'GET' && call.url === DETAIL_URL) return json(returnView(closed() ? 'FinanceRefusedClosed' : 'Approved'))
    if (call.method === 'GET' && call.url === CLOSURE_URL) return json(reading(closed() ? 'RefusedPermanent' : financeReading, closed()))
    if (call.method === 'POST' && call.url === CLOSURE_URL) return onPost(call)
    if (call.method === 'GET' && call.url.endsWith('/installments')) return json({}, 404)
    throw new Error(`unexpected ${call.method} ${call.url}`)
  }, capabilities)
}

describe('KT-16 Finance refusal closure of a customer return', () => {
  it('needs a reason, sends the version and the reason, then shows the record "Finans reddetti, kapatıldı"', async () => {
    const user = userEvent.setup()
    let closed = false
    const fetch = serve(() => closed, 'RefusedPermanent', () => {
      closed = true
      return json(returnView('FinanceRefusedClosed'))
    }, APPROVER_CAPS)
    renderPool(`/satis/iadeler/${RETURN_ID}`)

    expect((await screen.findByTestId('customer-return-physical-receipt')).textContent).toBe(T.receipt.Unknown)
    expect(screen.getByTestId('customer-return-finance-reading').textContent).toBe(T.reading.RefusedPermanent)
    await user.click(screen.getByTestId('customer-return-finance-closure-submit'))
    expect((await screen.findByText(T.reasonRequired)).getAttribute('role')).toBe('alert')
    expect(fetch.posts()).toHaveLength(0)

    await user.type(screen.getByLabelText(T.reasonLabel), '  Finans orijinal faturayı iptal etti ')
    await user.click(screen.getByTestId('customer-return-finance-closure-submit'))

    await waitFor(() => expect(screen.getByTestId('customer-return-finance-closed-by').textContent).toBe('SENTETIK-finans-kapatan'))
    const [post] = fetch.posts()
    expect(post.url).toBe(CLOSURE_URL)
    expect(post.body).toEqual({ expectedVersion: '3', reason: 'Finans orijinal faturayı iptal etti' })
    expect(post.companyId).toBe(COMPANY_A)
    expect(screen.getByRole('heading', { name: T.recordHeading })).toBeTruthy()
    expect(screen.queryByTestId('customer-return-finance-closure-submit')).toBeNull()
  })

  it('offers no command on a temporary refusal or to a reader, and still shows the reading', async () => {
    serve(() => false, 'RefusedTemporary', () => { throw new Error('no command') }, APPROVER_CAPS)
    renderPool(`/satis/iadeler/${RETURN_ID}`)
    expect((await screen.findByTestId('customer-return-finance-reading')).textContent).toBe(T.reading.RefusedTemporary)
    expect(screen.queryByTestId('customer-return-finance-closure-submit')).toBeNull()
    cleanup()
    vi.unstubAllGlobals()

    serve(() => false, 'RefusedPermanent', () => { throw new Error('no command') }, READER_CAPS)
    renderPool(`/satis/iadeler/${RETURN_ID}`)
    expect((await screen.findByTestId('customer-return-finance-reading')).textContent).toBe(T.reading.RefusedPermanent)
    expect(screen.queryByTestId('customer-return-finance-closure-submit')).toBeNull()
  })

  it('reads the closure view exactly', () => {
    expect(decodeCustomerReturnFinanceClosure(reading('RefusedPermanent', true), RETURN_ID)?.closure?.reason)
      .toBe('Finans orijinal faturayı iptal etti')
    expect(decodeCustomerReturnFinanceClosure({ ...reading('RefusedPermanent'), extra: 1 }, RETURN_ID)).toBeNull()
    expect(decodeCustomerReturnFinanceClosure({ ...reading('RefusedPermanent'), physicalReceipt: 'Maybe' }, RETURN_ID)).toBeNull()
    // A closure only in the closed state, and the closed state only with its closure.
    expect(decodeCustomerReturnFinanceClosure({ ...reading('RefusedPermanent', true), closure: null }, RETURN_ID)).toBeNull()
    expect(decodeCustomerReturnFinanceClosure(reading('RefusedPermanent'), 'other-id')).toBeNull()
  })
})
