import { decodeFinanceDocumentNumber, type FinanceDocumentNumber } from './documentNumber'
/**
 * Finance manual receipt wire contract v1 — runtime decoders and request encoders.
 *
 * SOURCE, pinned exactly: Finance Backend Draft #258 @fb482de
 *   `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/ManualReceiptV1.cs`
 *     (blob 4c8a153)
 *   `src/backend/Modules/Finance/examples/manual-receipt.normal.json` (blob 4d64909)
 *   `src/backend/Modules/Finance/examples/manual-receipt.negative.json` (blob 594f0b9)
 * serialized with `FinanceJson.CreateOptions()`: web camelCase, enums as STRINGS only,
 * `DateOnly` as `YYYY-MM-DD`, unmapped members DISALLOWED, nullable annotations respected.
 *
 * WHAT IS NOT PUBLISHED, and therefore not invented here: HTTP routes, methods, status
 * mappings, the idempotency/replay headers, a platform 403 code, grant names. Reads and
 * commands carry their outcome IN THE BODY (`ReadResult.outcome`, `CommandResult.outcome`);
 * this file decodes bodies and nothing else. The transport is `./port.ts`.
 *
 * Fail-closed rules on top of the C# shapes, each from the contract text:
 *
 *  - unknown members are rejected (`UnmappedMemberHandling.Disallow`), so a v1 client
 *    never renders a field whose meaning it does not know;
 *  - every id is a non-empty UUID (`Guid.Empty` is an identity error server-side);
 *  - source/bank `version` is an opaque non-blank string (`string Version`); only the
 *    profile version is a positive int64 in text (README "Profile versions are positive
 *    server-owned versions … lossless strings"); neither is ever parsed to a number;
 *  - `Visible` ⇔ money present; `Redacted`/`Unavailable` ⇔ money null. A redacted amount
 *    carrying digits is exactly the "hidden in the DOM" leak the spec forbids (§4);
 *  - allocation `Unavailable` ⇔ amount `Unavailable` with no money — never 0 (#258 test
 *    `UnavailableAllocationSerializesWithoutZero`);
 *  - money currency must be the source currency; every company id must be the context
 *    company (list/detail/successful resources "bind server company/source identity");
 *  - `resource` present ⇔ `Found` / `Succeeded`.
 */

import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText, positiveDifference, sameDecimal } from './decimalText'

// ---------------------------------------------------------------------------------
// Wire guards (local on purpose — other lanes' guards belong to their single writers)
// ---------------------------------------------------------------------------------

const UUID_RE = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/
const NIL_UUID = '00000000-0000-0000-0000-000000000000'

export function isBoundUuid(value: unknown): value is string {
  return typeof value === 'string' && UUID_RE.test(value) && value !== NIL_UUID
}

/** Int64.MaxValue — C# `long` profile versions (Settings `ProfileVersionV1.Version`). */
const INT64_MAX = '9223372036854775807'

/**
 * A positive C# `long` as decimal text: no sign, no leading zero, at most Int64.MaxValue.
 * Used ONLY for `ProfileReference.version`, which the Backend converts from a `long`.
 * Compared as text, never parsed: 19-digit values are ordered lexicographically.
 */
export function isPositiveInt64Text(value: unknown): value is string {
  if (typeof value !== 'string' || !/^[1-9][0-9]*$/.test(value) || value.length > INT64_MAX.length) return false
  return value.length < INT64_MAX.length || value <= INT64_MAX
}

/**
 * A source / bank account concurrency token: #258 types it as `string Version` and the
 * validators only require it to be non-blank. It is OPAQUE — `etag-v1` is as valid as
 * `9007199254740993` — carried verbatim, never parsed, never compared numerically.
 */
