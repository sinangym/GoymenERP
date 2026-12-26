/**
 * DEC-FIN-016 first release — the customer cheque / promissory note portfolio wire contract.
 *
 * SOURCE: `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/CustomerInstrumentV1.cs`, serialized with
 * `FinanceJson.CreateOptions()` (web camelCase, enums as names, `DateOnly` as `YYYY-MM-DD`, unknown members refused).
 * The fail-closed rules are the manual receipt contract's (./contract.ts): exact member sets, bound UUIDs, the
 * company bound to the verified shell company, `Visible` ⇔ money present and `Redacted`/`Unavailable` ⇔ no money,
 * and the face value in the instrument's own currency. A resource that breaks any of these is not rendered.
 */

import { isBoundUuid, isInstant, isOpaqueVersion, type AmountView, type Decoded, type MoneyText, type ValidationIssue } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import type { OutgoingPaymentPurpose } from './outgoingPaymentPurpose'

export type CustomerInstrumentKind = 'Cheque' | 'PromissoryNote'
export type CustomerInstrumentStatus =
  | 'InPortfolio'
  | 'AtBankForCollection'
  | 'Collected'
  | 'Bounced'
  | 'Protested'
  | 'ReturnedToCustomer'
  | 'Endorsed'
  | 'EndorsementSettled'
  | 'OpeningReversed'
  // P2-e3 (SINAN-CEVAP 7655514554 item 1): an opening bounced / protested instrument whose KarsiliksizEvrak receivable is
  // fully collected; reached and left by Finance only.
  | 'DishonouredSettled'
export type CustomerInstrumentTransition =
  | 'DepositForCollection'
  | 'WithdrawFromBank'
  | 'Dishonour'
  | 'ReturnToCustomer'
  | 'SettleEndorsement'
  // FNS-D276: EndorsementSettled → Bounced / Protested (the verified collection withdrawn; reason required).
  | 'RevokeEndorsementSettlement'
export type CustomerInstrumentAction = CustomerInstrumentTransition | 'Collect' | 'Endorse'

/** FNS-D276: the closed list of documents that verify an endorsee's collection. */
export type CustomerInstrumentSettlementEvidenceKind = 'EndorseeWrittenConfirmation' | 'BankStatementLine' | 'Other'
export const SETTLEMENT_EVIDENCE_KINDS: readonly CustomerInstrumentSettlementEvidenceKind[] = [
  'EndorseeWrittenConfirmation', 'BankStatementLine', 'Other',
]
/** The server's limits (`CustomerInstrumentSettlementEvidenceRules`). */
export const EVIDENCE_REFERENCE_MAX = 128
export const EVIDENCE_DESCRIPTION_MAX = 500

/** FNS-D276: the document of one settlement; `description` is required for `Other` and left out when empty. */
export interface CustomerInstrumentSettlementEvidence {
  readonly kind: CustomerInstrumentSettlementEvidenceKind
  readonly reference: string
  readonly documentOn: string
  readonly description?: string
}

const KINDS: readonly string[] = ['Cheque', 'PromissoryNote']
const STATUSES: readonly string[] = [
  'InPortfolio', 'AtBankForCollection', 'Collected', 'Bounced', 'Protested', 'ReturnedToCustomer', 'Endorsed',
  'EndorsementSettled', 'OpeningReversed', 'DishonouredSettled',
]
const ACTIONS: readonly string[] = [
  'DepositForCollection', 'WithdrawFromBank', 'Dishonour', 'ReturnToCustomer', 'SettleEndorsement',
  'RevokeEndorsementSettlement', 'Collect', 'Endorse',
]

export interface CustomerInstrumentView {
  readonly id: string
  readonly companyId: string
  readonly version: string
  readonly kind: CustomerInstrumentKind
  readonly status: CustomerInstrumentStatus
  readonly partyId: string
  readonly companyAccountId: string
  readonly serialNumber: string
  readonly drawer: string
  readonly bankName: string | null
  readonly branchName: string | null
  readonly dueOn: string
  readonly receivedOn: string
  readonly currencyId: string
  readonly amount: AmountView
  readonly description: string | null
  readonly treasuryAccountId: string | null
  readonly statusChangedOn: string
  readonly collectionSourceId: string | null
  readonly receivedBy: string
  readonly receivedAtUtc: string
  /** P2-f1a: the supplier account it was endorsed to; null when never endorsed (kept after a dishonour / settlement). */
  readonly endorseePartyId: string | null
  readonly endorseeCompanyAccountId: string | null
}

export interface CustomerInstrumentMovementView {
  readonly version: string
  readonly fromStatus: CustomerInstrumentStatus | null
  readonly toStatus: CustomerInstrumentStatus
  readonly occurredOn: string
  readonly treasuryAccountId: string | null
  readonly collectionSourceId: string | null
  readonly note: string | null
  readonly recordedBy: string
  readonly recordedAtUtc: string
  /** FNS-D276: only on a verified settlement step (Endorsed → EndorsementSettled); null otherwise. */
  readonly evidence: CustomerInstrumentSettlementEvidence | null
}

export interface CustomerInstrumentDetail {
  readonly instrument: CustomerInstrumentView
  readonly movements: readonly CustomerInstrumentMovementView[]
  readonly availableActions: readonly CustomerInstrumentAction[]
}

export interface CustomerInstrumentPage {
  readonly companyId: string
  readonly items: readonly CustomerInstrumentView[]
  readonly nextCursor: string | null
}

