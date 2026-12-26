import { decodeFinanceDocumentNumber, type FinanceDocumentNumber } from './documentNumber'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import {
  isBoundUuid,
  isInstant,
  isOpaqueVersion,
  isPositiveInt64Text,
  type CommandOutcomeName,
  type Decoded,
  type MoneyText,
  type ProfileReference,
  type ValidationIssue,
} from './contract'

export type ManualBankPaymentStatus = 'Draft' | 'Approved' | 'Recorded' | 'Cancelled' | 'Rejected'

/**
 * SINAN-CEVAP 7545246157: what the part of the payment not linked to an invoice is. Every new draft names one; a payment saved
 * before the field has none (the server reads it as a refund, the conservative reading) and omits the key.
 */
export type ManualBankPaymentPurpose = 'SupplierPayment' | 'CustomerAdvanceRefund'

export const MANUAL_BANK_PAYMENT_PURPOSES: readonly ManualBankPaymentPurpose[] = ['SupplierPayment', 'CustomerAdvanceRefund']

export interface ManualBankPaymentPreparation {
  readonly partyId: string
  readonly companyAccountId: string
  readonly treasuryAccountId: string
  readonly money: MoneyText
  readonly profile: ProfileReference
  readonly occurredOn: string
  readonly valueOn: string | null
  readonly bankReference: string | null
  readonly description: string | null
  readonly purpose?: ManualBankPaymentPurpose | null
  /** E-35 / FNS-D206: a cash payment says `Cash`; a bank payment omits the key (the server never writes it). */
  readonly treasuryKind?: ManualPaymentTreasuryKind | null
}

/** E-35 / FNS-D206: the book a manual payment moves money out of. */
export type ManualPaymentTreasuryKind = 'Bank' | 'Cash'

export interface ManualBankPaymentDraftSaveRequest {
  readonly paymentId: string | null
  readonly expectedVersion: string | null
  readonly preparation: ManualBankPaymentPreparation
  readonly linkedDocument: ManualBankPaymentLinkedDocumentRequest | null
}

export interface ManualBankPaymentLinkedDocumentRequest {
  readonly documentId: string
  readonly expectedVersion: string
}

export interface ManualBankPaymentLinkedDocument {
  readonly documentId: string
  readonly version: string
}

export interface ApproveManualBankPaymentRequest {
  readonly paymentId: string
  readonly expectedVersion: string
}

export interface RecordManualBankPaymentRequest extends ApproveManualBankPaymentRequest {
  readonly bankResultConfirmed: boolean
}

/** Refund cancel/reject slice: the preparer cancels (an Approved one needs a reason); an approver rejects with a reason. */
export interface CancelManualBankPaymentRequest extends ApproveManualBankPaymentRequest {
  readonly reason: string | null
}

export interface RejectManualBankPaymentRequest extends ApproveManualBankPaymentRequest {
  readonly reason: string
}

export interface ManualBankPaymentClosure {
  readonly closedBy: string
  readonly closedAtUtc: string
  readonly reason: string | null
}

export interface SupplierRefundDebtLine {
  readonly currencyId: string
  readonly total: string
  readonly returns: string
  readonly cancelledOrders: string
  readonly openOrderAdvance: string
  readonly closedOrderAdvance: string
}

/** What the payment's supplier still has to give back; `readable` false: the server could not read it (no figure). */
export interface SupplierRefundDebt {
  readonly readable: boolean
  readonly currencies: readonly SupplierRefundDebtLine[]
}

export interface ManualBankPaymentView {
  readonly documentNumber?: FinanceDocumentNumber
  readonly supplierRefundDebt?: SupplierRefundDebt
  readonly id: string
  readonly companyId: string
  readonly status: ManualBankPaymentStatus
  readonly preparation: ManualBankPaymentPreparation
  readonly linkedDocument: ManualBankPaymentLinkedDocument | null
  readonly preparedBy: string
  readonly preparedAtUtc: string
  readonly approvedBy: string | null
  readonly approvedAtUtc: string | null
  readonly recordedBy: string | null
  readonly recordedAtUtc: string | null
  readonly bankResultConfirmed: boolean
  readonly version: string
  readonly closure?: ManualBankPaymentClosure
}

export interface ManualBankPaymentPage {
  readonly companyId: string
  readonly items: readonly ManualBankPaymentView[]
  readonly nextCursor: string | null
}