export function isOpaqueVersion(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

export function isInstant(value: unknown): value is string {
  if (typeof value !== 'string' || value.length > 64) return false
  if (!/^\d{4}-\d{2}-\d{2}T.+(?:Z|[+-]\d{2}:\d{2})$/.test(value)) return false
  return !Number.isNaN(Date.parse(value))
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** Exactly these members — no more, none missing (nullable members must be present). */
function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const actual = Object.keys(value)
  return actual.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

function isNullableText(value: unknown): value is string | null {
  return value === null || typeof value === 'string'
}

// ---------------------------------------------------------------------------------
// Types (mirror ManualReceiptV1.cs)
// ---------------------------------------------------------------------------------

export interface MoneyText {
  readonly amount: string
  readonly currencyId: string
}

export interface ProfileReference {
  readonly profileId: string
  readonly version: string
}

export type SourceStage = 'Draft' | 'Recorded' | 'Reversed'
export type AmountDisclosure = 'Unavailable' | 'Redacted' | 'Visible'

export type AmountView =
  | { readonly disclosure: 'Visible'; readonly money: MoneyText }
  | { readonly disclosure: 'Redacted' | 'Unavailable'; readonly money: null }

export type UnallocatedView =
  | { readonly knowledge: 'Unavailable'; readonly amount: { readonly disclosure: 'Unavailable'; readonly money: null } }
  | { readonly knowledge: 'Known'; readonly amount: AmountView }

export interface BankAccountView {
  readonly id: string
  readonly companyId: string
  readonly currencyId: string
  readonly displayName: string
  readonly isActive: boolean
  readonly isUsableForReceipt: boolean
  readonly version: string
}

export interface BankAccountPage {
  readonly companyId: string
  readonly items: readonly BankAccountView[]
}

export interface SourceSummary {
  readonly id: string
  readonly companyId: string
  readonly sourceNumber: string
  readonly version: string
  readonly stage: SourceStage
  readonly partyId: string
  readonly companyAccountId: string
  readonly treasuryAccountId: string
  readonly currencyId: string
  readonly occurredOn: string
  readonly valueOn: string | null
  readonly amount: AmountView
  /** E-35: present only on a cash receipt; a bank receipt's summary has no such member (the #258 shape). */
  readonly treasuryKind?: 'Cash'
  /** E-35 / FNS-D207: a recorded cash receipt's approval state; absent on a bank receipt and on a cash draft. */
  readonly cashApprovalStatus?: CashReceiptApprovalStatus
}

/** E-35 / FNS-D207, FNS-D211: a recorded cash receipt waits for another person's approval or rejection. */
export type CashReceiptApprovalStatus = 'Pending' | 'Approved' | 'Rejected'

/** E-35: the decision on a recorded cash receipt. Pending has no decider; a rejection keeps its reason. */
export interface CashReceiptApprovalView {
  readonly status: CashReceiptApprovalStatus
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly rejectionReason: string | null
}

/**
 * DEC-FIN-014 customer POS collection. Who bears the bank's commission is decided per transaction;
 * `Customer` is recorded, not applied (a charge to the customer needs its own document — OPEN-016).
 */
export type PosCommissionBearer = 'Company' | 'Customer'

/**
 * The POS facts of a source. The GROSS is `source.amount` (the customer's debt closes at it); the
 * commission and the bank net are separate facts that follow the gross's disclosure exactly.
 */
export interface PosCollectionView {
  readonly commissionBearer: PosCommissionBearer
  readonly commission: AmountView
  readonly bankNet: AmountView
}

export interface FinanceAllocationPosition {
  readonly partyId: string
  readonly companyAccountId: string
  readonly availableAmount: string
  readonly assignmentVersion: string
  readonly transferId: string | null
}

export interface SourceDetail {
  readonly documentNumber?: FinanceDocumentNumber
  readonly source: SourceSummary
  readonly profile: ProfileReference
  readonly bankReference: string | null
  readonly description: string | null
  readonly recordedAtUtc: string | null
  readonly reversalSourceId: string | null
  readonly reversesSourceId: string | null
  readonly unallocated: UnallocatedView
  /** Present only on a POS collection; a bank transfer's body has no `pos` member at all (the #258 shape). */
  readonly pos: PosCollectionView | null
  readonly allocationPositions?: readonly FinanceAllocationPosition[]
  /** E-35: present exactly when the summary carries `cashApprovalStatus`, with the same status. */
  readonly cashApproval?: CashReceiptApprovalView
  /**
   * AG-078: present only on the receipt a cheque / note collection created; `instrumentId` null means the link is not
   * known (still a collection). Absent on every other receipt.
   */
  readonly collectedInstrument?: { readonly instrumentId: string | null }
  /** FNS-D263: what the money is for and who said so; absent when nobody did. */
  readonly purpose?: ReceiptPurpose
  readonly purposeChosenBy?: string
  /** The supplier advance (payment) this money pays back, and the part of it that is that refund once recorded. */
  readonly refundsAdvanceId?: string
  readonly advanceRefund?: AmountView
  /** The part that may be an advance refund and closes no invoice until it is explained. */
  readonly underAdvanceReview?: AmountView
  /** The open advances confirmed with "müşteri tahsilatı", and the account's open advances now. */
  readonly confirmedOpenAdvance?: AmountView
  readonly openAdvance?: AmountView
  /** FNS-D312: the supplier return this money pays, and the part of it that does once recorded. */
  readonly refundsReturnId?: string
  readonly returnRefund?: AmountView
}

export type ReceiptPurpose = 'CustomerReceipt' | 'SupplierAdvanceRefund' | 'SupplierReturnRefund'

export interface ReceiptOpenAdvance {
  readonly paymentId: string
  readonly occurredOn: string
  readonly bankReference: string | null
  readonly description: string | null
  readonly orderLinked: boolean
  readonly amount: AmountView
  readonly left: AmountView
}

/** FNS-D263: `GET /finance/manual-receipts/open-advances` — the account's open supplier advances in one currency. */
export interface ReceiptOpenAdvances {
  readonly total: AmountView
  readonly items: readonly ReceiptOpenAdvance[]
  /** FNS-D312: supplier returns still to be paid back; empty when the server names none. */
  readonly returns: readonly ReceiptOpenReturn[]
}

export interface ReceiptOpenReturn {
  readonly returnId: string
  readonly documentId: string
  readonly businessDate: string
  readonly amount: AmountView
  readonly left: AmountView
}

const ADVANCE_AMOUNT_KEYS = ['advanceRefund', 'underAdvanceReview', 'confirmedOpenAdvance', 'openAdvance', 'returnRefund'] as const
const ADVANCE_KEYS = ['purpose', 'purposeChosenBy', 'refundsAdvanceId', 'refundsReturnId', ...ADVANCE_AMOUNT_KEYS] as const

/** The FNS-D263 members of a receipt detail, each absent when there is none; null when they do not belong together. */
function decodeReceiptPurpose(value: Record<string, unknown>, currencyId: string): Partial<SourceDetail> | null {
  const has = (key: string) => Object.hasOwn(value, key)
  const { purpose, purposeChosenBy, refundsAdvanceId, refundsReturnId } = value
  if (has('purpose') ? purpose !== 'CustomerReceipt' && purpose !== 'SupplierAdvanceRefund' && purpose !== 'SupplierReturnRefund'
    : has('purposeChosenBy')) return null
  if (has('purpose') && (typeof purposeChosenBy !== 'string' || purposeChosenBy.trim().length === 0)) return null
  if (has('refundsAdvanceId') !== (purpose === 'SupplierAdvanceRefund') || (has('refundsAdvanceId') && !isBoundUuid(refundsAdvanceId))) return null
  if (has('refundsReturnId') !== (purpose === 'SupplierReturnRefund') || (has('refundsReturnId') && !isBoundUuid(refundsReturnId))
    || (has('returnRefund') && purpose !== 'SupplierReturnRefund')) return null
  if ((has('advanceRefund') && purpose !== 'SupplierAdvanceRefund') || (has('confirmedOpenAdvance') && purpose !== 'CustomerReceipt')) return null
  const amounts: Partial<Record<(typeof ADVANCE_AMOUNT_KEYS)[number], AmountView>> = {}
  for (const key of ADVANCE_AMOUNT_KEYS) {
    if (!has(key)) continue
    const amount = decodeAmountView(value[key], currencyId, true)
    if (amount === null) return null
    amounts[key] = amount
  }
  return {
    ...(has('purpose') ? { purpose: purpose as ReceiptPurpose, purposeChosenBy: purposeChosenBy as string } : {}),
    ...(has('refundsAdvanceId') ? { refundsAdvanceId: refundsAdvanceId as string } : {}),
    ...(has('refundsReturnId') ? { refundsReturnId: refundsReturnId as string } : {}),
    ...amounts,
  }
}

export function decodeReceiptOpenAdvances(companyAccountId: string, currencyId: string): (value: unknown) => Decoded<ReceiptOpenAdvances> {
  return (value) => {
    if (!isRecord(value) || !hasExactKeys(value, ['companyAccountId', 'currencyId', 'total', 'items', ...(Object.hasOwn(value, 'returns') ? ['returns'] : [])])
      || value.companyAccountId !== companyAccountId || value.currencyId !== currencyId || !Array.isArray(value.items)) return FAIL
    const total = decodeAmountView(value.total, currencyId, true)
    if (total === null) return FAIL
    const items: ReceiptOpenAdvance[] = []
    for (const item of value.items as unknown[]) {
      if (!isRecord(item) || !hasExactKeys(item, ['paymentId', 'occurredOn', 'bankReference', 'description', 'orderLinked', 'amount', 'left'])
        || !isBoundUuid(item.paymentId) || typeof item.occurredOn !== 'string' || !isDateOnly(item.occurredOn)
        || !isNullableText(item.bankReference) || !isNullableText(item.description) || typeof item.orderLinked !== 'boolean') return FAIL
      const amount = decodeAmountView(item.amount, currencyId, true)
      const left = decodeAmountView(item.left, currencyId, true)
      if (amount === null || left === null) return FAIL
      items.push({ paymentId: item.paymentId, occurredOn: item.occurredOn, bankReference: item.bankReference,
        description: item.description, orderLinked: item.orderLinked, amount, left })
    }
    if (!Object.hasOwn(value, 'returns')) return ok({ total, items, returns: [] })
    if (!Array.isArray(value.returns) || value.returns.length === 0) return FAIL
    const returns: ReceiptOpenReturn[] = []
    for (const item of value.returns as unknown[]) {
      if (!isRecord(item) || !hasExactKeys(item, ['returnId', 'documentId', 'businessDate', 'amount', 'left'])
        || !isBoundUuid(item.returnId) || !isBoundUuid(item.documentId) || typeof item.businessDate !== 'string' || !isDateOnly(item.businessDate)) return FAIL
      const amount = decodeAmountView(item.amount, currencyId, true)
      const left = decodeAmountView(item.left, currencyId, true)
      if (amount === null || left === null) return FAIL
      returns.push({ returnId: item.returnId, documentId: item.documentId, businessDate: item.businessDate, amount, left })
    }
    return ok({ total, items, returns })
  }
}

export type ReversalProposalStatus = 'Pending' | 'Approved' | 'Rejected'

export interface ReversalProposalView {
  readonly id: string
  readonly originalSourceId: string
  readonly occurredOn: string
  readonly reason: string
  readonly status: ReversalProposalStatus
  readonly proposedBy: string
  readonly proposedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly reversalSourceId: string | null
  readonly version: string
}

export interface ReversalProposalPage {
  readonly items: readonly ReversalProposalView[]
}

export type ReversalProposalCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: ReversalProposalView
      readonly isReplay: boolean
      readonly originalCorrelationId: string
      readonly issues: readonly ValidationIssue[]
    }
  | {
      readonly outcome: 'Unavailable' | 'Denied' | 'ValidationFailed' | 'VersionConflict' | 'IdempotencyConflict'
      readonly resource: null
      readonly isReplay: boolean
      readonly originalCorrelationId: string
      readonly issues: readonly ValidationIssue[]
    }

export interface SourcePage {
  readonly companyId: string
  readonly items: readonly SourceSummary[]
  readonly nextCursor: string | null
}

export type ReadOutcome = 'Unavailable' | 'Denied' | 'NotFound' | 'Found'

export type ReadResult<T> =
  | { readonly outcome: 'Found'; readonly resource: T }
  | { readonly outcome: 'Unavailable' | 'Denied' | 'NotFound'; readonly resource: null }

export interface ValidationIssue {
  readonly field: string
  readonly code: string
}

export type CommandOutcomeName =
  | 'Unavailable'
  | 'Denied'
  | 'ValidationFailed'
  | 'VersionConflict'
  | 'IdempotencyConflict'
  | 'Succeeded'

export type CommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: SourceDetail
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

export type Decoded<T> = { readonly ok: true; readonly value: T } | { readonly ok: false }

const FAIL = { ok: false } as const
function ok<T>(value: T): Decoded<T> {
  return { ok: true, value }
}

// ---------------------------------------------------------------------------------
// Decoders
// ---------------------------------------------------------------------------------

function decodeMoney(value: unknown, currencyId: string, allowZero: boolean): MoneyText | null {
  if (!isRecord(value) || !hasExactKeys(value, ['amount', 'currencyId'])) return null
  const amountOk = allowZero ? isNonNegativeDecimalText(value.amount) : isPositiveDecimalText(value.amount)
  if (!amountOk || value.currencyId !== currencyId) return null
  return { amount: value.amount as string, currencyId }
}

function decodeAmountView(value: unknown, currencyId: string, allowZero: boolean): AmountView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['disclosure', 'money'])) return null
  if (value.disclosure === 'Visible') {
    const money = decodeMoney(value.money, currencyId, allowZero)
    return money === null ? null : { disclosure: 'Visible', money }
  }
  if ((value.disclosure === 'Redacted' || value.disclosure === 'Unavailable') && value.money === null) {
    return { disclosure: value.disclosure, money: null }
  }
  return null
}

