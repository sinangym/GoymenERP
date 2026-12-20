/**
 * DBS-2 (FNS-D201, E-41): strict decoders for `GET /api/v1/finance/dbs`, `GET …/dbs/lines/{lineId}` and the DBS command
 * result. Exact key sets from contracts/openapi/goymen-erp-v1.json; any extra, missing or mistyped field is `null`. Amounts
 * stay the server's canonical text: usage, remaining limit and the limit warning are the server's, never computed here.
 */
import { isBoundUuid, isInstant, isOpaqueVersion } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import { hasExactKeys } from './wireShape'

export type DbsDirection = 'Collection' | 'Payment'
export type DbsLineStatus = 'Active' | 'Closed'
export type DbsProposalKind = 'Open' | 'ChangeLimit' | 'Close'
export type DbsProposalStatus = 'Proposed' | 'Approved' | 'Rejected'
export type DbsAssignmentStatus = 'Open' | 'Settled' | 'Cancelled'

export interface DbsLine {
  readonly id: string; readonly companyId: string; readonly direction: DbsDirection
  readonly bankPartyId: string; readonly bankCompanyAccountId: string
  readonly counterpartyPartyId: string | null; readonly counterpartyCompanyAccountId: string | null
  readonly currencyId: string; readonly limitAmount: string; readonly usedAmount: string; readonly remainingAmount: string
  readonly exceedsLimit: boolean; readonly openAssignmentCount: number; readonly nextDueDate: string | null
  readonly status: DbsLineStatus; readonly version: string
}
export interface DbsProposal {
  readonly id: string; readonly companyId: string; readonly lineId: string; readonly kind: DbsProposalKind
  readonly direction: DbsDirection; readonly bankPartyId: string; readonly bankCompanyAccountId: string
  readonly counterpartyPartyId: string | null; readonly counterpartyCompanyAccountId: string | null
  readonly currencyId: string; readonly limitAmount: string | null; readonly lineExpectedVersion: string | null
  readonly reason: string; readonly status: DbsProposalStatus; readonly isOwnProposal: boolean
  readonly proposedAtUtc: string; readonly decidedAtUtc: string | null; readonly decisionReason: string | null; readonly version: string
}
export interface DbsAssignment {
  readonly id: string; readonly companyId: string; readonly lineId: string; readonly openItemId: string
  readonly amount: string; readonly dueDate: string; readonly reference: string | null; readonly status: DbsAssignmentStatus
  readonly settlementAllocationId: string | null; readonly cancelReason: string | null
  readonly createdAtUtc: string; readonly closedAtUtc: string | null; readonly version: string
}
export interface DbsCurrency { readonly currencyId: string; readonly code: string; readonly displayLabel: string }
export interface DbsPartyDisplay { readonly partyId: string; readonly code: string; readonly legalName: string; readonly tradeName: string | null }
export interface DbsAssignableItem {
  readonly openItemId: string; readonly partyId: string; readonly companyAccountId: string; readonly outstandingAmount: string
  readonly dueOn: string | null; readonly economicDate: string | null; readonly version: string
}
export interface DbsSettlementCandidate { readonly assignmentId: string; readonly allocationId: string; readonly amount: string; readonly allocatedAtUtc: string }
export interface DbsWorkspace {
  readonly lines: readonly DbsLine[]; readonly pendingProposals: readonly DbsProposal[]
  readonly currencies: readonly DbsCurrency[]; readonly partyDisplays: readonly DbsPartyDisplay[]
}
export interface DbsLineDetail {
  readonly line: DbsLine; readonly assignments: readonly DbsAssignment[]; readonly proposals: readonly DbsProposal[]
  readonly assignableItems: readonly DbsAssignableItem[]; readonly settlementCandidates: readonly DbsSettlementCandidate[]
  readonly candidatesTruncated: boolean; readonly partyDisplays: readonly DbsPartyDisplay[]
  /** The assignments that use the line's limit now (open, or settled with a released allocation); the server's rule. */
  readonly usingAssignmentIds: readonly string[]
}
export interface DbsCommandResult {
  readonly outcome: string; readonly code: string | null; readonly proposal: DbsProposal | null; readonly line: DbsLine | null
  readonly assignment: DbsAssignment | null; readonly replayed: boolean; readonly originalCorrelationId: string | null
}

