/**
 * AG-079 / AG-108 (SAT-D524, K-04) — bağlantı: wire shapes, strict decoders and transport.
 *
 * The bağlantı quantity, the bound total and the remaining are the server's exact text; nothing is summed or compared here except
 * for display. A bind/revision above the bağlantı is the server's refusal (`sales_contract_commitment_exceeded`); the screen only
 * shows it. A command whose outcome is unknown keeps its key and is retried with the same key and body.
 */
import { decodeQuantityBuckets, type QuantityBuckets } from './quantityBuckets'
import { headers, readFailure, request } from './api'
import { CREATED_STATUS, STATE_COMMAND_STATUS, decodeProblem } from './contract'
import type { OrderCommandOutcome } from './orderAttempt'
import { SALES_CONTRACTS_PATH, salesContractPath } from './salesContract'
import type { ViewOutcome } from '../shell/uiState'

export const salesContractCommitmentPath = (contractId: string) => `${salesContractPath(contractId)}/commitment`
export const salesContractAllocationsPath = (contractId: string) => `${salesContractCommitmentPath(contractId)}/allocations`
export const salesContractAllocationPath = (contractId: string, allocationId: string, action: 'revisions' | 'withdrawal') =>
  `${salesContractAllocationsPath(contractId)}/${encodeURIComponent(allocationId)}/${action}`
export const SALES_CONTRACT_COMMITMENT_REPORT_PATH = '/sales/contract-commitments'

export const ALLOCATION_CHANGE = ['Bound', 'Revised', 'Withdrawn', 'Released'] as const
export type AllocationChange = (typeof ALLOCATION_CHANGE)[number]

export interface SalesContractAllocationRevision {
  readonly revision: number
  readonly quantity: string
  readonly delta: string
  readonly change: AllocationChange
  readonly productId: string
  readonly recordedBy: string
  readonly recordedAtUtc: string
  readonly reason: string | null
}

export interface SalesContractAllocation {
  readonly allocationId: string
  readonly orderId: string
  readonly orderLineId: string
  readonly productId: string
  readonly revision: number
  readonly quantity: string
  readonly isActive: boolean
  readonly revisions: readonly SalesContractAllocationRevision[]
}

/** R6: one bağlantı increase proposal (the ceiling moves only on approval by someone other than the proposer). */
export interface SalesContractIncreaseProposal {
  readonly proposalId: string
  readonly proposalNo: number
  readonly fromQuantity: string
  readonly toQuantity: string
  readonly state: 'Pending' | 'Approved' | 'Rejected'
  readonly proposedBy: string
  readonly proposedAtUtc: string
  readonly reason: string | null
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
}

export interface SalesContractCommitment {
  readonly contractId: string
  readonly contractNo: number
  readonly partyId: string
  readonly companyAccountId: string
  readonly unitId: string
  readonly committedQuantity: string
  /** Ü: approved net product determination. */
  readonly allocatedQuantity: string
  /** T−Ü: product not yet determined. */
  readonly productUndeterminedQuantity: string
  /** S: net definite shipment of the bound lines; null when the delivery owner did not answer (never 0). */
  readonly shippedQuantity: string | null
  /** Ü−S */
  readonly determinedNotShippedQuantity: string | null
  /** T−S */
  readonly notShippedQuantity: string | null
  /** Shown separately; never subtracted again. */
  readonly openShipmentRequestQuantity: string | null
  readonly version: string
  readonly createdBy: string
  readonly createdAtUtc: string
  readonly allocations: readonly SalesContractAllocation[]
  readonly increaseProposals: readonly SalesContractIncreaseProposal[]
  /** AG-049: the server's four buckets; null when the answer carries none (an older server). */
  readonly quantityBuckets: QuantityBuckets | null
}

export interface RecordCommitmentBody { readonly unitId: string; readonly quantity: string }
export interface BindAllocationBody {
  readonly expectedVersion: string
  readonly orderId: string
  readonly orderLineId: string
  readonly quantity: string
}
export interface ReviseAllocationBody { readonly expectedVersion: string; readonly quantity: string; readonly reason: string | null }
export interface WithdrawAllocationBody { readonly expectedVersion: string; readonly reason: string }

type Obj = Record<string, unknown>

