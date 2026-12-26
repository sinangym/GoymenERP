// @vitest-environment jsdom
// SENTETIK / NOT_ENV: S10 inceleme (2) — the reserved refund requests beside a customer refund, over a mocked read.
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { fetchPartyUnrecordedPayments } from '../cari/partyIbanApi'
import { addAmountTexts } from './decimalText'
import { MANUAL_BANK_PAYMENT_RESERVED_TEXT as T } from './manualBankPaymentText'
import type { ManualBankPaymentView } from './manualBankPaymentContract'
import { ReservedRefundsPanel } from './ReservedRefundsPanel'

vi.mock('../cari/partyIbanApi', () => ({ fetchPartyUnrecordedPayments: vi.fn() }))

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const party = '11111111-1111-4111-8111-111111111111'
const account = '55555555-5555-4555-8555-555555555555'
const currency = '66666666-6666-4666-8666-666666666666'

function payment(id: string, amount: string, overrides: Partial<ManualBankPaymentView['preparation']> = {},
  preparedBy = 'SENTETIK-hazirlayan'): ManualBankPaymentView {
  return {
    id, companyId: company, status: 'Draft', linkedDocument: null, preparedBy, preparedAtUtc: '2026-12-23T08:00:00+00:00',
    approvedBy: null, approvedAtUtc: null, recordedBy: null, recordedAtUtc: null, bankResultConfirmed: false, version: '1',
    preparation: { partyId: party, companyAccountId: account, treasuryAccountId: '77777777-7777-4777-8777-777777777777',
      money: { amount, currencyId: currency }, profile: { id: 'SENTETIK', version: '1' }, occurredOn: '2026-12-23',
      valueOn: null, bankReference: null, description: null, purpose: 'CustomerAdvanceRefund', ...overrides },
  } as ManualBankPaymentView
}

afterEach(() => { cleanup(); vi.clearAllMocks() })

describe('ReservedRefundsPanel', () => {
  it('adds wire texts exactly and refuses non-wire text', () => {
    expect(addAmountTexts(['4000', '1000.5', '0.01'])).toBe('5000.51')
    expect(addAmountTexts([])).toBe('0')
    expect(addAmountTexts(['1,5'])).toBeNull()
  })

  it('lists the account\'s unrecorded customer refunds with who asked and when, and their exact total; a supplier payment is not reserved', async () => {
    const current = payment('22222222-2222-4222-8222-222222222222', '4000.00')
    vi.mocked(fetchPartyUnrecordedPayments).mockResolvedValueOnce({ type: 'ok', data: { companyId: company, nextCursor: null, items: [
      current,
      payment('33333333-3333-4333-8333-333333333333', '1000.50', {}, 'SENTETIK-eski-taslak'),
      payment('44444444-4444-4444-8444-444444444444', '999.00', { purpose: 'SupplierPayment' }),
    ] } })
    render(<ReservedRefundsPanel companyId={company} payment={current} />)
    expect(await screen.findByText(T.title)).toBeTruthy()
    expect(screen.getByText('SENTETIK-eski-taslak')).toBeTruthy()
    expect(screen.getByText(`${T.total}: 5000.50`)).toBeTruthy()
    expect(screen.queryByText('999.00')).toBeNull()
    expect(vi.mocked(fetchPartyUnrecordedPayments).mock.calls[0].slice(0, 2)).toEqual([party, company])
  })

  it('says when the read fails', async () => {
    vi.mocked(fetchPartyUnrecordedPayments).mockResolvedValueOnce({ type: 'http', status: 503 })
    render(<ReservedRefundsPanel companyId={company} payment={payment('22222222-2222-4222-8222-222222222222', '1.00')} />)
    expect(await screen.findByText(T.unavailable)).toBeTruthy()
  })
})
