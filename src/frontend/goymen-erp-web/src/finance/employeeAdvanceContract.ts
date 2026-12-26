/**
 * İP-15 3b-2 — the employee work advance ledger client contract (S28.1–S28.4, S34; FNS-D142). Decoders are strict and fail
 * closed: an unknown status, a malformed amount or a missing field answers null (shown as "malformed"), never a guess.
 */
/** FNS-D252: 'Cancelled' — approved, never paid, cancelled by a second person with a reason. */
export type AdvanceStatus = 'Draft' | 'Approved' | 'Withdrawn' | 'Cancelled'
/** FNS-D249: 'Receivable' opens an employee receivable from a rejected payment (no money moved). */
export type MovementKind = 'Payment' | 'Refund' | 'Receivable'
/** FNS-D252: 'Reversed' — an approved payment from the wrong account reversed before any use. */
export type MovementStatus = 'Pending' | 'Approved' | 'Rejected' | 'Reversed'

export interface Advance {
  readonly id: string
  readonly version: string
  readonly employeeId: string
  readonly currencyId: string
  readonly amount: string
  readonly remaining: string
  readonly description: string
  readonly status: AdvanceStatus
  readonly preparedBy: string
  readonly approvedOn: string | null
  readonly dueOn: string | null
  /** FNS-D258: a work or a travel advance (a label only). */
  readonly purpose: AdvancePurpose
  /** FNS-D249: set only on an employee receivable — the rejected payment it came from (no due day; closes like a paid advance). */
  readonly receivableSource: ReceivableSource | null
  /** FNS-D252: set exactly on a cancelled advance. */
  readonly cancellation: Decision | null
}

/** FNS-D252: who cancelled (or reversed), and why. */
export interface Decision { readonly by: string; readonly reason: string }

export interface ReceivableSource { readonly kind: 'ClaimPayment' | 'ExpensePayment'; readonly paymentId: string }

export type AdvancePurpose = 'Business' | 'Travel'
/** FNS-D258 (ASSUMPTION-FNS-D258-STAGE-1): where the advance stands, derived by the server from the advance and its movements. */
export type AdvanceStage = 'Draft' | 'Withdrawn' | 'AwaitingPayment' | 'Given' | 'Open' | 'PartlySettled' | 'Closed' | 'Refunded' | 'Cancelled'
const STAGES: readonly AdvanceStage[] = ['Draft', 'Withdrawn', 'AwaitingPayment', 'Given', 'Open', 'PartlySettled', 'Closed', 'Refunded', 'Cancelled']

/** kural: what claims closed and what came back as money, shown apart. */
export interface AdvanceListItem {
  readonly advance: Advance; readonly overdueDays: number | null; readonly stage: AdvanceStage
  readonly offsetTotal: string; readonly refundTotal: string
  /** inceleme N3 (FNS-D258): refunds still waiting for the second person, never counted as money back. */
  readonly pendingRefundTotal: string
}

export interface AdvanceLimit { readonly openBalance: string; readonly amount: string; readonly limit: string; readonly total: string; readonly excess: string }

export interface AdvanceApprovalCheck {
  readonly advanceId: string
  readonly missingSettings: readonly string[]
  readonly policyCurrencyMismatch: boolean
  readonly limit: AdvanceLimit | null
  readonly limitExceeded: boolean
  readonly overdueBalance: string
  readonly overdueDays: number | null
}

export interface AdvanceMovement {
  readonly id: string
  readonly advanceId: string
  readonly version: string
  readonly kind: MovementKind
  /** FNS-D258: paid from / refunded into a cash or a bank account. */
  readonly sourceKind: 'Cash' | 'Bank'
  readonly amount: string
  readonly occurredOn: string
  readonly documentNumber: string
  readonly status: MovementStatus
  readonly recordedBy: string
  readonly accountingPending: boolean
  /** FNS-D252: set exactly on a reversed payment. */
  readonly reversal: Decision | null
  /** inceleme B5 (FNS-D258): a bank movement's confirmed bank number (and bulk line); never on a cash movement. */
  readonly bankReferenceNo: string | null; readonly bankLineNo: number | null
  /**
   * kural FNS-D284: a bank payment rejected after its confirmed bank number — the money stayed with the employee (no reversal);
   * the advance stays open on the employee, once, and is not paid again.
   */
  readonly moneyKept: { readonly on: string; readonly basis: 'BankNumberConfirmed' | 'CashPaymentRecorded' } | null
  /** FNS-D284: the reason a refund was recorded with (history). */
  readonly recordReason: string | null
}

/** FNS-D284: a payment that stands as money given to the employee (approved, or rejected with its money kept). */
export const isLivePayment = (item: AdvanceMovement): boolean =>
  (item.kind === 'Payment' || item.kind === 'Receivable') && item.status !== 'Reversed' && (item.status !== 'Rejected' || item.moneyKept !== null)