function decodeUnallocated(value: unknown, currencyId: string): UnallocatedView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['knowledge', 'amount'])) return null
  const amount = decodeAmountView(value.amount, currencyId, true)
  if (amount === null) return null
  if (value.knowledge === 'Unavailable') {
    return amount.disclosure === 'Unavailable'
      ? { knowledge: 'Unavailable', amount: { disclosure: 'Unavailable', money: null } }
      : null
  }
  if (value.knowledge === 'Known') {
    return amount.disclosure === 'Unavailable' ? null : { knowledge: 'Known', amount }
  }
  return null
}

function decodeProfile(value: unknown): ProfileReference | null {
  if (!isRecord(value) || !hasExactKeys(value, ['profileId', 'version'])) return null
  if (!isBoundUuid(value.profileId) || !isPositiveInt64Text(value.version)) return null
  return { profileId: value.profileId, version: value.version }
}

const STAGES: readonly string[] = ['Draft', 'Recorded', 'Reversed']

const SUMMARY_KEYS = [
  'id', 'companyId', 'sourceNumber', 'version', 'stage', 'partyId', 'companyAccountId',
  'treasuryAccountId', 'currencyId', 'occurredOn', 'valueOn', 'amount',
] as const

const CASH_APPROVAL_STATUSES: readonly string[] = ['Pending', 'Approved', 'Rejected']

