/**
 * P2-f1b — the given (own) cheque / promissory note register wire contract.
 *
 * SOURCE: `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/GivenInstrumentV1.cs`, serialized with
 * `FinanceJson.CreateOptions()` (web camelCase, enums as names, `DateOnly` as `YYYY-MM-DD`, unknown members refused).
 * Fail-closed like the customer instrument contract (./customerInstrumentContract.ts): exact member sets, bound UUIDs,
 * the company bound to the verified shell company, `Visible` ⇔ money present and `Redacted`/`Unavailable` ⇔ no money,
 * the face value in the instrument's own currency. A resource that breaks any of these is not rendered.
 */

import { isBoundUuid, isInstant, isOpaqueVersion, type AmountView, type Decoded, type MoneyText, type ValidationIssue } from './contract'
import { isDateOnly } from './dateOnly'
import { isPositiveDecimalText } from './decimalText'
import type { OutgoingPaymentPurpose } from './outgoingPaymentPurpose'

export type GivenInstrumentKind = 'Cheque' | 'PromissoryNote'
export type GivenInstrumentStatus = 'Issued' | 'Paid' | 'Returned' | 'Cancelled' | 'OpeningReversed'
export type GivenInstrumentTransition = 'Return' | 'Cancel'
export type GivenInstrumentAction = 'Pay' | GivenInstrumentTransition

const KINDS: readonly string[] = ['Cheque', 'PromissoryNote']
// P2-f2: OpeningReversed is an opening instrument reversed by the opening batch (final).
const STATUSES: readonly string[] = ['Issued', 'Paid', 'Returned', 'Cancelled', 'OpeningReversed']
const ACTIONS: readonly string[] = ['Pay', 'Return', 'Cancel']

export interface GivenInstrumentView {
  readonly id: string
  readonly companyId: string
  readonly version: string
  readonly kind: GivenInstrumentKind
  readonly status: GivenInstrumentStatus
  readonly partyId: string
  readonly companyAccountId: string
  readonly bankAccountId: string
  readonly serialNumber: string
  readonly dueOn: string
  readonly issuedOn: string
  readonly currencyId: string
  readonly amount: AmountView
  readonly description: string | null
  readonly statusChangedOn: string
  readonly issuedBy: string
  readonly issuedAtUtc: string
}

export interface GivenInstrumentMovementView {
  readonly version: string
  readonly fromStatus: GivenInstrumentStatus | null
  readonly toStatus: GivenInstrumentStatus
  readonly occurredOn: string
  readonly note: string | null
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

export interface GivenInstrumentDetail {
  readonly instrument: GivenInstrumentView
  readonly movements: readonly GivenInstrumentMovementView[]
  readonly availableActions: readonly GivenInstrumentAction[]
}

export interface GivenInstrumentPage {
  readonly companyId: string
  readonly items: readonly GivenInstrumentView[]
  readonly nextCursor: string | null
}

export type GivenInstrumentCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: GivenInstrumentView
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

export interface GivenInstrumentIssueRequest {
  readonly kind: GivenInstrumentKind
  readonly partyId: string
  readonly companyAccountId: string
  readonly bankAccountId: string
  readonly serialNumber: string
  readonly dueOn: string
  readonly issuedOn: string
  readonly money: MoneyText
  readonly description: string | null
  /** FNS-D166: why the supplier is paid; required, chosen by the user (no default). */
  readonly purpose: OutgoingPaymentPurpose
}

export interface GivenInstrumentPayRequest {
  readonly instrumentId: string
  readonly expectedVersion: string
  readonly paidOn: string
  readonly valueOn: string | null
}

export interface GivenInstrumentStatusChangeRequest {
  readonly instrumentId: string
  readonly expectedVersion: string
  readonly transition: GivenInstrumentTransition
  readonly occurredOn: string
  readonly note: string | null
}

const FAIL = { ok: false } as const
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

function isText(value: unknown): value is string {
  return typeof value === 'string' && value.length > 0
}

function isNullableText(value: unknown): value is string | null {
  return value === null || isText(value)
}

function isDate(value: unknown): value is string {
  return typeof value === 'string' && isDateOnly(value)
}

function decodeAmount(value: unknown, currencyId: string): AmountView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['disclosure', 'money'])) return null
  if (value.disclosure === 'Visible') {
    const money = value.money
    if (!isRecord(money) || !hasExactKeys(money, ['amount', 'currencyId'])) return null
    if (!isPositiveDecimalText(money.amount) || money.currencyId !== currencyId) return null
    return { disclosure: 'Visible', money: { amount: money.amount, currencyId } }
  }
  if ((value.disclosure === 'Redacted' || value.disclosure === 'Unavailable') && value.money === null) {
    return { disclosure: value.disclosure, money: null }
  }
  return null
}

export const GIVEN_INSTRUMENT_VIEW_KEYS = [
  'id', 'companyId', 'version', 'kind', 'status', 'partyId', 'companyAccountId', 'bankAccountId', 'serialNumber',
  'dueOn', 'issuedOn', 'currencyId', 'amount', 'description', 'statusChangedOn', 'issuedBy', 'issuedAtUtc',
] as const

