/**
 * İP-15 3b-2 (decision (a)) component cases — the work advance page on its three routes. COMPONENT/DOM EVIDENCE ONLY
 * (SENTETIK fixtures); the server's refusals are the HTTP host facts (FinanceEmployeeAdvanceHttpSqlServerRelationalAcceptanceTests).
 * Established here: an approve-only user opens the page and sees Approve but no draft form and no cash recording; the
 * payment approver sees the recorded movements and claim payments to decide; one menu entry for a user with several of the
 * names; a user with none opens none of the three addresses and the page reads nothing.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, installFetch, json } from '../settings/testHarness'
import { financeRoutes } from './financeRoutes'
import { FINANCE_CAPABILITY, FINANCE_ROUTE } from './capabilities'
import { ADVANCE_TEXT as T } from './employeeAdvanceText'

const EMPLOYEE = 'eeeeeeee-0000-4000-8000-000000000002'
const TRY = 'eeeeeeee-0000-4000-8000-000000000006'
const DRAFT = 'eeeeeeee-0000-4000-8000-0000000000a1'
const OPEN = 'eeeeeeee-0000-4000-8000-0000000000a2'
const MOVE = 'eeeeeeee-0000-4000-8000-0000000000b1'
const CLAIM_PAY = 'eeeeeeee-0000-4000-8000-0000000000b2'
const CLAIM = 'eeeeeeee-0000-4000-8000-0000000000b3'
afterEach(() => { vi.unstubAllGlobals(); document.body.innerHTML = '' })

function renderAt(path: string) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: financeRoutes }], { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
}
const advance = (id: string, status: string, amount: string) => ({
  id, version: status === 'Draft' ? '1' : '2', employeeId: EMPLOYEE, currencyId: TRY, amount, remaining: amount,
  description: 'SENTETIK iş avansı', status, preparedBy: 'SENTETIK', preparedAtUtc: '2026-12-22T09:00:00Z', approvedBy: null,
  approvedAtUtc: null, approvedOn: status === 'Approved' ? '2026-11-01' : null, dueOn: status === 'Approved' ? '2026-12-01' : null,
  policyVersion: null, policyLimit: null, openBalanceAtApproval: null, purpose: 'Business',
})
const movement = { id: MOVE, advanceId: OPEN, version: '1', kind: 'Payment', sourceKind: 'Cash', treasuryAccountId: TRY, currencyId: TRY,
  amount: '6000', occurredOn: '2026-12-22', documentNumber: 'SENT-KS-1', status: 'Pending', recordedBy: 'SENTETIK kaydeden',
  recordedAtUtc: '2026-12-22T09:00:00Z', decidedBy: null, decidedAtUtc: null, rejectionReason: null, reversalOn: null, accountingPending: true }
const claimPayment = { id: CLAIM_PAY, claimId: CLAIM, employeeId: EMPLOYEE, version: '1', treasuryAccountId: TRY, currencyId: TRY, amount: '800',
  occurredOn: '2026-12-22', documentNumber: 'SENT-KS-2', status: 'Pending', recordedBy: 'SENTETIK kaydeden', recordedAtUtc: '2026-12-22T09:00:00Z',
  decidedBy: null, decidedAtUtc: null, rejectionReason: null, reversalOn: null, lines: [], accountingPending: true }
const check = { advanceId: DRAFT, missingSettings: [], policyCurrencyMismatch: false, limit: null, limitExceeded: false,
  overdueBalance: '0', overdueDays: null }

const respond = (url: string, init: RequestInit | undefined) => {
  if ((init?.method ?? 'GET') !== 'GET') return undefined
  if (url.endsWith('/finance/employee-advances')) return json([
    { advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }, { advance: advance(OPEN, 'Approved', '6000'), overdueDays: null, stage: 'AwaitingPayment', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])
  if (url.endsWith('/finance/employee-advances/movements')) return json([movement])
  if (url.endsWith('/finance/expense-claim-payments')) return json([claimPayment])
  if (url.endsWith(`/finance/employee-advances/${DRAFT}/approval-check`)) return json(check)
  if (url.endsWith('/finance/expense-claims/choices')) return json({ canManage: true, employees: [], expenseItems: [], costCenters: [], currencies: [] })
  if (url.includes('/finance/cash-accounts')) return json({ companyId: COMPANY_A, items: [] })
  return undefined
}

describe('Employee advance page', () => {
  it('lets an approve-only user approve a draft but never draft or record cash, and reads no choices', async () => {
    const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.employeeAdvanceApproval], respond })
    renderAt(FINANCE_ROUTE.employeeAdvances)
    expect(await screen.findByRole('button', { name: T.approve })).toBeTruthy()
    expect(screen.getByText(T.approverIntro)).toBeTruthy()
    expect(screen.queryByText(T.newAdvance)).toBeNull()
    expect(screen.queryByRole('button', { name: `${T.pay} (6000)` })).toBeNull()
    expect(screen.queryByRole('button', { name: T.withdraw })).toBeNull()
    expect(calls.some((call) => call.url.endsWith('/finance/expense-claims/choices'))).toBe(false)
  })

  it('gives the payment approver the recorded movements and claim payments to decide, and no advance list', async () => {
    const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.employeeAdvancePaymentApproval], respond })
    renderAt(FINANCE_ROUTE.employeeAdvancePaymentApproval)
    expect(await screen.findByText('SENT-KS-1')).toBeTruthy()
    expect(await screen.findByText('SENT-KS-2')).toBeTruthy()
    expect(screen.getAllByRole('button', { name: T.approve })).toHaveLength(2)
    expect(screen.getAllByText(new RegExp(T.accountingPending.replace(/[()]/g, '\\$&')))).toHaveLength(2)
    expect(calls.some((call) => call.url.endsWith('/finance/employee-advances'))).toBe(false)
  })

  it('draws one menu entry for a user holding all three names', async () => {
    installFetch({ capabilities: [FINANCE_CAPABILITY.employeeAdvances, FINANCE_CAPABILITY.employeeAdvanceApproval,
      FINANCE_CAPABILITY.employeeAdvancePaymentApproval], respond })
    renderAt(FINANCE_ROUTE.employeeAdvances)
    expect(await screen.findByText(T.newAdvance)).toBeTruthy()
    expect(screen.getAllByRole('link', { name: 'İş avansları' })).toHaveLength(1)
  })

  it.each([FINANCE_ROUTE.employeeAdvances, FINANCE_ROUTE.employeeAdvanceApproval, FINANCE_ROUTE.employeeAdvancePaymentApproval])(
    'opens nothing at %s for a user with none of the names', async (path) => {
      const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaimsOwn], respond })
      renderAt(path)
      await new Promise((resolve) => setTimeout(resolve, 50))
      expect(screen.queryByRole('heading', { name: T.title })).toBeNull()
      expect(calls.some((call) => call.url.includes('/finance/employee-advances') || call.url.includes('/finance/expense-claim-payments')))
        .toBe(false)
    })

  it('keeps the approve-only user off the payment approval address', async () => {
    const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.employeeAdvanceApproval], respond })
    renderAt(FINANCE_ROUTE.employeeAdvancePaymentApproval)
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByRole('heading', { name: T.title })).toBeNull()
    expect(calls.some((call) => call.url.includes('/finance/expense-claim-payments'))).toBe(false)
  })
})
