import { describe, expect, it } from 'vitest'
import { isExpenseClaimWorkRequest, validExpenseClaimPreview } from './workExpenseClaimDecision'
import { EXPENSE_CLAIM_DECISION_REFUSAL_HINT, expenseClaimRefusalHint } from './workExpenseClaimDecisionText'

const id = 'f3850000-0000-4000-8000-0000000000aa'
const employee = 'f3850000-0000-4000-8000-0000000000bb'
const currency = 'f3850000-0000-4000-8000-0000000000cc'
const preview = (overrides: Record<string, unknown> = {}): Record<string, unknown> => ({
  sourceVersion: '3',
  rejectionSupported: true,
  rules: [{ ruleCode: 'finance.expense-claim-second-approval-required', threshold: null, actual: '12.5', deviation: null, unit: null }],
  references: [
    { role: 'expense-claim', recordId: id.toUpperCase() },
    { role: 'employee', recordId: employee },
    { role: 'currency', recordId: currency },
  ],
  ...overrides,
})

describe('expense claim Onaylarım request', () => {
  it('approves without a reason and rejects with a trimmed reason within 1000 characters, never delegated', () => {
    expect(isExpenseClaimWorkRequest({ expectedVersion: '3', approve: true, reason: null, delegationId: null })).toBe(true)
    expect(isExpenseClaimWorkRequest({ expectedVersion: '3', approve: false, reason: 'SENTETIK', delegationId: null })).toBe(true)
    expect(isExpenseClaimWorkRequest({ expectedVersion: '3', approve: false, reason: 'x'.repeat(1000), delegationId: null })).toBe(true)
    for (const bad of [
      { expectedVersion: '3', approve: true, reason: 'not', delegationId: null },
      { expectedVersion: '3', approve: false, reason: ' SENTETIK', delegationId: null },
      { expectedVersion: '3', approve: false, reason: '', delegationId: null },
      { expectedVersion: '3', approve: false, reason: 'x'.repeat(1001), delegationId: null },
      { expectedVersion: '03', approve: true, reason: null, delegationId: null },
      { expectedVersion: '9223372036854775807', approve: true, reason: null, delegationId: null },
      { expectedVersion: '3', approve: true, reason: null, delegationId: id },
    ]) expect(isExpenseClaimWorkRequest(bad)).toBe(false)
  })
})

describe('expense claim Onaylarım preview', () => {
  it('accepts one total rule naming the step and the claim, employee and currency references', () => {
    expect(validExpenseClaimPreview(preview(), id)).toBe(true)
    expect(validExpenseClaimPreview(preview({ rules: [{ ruleCode: 'finance.expense-claim-approval-required', threshold: null, actual: '1', deviation: null, unit: null }] }), id)).toBe(true)
  })

  it('refuses another claim, a missing reference, an unknown rule, a zero total and no rejection support', () => {
    expect(validExpenseClaimPreview(preview(), employee)).toBe(false)
    expect(validExpenseClaimPreview(preview({ references: (preview().references as unknown[]).slice(0, 2) }), id)).toBe(false)
    expect(validExpenseClaimPreview(preview({ rules: [{ ruleCode: 'other', threshold: null, actual: '1', deviation: null, unit: null }] }), id)).toBe(false)
    expect(validExpenseClaimPreview(preview({ rules: [{ ruleCode: 'finance.expense-claim-approval-required', threshold: null, actual: '0', deviation: null, unit: null }] }), id)).toBe(false)
    expect(validExpenseClaimPreview(preview({ rejectionSupported: false }), id)).toBe(false)
  })
})

describe('expense claim refusal hint', () => {
  it('explains the business-rule refusal (422) and nothing else', () => {
    expect(expenseClaimRefusalHint(422)).toBe(EXPENSE_CLAIM_DECISION_REFUSAL_HINT)
    expect(EXPENSE_CLAIM_DECISION_REFUSAL_HINT).toContain('ikinci adımı yalnız onay matrisindeki kuralın rolü')
    for (const status of [400, 403, 404, 409, 415]) expect(expenseClaimRefusalHint(status)).toBeNull()
  })
})