export type ManualBankPaymentCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: ManualBankPaymentView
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

const FAIL = { ok: false } as const
const COMMAND_OUTCOMES: readonly CommandOutcomeName[] = [
  'Unavailable',
  'Denied',
  'ValidationFailed',
  'VersionConflict',
  'IdempotencyConflict',
  'Succeeded',
]

function ok<T>(value: T): Decoded<T> {
  return { ok: true, value }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const actual = Object.keys(value)
  return actual.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

function isNullableText(value: unknown): value is string | null {
  return value === null || typeof value === 'string'
}

function isActor(value: unknown): value is string {
  return typeof value === 'string' && value.length > 0 && value.trim() === value
}

const PREPARATION_KEYS = [
  'partyId',
  'companyAccountId',
  'treasuryAccountId',
  'money',
  'profile',
  'occurredOn',
  'valueOn',
  'bankReference',
  'description',
] as const

function isPurpose(value: unknown): value is ManualBankPaymentPurpose {
  return typeof value === 'string' && (MANUAL_BANK_PAYMENT_PURPOSES as readonly string[]).includes(value)
}

function decodePreparation(value: unknown): ManualBankPaymentPreparation | null {
  // The server omits `purpose` for a payment saved before the field; when present it is one of the two known values.
  if (!isRecord(value)) return null
  const hasPurpose = Object.hasOwn(value, 'purpose')
  // E-35: a cash payment carries `treasuryKind`; a bank payment omits it, as before.
  const hasTreasuryKind = Object.hasOwn(value, 'treasuryKind')
  const keys: string[] = [...PREPARATION_KEYS]
  if (hasPurpose) keys.push('purpose')
  if (hasTreasuryKind) keys.push('treasuryKind')
  if (!hasExactKeys(value, keys)) return null
  if (hasPurpose && !isPurpose(value.purpose)) return null
  if (hasTreasuryKind && value.treasuryKind !== 'Bank' && value.treasuryKind !== 'Cash') return null
  if (
    !isBoundUuid(value.partyId)
    || !isBoundUuid(value.companyAccountId)
    || !isBoundUuid(value.treasuryAccountId)
    || !isRecord(value.money)
    || !hasExactKeys(value.money, ['amount', 'currencyId'])
    || !isPositiveDecimalText(value.money.amount)
    || !isBoundUuid(value.money.currencyId)
    || !isRecord(value.profile)
    || !hasExactKeys(value.profile, ['profileId', 'version'])
    || !isBoundUuid(value.profile.profileId)
    || !isPositiveInt64Text(value.profile.version)
    || typeof value.occurredOn !== 'string'
    || !isDateOnly(value.occurredOn)
    || !(value.valueOn === null || (typeof value.valueOn === 'string' && isDateOnly(value.valueOn)))
    || !isNullableText(value.bankReference)
    || !isNullableText(value.description)
  ) return null

  return {
    partyId: value.partyId,
    companyAccountId: value.companyAccountId,
    treasuryAccountId: value.treasuryAccountId,
    money: { amount: value.money.amount, currencyId: value.money.currencyId },
    profile: { profileId: value.profile.profileId, version: value.profile.version },
    occurredOn: value.occurredOn,
    valueOn: value.valueOn,
    bankReference: value.bankReference,
    description: value.description,
    purpose: hasPurpose ? value.purpose as ManualBankPaymentPurpose : null,
    ...(hasTreasuryKind ? { treasuryKind: value.treasuryKind as ManualPaymentTreasuryKind } : {}),
  }
}

function decodeLinkedDocument(value: unknown): ManualBankPaymentLinkedDocument | null | undefined {
  if (value === null) return null
  if (!isRecord(value) || !hasExactKeys(value, ['documentId', 'version'])) return undefined
  if (!isBoundUuid(value.documentId) || !isOpaqueVersion(value.version)) return undefined
  return { documentId: value.documentId, version: value.version }
}

const VIEW_KEYS = [
  'id',
  'companyId',
  'status',
  'preparation',
  'linkedDocument',
  'preparedBy',
  'preparedAtUtc',
  'approvedBy',
  'approvedAtUtc',
  'recordedBy',
  'recordedAtUtc',
  'bankResultConfirmed',
  'version',
] as const

function decodeClosure(value: unknown): ManualBankPaymentClosure | undefined | null {
  if (value === undefined) return undefined
  if (!isRecord(value) || !hasExactKeys(value, ['closedBy', 'closedAtUtc', 'reason'])) return null
  if (!isActor(value.closedBy) || !isInstant(value.closedAtUtc)) return null
  if (!(value.reason === null || (typeof value.reason === 'string' && value.reason.trim().length > 0))) return null
  return { closedBy: value.closedBy, closedAtUtc: value.closedAtUtc, reason: value.reason }
}

const REFUND_DEBT_AMOUNTS = ['total', 'returns', 'cancelledOrders', 'openOrderAdvance', 'closedOrderAdvance'] as const

function decodeSupplierRefundDebt(value: unknown): SupplierRefundDebt | null {
  if (!isRecord(value) || !hasExactKeys(value, ['readable', 'currencies']) || typeof value.readable !== 'boolean'
    || !Array.isArray(value.currencies) || (!value.readable && value.currencies.length > 0)) return null
  const known = value.currencies.every((line) => isRecord(line) && hasExactKeys(line, ['currencyId', ...REFUND_DEBT_AMOUNTS])
    && isBoundUuid(line.currencyId) && REFUND_DEBT_AMOUNTS.every((key) => isNonNegativeDecimalText(line[key])))
  return known ? (value as unknown as SupplierRefundDebt) : null
}

export function decodeManualBankPaymentView(value: unknown, companyId: string): Decoded<ManualBankPaymentView> {
  if (!isRecord(value)) return FAIL
  const keys: string[] = [...VIEW_KEYS]
  if (Object.hasOwn(value, 'documentNumber')) keys.push('documentNumber')
  if (Object.hasOwn(value, 'closure')) keys.push('closure')
  if (Object.hasOwn(value, 'supplierRefundDebt')) keys.push('supplierRefundDebt')
  if (!hasExactKeys(value, keys)) return FAIL
  const closure = decodeClosure(value.closure)
  if (closure === null) return FAIL
  const closed = value.status === 'Cancelled' || value.status === 'Rejected'
  if (closed !== (closure !== undefined)) return FAIL
  const supplierRefundDebt = Object.hasOwn(value, 'supplierRefundDebt') ? decodeSupplierRefundDebt(value.supplierRefundDebt) : undefined
  if (supplierRefundDebt === null || supplierRefundDebt !== undefined && value.status === 'Recorded') return FAIL
  const documentNumber = decodeFinanceDocumentNumber(value.documentNumber)
  if (documentNumber === null || documentNumber !== undefined && value.status !== 'Recorded') return FAIL
  const preparation = decodePreparation(value.preparation)
  const linkedDocument = decodeLinkedDocument(value.linkedDocument)
  if (
    !isBoundUuid(value.id)
    || value.companyId !== companyId
    || !['Draft', 'Approved', 'Recorded', 'Cancelled', 'Rejected'].includes(value.status as string)
    || preparation === null
    || linkedDocument === undefined
    || !isActor(value.preparedBy)
    || !isInstant(value.preparedAtUtc)
    || !(value.approvedBy === null || isActor(value.approvedBy))
    || !(value.approvedAtUtc === null || isInstant(value.approvedAtUtc))
    || !(value.recordedBy === null || isActor(value.recordedBy))
    || !(value.recordedAtUtc === null || isInstant(value.recordedAtUtc))
    || typeof value.bankResultConfirmed !== 'boolean'
    || !isOpaqueVersion(value.version)
  ) return FAIL

  const status = value.status as ManualBankPaymentStatus
  const draft = value.approvedBy === null && value.approvedAtUtc === null
    && value.recordedBy === null && value.recordedAtUtc === null && value.bankResultConfirmed === false
  const approved = isActor(value.approvedBy) && isInstant(value.approvedAtUtc)
    && value.preparedBy !== value.approvedBy
    && value.recordedBy === null && value.recordedAtUtc === null && value.bankResultConfirmed === false
  const recorded = isActor(value.approvedBy) && isInstant(value.approvedAtUtc)
    && value.preparedBy !== value.approvedBy
    && isActor(value.recordedBy) && isInstant(value.recordedAtUtc) && value.bankResultConfirmed === true
  if ((status === 'Draft' && !draft) || (status === 'Approved' && !approved) || (status === 'Recorded' && !recorded)) {
    return FAIL
  }
  // Cancelled by the preparer (from Draft, or from Approved with a reason); Rejected by someone else, from Draft, with a reason.
  if (status === 'Cancelled' && (closure!.closedBy !== value.preparedBy || !(draft || (approved && closure!.reason !== null)))) {
    return FAIL
  }
  if (status === 'Rejected' && (closure!.closedBy === value.preparedBy || closure!.reason === null || !draft)) return FAIL

  return ok({
    id: value.id,
    companyId,
    status,
    preparation,
    linkedDocument,
    preparedBy: value.preparedBy,
    preparedAtUtc: value.preparedAtUtc,
    approvedBy: value.approvedBy,
    approvedAtUtc: value.approvedAtUtc,
    recordedBy: value.recordedBy,
    recordedAtUtc: value.recordedAtUtc,
    bankResultConfirmed: value.bankResultConfirmed,
    version: value.version,
    ...(documentNumber === undefined ? {} : { documentNumber }),
    ...(closure === undefined ? {} : { closure }),
    ...(supplierRefundDebt === undefined ? {} : { supplierRefundDebt }),
  })
}

export function decodeManualBankPaymentPage(value: unknown, companyId: string): Decoded<ManualBankPaymentPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'items', 'nextCursor'])) return FAIL
  if (value.companyId !== companyId || !Array.isArray(value.items)) return FAIL
  if (!(value.nextCursor === null || (typeof value.nextCursor === 'string' && value.nextCursor.length > 0))) return FAIL
  const items: ManualBankPaymentView[] = []
  for (const raw of value.items) {
    const decoded = decodeManualBankPaymentView(raw, companyId)
    if (!decoded.ok) return FAIL
    items.push(decoded.value)
  }
  return ok({ companyId, items, nextCursor: value.nextCursor })
}

