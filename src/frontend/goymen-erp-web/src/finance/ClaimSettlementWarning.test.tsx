/**
 * İP-15 3b-2 inceleme — COMPONENT/DOM EVIDENCE ONLY (SENTETIK fixtures). An advance payment of the claim's employee that
 * still waits for its decision is shown as a warning on the claim's settlement; it blocks nothing (the buttons stay).
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { COMPANY_A, installFetch, json } from '../settings/testHarness'
import { ClaimSettlement } from './EmployeeAdvancePanel'
import { ADVANCE_TEXT as T } from './employeeAdvanceText'

const EMPLOYEE = 'eeeeeeee-0000-4000-8000-000000000002'
const OTHER = 'eeeeeeee-0000-4000-8000-000000000003'
const TRY = 'eeeeeeee-0000-4000-8000-000000000006'
const ADVANCE = 'eeeeeeee-0000-4000-8000-0000000000a2'
const CLAIM = 'eeeeeeee-0000-4000-8000-0000000000c9'
afterEach(() => { vi.unstubAllGlobals(); document.body.innerHTML = '' })

const advance = (employeeId: string) => ({
  id: ADVANCE, version: '2', employeeId, currencyId: TRY, amount: '5000', remaining: '5000', description: 'SENTETIK iş avansı',
  status: 'Approved', preparedBy: 'SENTETIK', preparedAtUtc: '2026-12-22T09:00:00Z', approvedBy: null, approvedAtUtc: null,
  approvedOn: '2026-12-01', dueOn: '2027-01-01', policyVersion: null, policyLimit: null, openBalanceAtApproval: null, purpose: 'Business',
})
const movement = (status: string) => ({
  id: 'eeeeeeee-0000-4000-8000-0000000000b1', advanceId: ADVANCE, version: '1', kind: 'Payment', sourceKind: 'Cash', treasuryAccountId: TRY,
  currencyId: TRY, amount: '5000', occurredOn: '2026-12-22', documentNumber: 'SENT-KS-1', status, recordedBy: 'SENTETIK',
  recordedAtUtc: '2026-12-22T09:00:00Z', decidedBy: null, decidedAtUtc: null, rejectionReason: null, reversalOn: null, accountingPending: true,
})

function renderFor(employeeId: string, status: string, unreadable = false) {
  installFetch({ capabilities: [], respond: (url, init) => {
    if ((init?.method ?? 'GET') !== 'GET') return undefined
    // inceleme: the list item carries its stage and the two totals (the decoder stays strict).
    if (url.endsWith('/finance/employee-advances')) return unreadable ? json({ malformed: true })
      : json([{ advance: advance(employeeId), overdueDays: null, stage: 'Given', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])
    if (url.endsWith('/finance/employee-advances/movements')) return json([movement(status)])
    if (url.includes('/finance/cash-accounts')) return json({ companyId: COMPANY_A, items: [] })
    return undefined
  } })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<QueryClientProvider client={client}><ClaimSettlement companyId={COMPANY_A} claimId={CLAIM} version="3" currencyId={TRY}
    employeeId={EMPLOYEE} done={() => undefined} /></QueryClientProvider>)
}

describe('Claim settlement', () => {
  it('warns when the employee has an advance payment waiting for its decision, and still offers the actions', async () => {
    renderFor(EMPLOYEE, 'Pending')
    expect(await screen.findByText(T.pendingAdvancePayment)).toBeTruthy()
    expect(screen.getByRole('button', { name: T.offset })).toBeTruthy()
  })

  it('says the advance list could not be read instead of staying silent', async () => {
    renderFor(EMPLOYEE, 'Pending', true)
    expect(await screen.findByText(T.pendingAdvanceUnread)).toBeTruthy()
    expect(screen.queryByText(T.pendingAdvancePayment)).toBeNull()
    expect(screen.getByRole('button', { name: T.offset })).toBeTruthy()
  })

  it('says nothing for a decided payment or another employee', async () => {
    renderFor(EMPLOYEE, 'Approved')
    await screen.findByRole('button', { name: T.offset })
    await new Promise((resolve) => setTimeout(resolve, 30))
    expect(screen.queryByText(T.pendingAdvancePayment)).toBeNull()
    document.body.innerHTML = ''
    renderFor(OTHER, 'Pending')
    await screen.findAllByRole('button', { name: T.offset })
    await new Promise((resolve) => setTimeout(resolve, 30))
    expect(screen.queryByText(T.pendingAdvancePayment)).toBeNull()
  })

  it('offers the claim\'s open rest against the receivable of its own rejected payment only (FNS-D285)', async () => {
    const PAYMENT = 'eeeeeeee-0000-4000-8000-0000000000d1'
    const RECEIVABLE = 'eeeeeeee-0000-4000-8000-0000000000e1'
    const receivable = { ...advance(EMPLOYEE), id: RECEIVABLE, version: '1', amount: '6000', remaining: '6000',
      receivableSource: { kind: 'ClaimPayment', paymentId: PAYMENT } }
    const sent: { url: string, body: unknown }[] = []
    installFetch({ capabilities: [], respond: (url, init) => {
      if ((init?.method ?? 'GET') === 'POST') { sent.push({ url, body: JSON.parse(String(init?.body)) }); return json({ outcome: 'Succeeded' }) }
      if (url.endsWith('/finance/employee-advances')) return json([
        { advance: receivable, overdueDays: null, stage: 'Open', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' },
        { advance: { ...receivable, id: 'eeeeeeee-0000-4000-8000-0000000000e2', receivableSource: { kind: 'ClaimPayment',
          paymentId: 'eeeeeeee-0000-4000-8000-0000000000d9' } }, overdueDays: null, stage: 'Open', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])
      if (url.endsWith('/finance/employee-advances/movements')) return json([])
      if (url.endsWith('/finance/expense-claim-payments')) return json([{ id: PAYMENT, claimId: CLAIM, employeeId: EMPLOYEE, version: '2',
        amount: '6000', occurredOn: '2026-12-22', documentNumber: 'SENT-KS-2', status: 'Rejected', recordedBy: 'SENTETIK', accountingPending: true,
        lines: [], receivableOn: '2026-12-22' }])
      if (url.includes('/finance/cash-accounts')) return json({ companyId: COMPANY_A, items: [] })
      return undefined
    } })
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
    render(<QueryClientProvider client={client}><ClaimSettlement companyId={COMPANY_A} claimId={CLAIM} version="5" currencyId={TRY}
      employeeId={EMPLOYEE} done={() => undefined} /></QueryClientProvider>)
    // Only the receivable of this claim's own payment is offered (the other claim's one is not).
    const offer = await screen.findAllByRole('button', { name: T.receivableOffset('6000') })
    expect(offer).toHaveLength(1)
    expect(screen.getByText(T.receivableOffsetNote)).toBeTruthy()
    fireEvent.click(offer[0])
    await screen.findByText(/./, { selector: '[role="status"]' }).catch(() => undefined)
    await new Promise((resolve) => setTimeout(resolve, 30))
    const post = sent.find((item) => item.url.endsWith(`/finance/expense-claims/${CLAIM}/receivable-offset`))
    expect(post?.body).toEqual({ claimId: CLAIM, expectedClaimVersion: '5', receivableId: RECEIVABLE, expectedReceivableVersion: '1' })
  })
})