const LINE_FIELDS = ['id', 'companyId', 'direction', 'bankPartyId', 'bankCompanyAccountId', 'counterpartyPartyId',
  'counterpartyCompanyAccountId', 'currencyId', 'limitAmount', 'usedAmount', 'remainingAmount', 'exceedsLimit',
  'openAssignmentCount', 'nextDueDate', 'status', 'version'] as const
const PROPOSAL_FIELDS = ['id', 'companyId', 'lineId', 'kind', 'direction', 'bankPartyId', 'bankCompanyAccountId',
  'counterpartyPartyId', 'counterpartyCompanyAccountId', 'currencyId', 'limitAmount', 'lineExpectedVersion', 'reason', 'status',
  'isOwnProposal', 'proposedAtUtc', 'decidedAtUtc', 'decisionReason', 'version'] as const
const ASSIGNMENT_FIELDS = ['id', 'companyId', 'lineId', 'openItemId', 'amount', 'dueDate', 'reference', 'status',
  'settlementAllocationId', 'cancelReason', 'createdAtUtc', 'closedAtUtc', 'version'] as const
const CURRENCY_FIELDS = ['currencyId', 'code', 'displayLabel'] as const
const PARTY_FIELDS = ['partyId', 'code', 'legalName', 'tradeName'] as const
const ITEM_FIELDS = ['openItemId', 'partyId', 'companyAccountId', 'outstandingAmount', 'dueOn', 'economicDate', 'version'] as const
const SETTLEMENT_FIELDS = ['assignmentId', 'allocationId', 'amount', 'allocatedAtUtc'] as const
const WORKSPACE_FIELDS = ['lines', 'pendingProposals', 'currencies', 'partyDisplays'] as const
const DETAIL_FIELDS = ['line', 'assignments', 'proposals', 'assignableItems', 'settlementCandidates', 'candidatesTruncated', 'partyDisplays', 'usingAssignmentIds'] as const
const RESULT_FIELDS = ['outcome', 'code', 'proposal', 'line', 'assignment', 'replayed', 'originalCorrelationId'] as const