/**
 * FNS-D245: the one 503 a customer advance refund states — the shipped prepayment ("sevkte kullanılan") use could not be
 * read, the refund was NOT recorded. The server sends it as a problem carrying this code and the issue field; every other
 * 503 is the platform's code-less answer (outcome unknown).
 */
export const CUSTOMER_REFUND_CASH_USE_UNAVAILABLE_CODE = 'finance_customer_refund_cash_use_unavailable'

const CASH_USE_PROBLEM_KEYS: ReadonlySet<string> = new Set(
  ['type', 'title', 'status', 'detail', 'instance', 'code', 'field', 'correlationId'])

/**
 * A 503 problem body as the definite cash-use refusal, or null. Strict: the status 503, the exact code, a field, and no
 * key outside the problem's own; anything else (another code, a code-less body, an unknown key) stays the unknown 503.
 */
export function decodeCustomerRefundCashUseUnavailable(value: unknown): ValidationIssue | null {
  if (!isRecord(value) || Object.keys(value).some((name) => !CASH_USE_PROBLEM_KEYS.has(name))) return null
  if (value.status !== 503 || value.code !== CUSTOMER_REFUND_CASH_USE_UNAVAILABLE_CODE) return null
  if (typeof value.field !== 'string' || value.field.length === 0) return null
  return { field: value.field, code: CUSTOMER_REFUND_CASH_USE_UNAVAILABLE_CODE }
}