/** A claim's cash payment (FNS-D142) as the approver needs it; its lines stay on the server's record. */
export interface ClaimPayment {
  readonly id: string
  readonly claimId: string
  readonly employeeId: string
  readonly version: string
  readonly amount: string
  readonly occurredOn: string
  readonly documentNumber: string
  readonly status: MovementStatus
  readonly recordedBy: string
  readonly accountingPending: boolean
  /** FNS-D249: the day a rejection made the amount the employee's receivable (an earlier rejection has none). */
  readonly receivableOn: string | null
}

export interface DecideClaimPaymentBody { readonly movementId: string; readonly expectedVersion: string; readonly approve: boolean; readonly reason: string | null }

export interface SaveAdvanceBody {
  readonly advanceId: string
  readonly expectedVersion: string | null
  readonly employeeId: string
  readonly currencyId: string
  readonly amount: string
  readonly description: string
  readonly purpose: AdvancePurpose
}
export interface ApproveAdvanceBody { readonly advanceId: string; readonly expectedVersion: string }
export interface WithdrawAdvanceBody { readonly advanceId: string; readonly expectedVersion: string; readonly reason: string }
/** FNS-D252. */
export interface CancelAdvanceBody { readonly advanceId: string; readonly expectedVersion: string; readonly reason: string }
export interface RecordMovementBody {
  readonly movementId: string
  readonly advanceId: string
  readonly expectedAdvanceVersion: string
  readonly kind: MovementKind
  readonly sourceKind: 'Cash' | 'Bank'
  readonly treasuryAccountId: string
  readonly amount: string
  readonly occurredOn: string
  /** FNS-D284: a refund's reason (required after a payment rejected with its money kept); omitted otherwise. */
  readonly reason?: string
}
export interface DecideMovementBody { readonly movementId: string; readonly expectedVersion: string; readonly approve: boolean; readonly reason: string | null }
export interface OffsetClaimBody { readonly claimId: string; readonly expectedClaimVersion: string }
/** FNS-D285: the claim's open rest against the receivable of its own rejected payment, by an independent person, once. */
export interface OffsetClaimWithReceivableBody {
  readonly claimId: string; readonly expectedClaimVersion: string; readonly receivableId: string; readonly expectedReceivableVersion: string
}
export interface RecordClaimPaymentBody {
  readonly paymentId: string
  readonly claimId: string
  readonly expectedClaimVersion: string
  readonly sourceKind: 'Cash'
  readonly treasuryAccountId: string
  readonly amount: string
  readonly occurredOn: string
}

export const ADVANCES_PATH = '/finance/employee-advances'
export const ADVANCE_DRAFTS_PATH = `${ADVANCES_PATH}/drafts`
export const ADVANCE_MOVEMENTS_PATH = `${ADVANCES_PATH}/movements`
export const advancePath = (id: string) => `${ADVANCES_PATH}/${encodeURIComponent(id)}`
export const movementDecisionPath = (id: string) => `/finance/employee-advance-movements/${encodeURIComponent(id)}/decision`
export const claimOffsetPath = (claimId: string) => `/finance/expense-claims/${encodeURIComponent(claimId)}/advance-offset`
export const claimReceivableOffsetPath = (claimId: string) => `/finance/expense-claims/${encodeURIComponent(claimId)}/receivable-offset`
export const claimPaymentPath = (claimId: string) => `/finance/expense-claims/${encodeURIComponent(claimId)}/cash-payments`
export const CLAIM_PAYMENTS_PATH = '/finance/expense-claim-payments'
export const claimPaymentDecisionPath = (id: string) => `${CLAIM_PAYMENTS_PATH}/${encodeURIComponent(id)}/decision`

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const AMOUNT = /^(0|[1-9]\d*)(\.\d*[1-9])?$/
const DATE = /^\d{4}-\d\d-\d\d$/
const VERSION = /^[1-9]\d{0,18}$/
const object = (raw: unknown): raw is Record<string, unknown> => raw !== null && typeof raw === 'object' && !Array.isArray(raw)
const guid = (raw: unknown): raw is string => typeof raw === 'string' && GUID.test(raw)
const amount = (raw: unknown): raw is string => typeof raw === 'string' && raw.length <= 64 && AMOUNT.test(raw)
const text = (raw: unknown): raw is string => typeof raw === 'string' && raw.trim().length > 0
const date = (raw: unknown): raw is string => typeof raw === 'string' && DATE.test(raw)
const optionalDate = (raw: unknown): raw is string | null | undefined => raw === null || raw === undefined || date(raw)
const days = (raw: unknown): raw is number | null | undefined => raw === null || raw === undefined || (typeof raw === 'number' && Number.isInteger(raw) && raw >= 1)
const oneOf = <T extends string>(raw: unknown, values: readonly T[]): raw is T => typeof raw === 'string' && (values as readonly string[]).includes(raw)

