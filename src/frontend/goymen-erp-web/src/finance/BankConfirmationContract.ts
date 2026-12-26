/**
 * S02 bank number confirmation and the intraday reconciliation lists — wire contract and strict decoders
 * (exact keys, fail-closed null; amounts stay decimal strings). The server reads the facts from the source; the client only
 * names the source, the bank account, the number and (for a not-yet-recorded virman leg) its amount and direction.
 */
import { isBoundUuid, isInstant, isPositiveInt64Text } from './contract'
import { isDateOnly as isDateOnlyText } from './dateOnly'
import { isPositiveDecimalText } from './decimalText'

export type BankSource = 'CreditMovement' | 'ManualPayment' | 'ExpensePayment' | 'Receipt' | 'InstrumentCollection' | 'TreasuryTransfer' | 'GivenInstrumentPayment'
  | 'EmployeeAdvanceMovement'
export type BankDirection = 'Incoming' | 'Outgoing'
export type ConfirmationStatus = 'Recorded' | 'Confirmed' | 'Rejected'
export type ConfirmationOutcome = 'Unavailable' | 'Denied' | 'ValidationFailed' | 'VersionConflict' | 'IdempotencyConflict' | 'Succeeded'
export type ReconciliationReason = 'NotOnStatement' | 'FactsDiffer'

export const BANK_SOURCES: readonly BankSource[] = ['Receipt', 'ManualPayment', 'ExpensePayment', 'TreasuryTransfer', 'CreditMovement',
  'InstrumentCollection', 'GivenInstrumentPayment', 'EmployeeAdvanceMovement']