export type CustomerInstrumentCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: CustomerInstrumentView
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

export interface CustomerInstrumentReceiveRequest {
  readonly kind: CustomerInstrumentKind
  readonly partyId: string
  readonly companyAccountId: string
  readonly serialNumber: string
  readonly drawer: string
  readonly bankName: string | null
  readonly branchName: string | null
  readonly dueOn: string
  readonly receivedOn: string
  readonly money: MoneyText
  readonly description: string | null
}

export interface CustomerInstrumentStatusChangeRequest {
  readonly instrumentId: string
  readonly expectedVersion: string
  readonly transition: CustomerInstrumentTransition
  readonly occurredOn: string
  readonly treasuryAccountId: string | null
  readonly note: string | null
  /** FNS-D276: required for `SettleEndorsement`, never sent on another step. */
  readonly evidence?: CustomerInstrumentSettlementEvidence
}

/** P2-f1a: endorse to a supplier's company account, at face value in the instrument's own currency. */
export interface CustomerInstrumentEndorseRequest {
  readonly instrumentId: string
  readonly expectedVersion: string
  readonly endorseePartyId: string
  readonly endorseeCompanyAccountId: string
  readonly endorsedOn: string
  readonly note: string | null
  /** FNS-D166: why the supplier is paid with the endorsement; required, chosen by the user (no default). */
  readonly purpose: OutgoingPaymentPurpose
}