/** A positive plain decimal as the server stores it (no sign, no exponent, no trailing zero, not zero). */
export const isPositiveAmount = (raw: string): boolean => AMOUNT.test(raw) && raw !== '0'

export function decodeAdvance(raw: unknown): Advance | null {
  if (!object(raw) || !guid(raw.id) || typeof raw.version !== 'string' || !VERSION.test(raw.version) || !guid(raw.employeeId)
    || !guid(raw.currencyId) || !amount(raw.amount) || !amount(raw.remaining) || !text(raw.description)
    || !oneOf(raw.status, ['Draft', 'Approved', 'Withdrawn', 'Cancelled'] as const) || !text(raw.preparedBy)
    || !optionalDate(raw.approvedOn) || !optionalDate(raw.dueOn)
    // inceleme: the server always sends the purpose; a missing one is malformed, never a guessed "Business".
    || !oneOf(raw.purpose, ['Business', 'Travel'] as const)) return null
  const source = raw.receivableSource
  if (source !== undefined && (!object(source) || !oneOf(source.kind, ['ClaimPayment', 'ExpensePayment'] as const)
    || !guid(source.paymentId))) return null
  // FNS-D252: the cancellation comes exactly with the Cancelled status (fail closed on either without the other).
  const cancellation = decodeDecision(raw.cancellation, 'cancelledBy', 'cancelledAtUtc')
  if (cancellation === undefined || (cancellation !== null) !== (raw.status === 'Cancelled')) return null
  return {
    id: raw.id, version: raw.version, employeeId: raw.employeeId, currencyId: raw.currencyId, amount: raw.amount,
    remaining: raw.remaining, description: raw.description, status: raw.status, preparedBy: raw.preparedBy,
    approvedOn: (raw.approvedOn as string | null | undefined) ?? null, dueOn: (raw.dueOn as string | null | undefined) ?? null,
    purpose: raw.purpose,
    receivableSource: source === undefined ? null : (source as unknown as ReceivableSource),
    cancellation,
  }
}

/** Absent → null; present and well formed → the decision; present and malformed → undefined (the caller refuses). */
function decodeDecision(raw: unknown, by: string, at: string): Decision | null | undefined {
  if (raw === undefined) return null
  if (!object(raw) || !text(raw[by]) || typeof raw[at] !== 'string' || Number.isNaN(Date.parse(raw[at] as string)) || !text(raw.reason)) return undefined
  return { by: raw[by] as string, reason: raw.reason as string }
}

export function decodeAdvanceList(raw: unknown): readonly AdvanceListItem[] | null {
  if (!Array.isArray(raw)) return null
  const items: AdvanceListItem[] = []
  for (const item of raw) {
    if (!object(item) || !days(item.overdueDays) || !oneOf(item.stage, STAGES) || !amount(item.offsetTotal)
      || !amount(item.refundTotal) || !amount(item.pendingRefundTotal)) return null
    const advance = decodeAdvance(item.advance)
    if (advance === null) return null
    items.push({ advance, overdueDays: (item.overdueDays as number | null | undefined) ?? null, stage: item.stage,
      offsetTotal: item.offsetTotal, refundTotal: item.refundTotal, pendingRefundTotal: item.pendingRefundTotal })
  }
  return items
}

function decodeLimit(raw: unknown): AdvanceLimit | null {
  if (!object(raw) || !amount(raw.openBalance) || !amount(raw.amount) || !amount(raw.limit) || !amount(raw.total) || !amount(raw.excess)) return null
  return { openBalance: raw.openBalance, amount: raw.amount, limit: raw.limit, total: raw.total, excess: raw.excess }
}

export function decodeApprovalCheck(raw: unknown): AdvanceApprovalCheck | null {
  if (!object(raw) || !guid(raw.advanceId) || !Array.isArray(raw.missingSettings)
    || !raw.missingSettings.every((name) => oneOf(name, ['currency', 'limit', 'openDays'] as const))
    || typeof raw.policyCurrencyMismatch !== 'boolean' || typeof raw.limitExceeded !== 'boolean' || !amount(raw.overdueBalance)
    || !days(raw.overdueDays)) return null
  const limit = raw.limit === null || raw.limit === undefined ? null : decodeLimit(raw.limit)
  if (raw.limit !== null && raw.limit !== undefined && limit === null) return null
  return {
    advanceId: raw.advanceId, missingSettings: raw.missingSettings as string[], policyCurrencyMismatch: raw.policyCurrencyMismatch,
    limit, limitExceeded: raw.limitExceeded, overdueBalance: raw.overdueBalance, overdueDays: (raw.overdueDays as number | null | undefined) ?? null,
  }
}