const DIRECTIONS: readonly BankDirection[] = ['Incoming', 'Outgoing']
const STATUSES: readonly ConfirmationStatus[] = ['Recorded', 'Confirmed', 'Rejected']
const OUTCOMES: readonly ConfirmationOutcome[] = ['Unavailable', 'Denied', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded']

export interface EarlierUse {
  readonly confirmationId: string; readonly sourceKind: BankSource; readonly sourceId: string; readonly lineNo: number | null
  readonly transactionOn: string; readonly amount: string; readonly direction: BankDirection; readonly status: ConfirmationStatus
  readonly reuseOpened: boolean
}
/** inceleme: a look-alike number (separators or leading zeros differ); shown to the confirmer, never a refusal. */
export interface SimilarUse {
  readonly confirmationId: string; readonly referenceNo: string; readonly sourceKind: BankSource; readonly sourceId: string
  readonly lineNo: number | null; readonly transactionOn: string; readonly amount: string; readonly direction: BankDirection
  readonly status: ConfirmationStatus
}
export interface BankConfirmation {
  readonly id: string; readonly version: string; readonly sourceKind: BankSource; readonly sourceId: string; readonly bankAccountId: string
  readonly currencyId: string; readonly amount: string; readonly transactionOn: string; readonly direction: BankDirection
  readonly referenceNo: string; readonly lineNo: number | null; readonly status: ConfirmationStatus; readonly reuseOpened: boolean
  readonly reuseReason: string | null; readonly reuseOpenedBy: string | null; readonly recordedBy: string; readonly recordedAtUtc: string
  readonly decidedBy: string | null; readonly decidedAtUtc: string | null; readonly rejectionReason: string | null
  readonly stale: boolean; readonly earlierUses: readonly EarlierUse[]
  /** 0: the ordinary use; 1, 2, ...: the bank's reuses. */
  readonly useSequence: number; readonly similarUses: readonly SimilarUse[]
  /** inceleme: a confirmation revoked after it was confirmed (status Rejected, the confirmer kept). */
  readonly revokedBy: string | null; readonly revokedAtUtc: string | null
  /** FNS-D291: the recorder's reason for another line of the number or a look-alike of the same amount and direction. */
  readonly similarReason: string | null
  /** Virman decision (b): a virman number whose virman is not recorded yet ("virman kaydı henüz yok"). */
  readonly sourcePending: boolean
}
export interface ConfirmationResult {
  readonly outcome: ConfirmationOutcome; readonly resource: BankConfirmation | null; readonly code: string | null
  readonly replayed: boolean; readonly originalCorrelationId: string | null
}
export interface Unmatched {
  readonly confirmationId: string; readonly sourceKind: BankSource; readonly sourceId: string; readonly referenceNo: string
  readonly lineNo: number | null; readonly transactionOn: string; readonly amount: string; readonly direction: BankDirection
  readonly reason: ReconciliationReason
  /** S02 P3-c review: the statement line a "facts differ" record explains, with its own facts; null when the number is not on it. */
  readonly statementLine: ShownStatementLine | null
}
export interface ShownStatementLine {
  readonly statementLineId: string; readonly importId: string; readonly lineNumber: number; readonly transactionOn: string
  readonly direction: BankDirection; readonly amount: string
}
export interface Missing {
  readonly statementLineId: string; readonly importId: string; readonly lineNumber: number; readonly transactionOn: string
  readonly direction: BankDirection; readonly amount: string; readonly reference: string
}
export interface Duplicate { readonly referenceNo: string; readonly statementLineCount: number; readonly confirmationCount: number }
/** S02 condition 4 report: entered, not yet confirmed or rejected (no final financial effect yet). */
export interface PendingNumber {
  readonly confirmationId: string; readonly sourceKind: BankSource; readonly sourceId: string; readonly referenceNo: string
  readonly lineNo: number | null; readonly transactionOn: string; readonly amount: string; readonly direction: BankDirection
  readonly recordedBy: string
  /** S02 P3-c review: the statement line the waiting number holds (null when none) and whether its facts differ from the record's. */
  readonly statementLine: ShownStatementLine | null; readonly factsDiffer: boolean
}
/** Confirmed numbers of the range no source has recorded its bank movement with yet ("kaydı olmayan teyit"). */
export interface WithoutRecord {
  readonly confirmationId: string; readonly sourceKind: BankSource; readonly sourceId: string; readonly referenceNo: string
  readonly lineNo: number | null; readonly transactionOn: string; readonly amount: string; readonly direction: BankDirection
  readonly confirmedBy: string; readonly sourcePending: boolean
}
/** inceleme S02 P3-3: a statement line of the range whose number was confirmed for another day ("başka günün teyidi"). */
export interface OtherDay {
  readonly statementLineId: string; readonly importId: string; readonly lineNumber: number; readonly transactionOn: string
  readonly direction: BankDirection; readonly amount: string; readonly reference: string; readonly confirmationId: string
  readonly confirmedOn: string; readonly confirmedDirection: BankDirection; readonly confirmedAmount: string
}
export interface Reconciliation {
  readonly bankAccountId: string; readonly from: string; readonly to: string
  readonly unmatched: readonly Unmatched[]; readonly missing: readonly Missing[]; readonly duplicates: readonly Duplicate[]
  readonly pending: readonly PendingNumber[]
  /** inceleme: statement lines that could not be compared ("kontrol edilemedi"), listed and counted. */
  readonly unchecked: readonly UncheckedLine[]; readonly uncheckedCount: number
  readonly withoutRecord: readonly WithoutRecord[]
  readonly otherDay: readonly OtherDay[]
}
export interface UncheckedLine {
  readonly statementLineId: string; readonly importId: string; readonly lineNumber: number; readonly transactionOn: string
  readonly direction: BankDirection; readonly amount: string; readonly reference: string | null
  readonly reason: 'NoReference' | 'InvalidReference'
}

const rec = (v: unknown): Record<string, unknown> | null => typeof v === 'object' && v !== null && !Array.isArray(v) ? v as Record<string, unknown> : null
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every((k) => Object.hasOwn(v, k))
const text = (v: unknown): v is string => typeof v === 'string' && v.length > 0
const one = <T extends string>(v: unknown, values: readonly T[]): v is T => typeof v === 'string' && (values as readonly string[]).includes(v)
const count = (v: unknown): v is number => Number.isSafeInteger(v) && (v as number) >= 0
const line = (v: unknown) => v === null || (Number.isSafeInteger(v) && (v as number) >= 1)
const date = (v: unknown): v is string => typeof v === 'string' && isDateOnlyText(v)
const amount = (v: unknown): v is string => typeof v === 'string' && isPositiveDecimalText(v)
const optionalText = (v: unknown) => v === null || text(v)
const list = <T>(v: unknown, decode: (x: unknown) => T | null): readonly T[] | null => {
  if (!Array.isArray(v)) return null
  const out: T[] = []
  for (const item of v) { const decoded = decode(item); if (decoded === null) return null; out.push(decoded) }
  return out
}

const EARLIER_KEYS = ['confirmationId', 'sourceKind', 'sourceId', 'lineNo', 'transactionOn', 'amount', 'direction', 'status', 'reuseOpened'] as const
function earlier(value: unknown): EarlierUse | null {
  const v = rec(value)
  return v !== null && exact(v, EARLIER_KEYS) && isBoundUuid(v.confirmationId) && one(v.sourceKind, BANK_SOURCES) && isBoundUuid(v.sourceId)
    && line(v.lineNo) && date(v.transactionOn) && amount(v.amount) && one(v.direction, DIRECTIONS) && one(v.status, STATUSES)
    && typeof v.reuseOpened === 'boolean' ? v as unknown as EarlierUse : null
}

const VIEW_KEYS = ['id', 'version', 'sourceKind', 'sourceId', 'bankAccountId', 'currencyId', 'amount', 'transactionOn', 'direction',
  'referenceNo', 'lineNo', 'status', 'reuseOpened', 'reuseReason', 'reuseOpenedBy', 'recordedBy', 'recordedAtUtc', 'decidedBy',
  'decidedAtUtc', 'rejectionReason', 'stale', 'earlierUses', 'useSequence', 'similarUses', 'revokedBy', 'revokedAtUtc', 'similarReason', 'sourcePending'] as const
const SIMILAR_KEYS = ['confirmationId', 'referenceNo', 'sourceKind', 'sourceId', 'lineNo', 'transactionOn', 'amount', 'direction', 'status'] as const
function similar(value: unknown): SimilarUse | null {
  const v = rec(value)
  return v !== null && exact(v, SIMILAR_KEYS) && isBoundUuid(v.confirmationId) && text(v.referenceNo) && one(v.sourceKind, BANK_SOURCES)
    && isBoundUuid(v.sourceId) && line(v.lineNo) && date(v.transactionOn) && amount(v.amount) && one(v.direction, DIRECTIONS)
    && one(v.status, STATUSES) ? v as unknown as SimilarUse : null
}
export function decodeConfirmation(value: unknown): BankConfirmation | null {
  const v = rec(value)
  if (v === null || !exact(v, VIEW_KEYS) || !isBoundUuid(v.id) || !isPositiveInt64Text(v.version) || !one(v.sourceKind, BANK_SOURCES)
    || !isBoundUuid(v.sourceId) || !isBoundUuid(v.bankAccountId) || !isBoundUuid(v.currencyId) || !amount(v.amount)
    || !date(v.transactionOn) || !one(v.direction, DIRECTIONS) || !text(v.referenceNo) || !line(v.lineNo) || !one(v.status, STATUSES)
    || typeof v.reuseOpened !== 'boolean' || !optionalText(v.reuseReason) || !optionalText(v.reuseOpenedBy) || !text(v.recordedBy)
    || !isInstant(v.recordedAtUtc) || !optionalText(v.decidedBy) || !(v.decidedAtUtc === null || isInstant(v.decidedAtUtc))
    || !optionalText(v.rejectionReason) || typeof v.stale !== 'boolean' || !count(v.useSequence) || !optionalText(v.revokedBy)
    || !(v.revokedAtUtc === null || isInstant(v.revokedAtUtc)) || !optionalText(v.similarReason) || typeof v.sourcePending !== 'boolean') return null
  if ((v.revokedBy === null) !== (v.revokedAtUtc === null) || (v.revokedBy !== null && v.status !== 'Rejected')) return null
  if ((v.status === 'Recorded') !== (v.decidedBy === null) || (v.decidedBy === null) !== (v.decidedAtUtc === null)) return null
  if (v.status === 'Rejected' && v.rejectionReason === null) return null
  if (v.reuseOpened !== (v.reuseOpenedBy !== null) || v.reuseOpened !== (v.reuseReason !== null)) return null
  const uses = list(v.earlierUses, earlier), looks = list(v.similarUses, similar)
  return uses === null || looks === null ? null : { ...(v as unknown as BankConfirmation), earlierUses: uses, similarUses: looks }
}

export const decodeConfirmationList = (value: unknown): readonly BankConfirmation[] | null => list(value, decodeConfirmation)

export function decodeConfirmationResult(value: unknown): ConfirmationResult | null {
  const v = rec(value)
  if (v === null || !exact(v, ['outcome', 'resource', 'code', 'replayed', 'originalCorrelationId']) || !one(v.outcome, OUTCOMES)
    || !optionalText(v.code) || typeof v.replayed !== 'boolean' || !optionalText(v.originalCorrelationId)) return null
  const resource = v.resource === null ? null : decodeConfirmation(v.resource)
  if (v.resource !== null && resource === null) return null
  if ((v.outcome === 'Succeeded') !== (resource !== null) && !(v.outcome === 'ValidationFailed' && resource !== null)) return null
  return { ...(v as unknown as ConfirmationResult), resource }
}

function shownLine(value: unknown): ShownStatementLine | null {
  const v = rec(value)
  return v !== null && exact(v, ['statementLineId', 'importId', 'lineNumber', 'transactionOn', 'direction', 'amount'])
    && isBoundUuid(v.statementLineId) && isBoundUuid(v.importId) && count(v.lineNumber) && date(v.transactionOn)
    && one(v.direction, DIRECTIONS) && amount(v.amount) ? v as unknown as ShownStatementLine : null
}
function unmatched(value: unknown): Unmatched | null {
  const v = rec(value)
  if (v === null || !exact(v, ['confirmationId', 'sourceKind', 'sourceId', 'referenceNo', 'lineNo', 'transactionOn', 'amount', 'direction', 'reason',
    'statementLine'])) return null
  // A line is shown only beside a difference (fail closed: a line on "not on the statement", or a malformed one, is refused).
  const shown = v.statementLine === null ? null : shownLine(v.statementLine)
  if (v.statementLine !== null && (shown === null || v.reason !== 'FactsDiffer')) return null
  return isBoundUuid(v.confirmationId) && one(v.sourceKind, BANK_SOURCES) && isBoundUuid(v.sourceId) && text(v.referenceNo) && line(v.lineNo)
    && date(v.transactionOn) && amount(v.amount) && one(v.direction, DIRECTIONS) && one(v.reason, ['NotOnStatement', 'FactsDiffer'] as const)
    ? { ...(v as unknown as Unmatched), statementLine: shown } : null
}
function missing(value: unknown): Missing | null {
  const v = rec(value)
  return v !== null && exact(v, ['statementLineId', 'importId', 'lineNumber', 'transactionOn', 'direction', 'amount', 'reference'])
    && isBoundUuid(v.statementLineId) && isBoundUuid(v.importId) && count(v.lineNumber) && date(v.transactionOn)
    && one(v.direction, DIRECTIONS) && amount(v.amount) && text(v.reference) ? v as unknown as Missing : null
}
function duplicate(value: unknown): Duplicate | null {
  const v = rec(value)
  return v !== null && exact(v, ['referenceNo', 'statementLineCount', 'confirmationCount']) && text(v.referenceNo)
    && count(v.statementLineCount) && count(v.confirmationCount) && (v.statementLineCount > 1 || v.confirmationCount > 1)
    ? v as unknown as Duplicate : null
}
function pendingNumber(value: unknown): PendingNumber | null {
  const v = rec(value)
  if (v === null || !exact(v, ['confirmationId', 'sourceKind', 'sourceId', 'referenceNo', 'lineNo', 'transactionOn', 'amount', 'direction', 'recordedBy',
    'statementLine', 'factsDiffer'])) return null
  // Fail closed: "facts differ" needs a line, and a line must be well formed.
  const shown = v.statementLine === null ? null : shownLine(v.statementLine)
  if (typeof v.factsDiffer !== 'boolean' || (v.statementLine !== null && shown === null) || (v.factsDiffer && shown === null)) return null
  return isBoundUuid(v.confirmationId) && one(v.sourceKind, BANK_SOURCES) && isBoundUuid(v.sourceId) && text(v.referenceNo) && line(v.lineNo)
    && date(v.transactionOn) && amount(v.amount) && one(v.direction, DIRECTIONS) && text(v.recordedBy)
    ? { ...(v as unknown as PendingNumber), statementLine: shown } : null
}
function withoutRecord(value: unknown): WithoutRecord | null {
  const v = rec(value)
  return v !== null && exact(v, ['confirmationId', 'sourceKind', 'sourceId', 'referenceNo', 'lineNo', 'transactionOn', 'amount', 'direction',
    'confirmedBy', 'sourcePending']) && isBoundUuid(v.confirmationId) && one(v.sourceKind, BANK_SOURCES) && isBoundUuid(v.sourceId)
    && text(v.referenceNo) && line(v.lineNo) && date(v.transactionOn) && amount(v.amount) && one(v.direction, DIRECTIONS) && text(v.confirmedBy)
    && typeof v.sourcePending === 'boolean' ? v as unknown as WithoutRecord : null
}
function otherDay(value: unknown): OtherDay | null {
  const v = rec(value)
  return v !== null && exact(v, ['statementLineId', 'importId', 'lineNumber', 'transactionOn', 'direction', 'amount', 'reference', 'confirmationId',
    'confirmedOn', 'confirmedDirection', 'confirmedAmount']) && isBoundUuid(v.statementLineId) && isBoundUuid(v.importId) && count(v.lineNumber)
    && date(v.transactionOn) && one(v.direction, DIRECTIONS) && amount(v.amount) && text(v.reference) && isBoundUuid(v.confirmationId)
    && date(v.confirmedOn) && v.confirmedOn !== v.transactionOn && one(v.confirmedDirection, DIRECTIONS) && amount(v.confirmedAmount)
    ? v as unknown as OtherDay : null
}
function uncheckedLine(value: unknown): UncheckedLine | null {
  const v = rec(value)
  return v !== null && exact(v, ['statementLineId', 'importId', 'lineNumber', 'transactionOn', 'direction', 'amount', 'reference', 'reason'])
    && isBoundUuid(v.statementLineId) && isBoundUuid(v.importId) && count(v.lineNumber) && date(v.transactionOn)
    && one(v.direction, DIRECTIONS) && amount(v.amount) && (v.reference === null || typeof v.reference === 'string')
    && one(v.reason, ['NoReference', 'InvalidReference'] as const) ? v as unknown as UncheckedLine : null
}
export function decodeReconciliation(value: unknown, bankAccountId: string): Reconciliation | null {
  const v = rec(value)
  if (v === null || !exact(v, ['bankAccountId', 'from', 'to', 'unmatched', 'missing', 'duplicates', 'pending', 'unchecked', 'uncheckedCount',
    'withoutRecord', 'otherDay']) || v.bankAccountId !== bankAccountId || !date(v.from) || !date(v.to)) return null
  const a = list(v.unmatched, unmatched), b = list(v.missing, missing), c = list(v.duplicates, duplicate), d = list(v.pending, pendingNumber)
  const e = list(v.unchecked, uncheckedLine), f = list(v.withoutRecord, withoutRecord), g = list(v.otherDay, otherDay)
  return a === null || b === null || c === null || d === null || e === null || f === null || g === null || v.uncheckedCount !== e.length ? null
    : { bankAccountId, from: v.from as string, to: v.to as string, unmatched: a, missing: b, duplicates: c, pending: d, unchecked: e,
      uncheckedCount: e.length, withoutRecord: f, otherDay: g }
}
