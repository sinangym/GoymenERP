/**
 * E-18 — the cash account (kasa) master's wire shapes (API-30, `CashAccountMasterV1.cs`), decoded strictly: exact member
 * sets (the OpenAPI schemas `CashAccountMasterPage`, `CashAccountMasterItem`, `CashAccountView`,
 * `CashAccountCurrencyCandidates`, `CashAccountCommandResult`), the verified shell company, bound identities, the
 * server's `long` version as canonical text and the view's own invariants. An answer that does not decode is never
 * shown as data.
 *
 * `./expensePaymentContract.ts#decodeCashAccountList` reads the same list for the payment screens but keeps only what
 * a payment needs (no version, no rejection reason, no ownership); the master needs the whole view, so it decodes the
 * page itself rather than widening that reduced decoder.
 *
 * A cash account holds no balance and no money: nothing here is an amount.
 */

import {
  isBoundUuid,
  isPositiveInt64Text,
  type CommandOutcomeName,
  type Decoded,
  type ValidationIssue,
} from './contract'

export type CashAccountStatus = 'Proposed' | 'Approved' | 'Rejected' | 'Passive'
export type CashAccountStateChange = 'Passivation' | 'Reactivation'

export interface CashAccountView {
  readonly id: string
  readonly companyId: string
  readonly currencyId: string
  readonly displayName: string
  readonly status: CashAccountStatus
  /** True exactly for an approved account (the server's `IsActive`); a passive account is readable, not active. */
  readonly isActive: boolean
  /** The opening rejection's reason; a change rejection's reason is not on the view. */
  readonly rejectionReason: string | null
  /** The passivation or reactivation awaiting its decision; the state does not move until it is approved. */
  readonly pendingChange: CashAccountStateChange | null
  readonly version: string
}

export interface CashAccountMasterItem {
  readonly account: CashAccountView
  /** The caller proposed the account: information only, the server refuses a self-decision. */
  readonly isOwnProposal: boolean
  /** The caller proposed the pending change: information only. */
  readonly isOwnPendingChange: boolean
}

export interface CashAccountMasterPage {
  readonly companyId: string
  readonly items: readonly CashAccountMasterItem[]
}

export interface CashAccountCurrencyCandidate {
  readonly currencyId: string
  readonly code: string
  readonly displayLabel: string
}

export interface CashAccountCurrencyCandidates {
  readonly companyId: string
  readonly items: readonly CashAccountCurrencyCandidate[]
}

export type CashAccountCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: CashAccountView
      readonly isReplay: boolean
      readonly originalCorrelationId: string
      readonly issues: readonly ValidationIssue[]
    }
  | {
      readonly outcome: Exclude<CommandOutcomeName, 'Succeeded'>
      readonly resource: null
      readonly isReplay: boolean
      readonly originalCorrelationId: string
      readonly issues: readonly ValidationIssue[]
    }

/** Exactly `CashAccountProposeRequest`: the company is the server's. */
export interface CashAccountProposeBody {
  readonly displayName: string
  readonly currencyId: string
}

/** Exactly `CashAccountStateChangeBody`: the account and the kind are the route's. */
export interface CashAccountStateChangeBody {
  readonly expectedVersion: string
}

export const CASH_ACCOUNT_VIEW_KEYS = [
  'id', 'companyId', 'currencyId', 'displayName', 'status', 'isActive', 'rejectionReason', 'pendingChange', 'version',
] as const
export const CASH_ACCOUNT_ITEM_KEYS = ['account', 'isOwnProposal', 'isOwnPendingChange'] as const
export const CASH_ACCOUNT_PAGE_KEYS = ['companyId', 'items'] as const
export const CASH_ACCOUNT_CANDIDATE_KEYS = ['currencyId', 'code', 'displayLabel'] as const
export const CASH_ACCOUNT_COMMAND_RESULT_KEYS = ['outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues'] as const
export const CASH_ACCOUNT_STATUSES: readonly CashAccountStatus[] = ['Proposed', 'Approved', 'Rejected', 'Passive']
export const CASH_ACCOUNT_STATE_CHANGES: readonly CashAccountStateChange[] = ['Passivation', 'Reactivation']

const COMMAND_OUTCOMES: readonly CommandOutcomeName[] = [
  'Unavailable', 'Denied', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded',
]

const FAIL = { ok: false } as const
const ok = <T,>(value: T): Decoded<T> => ({ ok: true, value })

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

const isText = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0

/**
 * One account. Beyond the member set, the view must be coherent: active exactly when approved; a pending passivation
 * only on an approved account and a pending reactivation only on a passive one; an opening rejection reason only on
 * a rejected account.
 */
