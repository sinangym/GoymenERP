/**
 * Peşin müşteri kuralı, Adım 1 — the wire shape of the account's
 * working terms ("çalışma şekli", `GET /finance/working-terms/parties/{partyId}/accounts/{companyAccountId}` and its
 * commands), decoded strictly like ./CreditLimitContract.ts: exact member sets, the verified shell company, the asked party
 * and account. An answer that does not decode is never shown as data.
 *
 * Source: `PartyWorkingTermsV1.cs` (Finance.Contracts). `NotSelected` is the absence of an approved record (no default:
 * never shown as Vadeli); a command chooses only `Credit` (Vadeli) or `Cash` (Peşin).
 */

import {
  isBoundUuid,
  isInstant,
  isPositiveInt64Text,
  type CommandOutcomeName,
  type Decoded,
  type ValidationIssue,
} from './contract'

export type WorkingTerms = 'NotSelected' | 'Credit' | 'Cash'
export type ChosenWorkingTerms = Exclude<WorkingTerms, 'NotSelected'>
export type WorkingTermsStatus = 'Proposed' | 'Approved' | 'Rejected' | 'Superseded'
export type WorkingTermsSource = 'Direct' | 'Proposal' | 'OpeningBatch'

export interface WorkingTermsRecord {
  readonly id: string
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly terms: ChosenWorkingTerms
  readonly status: WorkingTermsStatus
  readonly source: WorkingTermsSource
  readonly reason: string
  readonly revision: string | null
  readonly rejectionReason: string | null
  readonly proposedAtUtc: string
  readonly decidedAtUtc: string | null
  readonly supersededAtUtc: string | null
  readonly version: string
}

export interface WorkingTermsAccount {
  readonly companyId: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly terms: WorkingTerms
  readonly effective: WorkingTermsRecord | null
  readonly pending: WorkingTermsRecord | null
  readonly revision: string
  readonly isOwnPending: boolean
}

export type WorkingTermsCommandResult =
  | {
      readonly outcome: 'Succeeded'
      readonly resource: WorkingTermsRecord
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

/** `POST /finance/working-terms` (approver, one step) and `POST …/proposals` (proposer). */
export interface WorkingTermsChangeBody {
  readonly partyId: string
  readonly companyAccountId: string
  readonly terms: ChosenWorkingTerms
  readonly reason: string
  readonly expectedRevision: string
}

export interface WorkingTermsApprovalBody {
  readonly expectedVersion: string
}

export interface WorkingTermsRejectionBody {
  readonly expectedVersion: string
  readonly reason: string
}

const FAIL = { ok: false } as const
const ok = <T,>(value: T): Decoded<T> => ({ ok: true, value })

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => Object.prototype.hasOwnProperty.call(value, key))
}

const RECORD_FIELDS = [
  'id', 'companyId', 'partyId', 'companyAccountId', 'terms', 'status', 'source', 'reason', 'revision', 'rejectionReason',
  'proposedAtUtc', 'decidedAtUtc', 'supersededAtUtc', 'version',
] as const
const ACCOUNT_FIELDS = [
  'companyId', 'partyId', 'companyAccountId', 'terms', 'effective', 'pending', 'revision', 'isOwnPending',
] as const
const CHOSEN: readonly string[] = ['Credit', 'Cash']
const ALL_TERMS: readonly string[] = ['NotSelected', 'Credit', 'Cash']
const STATUSES: readonly string[] = ['Proposed', 'Approved', 'Rejected', 'Superseded']
const SOURCES: readonly string[] = ['Direct', 'Proposal', 'OpeningBatch']
const COMMAND_OUTCOMES: readonly string[] = [
  'Unavailable', 'Denied', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded',
]

const isRevisionText = (value: unknown): value is string => value === '0' || isPositiveInt64Text(value)
const isNullableInstant = (value: unknown): value is string | null => value === null || isInstant(value)