export interface CustomerInstrumentCollectRequest {
  readonly instrumentId: string
  readonly expectedVersion: string
  readonly treasuryAccountId: string
  readonly collectedOn: string
  readonly valueOn: string | null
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

function isNullableUuid(value: unknown): value is string | null {
  return value === null || isBoundUuid(value)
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

const VIEW_KEYS = [
  'id', 'companyId', 'version', 'kind', 'status', 'partyId', 'companyAccountId', 'serialNumber', 'drawer', 'bankName',
  'branchName', 'dueOn', 'receivedOn', 'currencyId', 'amount', 'description', 'treasuryAccountId', 'statusChangedOn',
  'collectionSourceId', 'receivedBy', 'receivedAtUtc', 'endorseePartyId', 'endorseeCompanyAccountId',
] as const

export function decodeCustomerInstrument(value: unknown, companyId: string): Decoded<CustomerInstrumentView> {
  if (!isRecord(value) || !hasExactKeys(value, VIEW_KEYS)) return FAIL
  const v = value
  if (!isBoundUuid(v.id) || v.companyId !== companyId || !isOpaqueVersion(v.version)) return FAIL
  if (typeof v.kind !== 'string' || !KINDS.includes(v.kind) || typeof v.status !== 'string' || !STATUSES.includes(v.status)) {
    return FAIL
  }
  if (!isBoundUuid(v.partyId) || !isBoundUuid(v.companyAccountId) || !isBoundUuid(v.currencyId)) return FAIL
  if (!isText(v.serialNumber) || !isText(v.drawer) || !isNullableText(v.bankName) || !isNullableText(v.branchName)) {
    return FAIL
  }
  if (v.kind === 'Cheque' && v.bankName === null) return FAIL
  if (!isDate(v.dueOn) || !isDate(v.receivedOn) || !isDate(v.statusChangedOn)) return FAIL
  if (!isNullableText(v.description) || !isNullableUuid(v.treasuryAccountId) || !isNullableUuid(v.collectionSourceId)) {
    return FAIL
  }
  // The status and its bank / collection facts agree (the database's CK_CustomerInstruments_State, read back).
  const collected = v.status === 'Collected'
  // P2-f2: an opening instrument whose receivable the opening closed is collected as a bank inflow only (no collection
  // source); an opening reversal may keep the bank it was at. The collection source is never on another status.
  if (!collected && v.collectionSourceId !== null) return FAIL
  if (v.status !== 'OpeningReversed'
    && (v.status === 'AtBankForCollection' || collected) !== (v.treasuryAccountId !== null)) return FAIL
  if (!isText(v.receivedBy) || !isInstant(v.receivedAtUtc)) return FAIL
  // P2-f1a: the endorsee is both ids or neither, never the instrument's own account; an endorsed or settled instrument
  // names it, and one in the portfolio, at the bank or collected never does (there is no way back from Endorsed).
  if (!isNullableUuid(v.endorseePartyId) || !isNullableUuid(v.endorseeCompanyAccountId)) return FAIL
  const endorsee = v.endorseePartyId !== null
  if (endorsee !== (v.endorseeCompanyAccountId !== null) || (endorsee && v.endorseeCompanyAccountId === v.companyAccountId)) {
    return FAIL
  }
  if ((v.status === 'Endorsed' || v.status === 'EndorsementSettled') && !endorsee) return FAIL
  if ((v.status === 'InPortfolio' || v.status === 'AtBankForCollection' || collected) && endorsee) return FAIL
  // P2-e3 / P2-e3c (#1365 review B P1-1): a settled dishonoured instrument holds no bank or collection (checked above);
  // CK_CustomerInstruments_State lets it keep an endorsee only when the opening closed its receivable (opening status 1, 2
  // or 7: it came back from an endorsement), never for an opening 4 / 5 or a live one. The opening status is not on the
  // wire, so the decoder accepts an endorsee on a settled instrument and the database holds the rest of the rule.
  const amount = decodeAmount(v.amount, v.currencyId)
  if (amount === null) return FAIL
  return ok({
    id: v.id,
    companyId,
    version: v.version,
    kind: v.kind as CustomerInstrumentKind,
    status: v.status as CustomerInstrumentStatus,
    partyId: v.partyId,
    companyAccountId: v.companyAccountId,
    serialNumber: v.serialNumber,
    drawer: v.drawer,
    bankName: v.bankName,
    branchName: v.branchName,
    dueOn: v.dueOn,
    receivedOn: v.receivedOn,
    currencyId: v.currencyId,
    amount,
    description: v.description,
    treasuryAccountId: v.treasuryAccountId,
    statusChangedOn: v.statusChangedOn,
    collectionSourceId: v.collectionSourceId,
    receivedBy: v.receivedBy,
    receivedAtUtc: v.receivedAtUtc,
    endorseePartyId: v.endorseePartyId,
    endorseeCompanyAccountId: v.endorseeCompanyAccountId,
  })
}

const EVIDENCE_KINDS: readonly string[] = SETTLEMENT_EVIDENCE_KINDS

/** FNS-D276: the database's CK_CustomerInstrumentMovements_Evidence, read back (complete or absent). */
export function decodeSettlementEvidence(value: unknown, occurredOn: string): CustomerInstrumentSettlementEvidence | null {
  if (!isRecord(value)) return null
  const keys = Object.hasOwn(value, 'description')
    ? ['kind', 'reference', 'documentOn', 'description']
    : ['kind', 'reference', 'documentOn']
  if (!hasExactKeys(value, keys) || typeof value.kind !== 'string' || !EVIDENCE_KINDS.includes(value.kind)) return null
  if (!isText(value.reference) || value.reference !== value.reference.trim() || value.reference.length > EVIDENCE_REFERENCE_MAX) {
    return null
  }
  if (!isDate(value.documentOn) || value.documentOn > occurredOn) return null
  const description = value.description
  if (description !== undefined && (!isText(description) || description.length > EVIDENCE_DESCRIPTION_MAX)) return null
  if (value.kind === 'Other' && description === undefined) return null
  return {
    kind: value.kind as CustomerInstrumentSettlementEvidenceKind,
    reference: value.reference,
    documentOn: value.documentOn,
    ...(description === undefined ? {} : { description }),
  }
}

function decodeMovement(value: unknown): CustomerInstrumentMovementView | null {
  const keys = [
    'version', 'fromStatus', 'toStatus', 'occurredOn', 'treasuryAccountId', 'collectionSourceId', 'note', 'recordedBy',
    'recordedAtUtc',
  ]
  // FNS-D276: a verified settlement step adds its evidence (left out on every other step).
  if (!isRecord(value) || !hasExactKeys(value, Object.hasOwn(value, 'evidence') ? [...keys, 'evidence'] : keys)) return null
  if (!isOpaqueVersion(value.version) || typeof value.toStatus !== 'string' || !STATUSES.includes(value.toStatus)) return null
  if (value.fromStatus !== null && (typeof value.fromStatus !== 'string' || !STATUSES.includes(value.fromStatus))) return null
  if (!isDate(value.occurredOn) || !isNullableUuid(value.treasuryAccountId) || !isNullableUuid(value.collectionSourceId)) {
    return null
  }
  if (!isNullableText(value.note) || !isText(value.recordedBy) || !isInstant(value.recordedAtUtc)) return null
  let evidence: CustomerInstrumentSettlementEvidence | null = null
  if (Object.hasOwn(value, 'evidence')) {
    if (value.fromStatus !== 'Endorsed' || value.toStatus !== 'EndorsementSettled') return null
    evidence = decodeSettlementEvidence(value.evidence, value.occurredOn)
    if (evidence === null) return null
  }
  return {
    version: value.version,
    fromStatus: value.fromStatus as CustomerInstrumentStatus | null,
    toStatus: value.toStatus as CustomerInstrumentStatus,
    occurredOn: value.occurredOn,
    treasuryAccountId: value.treasuryAccountId,
    collectionSourceId: value.collectionSourceId,
    note: value.note,
    recordedBy: value.recordedBy,
    recordedAtUtc: value.recordedAtUtc,
    evidence,
  }
}

export function decodeCustomerInstrumentDetail(value: unknown, companyId: string): Decoded<CustomerInstrumentDetail> {
  if (!isRecord(value) || !hasExactKeys(value, ['instrument', 'movements', 'availableActions'])) return FAIL
  const instrument = decodeCustomerInstrument(value.instrument, companyId)
  if (!instrument.ok || !Array.isArray(value.movements) || !Array.isArray(value.availableActions)) return FAIL
  const movements: CustomerInstrumentMovementView[] = []
  for (const raw of value.movements) {
    const movement = decodeMovement(raw)
    if (movement === null) return FAIL
    movements.push(movement)
  }
  const actions: CustomerInstrumentAction[] = []
  for (const raw of value.availableActions) {
    if (typeof raw !== 'string' || !ACTIONS.includes(raw)) return FAIL
    actions.push(raw as CustomerInstrumentAction)
  }
  return ok({ instrument: instrument.value, movements, availableActions: actions })
}

export function decodeCustomerInstrumentPage(value: unknown, companyId: string): Decoded<CustomerInstrumentPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'items', 'nextCursor'])) return FAIL
  if (value.companyId !== companyId || !Array.isArray(value.items) || !isNullableText(value.nextCursor)) return FAIL
  const items: CustomerInstrumentView[] = []
  for (const raw of value.items) {
    const item = decodeCustomerInstrument(raw, companyId)
    if (!item.ok) return FAIL
    items.push(item.value)
  }
  return ok({ companyId, items, nextCursor: value.nextCursor })
}