const QUANTITY = /^(0|[1-9][0-9]*)(\.[0-9]+)?$/
const SIGNED = /^-?(0|[1-9][0-9]*)(\.[0-9]+)?$/
const VERSION = /^[1-9][0-9]*$/
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

function exact(value: unknown, keys: readonly string[]): value is Obj {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return false
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => own.includes(key))
}

const isGuid = (value: unknown): value is string => typeof value === 'string' && GUID.test(value)
const isText = (value: unknown): value is string => typeof value === 'string' && value.length > 0
const isQuantity = (value: unknown): value is string => typeof value === 'string' && QUANTITY.test(value)
const isInstant = (value: unknown): value is string => typeof value === 'string' && !Number.isNaN(Date.parse(value))
const isPositiveInt = (value: unknown): value is number => typeof value === 'number' && Number.isInteger(value) && value >= 1

function decodeRevision(value: unknown): SalesContractAllocationRevision | null {
  if (!exact(value, ['revision', 'quantity', 'delta', 'change', 'productId', 'recordedBy', 'recordedAtUtc', 'reason'])) return null
  if (!isPositiveInt(value.revision) || !isQuantity(value.quantity) || typeof value.delta !== 'string' || !SIGNED.test(value.delta)
    || !ALLOCATION_CHANGE.includes(value.change as AllocationChange) || !isGuid(value.productId) || !isText(value.recordedBy)
    || !isInstant(value.recordedAtUtc) || !(value.reason === null || isText(value.reason))) return null
  return {
    revision: value.revision, quantity: value.quantity, delta: value.delta, change: value.change as AllocationChange,
    productId: value.productId, recordedBy: value.recordedBy, recordedAtUtc: value.recordedAtUtc, reason: value.reason as string | null,
  }
}

function decodeAllocation(value: unknown): SalesContractAllocation | null {
  if (!exact(value, ['allocationId', 'orderId', 'orderLineId', 'productId', 'revision', 'quantity', 'isActive', 'revisions'])) return null
  if (!isGuid(value.allocationId) || !isGuid(value.orderId) || !isGuid(value.orderLineId) || !isGuid(value.productId)
    || !isPositiveInt(value.revision) || !isQuantity(value.quantity) || typeof value.isActive !== 'boolean'
    || !Array.isArray(value.revisions) || value.revisions.length !== value.revision) return null
  const revisions = value.revisions.map(decodeRevision)
  if (revisions.some((item) => item === null)) return null
  return {
    allocationId: value.allocationId, orderId: value.orderId, orderLineId: value.orderLineId, productId: value.productId,
    revision: value.revision, quantity: value.quantity, isActive: value.isActive,
    revisions: revisions as SalesContractAllocationRevision[],
  }
}

/** The strict decoder: exact keys, ids, exact quantity text; `expectedContractId` binds the answer to the asked contract. */
export function decodeSalesContractCommitment(value: unknown, expectedContractId?: string): SalesContractCommitment | null {
  const hasBuckets = typeof value === 'object' && value !== null && 'quantityBuckets' in value
  if (!exact(value, ['contractId', 'contractNo', 'partyId', 'companyAccountId', 'unitId', 'committedQuantity', 'allocatedQuantity',
    'productUndeterminedQuantity', 'shippedQuantity', 'determinedNotShippedQuantity', 'notShippedQuantity',
    'openShipmentRequestQuantity', 'version', 'createdBy', 'createdAtUtc', 'allocations', 'increaseProposals',
    ...(hasBuckets ? ['quantityBuckets'] : [])])) return null
  const quantityBuckets = hasBuckets ? decodeQuantityBuckets(value.quantityBuckets) : null
  if (hasBuckets && quantityBuckets === null) return null
  if (!Array.isArray(value.increaseProposals)) return null
  const proposals = value.increaseProposals.map(decodeProposal)
  if (proposals.some((item) => item === null)) return null
  const optionalQuantity = (item: unknown) => item === null || isQuantity(item)
  if (!optionalQuantity(value.shippedQuantity) || !optionalQuantity(value.determinedNotShippedQuantity)
    || !optionalQuantity(value.notShippedQuantity) || !optionalQuantity(value.openShipmentRequestQuantity)
    || (value.shippedQuantity === null) !== (value.notShippedQuantity === null)
    || (value.shippedQuantity === null) !== (value.determinedNotShippedQuantity === null)) return null
  if (!isGuid(value.contractId) || typeof value.contractNo !== 'number' || !Number.isInteger(value.contractNo) || value.contractNo < 0
    || !isGuid(value.partyId) || !isGuid(value.companyAccountId) || !isGuid(value.unitId) || !isQuantity(value.committedQuantity)
    || !isQuantity(value.allocatedQuantity) || !isQuantity(value.productUndeterminedQuantity) || typeof value.version !== 'string'
    || !VERSION.test(value.version) || !isText(value.createdBy) || !isInstant(value.createdAtUtc) || !Array.isArray(value.allocations)) {
    return null
  }
  if (expectedContractId !== undefined && value.contractId.toLowerCase() !== expectedContractId.toLowerCase()) return null
  const allocations = value.allocations.map(decodeAllocation)
  if (allocations.some((item) => item === null)) return null
  return {
    contractId: value.contractId, contractNo: value.contractNo, partyId: value.partyId, companyAccountId: value.companyAccountId,
    unitId: value.unitId, committedQuantity: value.committedQuantity, allocatedQuantity: value.allocatedQuantity,
    productUndeterminedQuantity: value.productUndeterminedQuantity, shippedQuantity: value.shippedQuantity as string | null,
    determinedNotShippedQuantity: value.determinedNotShippedQuantity as string | null,
    notShippedQuantity: value.notShippedQuantity as string | null,
    openShipmentRequestQuantity: value.openShipmentRequestQuantity as string | null, version: value.version, createdBy: value.createdBy, createdAtUtc: value.createdAtUtc,
    allocations: allocations as SalesContractAllocation[],
    increaseProposals: proposals as SalesContractIncreaseProposal[],
    quantityBuckets,
  }
}