function decodeSummary(value: unknown, companyId: string): SourceSummary | null {
  if (!isRecord(value)) return null
  // E-35: a cash receipt adds `treasuryKind: "Cash"` and, once recorded, its approval state; a bank receipt adds neither.
  const cash = Object.hasOwn(value, 'treasuryKind')
  const approval = Object.hasOwn(value, 'cashApprovalStatus')
  if (!hasExactKeys(value, [...SUMMARY_KEYS, ...(cash ? ['treasuryKind'] : []), ...(approval ? ['cashApprovalStatus'] : [])])) return null
  if ((cash && value.treasuryKind !== 'Cash') || (approval && (!cash || value.stage === 'Draft'
    || typeof value.cashApprovalStatus !== 'string' || !CASH_APPROVAL_STATUSES.includes(value.cashApprovalStatus)))) return null
  const v = value
  if (
    !isBoundUuid(v.id) ||
    v.companyId !== companyId ||
    typeof v.sourceNumber !== 'string' ||
    v.sourceNumber.trim().length === 0 ||
    !isOpaqueVersion(v.version) ||
    typeof v.stage !== 'string' ||
    !STAGES.includes(v.stage) ||
    !isBoundUuid(v.partyId) ||
    !isBoundUuid(v.companyAccountId) ||
    !isBoundUuid(v.treasuryAccountId) ||
    !isBoundUuid(v.currencyId) ||
    typeof v.occurredOn !== 'string' ||
    !isDateOnly(v.occurredOn) ||
    !(v.valueOn === null || (typeof v.valueOn === 'string' && isDateOnly(v.valueOn)))
  ) {
    return null
  }
  const amount = decodeAmountView(v.amount, v.currencyId, false)
  if (amount === null) return null
  return {
    id: v.id,
    companyId,
    sourceNumber: v.sourceNumber,
    version: v.version,
    stage: v.stage as SourceStage,
    partyId: v.partyId,
    companyAccountId: v.companyAccountId,
    treasuryAccountId: v.treasuryAccountId,
    currencyId: v.currencyId,
    occurredOn: v.occurredOn,
    valueOn: v.valueOn as string | null,
    amount,
    ...(cash ? { treasuryKind: 'Cash' as const } : {}),
    ...(approval ? { cashApprovalStatus: v.cashApprovalStatus as CashReceiptApprovalStatus } : {}),
  }
}

