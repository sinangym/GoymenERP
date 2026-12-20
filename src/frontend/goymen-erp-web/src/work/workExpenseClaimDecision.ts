import { isBoundUuid, isPositiveInt64Text } from '../finance/contract'

/**
 * İP-15 3a-2 (Sinan #1189 7874130749): a submitted expense claim waits in Onaylarım for a holder of
 * `finance.expense-claims.approve` who is not the claim's employee, enterer, reviser, submitter or first approver. The
 * Settings approval matrix may ask for a second step (a second item of the same kind after the first approval). Approve
 * sends no reason; reject sends a trimmed, non-blank reason within the owner's 1000 characters. No delegation is offered.
 * These checks only refuse malformed input; the owner decides.
 */
export const EXPENSE_CLAIM_WORK_KIND = 'finance.expense-claim.v1'
export const EXPENSE_CLAIM_WORK_DECISION_CAPABILITY = 'finance.expense-claim.work-decision'
export const EXPENSE_CLAIM_REASON_LIMIT = 1000
const RULES = ['finance.expense-claim-approval-required', 'finance.expense-claim-second-approval-required']
const ROLES = ['expense-claim', 'employee', 'currency'] as const
const MAX_INT64 = '9223372036854775807'

const record = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const version = (value: unknown): value is string => typeof value === 'string' && value === value.trim() && isPositiveInt64Text(value) && value !== MAX_INT64

/** The command body: version, no delegation, and approve without a reason or reject with one. */
export const isExpenseClaimWorkRequest = (value: Record<string, unknown>): boolean =>
  version(value.expectedVersion) && value.delegationId === null
  && (value.approve === true ? value.reason === null
    : value.approve === false && typeof value.reason === 'string' && value.reason === value.reason.trim()
      && value.reason.length > 0 && value.reason.length <= EXPENSE_CLAIM_REASON_LIMIT)

/** The owner's preview: one total rule naming the step, the claim itself, its employee and currency. */
export const validExpenseClaimPreview = (value: Record<string, unknown>, id: string): boolean => {
  if (!version(value.sourceVersion) || value.rejectionSupported !== true || !Array.isArray(value.rules) || value.rules.length !== 1
    || !Array.isArray(value.references) || value.references.length !== ROLES.length) return false
  const rule: unknown = value.rules[0]
  if (!record(rule) || typeof rule.ruleCode !== 'string' || !RULES.includes(rule.ruleCode) || rule.threshold !== null
    || rule.deviation !== null || rule.unit !== null || typeof rule.actual !== 'string'
    || !/^(?:0|[1-9]\d*)(?:\.\d+)?$/.test(rule.actual) || !/[1-9]/.test(rule.actual)) return false
  const references = value.references as unknown[]
  return ROLES.every(role => references.filter(ref => record(ref) && ref.role === role && isBoundUuid(ref.recordId)).length === 1)
    && references.some(ref => record(ref) && ref.role === 'expense-claim' && typeof ref.recordId === 'string'
      && ref.recordId.toLowerCase() === id.toLowerCase())
}