export function decodeManualBankPaymentCommandResult(
  value: unknown,
  companyId: string,
): Decoded<ManualBankPaymentCommandResult> {
  if (!isRecord(value) || !hasExactKeys(value,
    ['outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues'])) return FAIL
  if (
    typeof value.outcome !== 'string'
    || !COMMAND_OUTCOMES.includes(value.outcome as CommandOutcomeName)
    || typeof value.isReplay !== 'boolean'
    || typeof value.originalCorrelationId !== 'string'
    || (value.isReplay && value.originalCorrelationId.length === 0)
    || !Array.isArray(value.issues)
  ) return FAIL

  const issues: ValidationIssue[] = []
  for (const raw of value.issues) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['field', 'code'])
      || typeof raw.field !== 'string' || typeof raw.code !== 'string' || raw.code.length === 0) return FAIL
    issues.push({ field: raw.field, code: raw.code })
  }
  const common = { isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId, issues }
  if (value.outcome === 'Succeeded') {
    const resource = decodeManualBankPaymentView(value.resource, companyId)
    return resource.ok ? ok({ outcome: 'Succeeded', resource: resource.value, ...common }) : FAIL
  }
  if (value.resource !== null) return FAIL
  return ok({
    outcome: value.outcome as Exclude<CommandOutcomeName, 'Succeeded'>,
    resource: null,
    ...common,
  })
}