type Wire = Record<string, unknown>
const record = (value: unknown): value is Wire => typeof value === 'object' && value !== null && !Array.isArray(value)
const date = (value: unknown): boolean => typeof value === 'string' && isDateOnly(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const nullable = (value: unknown, valid: (item: unknown) => boolean) => value === null || valid(value)
const sameCompany = (value: unknown, company: string) => isBoundUuid(value) && (value as string).toLowerCase() === company.toLowerCase()
const oneOf = <T extends string>(value: unknown, values: readonly T[]): value is T => typeof value === 'string' && values.includes(value as T)
const DIRECTIONS = ['Collection', 'Payment'] as const

function list<T>(value: unknown, decode: (item: unknown) => T | null, key: (item: T) => string): readonly T[] | null {
  if (!Array.isArray(value)) return null
  const items = value.map(decode)
  if (items.some(item => item === null)) return null
  const decoded = items as T[]
  return new Set(decoded.map(key)).size === decoded.length ? decoded : null
}

export function decodeDbsLine(value: unknown, company: string): DbsLine | null {
  if (!record(value) || !hasExactKeys(value, LINE_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !oneOf(value.direction, DIRECTIONS) || !isBoundUuid(value.bankPartyId) || !isBoundUuid(value.bankCompanyAccountId)
    || !nullable(value.counterpartyPartyId, isBoundUuid) || !nullable(value.counterpartyCompanyAccountId, isBoundUuid)
    || (value.counterpartyPartyId === null) !== (value.counterpartyCompanyAccountId === null)
    || value.direction === 'Collection' && value.counterpartyPartyId === null
    || !isBoundUuid(value.currencyId) || !isPositiveDecimalText(value.limitAmount) || !isNonNegativeDecimalText(value.usedAmount)
    || typeof value.remainingAmount !== 'string' || !/^-?(0|[1-9]\d*)(\.\d+)?$/.test(value.remainingAmount)
    || typeof value.exceedsLimit !== 'boolean' || !Number.isSafeInteger(value.openAssignmentCount) || (value.openAssignmentCount as number) < 0
    || !nullable(value.nextDueDate, date) || !oneOf(value.status, ['Active', 'Closed'] as const) || !isOpaqueVersion(value.version)) return null
  return value as unknown as DbsLine
}

export function decodeDbsProposal(value: unknown, company: string): DbsProposal | null {
  if (!record(value) || !hasExactKeys(value, PROPOSAL_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.lineId) || !oneOf(value.kind, ['Open', 'ChangeLimit', 'Close'] as const) || !oneOf(value.direction, DIRECTIONS)
    || !isBoundUuid(value.bankPartyId) || !isBoundUuid(value.bankCompanyAccountId)
    || !nullable(value.counterpartyPartyId, isBoundUuid) || !nullable(value.counterpartyCompanyAccountId, isBoundUuid)
    || !isBoundUuid(value.currencyId) || !nullable(value.limitAmount, isPositiveDecimalText)
    || (value.kind === 'Close') !== (value.limitAmount === null)
    || !nullable(value.lineExpectedVersion, isOpaqueVersion) || (value.kind === 'Open') !== (value.lineExpectedVersion === null)
    || !text(value.reason) || !oneOf(value.status, ['Proposed', 'Approved', 'Rejected'] as const) || typeof value.isOwnProposal !== 'boolean'
    || !isInstant(value.proposedAtUtc) || !nullable(value.decidedAtUtc, isInstant) || !nullable(value.decisionReason, text)
    || (value.status === 'Proposed') !== (value.decidedAtUtc === null) || !isOpaqueVersion(value.version)) return null
  return value as unknown as DbsProposal
}

export function decodeDbsAssignment(value: unknown, company: string): DbsAssignment | null {
  if (!record(value) || !hasExactKeys(value, ASSIGNMENT_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.lineId) || !isBoundUuid(value.openItemId) || !isPositiveDecimalText(value.amount) || !date(value.dueDate)
    || !nullable(value.reference, text) || !oneOf(value.status, ['Open', 'Settled', 'Cancelled'] as const)
    || !nullable(value.settlementAllocationId, isBoundUuid) || (value.status === 'Settled') !== (value.settlementAllocationId !== null)
    || !nullable(value.cancelReason, text) || (value.status === 'Cancelled') !== (value.cancelReason !== null)
    || !isInstant(value.createdAtUtc) || !nullable(value.closedAtUtc, isInstant) || (value.status === 'Open') !== (value.closedAtUtc === null)
    || !isOpaqueVersion(value.version)) return null
  return value as unknown as DbsAssignment
}

const currency = (value: unknown): DbsCurrency | null => record(value) && hasExactKeys(value, CURRENCY_FIELDS)
  && isBoundUuid(value.currencyId) && text(value.code) && text(value.displayLabel) ? value as unknown as DbsCurrency : null
const party = (value: unknown): DbsPartyDisplay | null => record(value) && hasExactKeys(value, PARTY_FIELDS)
  && isBoundUuid(value.partyId) && text(value.code) && text(value.legalName) && (value.tradeName === null || typeof value.tradeName === 'string')
  ? value as unknown as DbsPartyDisplay : null
const item = (value: unknown): DbsAssignableItem | null => record(value) && hasExactKeys(value, ITEM_FIELDS)
  && isBoundUuid(value.openItemId) && isBoundUuid(value.partyId) && isBoundUuid(value.companyAccountId)
  && isPositiveDecimalText(value.outstandingAmount) && nullable(value.dueOn, date) && nullable(value.economicDate, date)
  && isOpaqueVersion(value.version) ? value as unknown as DbsAssignableItem : null
const settlement = (value: unknown): DbsSettlementCandidate | null => record(value) && hasExactKeys(value, SETTLEMENT_FIELDS)
  && isBoundUuid(value.assignmentId) && isBoundUuid(value.allocationId) && isPositiveDecimalText(value.amount)
  && isInstant(value.allocatedAtUtc) ? value as unknown as DbsSettlementCandidate : null

export function decodeDbsWorkspace(value: unknown, company: string): DbsWorkspace | null {
  if (!record(value) || !hasExactKeys(value, WORKSPACE_FIELDS)) return null
  const lines = list(value.lines, line => decodeDbsLine(line, company), line => line.id)
  const pendingProposals = list(value.pendingProposals, proposal => decodeDbsProposal(proposal, company), proposal => proposal.id)
  const currencies = list(value.currencies, currency, entry => entry.currencyId)
  const partyDisplays = list(value.partyDisplays, party, entry => entry.partyId)
  if (lines === null || pendingProposals === null || currencies === null || partyDisplays === null
    || pendingProposals.some(proposal => proposal.status !== 'Proposed')) return null
  return { lines, pendingProposals, currencies, partyDisplays }
}

export function decodeDbsLineDetail(value: unknown, company: string, lineId: string): DbsLineDetail | null {
  if (!record(value) || !hasExactKeys(value, DETAIL_FIELDS) || typeof value.candidatesTruncated !== 'boolean') return null
  const line = decodeDbsLine(value.line, company)
  if (line === null || line.id.toLowerCase() !== lineId.toLowerCase()) return null
  const assignments = list(value.assignments, assignment => decodeDbsAssignment(assignment, company), assignment => assignment.id)
  const proposals = list(value.proposals, proposal => decodeDbsProposal(proposal, company), proposal => proposal.id)
  const assignableItems = list(value.assignableItems, item, entry => entry.openItemId)
  const settlementCandidates = list(value.settlementCandidates, settlement, entry => entry.allocationId)
  const partyDisplays = list(value.partyDisplays, party, entry => entry.partyId)
  const usingAssignmentIds = list(value.usingAssignmentIds, id => isBoundUuid(id) ? id as string : null, id => id.toLowerCase())
  if (assignments === null || proposals === null || assignableItems === null || settlementCandidates === null || partyDisplays === null
    || usingAssignmentIds === null
    || usingAssignmentIds.some(id => !assignments.some(entry => entry.id === id && entry.status !== 'Cancelled'))
    || assignments.some(entry => entry.lineId !== line.id) || proposals.some(entry => entry.lineId !== line.id)
    || settlementCandidates.some(entry => !assignments.some(assignment => assignment.id === entry.assignmentId))) return null
  return { line, assignments, proposals, assignableItems, settlementCandidates, candidatesTruncated: value.candidatesTruncated, partyDisplays,
    usingAssignmentIds }
}

export function decodeDbsCommandResult(value: unknown, company: string): DbsCommandResult | null {
  if (!record(value) || !hasExactKeys(value, RESULT_FIELDS) || !text(value.outcome) || !nullable(value.code, text)
    || typeof value.replayed !== 'boolean' || !nullable(value.originalCorrelationId, text)) return null
  const proposal = value.proposal === null ? null : decodeDbsProposal(value.proposal, company)
  const line = value.line === null ? null : decodeDbsLine(value.line, company)
  const assignment = value.assignment === null ? null : decodeDbsAssignment(value.assignment, company)
  if (value.proposal !== null && proposal === null || value.line !== null && line === null
    || value.assignment !== null && assignment === null) return null
  return { outcome: value.outcome, code: value.code as string | null, proposal, line, assignment, replayed: value.replayed,
    originalCorrelationId: value.originalCorrelationId as string | null }
}
