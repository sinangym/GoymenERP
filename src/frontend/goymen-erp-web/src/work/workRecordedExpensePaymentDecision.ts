import { isBoundUuid, isPositiveInt64Text } from '../finance/contract'

/**
 * FNS-D208, FNS-D210, FNS-D213, FNS-D215: a record-first expense payment waits in Onaylarım, after its record, for a person
 * other than its recorder (and other than its preparer or a reviser of its draft). Approve sends no reason; reject sends a
 * trimmed, non-blank reason within the owner's 1000 characters and NO date: the server books the reversal on the rejection
 * day. These checks only refuse malformed input; the owner decides.
 */
export const RECORDED_EXPENSE_PAYMENT_WORK_KIND = 'finance.recorded-expense-payment.v1'
export const RECORDED_EXPENSE_PAYMENT_WORK_DECISION_CAPABILITY = 'finance.recorded-expense-payment.work-decision'
export const RECORDED_EXPENSE_PAYMENT_REASON_LIMIT = 1000
const RULE = 'finance.recorded-expense-payment-approval-required'
const ROLES = ['expense-payment', 'expense-item', 'currency'] as const
const ACCOUNT_ROLES: readonly string[] = ['bank-account', 'cash-account']
const MAX_INT64 = '9223372036854775807'

const record = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const version = (value: unknown): value is string => typeof value === 'string' && value === value.trim() && isPositiveInt64Text(value) && value !== MAX_INT64

/** The command body: version, no delegation (the owner offers none for this purpose), and approve without a reason or reject
 * with one (never a date). */
export const isRecordedExpensePaymentWorkRequest = (value: Record<string, unknown>): boolean =>
  version(value.expectedVersion) && value.delegationId === null
  && (value.approve === true ? value.reason === null
    : value.approve === false && typeof value.reason === 'string' && value.reason === value.reason.trim()
      && value.reason.length > 0 && value.reason.length <= RECORDED_EXPENSE_PAYMENT_REASON_LIMIT)

/** The owner's preview: one amount rule, the payment itself, its bank or cash account, its expense item and currency. */
export const validRecordedExpensePaymentPreview = (value: Record<string, unknown>, id: string): boolean => {
  if (!version(value.sourceVersion) || value.rejectionSupported !== true || !Array.isArray(value.rules) || value.rules.length !== 1
    || !Array.isArray(value.references) || value.references.length !== ROLES.length + 1) return false
  const rule: unknown = value.rules[0]
  if (!record(rule) || rule.ruleCode !== RULE || rule.threshold !== null || rule.deviation !== null || rule.unit !== null
    || typeof rule.actual !== 'string' || !/^(?:0|[1-9]\d*)(?:\.\d+)?$/.test(rule.actual) || !/[1-9]/.test(rule.actual)) return false
  const references = value.references as unknown[]
  return ROLES.every(role => references.filter(ref => record(ref) && ref.role === role && isBoundUuid(ref.recordId)).length === 1)
    && references.filter(ref => record(ref) && typeof ref.role === 'string' && ACCOUNT_ROLES.includes(ref.role)
      && isBoundUuid(ref.recordId)).length === 1
    && references.some(ref => record(ref) && ref.role === 'expense-payment' && typeof ref.recordId === 'string'
      && ref.recordId.toLowerCase() === id.toLowerCase())
}