/**
 * E-35: Pending carries no decider; Approved names who and when; Rejected names who, when and why, or — when its
 * rejection record cannot be read — nothing at all. Anything in between is not a decision this screen can show.
 */
function decodeCashApproval(value: unknown, status: CashReceiptApprovalStatus): CashReceiptApprovalView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['status', 'decidedBy', 'decidedAtUtc', 'rejectionReason'])) return null
  if (value.status !== status || !isNullableText(value.decidedBy) || !isNullableText(value.rejectionReason)
    || !(value.decidedAtUtc === null || isInstant(value.decidedAtUtc))) return null
  const decided = value.decidedBy !== null && value.decidedAtUtc !== null
  const silent = value.decidedBy === null && value.decidedAtUtc === null
  const valid = status === 'Pending' ? silent && value.rejectionReason === null
    : status === 'Approved' ? decided && value.rejectionReason === null
      : (decided && value.rejectionReason !== null) || (silent && value.rejectionReason === null)
  return valid ? { status, decidedBy: value.decidedBy, decidedAtUtc: value.decidedAtUtc as string | null, rejectionReason: value.rejectionReason } : null
}

const DETAIL_KEYS = [
  'source', 'profile', 'bankReference', 'description', 'recordedAtUtc',
  'reversalSourceId', 'reversesSourceId', 'unallocated',
] as const

const POS_DETAIL_KEYS = [...DETAIL_KEYS, 'pos'] as const

const POS_BEARERS: readonly string[] = ['Company', 'Customer']

/**
 * DEC-FIN-014, fail-closed: a known bearer; commission (zero allowed) and net (positive) in the
 * source currency with the SAME disclosure as the gross; and when visible, gross = commission + net
 * exactly — three amounts that disagree are not shown as money.
 */
function decodePos(value: unknown, gross: AmountView, currencyId: string): PosCollectionView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['commissionBearer', 'commission', 'bankNet'])) return null
  if (typeof value.commissionBearer !== 'string' || !POS_BEARERS.includes(value.commissionBearer)) return null
  const commission = decodeAmountView(value.commission, currencyId, true)
  const bankNet = decodeAmountView(value.bankNet, currencyId, false)
  if (commission === null || bankNet === null) return null
  if (commission.disclosure !== gross.disclosure || bankNet.disclosure !== gross.disclosure) return null
  if (gross.disclosure === 'Visible' && commission.disclosure === 'Visible' && bankNet.disclosure === 'Visible') {
    const derived = positiveDifference(gross.money.amount, commission.money.amount)
    if (derived === null || !sameDecimal(derived, bankNet.money.amount)) return null
  }
  return { commissionBearer: value.commissionBearer as PosCommissionBearer, commission, bankNet }
}

/** Server-owned available positions; this decoder does not derive or sum money. */
export function decodeAllocationPositions(value: unknown, originalPartyId: string,
  originalAccountId: string, requireOriginal = true): readonly FinanceAllocationPosition[] | null {
  if (!Array.isArray(value) || value.length === 0) return null
  const accounts = new Set<string>()
  let originals = 0
  for (const item of value) {
    if (!isRecord(item) || !hasExactKeys(item, ['partyId', 'companyAccountId', 'availableAmount', 'assignmentVersion', 'transferId'])
      || !isBoundUuid(item.partyId) || !isBoundUuid(item.companyAccountId) || !isNonNegativeDecimalText(item.availableAmount)
      || accounts.has(item.companyAccountId)) return null
    accounts.add(item.companyAccountId)
    if (item.companyAccountId === originalAccountId) {
      if (item.partyId !== originalPartyId || item.assignmentVersion !== '0' || item.transferId !== null) return null
      originals += 1
    } else if (!isPositiveInt64Text(item.assignmentVersion) || !isBoundUuid(item.transferId)) return null
  }
  return (!requireOriginal || originals === 1) ? value as FinanceAllocationPosition[] : null
}

