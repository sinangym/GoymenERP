import { describe, expect, it } from 'vitest'
import { EXPENSE_CLAIM_PROBLEM } from './expenseClaimContract'
import { expenseClaimRefusalText } from './expenseClaimText'

describe('expense claim spending date (S19)', () => {
  it('names the Istanbul business day rule for a future spending date', () => {
    expect(EXPENSE_CLAIM_PROBLEM.spentOnFuture).toBe('finance_expense_claim_spent_on_future')
    expect(expenseClaimRefusalText(422, EXPENSE_CLAIM_PROBLEM.spentOnFuture)).toContain('İstanbul iş günü')
  })
})
