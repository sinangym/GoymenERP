import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ShellStateContext } from '../shell/shellContext'
import { initialShellState } from '../shell/shellState'
import { FinancePortProvider } from './financePort'
import { issueText, SUPPLIER_REFUND_DEBT_TEXT as T } from './financeText'
import { ManualBankPaymentDetailPage } from './ManualBankPaymentPages'
import { decodeManualBankPaymentView, type ManualBankPaymentView, type SupplierRefundDebt } from './manualBankPaymentContract'
import type { FinanceReceiptPort } from './port'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const PAYMENT = '22222222-2222-4222-8222-222222222222'
const CURRENCY = '66666666-6666-4666-8666-666666666666'
const DEBT: SupplierRefundDebt = { readable: true, currencies: [{ currencyId: CURRENCY, total: '15000.00', returns: '10000.00',
  cancelledOrders: '5000.00', openOrderAdvance: '7000.00', closedOrderAdvance: '0' }] }
const draft = (supplierRefundDebt?: unknown): ManualBankPaymentView => ({
  id: PAYMENT, companyId: COMPANY, status: 'Draft', linkedDocument: null,
  preparation: { partyId: '33333333-3333-4333-8333-333333333333', companyAccountId: '44444444-4444-4444-8444-444444444444',
    treasuryAccountId: '55555555-5555-4555-8555-555555555555', money: { amount: '500000.01', currencyId: CURRENCY },
    profile: { profileId: '77777777-7777-4777-8777-777777777777', version: '1' }, occurredOn: '2026-12-26', valueOn: null,
    bankReference: null, description: null },
  preparedBy: 'SENTETIK-maker', preparedAtUtc: '2026-12-26T08:00:00Z', approvedBy: null, approvedAtUtc: null, recordedBy: null,
  recordedAtUtc: null, bankResultConfirmed: false, version: '1',
  ...(supplierRefundDebt === undefined ? {} : { supplierRefundDebt }) } as ManualBankPaymentView)

function show(view: ManualBankPaymentView, approve = vi.fn()) {
  const port = { manualBankPaymentDetail: vi.fn(async () => ({ kind: 'body', body: { outcome: 'Found', resource: view } })),
    approveManualBankPayment: approve } as unknown as FinanceReceiptPort
  return render(<ShellStateContext.Provider value={{ ...initialShellState, sessionEpoch: 1 }}><FinancePortProvider port={port}>
    <ManualBankPaymentDetailPage companyId={COMPANY} actorId="SENTETIK-checker" paymentId={PAYMENT} canEdit={false} canApprove
      canRecord={false} onOpen={() => undefined} /></FinancePortProvider></ShellStateContext.Provider>)
}

describe('manual bank payment: what the supplier owes back (FNS-D253)', () => {
  it('shows the debt and the information figures before the decision and says why a new advance is refused', async () => {
    const approve = vi.fn(async () => ({ kind: 'body', body: { outcome: 'ValidationFailed', resource: null, isReplay: false,
      originalCorrelationId: 'SENTETIK', issues: [{ field: 'money.amount', code: 'supplier_refund_debt_requires_order' }] } }))
    show(draft(DEBT), approve)
    expect(await screen.findByText(T.warning)).toBeTruthy()
    for (const amount of ['15000.00', '10000.00', '5000.00', '7000.00']) expect(screen.getByText(new RegExp(`^${amount.replace('.', '\\.')} `))).toBeTruthy()
    expect(screen.getByText(T.closedOrderAdvance)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: /[Oo]nayla/ }))
    expect(await screen.findByText(issueText('supplier_refund_debt_requires_order'))).toBeTruthy()
    expect(screen.getByText(T.warning)).toBeTruthy()
  })

  it('states an unreadable debt without a figure and shows nothing when the server sends none', async () => {
    const mounted = show(draft({ readable: false, currencies: [] }))
    expect(await screen.findByText(T.unreadable)).toBeTruthy()
    mounted.unmount()
    show(draft())
    await screen.findByText('SENTETIK-maker')
    expect(screen.queryByText(T.title)).toBeNull()
  })

  it.each([
    ['a figure beside an unreadable answer', { ...DEBT, readable: false }],
    ['a missing amount', { readable: true, currencies: [{ ...DEBT.currencies[0], total: undefined }] }],
    ['a signed amount', { readable: true, currencies: [{ ...DEBT.currencies[0], returns: '-1.00' }] }],
    ['an extra key', { ...DEBT, note: 'x' }],
  ])('rejects %s as malformed', (_name, debt) => {
    expect(decodeManualBankPaymentView(draft(debt), COMPANY).ok).toBe(false)
  })
})