const COMMAND_OUTCOMES: readonly string[] = [
  'Unavailable', 'Denied', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded',
]

export function decodeCustomerInstrumentCommandResult(
  value: unknown,
  companyId: string,
): Decoded<CustomerInstrumentCommandResult> {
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
    const resource = decodeCustomerInstrument(value.resource, companyId)
    return resource.ok ? ok({ outcome: 'Succeeded', resource: resource.value, ...common }) : FAIL
  }
  if (value.resource !== null) return FAIL
  return ok({
    outcome: value.outcome as Exclude<CustomerInstrumentCommandResult['outcome'], 'Succeeded'>,
    resource: null,
    ...common,
  })
}

// ---------------------------------------------------------------------------------
// Risk view (user decision 2026-09-27): the debt closes at collection or endorsement (P2-f1a); the risk is tracked
// separately, facts only — an endorsed instrument stays open exposure until it is settled.
// ---------------------------------------------------------------------------------

export interface CustomerInstrumentRiskBucket {
  readonly count: number
  readonly amount: AmountView
}

export const RISK_BUCKETS = [
  'inPortfolioNotDue', 'inPortfolioOverdue', 'atBankForCollection', 'dishonoured', 'returnedToCustomer', 'collected',
  'endorsed', 'endorsementSettled', 'openExposure',
] as const
export type CustomerInstrumentRiskBucketName = (typeof RISK_BUCKETS)[number]
export type CustomerInstrumentRiskFigures = Readonly<Record<CustomerInstrumentRiskBucketName, CustomerInstrumentRiskBucket>>

export interface CustomerInstrumentRiskLine {
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly figures: CustomerInstrumentRiskFigures
}

export interface CustomerInstrumentRiskTotal {
  readonly currencyId: string
  readonly figures: CustomerInstrumentRiskFigures
}

export interface CustomerInstrumentRiskView {
  readonly companyId: string
  readonly asOf: string
  readonly partyId: string | null
  readonly companyAccountId: string | null
  readonly customers: readonly CustomerInstrumentRiskLine[]
  readonly totals: readonly CustomerInstrumentRiskTotal[]
  /**
   * SINAN-CEVAP 7699654748: the view shows a live dishonoured cheque / note with no item link of its own at its whole face
   * value — the dated view never applies the Sales risk's open-receivable cap (SINAN-CEVAP 7697199223 item 3).
   */
  readonly uncappedDishonoured: boolean
}

export interface CustomerInstrumentRiskRequest {
  readonly asOf: string
  readonly partyId: string | null
  readonly companyAccountId: string | null
}

function decodeRiskAmount(value: unknown, currencyId: string): AmountView | null {
  if (!isRecord(value) || !hasExactKeys(value, ['disclosure', 'money'])) return null
  if (value.disclosure === 'Visible') {
    const money = value.money
    if (!isRecord(money) || !hasExactKeys(money, ['amount', 'currencyId'])) return null
    // A bucket may be empty: zero is a real sum here, never a placeholder.
    if (!isNonNegativeDecimalText(money.amount) || money.currencyId !== currencyId) return null
    return { disclosure: 'Visible', money: { amount: money.amount, currencyId } }
  }
  if ((value.disclosure === 'Redacted' || value.disclosure === 'Unavailable') && value.money === null) {
    return { disclosure: value.disclosure, money: null }
  }
  return null
}

function decodeFigures(value: unknown, currencyId: string): CustomerInstrumentRiskFigures | null {
  if (!isRecord(value) || !hasExactKeys(value, RISK_BUCKETS)) return null
  const figures: Partial<Record<CustomerInstrumentRiskBucketName, CustomerInstrumentRiskBucket>> = {}
  for (const name of RISK_BUCKETS) {
    const bucket = value[name]
    if (!isRecord(bucket) || !hasExactKeys(bucket, ['count', 'amount'])) return null
    if (typeof bucket.count !== 'number' || !Number.isSafeInteger(bucket.count) || bucket.count < 0) return null
    const amount = decodeRiskAmount(bucket.amount, currencyId)
    // An empty bucket's visible sum is zero and a non-empty one's is not: the two facts must agree.
    if (amount === null || (amount.disclosure === 'Visible' && (bucket.count === 0) !== !/[1-9]/.test(amount.money.amount))) {
      return null
    }
    figures[name] = { count: bucket.count, amount }
  }
  return figures as CustomerInstrumentRiskFigures
}

