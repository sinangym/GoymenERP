import { describe, expect, it } from 'vitest'
import { decodeExpenseClaimDecisionView, expenseClaimDecisionViewPath } from './expenseClaimContract'

const CLAIM = 'f3850000-0000-4000-8000-0000000000aa'
const ITEM = 'f3850000-0000-4000-8000-0000000000bb'
const LINE = 'f3850000-0000-4000-8000-0000000000cc'
const claim = (status: string) => ({
  id: CLAIM,
  employeeId: 'f3850000-0000-4000-8000-0000000000dd',
  employeeCode: 'SENT-1',
  employeeName: 'SENTETIK Çalışan',
  currencyId: 'f3850000-0000-4000-8000-0000000000ee',
  description: 'SENTETIK gezi',
  status,
  total: '12.5',
  version: '2',
  preparedBy: 'SENTETIK-user',
  preparedAtUtc: '2026-12-19T09:00:00+00:00',
  submittedAtUtc: '2026-12-19T10:00:00+00:00',
  lines: [{ lineNo: 1, expenseItemId: ITEM, costCenterId: LINE, spentOn: '2026-12-01', amount: '12.5', description: 'SENTETIK taksi',
    receipt: { documentId: 'f3850000-0000-4000-8000-0000000000ff', versionNo: 1, sha256: 'A'.repeat(64) } }],
})
const view = (status = 'Submitted', extra: Record<string, unknown> = {}) => ({
  claim: claim(status),
  expenseItems: [{ id: ITEM, code: 'SENT-ITEM', name: 'SENTETIK kalem' }],
  costCenters: [{ id: LINE, code: 'L1', name: 'SENTETIK hat' }],
  ...extra,
})

describe('expense claim decision view (approver, read-only)', () => {
  it('reads the waiting claim with the names its lines carry', () => {
    const decoded = decodeExpenseClaimDecisionView(view())
    expect(decoded?.claim.lines).toHaveLength(1)
    expect(decoded?.expenseItems[0]?.name).toBe('SENTETIK kalem')
    expect(decodeExpenseClaimDecisionView(view('FirstApproved'))).not.toBeNull()
    expect(expenseClaimDecisionViewPath(CLAIM)).toBe(`/finance/expense-claims/${CLAIM}/decision-view`)
  })

  it('fails closed on a non-waiting claim, an extra key or a malformed name list', () => {
    for (const status of ['Draft', 'Approved', 'Rejected', 'Withdrawn']) expect(decodeExpenseClaimDecisionView(view(status))).toBeNull()
    expect(decodeExpenseClaimDecisionView(view('Submitted', { canManage: true }))).toBeNull()
    expect(decodeExpenseClaimDecisionView(view('Submitted', { costCenters: [{ id: LINE, code: 'L1' }] }))).toBeNull()
    expect(decodeExpenseClaimDecisionView(null)).toBeNull()
  })
})
