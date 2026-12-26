/**
 * İP-15 3b-2 component cases — the employee advance panel on Finans > Masraf beyanları. COMPONENT/DOM EVIDENCE ONLY
 * (SENTETIK fixtures); the rules are the backend's real SQL facts. Established here: the approver's check (missing policy,
 * limit figures, overdue warning) is shown as the server says, the overdue days in the list, the cash payment body with
 * the advance amount and the SAME movement id and key on retry after an unknown answer, bank closed text, and the
 * "offset first" refusal of a claim payment in words.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, commands, installFetch, json, problem } from '../settings/testHarness'
import { financeRoutes } from './financeRoutes'
import { FINANCE_CAPABILITY, FINANCE_ROUTE } from './capabilities'
import { ADVANCE_TEXT as T } from './employeeAdvanceText'
import { decodeAdvanceList, decodeApprovalCheck, decodeMovement } from './employeeAdvanceContract'

const EMPLOYEE = 'eeeeeeee-0000-4000-8000-000000000002'
const TRY = 'eeeeeeee-0000-4000-8000-000000000006'
const DRAFT = 'eeeeeeee-0000-4000-8000-0000000000a1'
const OPEN = 'eeeeeeee-0000-4000-8000-0000000000a2'
const CASH = 'eeeeeeee-0000-4000-8000-0000000000c1'
const COMPANY = COMPANY_A
afterEach(() => { vi.unstubAllGlobals(); document.body.innerHTML = '' })

function renderAt(path: string) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: financeRoutes }], { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
}
const advance = (id: string, status: string, amount: string, over: Record<string, unknown> = {}) => ({
  id, version: status === 'Draft' ? '1' : '2', employeeId: EMPLOYEE, currencyId: TRY, amount, remaining: amount,
  description: 'SENTETIK iş avansı', status, preparedBy: 'SENTETIK', preparedAtUtc: '2026-12-22T09:00:00Z', approvedBy: null,
  approvedAtUtc: null, approvedOn: status === 'Approved' ? '2026-11-01' : null, dueOn: status === 'Approved' ? '2026-12-01' : null,
  policyVersion: null, policyLimit: null, openBalanceAtApproval: null, purpose: 'Business', ...over,
})
const choices = {
  canManage: true, employees: [{ id: EMPLOYEE, code: 'SENT-1', name: 'SENTETIK Çalışan' }], expenseItems: [], costCenters: [],
  currencies: [{ id: TRY, code: 'TRY', name: 'Türk lirası' }],
}
const check = { advanceId: DRAFT, missingSettings: [], policyCurrencyMismatch: false,
  limit: { openBalance: '6000', amount: '5000', limit: '10000', total: '11000', excess: '1000' }, limitExceeded: true,
  overdueBalance: '6000', overdueDays: 21 }

function respond(extra?: (url: string, init: RequestInit | undefined) => Response | undefined) {
  return (url: string, init: RequestInit | undefined) => {
    const get = (init?.method ?? 'GET') === 'GET'
    const hit = extra?.(url, init)
    if (hit !== undefined) return hit
    if (get && url.endsWith('/finance/expense-claims')) return json({ claims: [] })
    if (get && url.endsWith('/finance/expense-claims/choices')) return json(choices)
    if (get && url.endsWith('/finance/employee-advances')) return json([
      { advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' },
      { advance: advance(OPEN, 'Approved', '6000'), overdueDays: 21, stage: 'AwaitingPayment', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' },
    ])
    if (get && url.endsWith('/finance/employee-advances/movements')) return json([])
    if (get && url.endsWith(`/finance/employee-advances/${DRAFT}/approval-check`)) return json(check)
    if (get && url.includes('/finance/cash-accounts')) return json({ companyId: COMPANY, items: [] })
    return undefined
  }
}

describe('Employee advance panel', () => {
  it('shows the limit figures, the excess and the overdue warning from the server, and the overdue days in the list', async () => {
    installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond() })
    renderAt(FINANCE_ROUTE.expenseClaims)
    expect(await screen.findByText(T.limitLine('6000', '5000', '10000'))).toBeTruthy()
    expect(screen.getByText(T.limitExceeded('1000'))).toBeTruthy()
    expect(screen.getByText(T.overdueWarning('6000', 21))).toBeTruthy()
    expect(screen.getByText(new RegExp(T.overdue(21)))).toBeTruthy()
    expect(screen.getAllByText(T.bankIntro).length).toBeGreaterThan(0)
  })

  it('names the missing policy settings when the policy is not recorded', async () => {
    installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url) =>
      url.endsWith(`/finance/employee-advances/${DRAFT}/approval-check`)
        ? json({ ...check, missingSettings: ['currency', 'limit', 'openDays'], limit: null, limitExceeded: false, overdueBalance: '0', overdueDays: null })
        : undefined) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    expect(await screen.findByText(T.missing(['currency', 'limit', 'openDays']))).toBeTruthy()
  })

  it('sends the advance amount for a payment and keeps the same movement id and key on a retry after an unknown answer', async () => {
    let count = 0
    const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url, init) => {
      if ((init?.method ?? 'GET') === 'GET' && url.includes('/finance/cash-accounts')) return json({ companyId: COMPANY, items: [
        { account: { id: CASH, companyId: COMPANY, currencyId: TRY, displayName: 'SENTETIK Kasa', status: 'Approved', isActive: true,
          rejectionReason: null, pendingChange: null, version: '2' }, isOwnProposal: false, isOwnPendingChange: false }] })
      // inceleme: an eligible and a not-eligible bank account; only the eligible one is offered.
      if ((init?.method ?? 'GET') === 'GET' && url.includes('/finance/bank-accounts/master')) return json({ companyId: COMPANY, items: [
        ['SENTETIK Banka', 'Eligible', '61000000-0000-4000-8000-000000000001'],
        ['SENTETIK Uygunsuz Banka', 'NotEligible', '61000000-0000-4000-8000-000000000002'],
      ].map(([displayName, moneyEligibility, id]) => ({
        account: { id, companyId: COMPANY, currencyId: TRY, displayName, isActive: true, isUsableForReceipt: true, version: '2' },
        isOwnProposal: false, isOwnPendingIbanProposal: false, card: { bankName: 'SENTETIK', accountType: 'SENTETIK', branchName: null,
          branchCode: null, iban: null, accountNumber: null, moneyEligibility, pendingIbanChange: null, code: null } })) })
      if (init?.method === 'POST' && url.endsWith(`/finance/employee-advances/${OPEN}/movements`))
        return ++count === 1 ? problem(503) : json({ outcome: 'Succeeded' })
      return undefined
    }) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    const user = userEvent.setup()
    const pay = await screen.findByRole('button', { name: `${T.pay} (6000)` })
    const form = pay.closest('form') as HTMLFormElement
    const account = within(form).getByLabelText(T.cashAccount) as HTMLSelectElement
    await screen.findByRole('option', { name: 'SENTETIK Kasa' })
    await user.selectOptions(account, CASH)
    await user.click(pay)
    expect(await within(form).findByText(T.unknown)).toBeTruthy()
    await user.click(within(form).getByRole('button', { name: T.retry }))
    await within(form).findByText(T.saved)
    const sent = commands(calls).filter((call) => call.url.endsWith('/movements'))
    expect(sent).toHaveLength(2)
    expect(sent[0].body).toMatchObject({ kind: 'Payment', sourceKind: 'Cash', amount: '6000', treasuryAccountId: CASH, advanceId: OPEN })
    expect(sent[1].body).toEqual(sent[0].body)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
    // FNS-D258: the bank is offered; choosing it names the movement id to number first and lists the bank accounts instead.
    await user.selectOptions(within(form).getByLabelText(T.source), 'Bank')
    expect(within(form).getByText(T.bankNumberFirst, { exact: false })).toBeTruthy()
    const banks = within(form).getByLabelText(T.bankAccount)
    expect(within(banks).getByRole('option', { name: 'SENTETIK Banka' })).toBeTruthy()
    expect(within(banks).queryByRole('option', { name: 'SENTETIK Uygunsuz Banka' })).toBeNull()
  })
})

describe('Employee advance cancellation and wrong-account reversal (FNS-D252)', () => {
  const PAYMENT = 'eeeeeeee-0000-4000-8000-0000000000f1'
  const paidMovement = { id: PAYMENT, advanceId: OPEN, version: '2', kind: 'Payment', sourceKind: 'Cash', treasuryAccountId: CASH,
    currencyId: TRY, amount: '6000', occurredOn: '2026-12-22', documentNumber: 'SNT-000001', status: 'Approved',
    recordedBy: 'SENTETIK-kaydeden', recordedAtUtc: '2026-12-22T09:00:00Z', decidedBy: 'SENTETIK-onay', decidedAtUtc: '2026-12-22T10:00:00Z',
    rejectionReason: null, reversalOn: null, accountingPending: true }

  it('cancels an approved, unpaid advance with a trimmed reason, and says why a refusal came', async () => {
    const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url, init) =>
      init?.method === 'POST' && url.endsWith(`/finance/employee-advances/${OPEN}/cancel`)
        ? json({ outcome: 'ValidationFailed', resource: null, code: 'finance_employee_advance_cancel_payment_live' }, 422) : undefined) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    const user = userEvent.setup()
    const cancel = await screen.findByRole('button', { name: T.cancel }) as HTMLButtonElement
    const form = cancel.closest('form') as HTMLFormElement
    expect(cancel.disabled).toBe(true)
    await user.type(within(form).getByLabelText(T.cancelReason), '  SENTETIK yanlış çalışan  ')
    await user.click(cancel)
    const sent = commands(calls).filter((call) => call.url.endsWith('/cancel'))
    expect(sent).toHaveLength(1)
    expect(sent[0].body).toEqual({ advanceId: OPEN, expectedVersion: '2', reason: 'SENTETIK yanlış çalışan' })
    expect(await within(form).findByText(T.refused('finance_employee_advance_cancel_payment_live'))).toBeTruthy()
  })

  it('never offers a reversal of a paid advance: the money comes back by a refund, and a refusal names it', async () => {
    installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url, init) => {
      const get = (init?.method ?? 'GET') === 'GET'
      if (get && url.endsWith('/finance/employee-advances')) return json([
        { advance: advance(OPEN, 'Approved', '6000', { version: '4' }), overdueDays: null, stage: 'Open', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])
      if (get && url.endsWith('/finance/employee-advances/movements')) return json([paidMovement])
      return undefined
    }) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    expect(await screen.findByRole('button', { name: T.refund })).toBeTruthy()
    expect(screen.queryByRole('button', { name: /ters kaydet/i })).toBeNull()
    // A paid advance is not cancellable from the screen either.
    expect(screen.queryByRole('button', { name: T.cancel })).toBeNull()
    expect(T.refused('finance_employee_advance_reversal_use_refund')).toContain('Önce iade kaydedin')
    expect(T.refused('finance_employee_advance_reversal_use_refund')).toContain('sonra doğru kasadan yeni avans açın')
    // A refund whose money came back in a closed period says why it cannot be approved (no generic text).
    expect(T.refused('finance_period_not_open')).toBe('Paranın alındığı gün kapalı bir dönemde; bu iade onaylanamaz. Reddedin, dönem kararı verildikten sonra yeniden kaydedin.')
  })

  it('shows a refund waiting for the second person apart from the money that came back', async () => {
    installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url, init) => {
      const get = (init?.method ?? 'GET') === 'GET'
      if (get && url.endsWith('/finance/employee-advances')) return json([
        { advance: advance(OPEN, 'Approved', '5000', { version: '4' }), overdueDays: null, stage: 'Open', offsetTotal: '0', refundTotal: '0',
          pendingRefundTotal: '5000' }])
      if (get && url.endsWith('/finance/employee-advances/movements')) return json([])
      return undefined
    }) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    const line = await waitFor(() => {
      const found = [...document.querySelectorAll('li p')].find((p) => p.textContent?.includes(`${T.pendingRefundTotal}: 5000`))
      expect(found).toBeTruthy()
      return found as HTMLElement
    })
    expect(line.textContent).toContain(`${T.refundTotal}: 0`)
    expect(line.textContent).toContain(T.stages.Open)
  })

  it('decodes the cancellation and the reversal only with their own status, and fails closed otherwise', () => {
    const cancellation = { cancelledBy: 'SENTETIK-iptal', cancelledAtUtc: '2026-12-22T11:00:00Z', reason: 'SENTETIK yanlış çalışan' }
    const item = (over: Record<string, unknown>, stage = 'Cancelled') =>
      [{ advance: advance(OPEN, 'Cancelled', '6000', over), overdueDays: null, stage, offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }]
    expect(decodeAdvanceList(item({ cancellation }))?.[0].advance.cancellation).toEqual({ by: 'SENTETIK-iptal', reason: 'SENTETIK yanlış çalışan' })
    expect(decodeAdvanceList(item({}))).toBeNull()
    expect(decodeAdvanceList(item({ cancellation: { ...cancellation, reason: ' ' } }))).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(OPEN, 'Approved', '6000', { cancellation }), overdueDays: null, stage: 'Open',
      offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toBeNull()
    const reversal = { reversedBy: 'SENTETIK-ters', reversedAtUtc: '2026-12-22T12:00:00Z', reason: 'SENTETIK yanlış kasa' }
    expect(decodeMovement({ ...paidMovement, version: '3', status: 'Reversed', reversalOn: '2026-12-22', reversal })?.reversal?.by).toBe('SENTETIK-ters')
    expect(decodeMovement({ ...paidMovement, status: 'Reversed', reversalOn: '2026-12-22' })).toBeNull()
    expect(decodeMovement({ ...paidMovement, status: 'Reversed', reversalOn: null, reversal })).toBeNull()
    expect(decodeMovement({ ...paidMovement, kind: 'Refund', status: 'Reversed', reversalOn: '2026-12-22', reversal })).toBeNull()
    expect(decodeMovement({ ...paidMovement, reversal })).toBeNull()
    expect(decodeMovement(paidMovement)?.reversal).toBeNull()
    // inceleme B5 (FNS-D258): a bank movement shows the confirmed bank number it took; a cash one never carries one.
    const bankMovement = { ...paidMovement, sourceKind: 'Bank', bankReferenceNo: 'DEK-77', bankLineNo: 2 }
    expect(decodeMovement(bankMovement)).toMatchObject({ bankReferenceNo: 'DEK-77', bankLineNo: 2 })
    expect(decodeMovement({ ...bankMovement, sourceKind: 'Cash' })).toBeNull()
    expect(decodeMovement({ ...bankMovement, bankReferenceNo: null })).toBeNull()
    expect(decodeMovement({ ...bankMovement, bankLineNo: 0 })).toBeNull()
    expect(decodeMovement(paidMovement)).toMatchObject({ bankReferenceNo: null, bankLineNo: null })
    expect(T.bankNumber('DEK-77', 2)).toBe('Banka işlem no: DEK-77 / satır 2')
  })
})

describe('A bank advance payment rejected with its money kept (FNS-D284)', () => {
  const PAYMENT = 'eeeeeeee-0000-4000-8000-0000000000f2'
  const kept = { id: PAYMENT, advanceId: OPEN, version: '2', kind: 'Payment', sourceKind: 'Bank', treasuryAccountId: CASH,
    currencyId: TRY, amount: '10000', occurredOn: '2026-12-22', documentNumber: 'SNT-000002', status: 'Rejected',
    recordedBy: 'SENTETIK-kaydeden', recordedAtUtc: '2026-12-22T09:00:00Z', decidedBy: 'SENTETIK-ret', decidedAtUtc: '2026-12-23T10:00:00Z',
    rejectionReason: 'SENTETIK banka iade etmedi', reversalOn: null, accountingPending: true, bankReferenceNo: 'AVN-KEPT',
    moneyKept: { on: '2026-12-23', basis: 'BankNumberConfirmed' } }

  it('decodes the money kept only on a rejected bank payment without a reversal day', () => {
    expect(decodeMovement(kept)?.moneyKept).toEqual({ on: '2026-12-23', basis: 'BankNumberConfirmed' })
    expect(decodeMovement({ ...kept, moneyKept: undefined })?.moneyKept).toBeNull()
    expect(decodeMovement({ ...kept, status: 'Approved' })).toBeNull()
    expect(decodeMovement({ ...kept, sourceKind: 'Cash', bankReferenceNo: undefined })).toBeNull()
    // Cash (FNS-D249's rule): its own basis; never the bank's.
    expect(decodeMovement({ ...kept, sourceKind: 'Cash', bankReferenceNo: undefined,
      moneyKept: { on: '2026-12-23', basis: 'CashPaymentRecorded' } })?.moneyKept?.basis).toBe('CashPaymentRecorded')
    expect(decodeMovement({ ...kept, moneyKept: { on: '2026-12-23', basis: 'CashPaymentRecorded' } })).toBeNull()
    // A record reason only on a refund.
    expect(decodeMovement({ ...kept, recordReason: 'SENTETIK' })).toBeNull()
    expect(decodeMovement({ ...kept, kind: 'Refund', status: 'Pending', moneyKept: undefined, decidedBy: null, decidedAtUtc: null,
      rejectionReason: null, recordReason: 'SENTETIK para verilmedi' })?.recordReason).toBe('SENTETIK para verilmedi')
    expect(decodeMovement({ ...kept, reversalOn: '2026-12-23' })).toBeNull()
    expect(decodeMovement({ ...kept, kind: 'Refund' })).toBeNull()
    expect(decodeMovement({ ...kept, moneyKept: { on: '2026-12-23', basis: 'CashGiven' } })).toBeNull()
    expect(decodeMovement({ ...kept, moneyKept: { on: '2026-12-23', basis: 'BankNumberConfirmed', extra: 1 } })).toBeNull()
  })

  it('shows the 10.000 once as open, says the money stayed with the employee, offers a refund and never a second payment', async () => {
    installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url, init) => {
      const get = (init?.method ?? 'GET') === 'GET'
      if (get && url.endsWith('/finance/employee-advances')) return json([
        { advance: advance(OPEN, 'Approved', '10000', { version: '4' }), overdueDays: null, stage: 'Open', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])
      if (get && url.endsWith('/finance/employee-advances/movements')) return json([kept])
      return undefined
    }) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    expect(await screen.findByText(T.moneyKept('BankNumberConfirmed', '2026-12-23'), { exact: false })).toBeTruthy()
    expect(screen.getByRole('button', { name: T.refund })).toBeTruthy()
    expect(screen.queryByRole('button', { name: `${T.pay} (10000)` })).toBeNull()
    expect(screen.queryByRole('button', { name: /ters kaydet/i })).toBeNull()
    expect(screen.queryByText('20000', { exact: false })).toBeNull()
  })

  it('sends the refund of a kept cash payment only with its reason, and the rejection says how money not given is corrected', async () => {
    const cashKept = { ...kept, sourceKind: 'Cash', bankReferenceNo: undefined, moneyKept: { on: '2026-12-23', basis: 'CashPaymentRecorded' } }
    const calls = installFetch({ capabilities: [FINANCE_CAPABILITY.expenseClaims], respond: respond((url, init) => {
      const get = (init?.method ?? 'GET') === 'GET'
      if (get && url.endsWith('/finance/employee-advances')) return json([
        { advance: advance(OPEN, 'Approved', '10000', { version: '4' }), overdueDays: null, stage: 'Open', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])
      if (get && url.endsWith('/finance/employee-advances/movements')) return json([cashKept])
      if (get && url.includes('/finance/cash-accounts')) return json({ companyId: COMPANY, items: [
        { account: { id: CASH, companyId: COMPANY, currencyId: TRY, displayName: 'SENTETIK Kasa', status: 'Approved', isActive: true,
          rejectionReason: null, pendingChange: null, version: '2' }, isOwnProposal: false, isOwnPendingChange: false }] })
      if (init?.method === 'POST' && url.endsWith(`/finance/employee-advances/${OPEN}/movements`)) return json({ outcome: 'Succeeded' })
      return undefined
    }) })
    renderAt(FINANCE_ROUTE.expenseClaims)
    const user = userEvent.setup()
    expect(await screen.findByText(T.moneyKept('CashPaymentRecorded', '2026-12-23'), { exact: false })).toBeTruthy()
    const refund = screen.getByRole('button', { name: T.refund })
    const form = refund.closest('form') as HTMLFormElement
    await user.selectOptions(within(form).getByLabelText(T.cashAccount), CASH)
    await user.type(within(form).getByLabelText(T.movementAmount), '10000')
    expect((refund as HTMLButtonElement).disabled).toBe(true)
    await user.type(within(form).getByLabelText(T.refundReasonRequired), ' SENTETIK para verilmedi ')
    await user.click(refund)
    await within(form).findByText(T.saved)
    const sent = commands(calls).filter((call) => call.url.endsWith('/movements'))
    expect(sent[0].body).toMatchObject({ kind: 'Refund', amount: '10000', treasuryAccountId: CASH, reason: 'SENTETIK para verilmedi' })
    expect(T.paymentRejectNote).toContain('İade al')
    // kural: the refund form says the cash rises only at the independent approval.
    expect(within(form).getByText(T.refundOnApprovalNote)).toBeTruthy()
  })
})

describe('Employee advance contract', () => {
  it('fails closed on an unknown status or a malformed remainder', () => {
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toHaveLength(1)
    // inceleme N3 (FNS-D258): the waiting refund is its own total; absent or malformed, the list is refused.
    expect(decodeAdvanceList([{ advance: advance(OPEN, 'Approved', '5000', { version: '4' }), overdueDays: null, stage: 'Open', offsetTotal: '0',
      refundTotal: '0', pendingRefundTotal: '5000' }])?.[0].pendingRefundTotal).toBe('5000')
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0' }])).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0',
      pendingRefundTotal: 'beş' }])).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Paid', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000', { remaining: '-1' }), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toBeNull()
    // FNS-D258: the stage is the server's; an unknown one, or none, fails closed. inceleme: the purpose is required too.
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000', { purpose: undefined }), overdueDays: null, stage: 'Draft',
      offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toBeNull()
    // kural: the claim-closed and the money-refunded totals come from the server; a missing one fails closed.
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0' }])).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Paid', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null }])).toBeNull()
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000'), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])?.[0].advance.purpose).toBe('Business')
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000', { purpose: 'Travel' }), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])?.[0].advance.purpose)
      .toBe('Travel')
    expect(decodeAdvanceList([{ advance: advance(DRAFT, 'Draft', '5000', { purpose: 'Holiday' }), overdueDays: null, stage: 'Draft', offsetTotal: '0', refundTotal: '0', pendingRefundTotal: '0' }])).toBeNull()
    expect(decodeApprovalCheck({ ...check, missingSettings: ['vat'] })).toBeNull()
    expect(decodeApprovalCheck(check)?.limit?.excess).toBe('1000')
  })
})