export function decodeCustomerInstrumentRisk(value: unknown, companyId: string): Decoded<CustomerInstrumentRiskView> {
  const keys = ['companyId', 'asOf', 'partyId', 'companyAccountId', 'customers', 'totals', 'uncappedDishonoured']
  if (!isRecord(value) || !hasExactKeys(value, keys)) return FAIL
  if (value.companyId !== companyId || !isDate(value.asOf) || typeof value.uncappedDishonoured !== 'boolean'
    || !isNullableUuid(value.partyId)
    || !isNullableUuid(value.companyAccountId) || (value.partyId === null) !== (value.companyAccountId === null)
    || !Array.isArray(value.customers) || !Array.isArray(value.totals)) {
    return FAIL
  }
  const customers: CustomerInstrumentRiskLine[] = []
  for (const raw of value.customers) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['partyId', 'companyAccountId', 'currencyId', 'figures'])) return FAIL
    if (!isBoundUuid(raw.partyId) || !isBoundUuid(raw.companyAccountId) || !isBoundUuid(raw.currencyId)) return FAIL
    // A customer-scoped view carries only that customer.
    if (value.partyId !== null && (raw.partyId !== value.partyId || raw.companyAccountId !== value.companyAccountId)) {
      return FAIL
    }
    const figures = decodeFigures(raw.figures, raw.currencyId)
    if (figures === null) return FAIL
    customers.push({ partyId: raw.partyId, companyAccountId: raw.companyAccountId, currencyId: raw.currencyId, figures })
  }
  const totals: CustomerInstrumentRiskTotal[] = []
  for (const raw of value.totals) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['currencyId', 'figures']) || !isBoundUuid(raw.currencyId)) return FAIL
    const figures = decodeFigures(raw.figures, raw.currencyId)
    if (figures === null) return FAIL
    totals.push({ currencyId: raw.currencyId, figures })
  }
  return ok({
    companyId,
    asOf: value.asOf,
    partyId: value.partyId,
    companyAccountId: value.companyAccountId,
    customers,
    totals,
    uncappedDishonoured: value.uncappedDishonoured,
  })
}

// ---------------------------------------------------------------------------------
// P2-f1c (SINAN-CEVAP 7568133617 maddeler 1 ve 2): the overdue endorsed list with its per-item bulk settlement, and the
// endorsement as an allocatable source (`CustomerInstrumentEndorsementV1.cs`).
// ---------------------------------------------------------------------------------

export interface CustomerInstrumentOverdueEndorsementPage {
  readonly companyId: string
  readonly asOf: string
  readonly items: readonly CustomerInstrumentView[]
  readonly windowFull: boolean
}

export interface CustomerInstrumentOverdueEndorsementRequest {
  readonly asOf: string
}

export interface CustomerInstrumentSettlementItem {
  readonly instrumentId: string
  readonly expectedVersion: string
  /** FNS-D276: the document that verifies the endorsee's collection of THIS instrument (required). */
  readonly evidence: CustomerInstrumentSettlementEvidence
}

export interface CustomerInstrumentBulkSettleRequest {
  readonly occurredOn: string
  readonly items: readonly CustomerInstrumentSettlementItem[]
  readonly note: string | null
}

export interface CustomerInstrumentBulkSettleItemResult {
  readonly instrumentId: string
  readonly outcome: CustomerInstrumentCommandResult['outcome']
  /** The settled instrument (EndorsementSettled) on success; null otherwise. */
  readonly resource: CustomerInstrumentView | null
  readonly isReplay: boolean
  readonly originalCorrelationId: string
  readonly issues: readonly ValidationIssue[]
}

export interface CustomerInstrumentBulkSettleResult {
  readonly outcome: CustomerInstrumentCommandResult['outcome']
  readonly companyId: string
  readonly items: readonly CustomerInstrumentBulkSettleItemResult[]
  readonly isReplay: boolean
  readonly originalCorrelationId: string
  readonly issues: readonly ValidationIssue[]
}

export type CustomerInstrumentAllocationStatus = 'Active' | 'Released'
export type CustomerInstrumentAllocationReleaseKind = 'Command' | 'Dishonour' | 'InvoiceCancellation'

export interface CustomerInstrumentAllocationView {
  readonly id: string
  readonly companyId: string
  readonly instrumentId: string
  readonly openItemId: string
  readonly currencyId: string
  /** #1292 review A P2-1: shown only with the instrument amount grant (`Redacted` / `Unavailable` otherwise). */
  readonly amount: AmountView
  readonly status: CustomerInstrumentAllocationStatus
  readonly version: string
  readonly reason: string
  readonly economicDate: string
  readonly createdBy: string
  readonly createdAtUtc: string
  readonly releaseKind: CustomerInstrumentAllocationReleaseKind | null
  readonly releasedBy: string | null
  readonly releasedAtUtc: string | null
  readonly releaseReason: string | null
  readonly releaseEconomicDate: string | null
  /**
   * P2-f1d (SINAN-CEVAP 7578572430 madde 1): a cross-currency allocation's open item side, its TCMB forex selling rate and
   * the rate day (the endorsement day) — all four or none. The item side follows the same disclosure as `amount`.
   */
  readonly itemCurrencyId: string | null
  readonly itemAmount: AmountView | null
  readonly exchangeRate: string | null
  readonly rateDay: string | null
  /** P2-f1d (madde 2): the beneficiary account that allocated a credit a balance transfer moved to it (both or neither). */
  readonly allocationPartyId: string | null
  readonly allocationAccountId: string | null
}

export interface CustomerInstrumentAllocationPage {
  readonly companyId: string
  readonly instrumentId: string
  readonly instrumentVersion: string
  readonly instrumentStatus: CustomerInstrumentStatus
  readonly currencyId: string
  readonly originalAmount: AmountView
  /** The server's figure; a visible zero when nothing is left (or the instrument is no longer endorsed). */
  readonly unallocatedAmount: AmountView
  readonly items: readonly CustomerInstrumentAllocationView[]
}

export type CustomerInstrumentAllocationCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: CustomerInstrumentAllocationView
      readonly isReplay: boolean
      readonly originalCorrelationId: string
      readonly issues: readonly ValidationIssue[]
    }
  | {
      readonly outcome: Exclude<CustomerInstrumentCommandResult['outcome'], 'Succeeded'>
      readonly resource: null
      readonly isReplay: boolean
      readonly originalCorrelationId: string
      readonly issues: readonly ValidationIssue[]
    }

export interface CreateCustomerInstrumentAllocationRequest {
  readonly allocationId: string
  readonly instrumentId: string
  readonly expectedInstrumentVersion: string
  readonly openItemId: string
  readonly expectedOpenItemVersion: string
  readonly amount: string
  readonly reason: string
  readonly economicDate: string
  /** P2-f1d: a cross-currency pair names the FOREIGN side's currency (the amount's); left out for the same currency. */
  readonly amountCurrencyId?: string
}

export interface ReleaseCustomerInstrumentAllocationRequest {
  readonly allocationId: string
  readonly expectedAllocationVersion: string
  readonly expectedOpenItemVersion: string
  readonly reason: string
  readonly economicDate: string
}

function decodeIssues(value: unknown): ValidationIssue[] | null {
  if (!Array.isArray(value)) return null
  const issues: ValidationIssue[] = []
  for (const raw of value) {
    if (!isRecord(raw) || !hasExactKeys(raw, ['field', 'code']) || typeof raw.field !== 'string' || !isText(raw.code)) {
      return null
    }
    issues.push({ field: raw.field, code: raw.code })
  }
  return issues
}

export function decodeCustomerInstrumentOverdueEndorsementPage(
  value: unknown,
  companyId: string,
  asOf: string,
): Decoded<CustomerInstrumentOverdueEndorsementPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'asOf', 'items', 'windowFull'])) return FAIL
  if (value.companyId !== companyId || value.asOf !== asOf || !Array.isArray(value.items)
    || typeof value.windowFull !== 'boolean') {
    return FAIL
  }
  const items: CustomerInstrumentView[] = []
  for (const raw of value.items) {
    const item = decodeCustomerInstrument(raw, companyId)
    // Only an endorsed, not settled instrument due before the as-of day belongs in this list.
    if (!item.ok || item.value.status !== 'Endorsed' || !(item.value.dueOn < asOf)) return FAIL
    items.push(item.value)
  }
  return ok({ companyId, asOf, items, windowFull: value.windowFull })
}

export function decodeCustomerInstrumentBulkSettleResult(
  value: unknown,
  companyId: string,
  requested: readonly string[],
): Decoded<CustomerInstrumentBulkSettleResult> {
  const keys = ['outcome', 'companyId', 'items', 'isReplay', 'originalCorrelationId', 'issues']
  if (!isRecord(value) || !hasExactKeys(value, keys)) return FAIL
  if (typeof value.outcome !== 'string' || !COMMAND_OUTCOMES.includes(value.outcome) || value.companyId !== companyId
    || !Array.isArray(value.items) || typeof value.isReplay !== 'boolean' || typeof value.originalCorrelationId !== 'string') {
    return FAIL
  }
  const issues = decodeIssues(value.issues)
  if (issues === null) return FAIL
  const items: CustomerInstrumentBulkSettleItemResult[] = []
  for (const raw of value.items) {
    const itemKeys = ['instrumentId', 'outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues']
    if (!isRecord(raw) || !hasExactKeys(raw, itemKeys) || !isBoundUuid(raw.instrumentId)) return FAIL
    if (typeof raw.outcome !== 'string' || !COMMAND_OUTCOMES.includes(raw.outcome) || typeof raw.isReplay !== 'boolean'
      || typeof raw.originalCorrelationId !== 'string' || (raw.isReplay && raw.originalCorrelationId.length === 0)) {
      return FAIL
    }
    const itemIssues = decodeIssues(raw.issues)
    if (itemIssues === null) return FAIL
    let resource: CustomerInstrumentView | null = null
    if (raw.outcome === 'Succeeded') {
      const decoded = decodeCustomerInstrument(raw.resource, companyId)
      if (!decoded.ok || decoded.value.id !== raw.instrumentId || decoded.value.status !== 'EndorsementSettled') return FAIL
      resource = decoded.value
    } else if (raw.resource !== null) {
      return FAIL
    }
    items.push({
      instrumentId: raw.instrumentId,
      outcome: raw.outcome as CustomerInstrumentCommandResult['outcome'],
      resource,
      isReplay: raw.isReplay,
      originalCorrelationId: raw.originalCorrelationId,
      issues: itemIssues,
    })
  }
  // A processed request answers every requested instrument once, in order; a refused one answers none.
  if (value.outcome === 'Succeeded'
    ? items.length !== requested.length || items.some((item, index) => item.instrumentId !== requested[index])
    : items.length !== 0) {
    return FAIL
  }
  return ok({
    outcome: value.outcome as CustomerInstrumentCommandResult['outcome'],
    companyId,
    items,
    isReplay: value.isReplay,
    originalCorrelationId: value.originalCorrelationId,
    issues,
  })
}