function decodeProposal(value: unknown): SalesContractIncreaseProposal | null {
  if (!exact(value, ['proposalId', 'proposalNo', 'fromQuantity', 'toQuantity', 'state', 'proposedBy', 'proposedAtUtc', 'reason',
    'decidedBy', 'decidedAtUtc', 'decisionReason'])) return null
  if (!isGuid(value.proposalId) || !isPositiveInt(value.proposalNo) || !isQuantity(value.fromQuantity) || !isQuantity(value.toQuantity)
    || !(value.state === 'Pending' || value.state === 'Approved' || value.state === 'Rejected') || !isText(value.proposedBy)
    || !isInstant(value.proposedAtUtc) || !(value.reason === null || isText(value.reason))
    || !(value.decidedBy === null || isText(value.decidedBy)) || !(value.decidedAtUtc === null || isInstant(value.decidedAtUtc))
    || !(value.decisionReason === null || isText(value.decisionReason))) return null
  return {
    proposalId: value.proposalId, proposalNo: value.proposalNo, fromQuantity: value.fromQuantity, toQuantity: value.toQuantity,
    state: value.state, proposedBy: value.proposedBy, proposedAtUtc: value.proposedAtUtc, reason: value.reason as string | null,
    decidedBy: value.decidedBy as string | null, decidedAtUtc: value.decidedAtUtc as string | null,
    decisionReason: value.decisionReason as string | null,
  }
}

export const salesContractIncreasesPath = (contractId: string) => `${salesContractCommitmentPath(contractId)}/increases`
export const salesContractIncreaseDecisionPath = (contractId: string, proposalId: string, decision: 'approval' | 'rejection') =>
  `${salesContractIncreasesPath(contractId)}/${encodeURIComponent(proposalId)}/${decision}`

export interface ProposeIncreaseBody { readonly expectedVersion: string; readonly quantity: string; readonly reason: string | null }
export interface DecideIncreaseBody { readonly expectedVersion: string; readonly reason: string | null }

export function decodeSalesContractCommitmentList(value: unknown): readonly SalesContractCommitment[] | null {
  if (!exact(value, ['items']) || !Array.isArray(value.items)) return null
  const items = value.items.map((item) => decodeSalesContractCommitment(item))
  return items.some((item) => item === null) ? null : (items as SalesContractCommitment[])
}