export function decodeCashAccountView(value: unknown, companyId: string): CashAccountView | null {
  if (!isRecord(value) || !hasExactKeys(value, CASH_ACCOUNT_VIEW_KEYS)) return null
  const { id, currencyId, displayName, status, isActive, rejectionReason, pendingChange, version } = value
  if (
    !isBoundUuid(id) ||
    value.companyId !== companyId ||
    !isBoundUuid(currencyId) ||
    !isText(displayName) ||
    typeof status !== 'string' ||
    !(CASH_ACCOUNT_STATUSES as readonly string[]).includes(status) ||
    typeof isActive !== 'boolean' ||
    isActive !== (status === 'Approved') ||
    !(rejectionReason === null || isText(rejectionReason)) ||
    (rejectionReason !== null && status !== 'Rejected') ||
    !(pendingChange === null || (typeof pendingChange === 'string' &&
      (CASH_ACCOUNT_STATE_CHANGES as readonly string[]).includes(pendingChange))) ||
    (pendingChange === 'Passivation' && status !== 'Approved') ||
    (pendingChange === 'Reactivation' && status !== 'Passive') ||
    !isPositiveInt64Text(version)
  ) {
    return null
  }
  return {
    id,
    companyId,
    currencyId,
    displayName,
    status: status as CashAccountStatus,
    isActive,
    rejectionReason,
    pendingChange: pendingChange as CashAccountStateChange | null,
    version,
  }
}

export function decodeCashAccountMasterPage(value: unknown, companyId: string): Decoded<CashAccountMasterPage> {
  if (!isRecord(value) || !hasExactKeys(value, CASH_ACCOUNT_PAGE_KEYS)) return FAIL
  if (!isBoundUuid(companyId) || value.companyId !== companyId || !Array.isArray(value.items)) return FAIL
  const items: CashAccountMasterItem[] = []
  const seen = new Set<string>()
  for (const raw of value.items) {
    if (
      !isRecord(raw) ||
      !hasExactKeys(raw, CASH_ACCOUNT_ITEM_KEYS) ||
      typeof raw.isOwnProposal !== 'boolean' ||
      typeof raw.isOwnPendingChange !== 'boolean'
    ) {
      return FAIL
    }
    const account = decodeCashAccountView(raw.account, companyId)
    if (account === null || seen.has(account.id.toLowerCase())) return FAIL
    // Ownership of a change that is not pending is not a state the server describes.
    if (raw.isOwnPendingChange && account.pendingChange === null) return FAIL
    seen.add(account.id.toLowerCase())
    items.push({ account, isOwnProposal: raw.isOwnProposal, isOwnPendingChange: raw.isOwnPendingChange })
  }
  return ok({ companyId, items })
}

/** Settings' candidates as given: order kept, never filtered or defaulted; an empty list is "no candidates". */
export function decodeCashAccountCurrencyCandidates(value: unknown,
  companyId: string): Decoded<CashAccountCurrencyCandidates> {
  if (!isRecord(value) || !hasExactKeys(value, CASH_ACCOUNT_PAGE_KEYS)) return FAIL
  if (!isBoundUuid(companyId) || value.companyId !== companyId || !Array.isArray(value.items)) return FAIL
  const items: CashAccountCurrencyCandidate[] = []
  const seen = new Set<string>()
  for (const raw of value.items) {
    if (!isRecord(raw) || !hasExactKeys(raw, CASH_ACCOUNT_CANDIDATE_KEYS)) return FAIL
    if (!isBoundUuid(raw.currencyId) || seen.has(raw.currencyId.toLowerCase()) || !isText(raw.code) ||
      !isText(raw.displayLabel)) {
      return FAIL
    }
    seen.add(raw.currencyId.toLowerCase())
    items.push({ currencyId: raw.currencyId, code: raw.code, displayLabel: raw.displayLabel })
  }
  return ok({ companyId, items })
}

export function decodeCashAccountCommandResult(value: unknown, companyId: string): Decoded<CashAccountCommandResult> {
  if (!isRecord(value) || !hasExactKeys(value, CASH_ACCOUNT_COMMAND_RESULT_KEYS)) return FAIL
  if (
    typeof value.outcome !== 'string' ||
    !(COMMAND_OUTCOMES as readonly string[]).includes(value.outcome) ||
    typeof value.isReplay !== 'boolean' ||
    typeof value.originalCorrelationId !== 'string' ||
    // A replay names the first attempt's correlation.
    (value.isReplay && value.originalCorrelationId.length === 0) ||
    !Array.isArray(value.issues)
  ) {
    return FAIL
  }
  const issues: ValidationIssue[] = []
  for (const raw of value.issues) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['field', 'code'])) return FAIL
    if (typeof raw.field !== 'string' || typeof raw.code !== 'string' || raw.code.length === 0) return FAIL
    issues.push({ field: raw.field, code: raw.code })
  }
  const common = { isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId, issues }
  if (value.outcome === 'Succeeded') {
    const resource = decodeCashAccountView(value.resource, companyId)
    return resource === null ? FAIL : ok({ outcome: 'Succeeded', resource, ...common })
  }
  if (value.resource !== null) return FAIL
  return ok({ outcome: value.outcome as Exclude<CommandOutcomeName, 'Succeeded'>, resource: null, ...common })
}