export function decodeGivenInstrument(value: unknown, companyId: string): Decoded<GivenInstrumentView> {
  if (!isRecord(value) || !hasExactKeys(value, GIVEN_INSTRUMENT_VIEW_KEYS)) return FAIL
  const v = value
  if (!isBoundUuid(v.id) || v.companyId !== companyId || !isOpaqueVersion(v.version)) return FAIL
  if (typeof v.kind !== 'string' || !KINDS.includes(v.kind) || typeof v.status !== 'string' || !STATUSES.includes(v.status)) {
    return FAIL
  }
  if (!isBoundUuid(v.partyId) || !isBoundUuid(v.companyAccountId) || !isBoundUuid(v.bankAccountId)
    || !isBoundUuid(v.currencyId)) {
    return FAIL
  }
  if (!isText(v.serialNumber) || !isNullableText(v.description)) return FAIL
  if (!isDate(v.dueOn) || !isDate(v.issuedOn) || !isDate(v.statusChangedOn) || v.statusChangedOn < v.issuedOn) return FAIL
  // A first version is the issue itself: still Issued. Every other status is the one step after it.
  if ((v.version === '1') !== (v.status === 'Issued')) return FAIL
  if (!isText(v.issuedBy) || !isInstant(v.issuedAtUtc)) return FAIL
  const amount = decodeAmount(v.amount, v.currencyId)
  if (amount === null) return FAIL
  return ok({
    id: v.id,
    companyId,
    version: v.version,
    kind: v.kind as GivenInstrumentKind,
    status: v.status as GivenInstrumentStatus,
    partyId: v.partyId,
    companyAccountId: v.companyAccountId,
    bankAccountId: v.bankAccountId,
    serialNumber: v.serialNumber,
    dueOn: v.dueOn,
    issuedOn: v.issuedOn,
    currencyId: v.currencyId,
    amount,
    description: v.description,
    statusChangedOn: v.statusChangedOn,
    issuedBy: v.issuedBy,
    issuedAtUtc: v.issuedAtUtc,
  })
}

function decodeMovement(value: unknown): GivenInstrumentMovementView | null {
  const keys = ['version', 'fromStatus', 'toStatus', 'occurredOn', 'note', 'recordedBy', 'recordedAtUtc']
  if (!isRecord(value) || !hasExactKeys(value, keys)) return null
  if (!isOpaqueVersion(value.version) || typeof value.toStatus !== 'string' || !STATUSES.includes(value.toStatus)) return null
  if (value.fromStatus !== null && (typeof value.fromStatus !== 'string' || !STATUSES.includes(value.fromStatus))) return null
  if (!isDate(value.occurredOn) || !isNullableText(value.note) || !isText(value.recordedBy)
    || !isInstant(value.recordedAtUtc)) {
    return null
  }
  return {
    version: value.version,
    fromStatus: value.fromStatus as GivenInstrumentStatus | null,
    toStatus: value.toStatus as GivenInstrumentStatus,
    occurredOn: value.occurredOn,
    note: value.note,
    recordedBy: value.recordedBy,
    recordedAtUtc: value.recordedAtUtc,
  }
}

export function decodeGivenInstrumentDetail(value: unknown, companyId: string): Decoded<GivenInstrumentDetail> {
  if (!isRecord(value) || !hasExactKeys(value, ['instrument', 'movements', 'availableActions'])) return FAIL
  const instrument = decodeGivenInstrument(value.instrument, companyId)
  if (!instrument.ok || !Array.isArray(value.movements) || !Array.isArray(value.availableActions)) return FAIL
  const movements: GivenInstrumentMovementView[] = []
  for (const raw of value.movements) {
    const movement = decodeMovement(raw)
    if (movement === null) return FAIL
    movements.push(movement)
  }
  const actions: GivenInstrumentAction[] = []
  for (const raw of value.availableActions) {
    if (typeof raw !== 'string' || !ACTIONS.includes(raw)) return FAIL
    actions.push(raw as GivenInstrumentAction)
  }
  // Only an issued instrument has a next step; a final one offers none.
  if (instrument.value.status !== 'Issued' && actions.length > 0) return FAIL
  return ok({ instrument: instrument.value, movements, availableActions: actions })
}

export function decodeGivenInstrumentPage(value: unknown, companyId: string): Decoded<GivenInstrumentPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'items', 'nextCursor'])) return FAIL
  if (value.companyId !== companyId || !Array.isArray(value.items) || !isNullableText(value.nextCursor)) return FAIL
  const items: GivenInstrumentView[] = []
  for (const raw of value.items) {
    const item = decodeGivenInstrument(raw, companyId)
    if (!item.ok) return FAIL
    items.push(item.value)
  }
  return ok({ companyId, items, nextCursor: value.nextCursor })
}

const COMMAND_OUTCOMES: readonly string[] = [
  'Unavailable', 'Denied', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded',
]

export function decodeGivenInstrumentCommandResult(value: unknown, companyId: string): Decoded<GivenInstrumentCommandResult> {
  if (!isRecord(value) || !hasExactKeys(value, ['outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues'])) {
    return FAIL
  }
  if (typeof value.outcome !== 'string' || !COMMAND_OUTCOMES.includes(value.outcome) || typeof value.isReplay !== 'boolean'
    || typeof value.originalCorrelationId !== 'string' || (value.isReplay && value.originalCorrelationId.length === 0)
    || !Array.isArray(value.issues)) {
    return FAIL
  }
  const issues: ValidationIssue[] = []
  for (const raw of value.issues) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['field', 'code']) || typeof raw.field !== 'string' || !isText(raw.code)) {
      return FAIL
    }
    issues.push({ field: raw.field, code: raw.code })
  }
  const common = { isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId, issues }
  if (value.outcome === 'Succeeded') {
    const resource = decodeGivenInstrument(value.resource, companyId)
    return resource.ok ? ok({ outcome: 'Succeeded', resource: resource.value, ...common }) : FAIL
  }
  if (value.resource !== null) return FAIL
  return ok({
    outcome: value.outcome as Exclude<GivenInstrumentCommandResult['outcome'], 'Succeeded'>,
    resource: null,
    ...common,
  })
}