export function decodeSourceDetail(value: unknown, companyId: string): Decoded<SourceDetail> {
  if (!isRecord(value)) return FAIL
  const keys = value.pos === undefined ? DETAIL_KEYS : POS_DETAIL_KEYS
  const metadataKeys = value.allocationPositions === undefined ? keys : [...keys, 'allocationPositions']
  const numberedKeys = Object.hasOwn(value, 'documentNumber') ? [...metadataKeys, 'documentNumber'] : metadataKeys
  const hasCashApproval = Object.hasOwn(value, 'cashApproval')
  const approvalKeys = hasCashApproval ? [...numberedKeys, 'cashApproval'] : numberedKeys
  const hasCollectedInstrument = Object.hasOwn(value, 'collectedInstrument')
  if (!hasExactKeys(value, [...approvalKeys, ...(hasCollectedInstrument ? ['collectedInstrument'] : []),
    ...ADVANCE_KEYS.filter((key) => Object.hasOwn(value, key))])) return FAIL
  if (hasCollectedInstrument && !(isRecord(value.collectedInstrument) && hasExactKeys(value.collectedInstrument, ['instrumentId'])
    && (value.collectedInstrument.instrumentId === null || isBoundUuid(value.collectedInstrument.instrumentId)))) return FAIL
  const documentNumber = decodeFinanceDocumentNumber(value.documentNumber)
  if (documentNumber === null) return FAIL
  const source = decodeSummary(value.source, companyId)
  const profile = decodeProfile(value.profile)
  if (source === null || profile === null || documentNumber !== undefined
    && (source.stage === 'Draft' || source.sourceNumber !== documentNumber.number || value.recordedAtUtc === null)) return FAIL
  const purposeFacts = decodeReceiptPurpose(value, source.currencyId)
  if (purposeFacts === null) return FAIL
  // E-35: the approval is there exactly when the summary names its status, and they agree; a cash receipt has no POS.
  const cashApproval = source.cashApprovalStatus === undefined ? undefined : decodeCashApproval(value.cashApproval, source.cashApprovalStatus)
  if (hasCashApproval !== (source.cashApprovalStatus !== undefined) || cashApproval === null
    || (source.treasuryKind === 'Cash' && value.pos !== undefined && value.pos !== null)) return FAIL
  const unallocated = decodeUnallocated(value.unallocated, source.currencyId)
  // An explicit `pos: null` is the bank transfer too; a present `pos` must be a whole POS fact set.
  const pos = value.pos === undefined || value.pos === null ? null : decodePos(value.pos, source.amount, source.currencyId)
  if (value.pos !== undefined && value.pos !== null && pos === null) return FAIL
  if (
    unallocated === null ||
    !isNullableText(value.bankReference) ||
    !isNullableText(value.description) ||
    !(value.recordedAtUtc === null || isInstant(value.recordedAtUtc)) ||
    !(value.reversalSourceId === null || isBoundUuid(value.reversalSourceId)) ||
    !(value.reversesSourceId === null || isBoundUuid(value.reversesSourceId))
  ) {
    return FAIL
  }
  const positions = value.allocationPositions === undefined ? undefined
    : decodeAllocationPositions(value.allocationPositions, source.partyId, source.companyAccountId)
  if (positions === null || (positions !== undefined && (source.stage !== 'Recorded'
    || source.amount.disclosure !== 'Visible' || unallocated.knowledge !== 'Known'
    || unallocated.amount.disclosure !== 'Visible' || value.reversalSourceId !== null || value.reversesSourceId !== null))) return FAIL
  return ok({
    source,
    profile,
    bankReference: value.bankReference,
    description: value.description,
    recordedAtUtc: value.recordedAtUtc as string | null,
    reversalSourceId: value.reversalSourceId as string | null,
    reversesSourceId: value.reversesSourceId as string | null,
    unallocated,
    pos,
    ...(positions === undefined ? {} : { allocationPositions: positions }),
    ...(documentNumber === undefined ? {} : { documentNumber }),
    ...(cashApproval === undefined ? {} : { cashApproval }),
    ...(hasCollectedInstrument ? { collectedInstrument: { instrumentId: (value.collectedInstrument as { instrumentId: string | null }).instrumentId } } : {}),
    ...purposeFacts,
  })
}

/**
 * A detail read answers ONE source. A well-formed body about another source of the same
 * company is not that answer and is refused like any other malformed response.
 */
export function decodeSourceDetailFor(sourceId: string): (value: unknown, companyId: string) => Decoded<SourceDetail> {
  return (value, companyId) => {
    const decoded = decodeSourceDetail(value, companyId)
    return decoded.ok && decoded.value.source.id === sourceId ? decoded : FAIL
  }
}

const REVERSAL_PROPOSAL_KEYS = [
  'id', 'originalSourceId', 'occurredOn', 'reason', 'status', 'proposedBy', 'proposedAtUtc',
  'decidedBy', 'decidedAtUtc', 'decisionReason', 'reversalSourceId', 'version',
] as const