const ALLOCATION_KEYS = [
  'id', 'companyId', 'instrumentId', 'openItemId', 'currencyId', 'amount', 'status', 'version', 'reason', 'economicDate',
  'createdBy', 'createdAtUtc', 'releaseKind', 'releasedBy', 'releasedAtUtc', 'releaseReason', 'releaseEconomicDate',
  'itemCurrencyId', 'itemAmount', 'exchangeRate', 'rateDay', 'allocationPartyId', 'allocationAccountId',
] as const
const RELEASE_KINDS: readonly string[] = ['Command', 'Dishonour', 'InvoiceCancellation']

export function decodeCustomerInstrumentAllocation(
  value: unknown,
  companyId: string,
): Decoded<CustomerInstrumentAllocationView> {
  if (!isRecord(value) || !hasExactKeys(value, ALLOCATION_KEYS)) return FAIL
  const v = value
  if (!isBoundUuid(v.id) || v.companyId !== companyId || !isBoundUuid(v.instrumentId) || !isBoundUuid(v.openItemId)
    || !isBoundUuid(v.currencyId) || !isOpaqueVersion(v.version)
    || !isText(v.reason) || !isDate(v.economicDate) || !isText(v.createdBy) || !isInstant(v.createdAtUtc)) {
    return FAIL
  }
  const amount = decodeAmount(v.amount, v.currencyId)
  if (amount === null) return FAIL
  // The database's CK_CustomerInstrumentAllocations_Status / _Release, read back.
  if (v.status === 'Active') {
    if (v.releaseKind !== null || v.releasedBy !== null || v.releasedAtUtc !== null || v.releaseReason !== null
      || v.releaseEconomicDate !== null) {
      return FAIL
    }
  } else if (v.status === 'Released') {
    if (typeof v.releaseKind !== 'string' || !RELEASE_KINDS.includes(v.releaseKind) || !isText(v.releasedBy)
      || !isInstant(v.releasedAtUtc) || !isText(v.releaseReason) || !isDate(v.releaseEconomicDate)
      || v.releaseEconomicDate < v.economicDate) {
      return FAIL
    }
  } else {
    return FAIL
  }
  // P2-f1d: the database's CK_CustomerInstrumentAllocations_CrossCurrency / _Beneficiary, read back.
  let itemAmount: AmountView | null = null
  if (v.itemCurrencyId === null) {
    if (v.itemAmount !== null || v.exchangeRate !== null || v.rateDay !== null) return FAIL
  } else {
    if (!isBoundUuid(v.itemCurrencyId) || v.itemCurrencyId === v.currencyId || typeof v.exchangeRate !== 'string'
      || !isPositiveDecimalText(v.exchangeRate) || !isDate(v.rateDay)) {
      return FAIL
    }
    itemAmount = decodeAmount(v.itemAmount, v.itemCurrencyId)
    if (itemAmount === null || itemAmount.disclosure !== amount.disclosure) return FAIL
  }
  if (v.allocationPartyId === null ? v.allocationAccountId !== null
    : !isBoundUuid(v.allocationPartyId) || !isBoundUuid(v.allocationAccountId)) {
    return FAIL
  }
  return ok({
    id: v.id,
    companyId,
    instrumentId: v.instrumentId,
    openItemId: v.openItemId,
    currencyId: v.currencyId,
    amount,
    status: v.status as CustomerInstrumentAllocationStatus,
    version: v.version,
    reason: v.reason,
    economicDate: v.economicDate,
    createdBy: v.createdBy,
    createdAtUtc: v.createdAtUtc,
    releaseKind: v.releaseKind as CustomerInstrumentAllocationReleaseKind | null,
    releasedBy: v.releasedBy as string | null,
    releasedAtUtc: v.releasedAtUtc as string | null,
    releaseReason: v.releaseReason as string | null,
    releaseEconomicDate: v.releaseEconomicDate as string | null,
    itemCurrencyId: v.itemCurrencyId as string | null,
    itemAmount,
    exchangeRate: v.exchangeRate as string | null,
    rateDay: v.rateDay as string | null,
    allocationPartyId: v.allocationPartyId as string | null,
    allocationAccountId: v.allocationAccountId as string | null,
  })
}

export function decodeCustomerInstrumentAllocationPage(
  value: unknown,
  companyId: string,
  instrumentId: string,
): Decoded<CustomerInstrumentAllocationPage> {
  const keys = ['companyId', 'instrumentId', 'instrumentVersion', 'instrumentStatus', 'currencyId', 'originalAmount',
    'unallocatedAmount', 'items']
  if (!isRecord(value) || !hasExactKeys(value, keys)) return FAIL
  const v = value
  if (v.companyId !== companyId || v.instrumentId !== instrumentId || !isOpaqueVersion(v.instrumentVersion)
    || typeof v.instrumentStatus !== 'string' || !STATUSES.includes(v.instrumentStatus) || !isBoundUuid(v.currencyId)
    || !Array.isArray(v.items)) {
    return FAIL
  }
  const originalAmount = decodeAmount(v.originalAmount, v.currencyId)
  // Zero is a real figure for what is left (non-negative), never a placeholder; both follow one disclosure decision.
  const unallocatedAmount = decodeRiskAmount(v.unallocatedAmount, v.currencyId)
  if (originalAmount === null || unallocatedAmount === null || originalAmount.disclosure !== unallocatedAmount.disclosure) {
    return FAIL
  }
  const items: CustomerInstrumentAllocationView[] = []
  for (const raw of v.items) {
    const item = decodeCustomerInstrumentAllocation(raw, companyId)
    if (!item.ok || item.value.instrumentId !== instrumentId || item.value.currencyId !== v.currencyId) return FAIL
    items.push(item.value)
  }
  return ok({
    companyId,
    instrumentId,
    instrumentVersion: v.instrumentVersion,
    instrumentStatus: v.instrumentStatus as CustomerInstrumentStatus,
    currencyId: v.currencyId,
    originalAmount,
    unallocatedAmount,
    items,
  })
}

