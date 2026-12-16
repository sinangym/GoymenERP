import { describe, expect, it } from 'vitest'
import { isWorkDecisionKind, isWorkDecisionRequest, workDecisionReasonLimit, WORK_DECISION_KINDS } from './workDecisionApi'
import {
  isRecordedExpensePaymentWorkRequest,
  RECORDED_EXPENSE_PAYMENT_WORK_KIND as KIND,
  validRecordedExpensePaymentPreview,
} from './workRecordedExpensePaymentDecision'

// SENTETIK shapes only (FNS-D208/D213/D215): the record-first expense payment's Onaylarım purpose.
const PAYMENT = '33333333-3333-4333-8333-333333333333'
const reference = (role: string, recordId: string) => ({ role, label: role, recordId, link: null })
const preview = (patch: Record<string, unknown> = {}) => ({
  sourceVersion: '2', rejectionSupported: true,
  rules: [{ ruleCode: 'finance.recorded-expense-payment-approval-required', threshold: null, actual: '1250.5', deviation: null, unit: null }],
  references: [reference('expense-payment', PAYMENT), reference('cash-account', '44444444-4444-4444-8444-444444444444'),
    reference('expense-item', '55555555-5555-4555-8555-555555555555'), reference('currency', '22222222-2222-4222-8222-222222222222')],
  ...patch,
})

describe('recorded expense payment Work purpose', () => {
  it('is one published kind with the owner reason bound', () => {
    expect(WORK_DECISION_KINDS.filter(kind => kind === KIND)).toEqual([KIND])
    expect(isWorkDecisionKind(KIND)).toBe(true)
    expect(workDecisionReasonLimit(KIND)).toBe(1000)
  })

  it('approves without a reason and rejects with a trimmed reason, never a date or a delegation', () => {
    const base = { expectedVersion: '2', delegationId: null }
    expect(isRecordedExpensePaymentWorkRequest({ ...base, approve: true, reason: null })).toBe(true)
    expect(isRecordedExpensePaymentWorkRequest({ ...base, approve: false, reason: 'SENTETIK ret' })).toBe(true)
    expect(isRecordedExpensePaymentWorkRequest({ ...base, approve: true, reason: 'x' })).toBe(false)
    expect(isRecordedExpensePaymentWorkRequest({ ...base, approve: false, reason: ' x ' })).toBe(false)
    expect(isRecordedExpensePaymentWorkRequest({ ...base, approve: false, reason: 'x'.repeat(1001) })).toBe(false)
    expect(isRecordedExpensePaymentWorkRequest({ ...base, delegationId: PAYMENT, approve: true, reason: null })).toBe(false)
    expect(isWorkDecisionRequest({ ...base, approve: false, reason: 'SENTETIK ret' }, KIND)).toBe(true)
  })

  it('takes the owner preview with one account reference and the payment itself', () => {
    expect(validRecordedExpensePaymentPreview(preview(), PAYMENT.toUpperCase())).toBe(true)
    expect(validRecordedExpensePaymentPreview(preview({ rejectionSupported: false }), PAYMENT)).toBe(false)
    expect(validRecordedExpensePaymentPreview(preview(), '99999999-9999-4999-8999-999999999999')).toBe(false)
    const twoAccounts = preview().references.concat([reference('bank-account', '77777777-7777-4777-8777-777777777777')])
    expect(validRecordedExpensePaymentPreview(preview({ references: twoAccounts }), PAYMENT)).toBe(false)
  })
})