export function decodeReversalProposal(value: unknown, dateValidator: (value: string) => boolean = isDateOnly): Decoded<ReversalProposalView> {
  if (!isRecord(value) || !hasExactKeys(value, REVERSAL_PROPOSAL_KEYS)) return FAIL
  if (
    !isBoundUuid(value.id) ||
    !isBoundUuid(value.originalSourceId) ||
    typeof value.occurredOn !== 'string' || !dateValidator(value.occurredOn) ||
    typeof value.reason !== 'string' || value.reason.trim() !== value.reason || value.reason.length === 0 ||
    !['Pending', 'Approved', 'Rejected'].includes(value.status as string) ||
    typeof value.proposedBy !== 'string' || value.proposedBy.length === 0 ||
    !isInstant(value.proposedAtUtc) ||
    !(value.decidedBy === null || (typeof value.decidedBy === 'string' && value.decidedBy.length > 0)) ||
    !(value.decidedAtUtc === null || isInstant(value.decidedAtUtc)) ||
    !(value.decisionReason === null || (typeof value.decisionReason === 'string' && value.decisionReason.length > 0)) ||
    !(value.reversalSourceId === null || isBoundUuid(value.reversalSourceId)) ||
    typeof value.version !== 'string' || value.version.trim() !== value.version || value.version.length === 0
  ) return FAIL

  const status = value.status as ReversalProposalStatus
  const pendingShape = value.decidedBy === null && value.decidedAtUtc === null
    && value.decisionReason === null && value.reversalSourceId === null
  const approvedShape = value.decidedBy !== null && value.decidedAtUtc !== null
    && value.decisionReason === null && value.reversalSourceId !== null
  const rejectedShape = value.decidedBy !== null && value.decidedAtUtc !== null
    && value.decisionReason !== null && value.reversalSourceId === null
  if ((status === 'Pending' && !pendingShape) || (status === 'Approved' && !approvedShape)
    || (status === 'Rejected' && !rejectedShape)) return FAIL

  return ok({
    id: value.id as string,
    originalSourceId: value.originalSourceId as string,
    occurredOn: value.occurredOn as string,
    reason: value.reason,
    status,
    proposedBy: value.proposedBy,
    proposedAtUtc: value.proposedAtUtc as string,
    decidedBy: value.decidedBy as string | null,
    decidedAtUtc: value.decidedAtUtc as string | null,
    decisionReason: value.decisionReason as string | null,
    reversalSourceId: value.reversalSourceId as string | null,
    version: value.version,
  })
}

export function decodeReversalProposalPage(value: unknown): Decoded<ReversalProposalPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['items']) || !Array.isArray(value.items)) return FAIL
  const items: ReversalProposalView[] = []
  for (const raw of value.items) {
    const decoded = decodeReversalProposal(raw)
    if (!decoded.ok) return FAIL
    items.push(decoded.value)
  }
  return ok({ items })
}

export function decodeReversalProposalCommandResult(value: unknown): Decoded<ReversalProposalCommandResult> {
  if (!isRecord(value) || !hasExactKeys(value,
    ['outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues'])) return FAIL
  if (typeof value.outcome !== 'string' || !COMMAND_OUTCOMES.includes(value.outcome)
    || typeof value.isReplay !== 'boolean' || typeof value.originalCorrelationId !== 'string'
    || (value.isReplay && value.originalCorrelationId.length === 0) || !Array.isArray(value.issues)) return FAIL
  const issues: ValidationIssue[] = []
  for (const raw of value.issues) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['field', 'code'])
      || typeof raw.field !== 'string' || typeof raw.code !== 'string' || raw.code.length === 0) return FAIL
    issues.push({ field: raw.field, code: raw.code })
  }
  const common = { isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId, issues }
  if (value.outcome === 'Succeeded') {
    const resource = decodeReversalProposal(value.resource)
    return resource.ok ? ok({ outcome: 'Succeeded', resource: resource.value, ...common }) : FAIL
  }
  if (value.resource !== null) return FAIL
  return ok({ outcome: value.outcome as Exclude<ReversalProposalCommandResult['outcome'], 'Succeeded'>,
    resource: null, ...common })
}

export function decodeSourcePage(value: unknown, companyId: string): Decoded<SourcePage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'items', 'nextCursor'])) return FAIL
  if (value.companyId !== companyId || !Array.isArray(value.items)) return FAIL
  if (!(value.nextCursor === null || (typeof value.nextCursor === 'string' && value.nextCursor.length > 0))) {
    return FAIL
  }
  const items: SourceSummary[] = []
  for (const raw of value.items) {
    const item = decodeSummary(raw, companyId)
    if (item === null) return FAIL
    items.push(item)
  }
  return ok({ companyId, items, nextCursor: value.nextCursor })
}

const BANK_KEYS = ['id', 'companyId', 'currencyId', 'displayName', 'isActive', 'isUsableForReceipt', 'version'] as const

export function decodeBankAccountPage(value: unknown, companyId: string): Decoded<BankAccountPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'items'])) return FAIL
  if (value.companyId !== companyId || !Array.isArray(value.items)) return FAIL
  const items: BankAccountView[] = []
  for (const raw of value.items) {
    if (!isRecord(raw) || !hasExactKeys(raw, BANK_KEYS)) return FAIL
    if (
      !isBoundUuid(raw.id) ||
      raw.companyId !== companyId ||
      !isBoundUuid(raw.currencyId) ||
      typeof raw.displayName !== 'string' ||
      raw.displayName.trim().length === 0 ||
      typeof raw.isActive !== 'boolean' ||
      typeof raw.isUsableForReceipt !== 'boolean' ||
      !isOpaqueVersion(raw.version)
    ) {
      return FAIL
    }
    items.push({
      id: raw.id,
      companyId,
      currencyId: raw.currencyId,
      displayName: raw.displayName,
      isActive: raw.isActive,
      isUsableForReceipt: raw.isUsableForReceipt,
      version: raw.version,
    })
  }
  return ok({ companyId, items })
}