function decodeRecord(value: unknown, companyId: string): WorkingTermsRecord | null {
  if (!isRecord(value) || !hasExactKeys(value, RECORD_FIELDS)) return null
  const {
    id, partyId, companyAccountId, terms, status, source, reason, revision, rejectionReason, proposedAtUtc, decidedAtUtc,
    supersededAtUtc, version,
  } = value
  if (value.companyId !== companyId) return null
  if (!isBoundUuid(id) || !isBoundUuid(partyId) || !isBoundUuid(companyAccountId)) return null
  if (typeof terms !== 'string' || !CHOSEN.includes(terms)) return null
  if (typeof status !== 'string' || !STATUSES.includes(status)) return null
  if (typeof source !== 'string' || !SOURCES.includes(source)) return null
  if (typeof reason !== 'string' || reason.trim().length === 0 || !isPositiveInt64Text(version)) return null
  if (!isInstant(proposedAtUtc) || !isNullableInstant(decidedAtUtc) || !isNullableInstant(supersededAtUtc)) return null
  if (revision !== null && !isPositiveInt64Text(revision)) return null
  if (status === 'Rejected') {
    if (typeof rejectionReason !== 'string' || rejectionReason.trim().length === 0) return null
    if (revision !== null || decidedAtUtc === null || source !== 'Proposal') return null
  } else if (rejectionReason !== null) {
    return null
  }
  if (status === 'Proposed' && (revision !== null || decidedAtUtc !== null || supersededAtUtc !== null || source !== 'Proposal')) {
    return null
  }
  if (status === 'Approved' && (revision === null || decidedAtUtc === null || supersededAtUtc !== null)) return null
  if (status === 'Superseded' && supersededAtUtc === null) return null
  return {
    id, companyId, partyId, companyAccountId, terms: terms as ChosenWorkingTerms, status: status as WorkingTermsStatus,
    source: source as WorkingTermsSource, reason, revision, rejectionReason: rejectionReason as string | null, proposedAtUtc,
    decidedAtUtc, supersededAtUtc, version,
  }
}

/** One account's working terms, of the asked party and account, in the verified shell company. */
export function decodeWorkingTermsAccount(value: unknown, companyId: string, partyId: string,
  companyAccountId: string): Decoded<WorkingTermsAccount> {
  if (!isRecord(value) || !hasExactKeys(value, ACCOUNT_FIELDS)) return FAIL
  if (value.companyId !== companyId || value.partyId !== partyId || value.companyAccountId !== companyAccountId) return FAIL
  const { terms, revision, isOwnPending } = value
  if (typeof terms !== 'string' || !ALL_TERMS.includes(terms) || !isRevisionText(revision) || typeof isOwnPending !== 'boolean') {
    return FAIL
  }
  const effective = value.effective === null ? null : decodeRecord(value.effective, companyId)
  const pending = value.pending === null ? null : decodeRecord(value.pending, companyId)
  if ((value.effective !== null && effective === null) || (value.pending !== null && pending === null)) return FAIL
  // NotSelected is exactly "no effective record"; otherwise the effective record names the terms and the revision.
  if (effective === null ? terms !== 'NotSelected' || revision !== '0'
    : effective.status !== 'Approved' || effective.terms !== terms || effective.revision !== revision) return FAIL
  if (pending !== null && pending.status !== 'Proposed') return FAIL
  if (isOwnPending && pending === null) return FAIL
  for (const record of [effective, pending]) {
    if (record !== null && (record.partyId !== partyId || record.companyAccountId !== companyAccountId)) return FAIL
  }
  return ok({ companyId, partyId, companyAccountId, terms: terms as WorkingTerms, effective, pending, revision, isOwnPending })
}

export function decodeWorkingTermsCommandResult(value: unknown, companyId: string): Decoded<WorkingTermsCommandResult> {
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
    if (!isRecord(raw) || !hasExactKeys(raw, ['field', 'code'])) return FAIL
    if (typeof raw.field !== 'string' || typeof raw.code !== 'string' || raw.code.length === 0) return FAIL
    issues.push({ field: raw.field, code: raw.code })
  }
  const common = { isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId, issues }
  if (value.outcome === 'Succeeded') {
    const resource = decodeRecord(value.resource, companyId)
    return resource === null || issues.length > 0 ? FAIL : ok({ outcome: 'Succeeded', resource, ...common })
  }
  if (value.resource !== null) return FAIL
  return ok({ outcome: value.outcome as Exclude<CommandOutcomeName, 'Succeeded'>, resource: null, ...common })
}
