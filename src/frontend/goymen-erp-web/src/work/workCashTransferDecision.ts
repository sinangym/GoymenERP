import { isBoundUuid } from '../finance/contract'

/**
 * FNS-D208, FNS-D210, FNS-D213, FNS-D215, FNS-D221: a recorded virman (same-currency transfer or currency exchange) waits
 * in Onaylarım for a person other
 * than its recorder. The money already moved when it was recorded. Approve sends no reason; reject sends a trimmed,
 * non-blank reason within the owner's 1000 characters and NO date: the server books the virman's reversal on the rejection
 * day. A waiting virman is version 1. These checks only refuse malformed input; the owner decides.
 */
export const CASH_TRANSFER_WORK_KIND = 'finance.cash-transfer.v1'
export const CASH_TRANSFER_WORK_DECISION_CAPABILITY = 'finance.cash-transfer.work-decision'
export const CASH_TRANSFER_REASON_LIMIT = 1000
const RULE = 'finance.cash-transfer-approval-required'
const ROLES = ['cash-transfer', 'source-account', 'target-account', 'currency'] as const

const record = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)

/** The command body: version 1, no delegation (the owner offers none for this purpose), and approve without a reason or
 * reject with one (never a date). */
export const isCashTransferWorkRequest = (value: Record<string, unknown>): boolean =>
  value.expectedVersion === '1' && value.delegationId === null
  && (value.approve === true ? value.reason === null
    : value.approve === false && typeof value.reason === 'string' && value.reason === value.reason.trim()
      && value.reason.length > 0 && value.reason.length <= CASH_TRANSFER_REASON_LIMIT)

/** The owner's preview: one amount rule, the virman itself, its source and target accounts and its (source) currency; a
 * currency exchange also names its target currency (FNS-D221). Version 1 while it waits, 2 once decided. */
export const validCashTransferPreview = (value: Record<string, unknown>, id: string): boolean => {
  if ((value.sourceVersion !== '1' && value.sourceVersion !== '2') || value.rejectionSupported !== true
    || !Array.isArray(value.rules) || value.rules.length !== 1 || !Array.isArray(value.references)) return false
  const targets = value.references.filter(ref => record(ref) && ref.role === 'target-currency')
  if (value.references.length !== ROLES.length + targets.length || targets.length > 1
    || targets.some(ref => !isBoundUuid((ref as Record<string, unknown>).recordId))) return false
  const rule: unknown = value.rules[0]
  if (!record(rule) || rule.ruleCode !== RULE || rule.threshold !== null || rule.deviation !== null || rule.unit !== null
    || typeof rule.actual !== 'string' || !/^(?:0|[1-9]\d*)(?:\.\d+)?$/.test(rule.actual) || !/[1-9]/.test(rule.actual)) return false
  const references = value.references as unknown[]
  return ROLES.every(role => references.filter(ref => record(ref) && ref.role === role && isBoundUuid(ref.recordId)).length === 1)
    && references.some(ref => record(ref) && ref.role === 'cash-transfer' && typeof ref.recordId === 'string'
      && ref.recordId.toLowerCase() === id.toLowerCase())
}