/** 404 = no bağlantı recorded on this contract yet (the screen offers to record one); any other failure is a view state. */
export async function fetchSalesContractCommitment(contractId: string, companyId: string, signal?: AbortSignal):
  Promise<ViewOutcome<SalesContractCommitment | null>> {
  const raw = await request(salesContractCommitmentPath(contractId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status === 404) return { type: 'ok-single', data: null }
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const view = decodeSalesContractCommitment(raw.body, contractId)
  return view === null ? { type: 'malformed' } : { type: 'ok-single', data: view }
}

export async function fetchSalesContractCommitmentReport(companyId: string, signal?: AbortSignal):
  Promise<ViewOutcome<readonly SalesContractCommitment[]>> {
  const raw = await request(SALES_CONTRACT_COMMITMENT_REPORT_PATH, { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const items = decodeSalesContractCommitmentList(raw.body)
  return items === null ? { type: 'malformed' } : { type: 'ok-single', data: items }
}

export interface CommitmentMutation { readonly commitment: SalesContractCommitment; readonly isReplay: boolean }
export interface CommitmentCommandContext { readonly idempotencyKey: string; readonly companyId: string }

async function command(path: string, body: unknown, expectedStatus: number, contractId: string, context: CommitmentCommandContext,
  signal?: AbortSignal): Promise<OrderCommandOutcome<CommitmentMutation>> {
  const raw = await request(path, {
    method: 'POST',
    headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey },
    body: JSON.stringify(body),
  }, signal)
  if ('failure' in raw) {
    if (raw.failure === 'aborted') return { type: 'aborted' }
    if (raw.failure === 'offline') return { type: 'offline' }
    return { type: 'network-error' }
  }
  if (raw.status !== expectedStatus) {
    if (raw.status >= 200 && raw.status < 300) return { type: 'malformed' }
    return { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const commitment = decodeSalesContractCommitment(raw.body, contractId)
  if (commitment === null || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: { commitment, isReplay: raw.replayed } }
}

export const recordSalesContractCommitment = (contractId: string, body: RecordCommitmentBody, context: CommitmentCommandContext,
  signal?: AbortSignal) =>
  command(salesContractCommitmentPath(contractId), { unitId: body.unitId, quantity: body.quantity }, CREATED_STATUS, contractId,
    context, signal)

export const bindSalesContractAllocation = (contractId: string, body: BindAllocationBody, context: CommitmentCommandContext,
  signal?: AbortSignal) =>
  command(salesContractAllocationsPath(contractId), {
    expectedVersion: body.expectedVersion, orderId: body.orderId, orderLineId: body.orderLineId, quantity: body.quantity,
  }, STATE_COMMAND_STATUS, contractId, context, signal)

export const reviseSalesContractAllocation = (contractId: string, allocationId: string, body: ReviseAllocationBody,
  context: CommitmentCommandContext, signal?: AbortSignal) =>
  command(salesContractAllocationPath(contractId, allocationId, 'revisions'), {
    expectedVersion: body.expectedVersion, quantity: body.quantity, reason: body.reason,
  }, STATE_COMMAND_STATUS, contractId, context, signal)

export const withdrawSalesContractAllocation = (contractId: string, allocationId: string, body: WithdrawAllocationBody,
  context: CommitmentCommandContext, signal?: AbortSignal) =>
  command(salesContractAllocationPath(contractId, allocationId, 'withdrawal'), {
    expectedVersion: body.expectedVersion, reason: body.reason,
  }, STATE_COMMAND_STATUS, contractId, context, signal)

/** R6: propose raising the bağlantı (the ceiling stays until another person approves it). */
export const proposeSalesContractIncrease = (contractId: string, body: ProposeIncreaseBody, context: CommitmentCommandContext,
  signal?: AbortSignal) =>
  command(salesContractIncreasesPath(contractId), { expectedVersion: body.expectedVersion, quantity: body.quantity, reason: body.reason },
    STATE_COMMAND_STATUS, contractId, context, signal)

/** R6: approve (no reason member) or reject (reason required) the pending increase. */
export const decideSalesContractIncrease = (contractId: string, proposalId: string, decision: 'approval' | 'rejection',
  body: DecideIncreaseBody, context: CommitmentCommandContext, signal?: AbortSignal) =>
  command(salesContractIncreaseDecisionPath(contractId, proposalId, decision),
    decision === 'approval' ? { expectedVersion: body.expectedVersion } : { expectedVersion: body.expectedVersion, reason: body.reason },
    STATE_COMMAND_STATUS, contractId, context, signal)

/** Kept for the report screen's future route: the list path of the contracts the report numbers refer to. */
export const SALES_CONTRACTS_LIST_PATH = SALES_CONTRACTS_PATH