export function decodeMovement(raw: unknown): AdvanceMovement | null {
  if (!object(raw) || !guid(raw.id) || !guid(raw.advanceId) || typeof raw.version !== 'string' || !VERSION.test(raw.version)
    || !oneOf(raw.kind, ['Payment', 'Refund', 'Receivable'] as const) || !amount(raw.amount) || !date(raw.occurredOn) || !text(raw.documentNumber)
    || !oneOf(raw.status, ['Pending', 'Approved', 'Rejected', 'Reversed'] as const) || !text(raw.recordedBy) || typeof raw.accountingPending !== 'boolean'
    || !oneOf(raw.sourceKind, ['Cash', 'Bank'] as const))
    return null
  // FNS-D252: the reversal comes exactly with the Reversed status, on a payment, with its day.
  const reversal = decodeDecision(raw.reversal, 'reversedBy', 'reversedAtUtc')
  if (reversal === undefined || (reversal !== null) !== (raw.status === 'Reversed')
    || (reversal !== null && (raw.kind !== 'Payment' || !date(raw.reversalOn)))) return null
  // inceleme B5: the bank number only on a bank movement; a line number only with a number (fail closed otherwise).
  // FNS-D284: money kept only on a rejected payment without a reversal day, with its own day and the basis of its source
  // (a cash payment, or a bank payment with its confirmed number); fail closed otherwise.
  const kept = raw.moneyKept ?? null
  if (kept !== null && (!object(kept) || Object.keys(kept).length !== 2 || !date(kept.on)
    || kept.basis !== (raw.sourceKind === 'Cash' ? 'CashPaymentRecorded' : 'BankNumberConfirmed')
    || raw.status !== 'Rejected' || raw.kind !== 'Payment' || (raw.reversalOn ?? null) !== null)) return null
  const recordReason = raw.recordReason ?? null
  if (recordReason !== null && (!text(recordReason) || raw.kind !== 'Refund')) return null
  const bankReferenceNo = raw.bankReferenceNo ?? null
  const bankLineNo = raw.bankLineNo ?? null
  if ((bankReferenceNo !== null && (!text(bankReferenceNo) || raw.sourceKind !== 'Bank'))
    || (bankLineNo !== null && (bankReferenceNo === null || typeof bankLineNo !== 'number' || !Number.isInteger(bankLineNo) || bankLineNo < 1)))
    return null
  return {
    id: raw.id, advanceId: raw.advanceId, version: raw.version, kind: raw.kind, sourceKind: raw.sourceKind, amount: raw.amount, occurredOn: raw.occurredOn,
    documentNumber: raw.documentNumber, status: raw.status, recordedBy: raw.recordedBy, accountingPending: raw.accountingPending,
    reversal, bankReferenceNo: bankReferenceNo as string | null, bankLineNo: bankLineNo as number | null,
    moneyKept: kept === null ? null : { on: kept.on as string, basis: kept.basis as 'BankNumberConfirmed' | 'CashPaymentRecorded' },
    recordReason: recordReason as string | null,
  }
}

export function decodeMovementList(raw: unknown): readonly AdvanceMovement[] | null {
  if (!Array.isArray(raw)) return null
  const items = raw.map(decodeMovement)
  return items.some((item) => item === null) ? null : (items as AdvanceMovement[])
}

export function decodeClaimPayment(raw: unknown): ClaimPayment | null {
  if (!object(raw) || !guid(raw.id) || !guid(raw.claimId) || !guid(raw.employeeId) || typeof raw.version !== 'string'
    || !VERSION.test(raw.version) || !amount(raw.amount) || !date(raw.occurredOn) || !text(raw.documentNumber)
    || !oneOf(raw.status, ['Pending', 'Approved', 'Rejected'] as const) || !text(raw.recordedBy) || typeof raw.accountingPending !== 'boolean'
    || !Array.isArray(raw.lines) || !(raw.receivableOn === undefined || (raw.status === 'Rejected' && date(raw.receivableOn)))) return null
  return {
    id: raw.id, claimId: raw.claimId, employeeId: raw.employeeId, version: raw.version, amount: raw.amount, occurredOn: raw.occurredOn,
    documentNumber: raw.documentNumber, status: raw.status, recordedBy: raw.recordedBy, accountingPending: raw.accountingPending,
    receivableOn: (raw.receivableOn as string | undefined) ?? null,
  }
}

export function decodeClaimPaymentList(raw: unknown): readonly ClaimPayment[] | null {
  if (!Array.isArray(raw)) return null
  const items = raw.map(decodeClaimPayment)
  return items.some((item) => item === null) ? null : (items as ClaimPayment[])
}

/** A command answer: the server's outcome is Succeeded on 200; only the fact that it applied matters to the screen. */
export const decodeCommandApplied = (raw: unknown): true | null => object(raw) && raw.outcome === 'Succeeded' ? true : null
