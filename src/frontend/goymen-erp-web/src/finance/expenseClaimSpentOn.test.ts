import { describe, expect, it } from 'vitest'
import { EXPENSE_CLAIM_PROBLEM } from './expenseClaimContract'
import { expenseClaimRefusalText } from './expenseClaimText'

describe('expense claim spending date (S19)', () => {
  it('names the Istanbul business day rule for a future spending date', () => {
    expect(EXPENSE_CLAIM_PROBLEM.spentOnFuture).toBe('finance_expense_claim_spent_on_future')
    expect(expenseClaimRefusalText(422, EXPENSE_CLAIM_PROBLEM.spentOnFuture)).toContain('İstanbul iş günü')
  })

  it('says that spending on or before the opening cut-off comes only through an approved late transfer (YOL-D259)', () => {
    expect(EXPENSE_CLAIM_PROBLEM.spentBeforeOpeningCutoff).toBe('finance_expense_claim_spent_before_opening_cutoff')
    const text = expenseClaimRefusalText(422, EXPENSE_CLAIM_PROBLEM.spentBeforeOpeningCutoff)
    expect(text).toContain('onaylı geç devir')
    expect(text).toContain('Form silinmedi')
    expect(text).toContain('öteki satırları kaydedebilirsiniz')
  })
})
