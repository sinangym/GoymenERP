import { isBoundUuid, isPositiveInt64Text } from '../finance/contract'

/**
 * E-35 (FNS-D207, FNS-D210, FNS-D211, FNS-D214): a recorded cash receipt waits in Onaylarım for a person other than its
 * recorder. Approve sends no reason; reject sends a trimmed, non-blank reason within the owner's 1000 characters and NO date:
 * the server books the reversal on the rejection day. These checks only refuse malformed input; the owner decides.
 */
export const CASH_RECEIPT_WORK_KIND = 'finance.cash-receipt.v1'
export const CASH_RECEIPT_WORK_DECISION_CAPABILITY = 'finance.cash-receipt.work-decision'
export const CASH_RECEIPT_REASON_LIMIT = 1000
const RULE = 'finance.cash-receipt-approval-required'
const ROLES = ['manual-receipt', 'party', 'company-account', 'cash-account', 'currency'] as const
/** FNS-D263: the chosen purpose (its label is who chose it) and the account's open supplier advances; each at most once. */
const PURPOSE_ROLES: readonly unknown[] = ['receipt-purpose-customer', 'receipt-purpose-advance-refund', 'receipt-purpose-return-refund']
export const OPEN_ADVANCE_ROLE = 'open-supplier-advance'
const MAX_INT64 = '9223372036854775807'

const record = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const version = (value: unknown): value is string => typeof value === 'string' && value === value.trim() && isPositiveInt64Text(value) && value !== MAX_INT64

/** The command body: version, no delegation (the owner offers none for this purpose), and approve without a reason or reject
 * with one (never a date). */
export const isCashReceiptWorkRequest = (value: Record<string, unknown>): boolean =>
  version(value.expectedVersion) && value.delegationId === null
  && (value.approve === true ? value.reason === null
    : value.approve === false && typeof value.reason === 'string' && value.reason === value.reason.trim()
      && value.reason.length > 0 && value.reason.length <= CASH_RECEIPT_REASON_LIMIT)

/** The owner's preview: one amount rule, the receipt itself and its party, account, cash account and currency. */
export const validCashReceiptPreview = (value: Record<string, unknown>, id: string): boolean => {
  if (!version(value.sourceVersion) || value.rejectionSupported !== true || !Array.isArray(value.rules) || value.rules.length !== 1
    || !Array.isArray(value.references) || value.references.filter(ref => !record(ref) || !PURPOSE_ROLES.includes(ref.role) && ref.role !== OPEN_ADVANCE_ROLE).length !== ROLES.length
    || value.references.filter(ref => record(ref) && PURPOSE_ROLES.includes(ref.role)).length > 1
    || value.references.filter(ref => record(ref) && ref.role === OPEN_ADVANCE_ROLE).length > 1) return false
  const rule: unknown = value.rules[0]
  if (!record(rule) || rule.ruleCode !== RULE || rule.threshold !== null || rule.deviation !== null || rule.unit !== null
    || typeof rule.actual !== 'string' || !/^(?:0|[1-9]\d*)(?:\.\d+)?$/.test(rule.actual) || !/[1-9]/.test(rule.actual)) return false
  const references = value.references as unknown[]
  return ROLES.every(role => references.filter(ref => record(ref) && ref.role === role && isBoundUuid(ref.recordId)).length === 1)
    && references.some(ref => record(ref) && ref.role === 'manual-receipt' && typeof ref.recordId === 'string'
      && ref.recordId.toLowerCase() === id.toLowerCase())
}