export function decodeCustomerInstrumentAllocationCommandResult(
  value: unknown,
  companyId: string,
): Decoded<CustomerInstrumentAllocationCommandResult> {
  if (!isRecord(value) || !hasExactKeys(value, ['outcome', 'resource', 'isReplay', 'originalCorrelationId', 'issues'])) {
    return FAIL
  }
  if (typeof value.outcome !== 'string' || !COMMAND_OUTCOMES.includes(value.outcome) || typeof value.isReplay !== 'boolean'
    || typeof value.originalCorrelationId !== 'string' || (value.isReplay && value.originalCorrelationId.length === 0)) {
    return FAIL
  }
  const issues = decodeIssues(value.issues)
  if (issues === null) return FAIL
  const common = { isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId, issues }
  if (value.outcome === 'Succeeded') {
    const resource = decodeCustomerInstrumentAllocation(value.resource, companyId)
    return resource.ok ? ok({ outcome: 'Succeeded', resource: resource.value, ...common }) : FAIL
  }
  if (value.resource !== null) return FAIL
  return ok({
    outcome: value.outcome as Exclude<CustomerInstrumentCommandResult['outcome'], 'Succeeded'>,
    resource: null,
    ...common,
  })
}

// ---------------------------------------------------------------------------------
// FNS-D276: the Finance review list of revoked endorsement settlements (`CustomerInstrumentSettlementEvidenceV1.cs`).
// ---------------------------------------------------------------------------------

export interface CustomerInstrumentSettlementReviewView {
  readonly id: string
  readonly companyId: string
  readonly instrumentId: string
  readonly kind: CustomerInstrumentKind
  readonly serialNumber: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly faceAmount: AmountView
  /** Already used (allocated to invoices); not reversed, not deleted. Zero is a real figure. */
  readonly usedAmount: AmountView
  /** The right that disappeared with the revocation. Zero is a real figure. */
  readonly unusedAmount: AmountView
  readonly reason: string
  readonly revokedOn: string
  readonly status: 'Open'
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

export interface CustomerInstrumentSettlementReviewPage {
  readonly companyId: string
  readonly items: readonly CustomerInstrumentSettlementReviewView[]
  readonly windowFull: boolean
}

const REVIEW_KEYS = [
  'id', 'companyId', 'instrumentId', 'kind', 'serialNumber', 'partyId', 'companyAccountId', 'currencyId', 'faceAmount',
  'usedAmount', 'unusedAmount', 'reason', 'revokedOn', 'status', 'recordedBy', 'recordedAtUtc',
] as const

function decodeReview(value: unknown, companyId: string): CustomerInstrumentSettlementReviewView | null {
  if (!isRecord(value) || !hasExactKeys(value, REVIEW_KEYS)) return null
  const v = value
  if (!isBoundUuid(v.id) || v.companyId !== companyId || !isBoundUuid(v.instrumentId) || typeof v.kind !== 'string'
    || !KINDS.includes(v.kind) || !isText(v.serialNumber) || !isBoundUuid(v.partyId) || !isBoundUuid(v.companyAccountId)
    || !isBoundUuid(v.currencyId) || !isText(v.reason) || !isDate(v.revokedOn) || v.status !== 'Open'
    || !isText(v.recordedBy) || !isInstant(v.recordedAtUtc)) {
    return null
  }
  const faceAmount = decodeAmount(v.faceAmount, v.currencyId)
  const usedAmount = decodeRiskAmount(v.usedAmount, v.currencyId)
  const unusedAmount = decodeRiskAmount(v.unusedAmount, v.currencyId)
  // One disclosure decision covers the three figures.
  if (faceAmount === null || usedAmount === null || unusedAmount === null
    || usedAmount.disclosure !== faceAmount.disclosure || unusedAmount.disclosure !== faceAmount.disclosure) {
    return null
  }
  return {
    id: v.id,
    companyId,
    instrumentId: v.instrumentId,
    kind: v.kind as CustomerInstrumentKind,
    serialNumber: v.serialNumber,
    partyId: v.partyId,
    companyAccountId: v.companyAccountId,
    currencyId: v.currencyId,
    faceAmount,
    usedAmount,
    unusedAmount,
    reason: v.reason,
    revokedOn: v.revokedOn,
    status: 'Open',
    recordedBy: v.recordedBy,
    recordedAtUtc: v.recordedAtUtc,
  }
}

export function decodeCustomerInstrumentSettlementReviewPage(
  value: unknown,
  companyId: string,
): Decoded<CustomerInstrumentSettlementReviewPage> {
  if (!isRecord(value) || !hasExactKeys(value, ['companyId', 'items', 'windowFull'])) return FAIL
  if (value.companyId !== companyId || !Array.isArray(value.items) || typeof value.windowFull !== 'boolean') return FAIL
  const items: CustomerInstrumentSettlementReviewView[] = []
  for (const raw of value.items) {
    const item = decodeReview(raw, companyId)
    if (item === null) return FAIL
    items.push(item)
  }
  return ok({ companyId, items, windowFull: value.windowFull })
}