const READ_OUTCOMES: readonly string[] = ['Unavailable', 'Denied', 'NotFound', 'Found']

export function decodeReadResult<T>(
  value: unknown,
  decodeResource: (resource: unknown) => Decoded<T>,
): Decoded<ReadResult<T>> {
  if (!isRecord(value) || !hasExactKeys(value, ['outcome', 'resource'])) return FAIL
  if (typeof value.outcome !== 'string' || !READ_OUTCOMES.includes(value.outcome)) return FAIL
  if (value.outcome !== 'Found') {
    return value.resource === null
      ? ok({ outcome: value.outcome as 'Unavailable' | 'Denied' | 'NotFound', resource: null })
      : FAIL
  }
  const resource = decodeResource(value.resource)
  return resource.ok ? ok({ outcome: 'Found', resource: resource.value }) : FAIL
}

const COMMAND_OUTCOMES: readonly string[] = [
  'Unavailable', 'Denied', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded',
]

export function decodeCommandResult(value: unknown, companyId: string): Decoded<CommandResult> {
  if (!isRecord(value) || !hasExactKeys(value, ['outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues'])) {
    return FAIL
  }
  if (
    typeof value.outcome !== 'string' ||
    !COMMAND_OUTCOMES.includes(value.outcome) ||
    typeof value.isReplay !== 'boolean' ||
    typeof value.originalCorrelationId !== 'string' ||
    // A replay names the first attempt's correlation. A status-only answer (403 Denied, 503
    // Unavailable, restated by the HTTP port) carries none, and is still a definite outcome.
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
    const resource = decodeSourceDetail(value.resource, companyId)
    return resource.ok ? ok({ outcome: 'Succeeded', resource: resource.value, ...common }) : FAIL
  }
  if (value.resource !== null) return FAIL
  return ok({ outcome: value.outcome as Exclude<CommandOutcomeName, 'Succeeded'>, resource: null, ...common })
}

// ---------------------------------------------------------------------------------
// Request encoders — exact member sets of DraftSaveRequest / RecordRequest / ReverseRequest
// ---------------------------------------------------------------------------------

/** DEC-FIN-014: the typed POS facts. The bank net is never sent — the server derives gross − commission. */
export interface PosCollectionInput {
  readonly commissionAmount: string
  readonly commissionBearer: PosCommissionBearer
}

export interface ReceiptPreparation {
  readonly partyId: string
  readonly companyAccountId: string
  readonly treasuryAccountId: string
  readonly money: MoneyText
  readonly profile: ProfileReference
  readonly occurredOn: string
  readonly valueOn: string | null
  readonly bankReference: string | null
  readonly description: string | null
  /** Only on a POS collection (then `money.amount` is the GROSS); omitted for a bank transfer, never `null`. */
  readonly pos?: PosCollectionInput
  /** E-35 / FNS-D206: only a cash receipt sends `Cash`; a bank receipt omits the member (its idempotency hash is unchanged). */
  readonly treasuryKind?: 'Cash'
  /** FNS-D263: omitted while nobody has said what the money is for. */
  readonly purpose?: ReceiptPurpose
  readonly refundsAdvanceId?: string
  /** FNS-D312: with `SupplierReturnRefund`, the return it pays. */
  readonly refundsReturnId?: string
  /** With `CustomerReceipt` on an account with open advances: their total as shown and confirmed. */
  readonly confirmedOpenAdvance?: string
}

/** Create sends `draftId` and `expectedVersion` both null; update sends both (README). */
export type DraftIdentity =
  | { readonly draftId: null; readonly expectedVersion: null }
  | { readonly draftId: string; readonly expectedVersion: string }

export interface DraftSaveRequest {
  readonly draftId: string | null
  readonly expectedVersion: string | null
  readonly preparation: ReceiptPreparation
}

export interface RecordRequest {
  readonly draftId: string
  readonly expectedVersion: string
}

export interface ReverseRequest {
  readonly sourceId: string
  readonly expectedVersion: string
  readonly occurredOn: string
  readonly reason: string
}

export interface ProposeReversalRequest {
  readonly sourceId: string
  readonly expectedVersion: string
  readonly occurredOn: string
  readonly reason: string
}

export interface ApproveReversalRequest {
  readonly proposalId: string
  readonly expectedVersion: string
}

export interface RejectReversalRequest {
  readonly proposalId: string
  readonly expectedVersion: string
  readonly reason: string
}

export function draftSaveRequest(identity: DraftIdentity, preparation: ReceiptPreparation): DraftSaveRequest {
  return { draftId: identity.draftId, expectedVersion: identity.expectedVersion, preparation }
}
