/**
 * AG-109 (DEC-SAL-003, K-04) — sürümlü sevk talebi: wire shapes, strict decoders and transport. Every number is the server's exact
 * text; the request never moves stock. A request above the line is the server's refusal (`sales_shipment_request_exceeds_line`).
 */
import { headers, readFailure, request } from './api'
import { APPROVAL_STATE, REV_0, STATE_COMMAND_STATUS, decodeProblem, salesDraftDetailPath, type DraftDetail } from './contract'
import type { OrderCommandOutcome } from './orderAttempt'
import type { ViewOutcome } from '../shell/uiState'
import { decodeQuantityBuckets, type QuantityBuckets } from './quantityBuckets'

export const salesShipmentRequestsPath = (draftId: string) => `${salesDraftDetailPath(draftId)}/shipment-requests`
export const salesLineShipmentRequestsPath = (draftId: string, lineId: string) =>
  `${salesDraftDetailPath(draftId)}/lines/${encodeURIComponent(lineId)}/shipment-requests`
export const salesShipmentRequestActionPath = (draftId: string, lineId: string, requestId: string,
  action: 'revisions' | 'remainder-withdrawal') =>
  `${salesLineShipmentRequestsPath(draftId, lineId)}/${encodeURIComponent(requestId)}/${action}`

export const SHIPMENT_REQUEST_CHANGE = ['Requested', 'Revised', 'RemainderWithdrawn'] as const
export type ShipmentRequestChange = (typeof SHIPMENT_REQUEST_CHANGE)[number]

export interface ShipmentRequestRevision {
  readonly revision: number
  readonly quantity: string
  readonly delta: string
  readonly requestedDate: string
  readonly deliveryAddress: string | null
  readonly change: ShipmentRequestChange
  readonly recordedBy: string
  readonly recordedAtUtc: string
  readonly reason: string | null
}

export interface ShipmentRequest {
  readonly requestId: string
  readonly revision: number
  readonly quantity: string
  readonly shippedQuantity: string
  readonly openQuantity: string
  readonly requestedDate: string
  readonly deliveryAddress: string | null
  readonly revisions: readonly ShipmentRequestRevision[]
}

export interface LineShipmentRequests {
  readonly orderId: string
  readonly orderLineId: string
  readonly unitId: string
  readonly lineQuantity: string
  readonly requestedQuantity: string
  readonly openRequestedQuantity: string
  readonly availableToRequest: string
  readonly shippedKnown: boolean
  readonly version: string
  readonly requests: readonly ShipmentRequest[]
  /** S29: part of the line was shipped before the request link existed; that part serves no request (a note says so). */
  readonly hasUnlinkedLegacyShipment: boolean
}

/** AG-110 Option 3: why a line takes no new request now ('None' = it does). */
export const SHIPMENT_REQUEST_HOLD = ['None', 'NotOpen', 'LineRevisionPending', 'CommonTermsRevisionPending'] as const
export type ShipmentRequestHold = (typeof SHIPMENT_REQUEST_HOLD)[number]

export interface OrderShipmentRequests {
  readonly orderId: string
  readonly lines: readonly LineShipmentRequests[]
  readonly holds: readonly { readonly orderLineId: string; readonly hold: ShipmentRequestHold }[]
  /** AG-049: every active line's server buckets in the line's unit (empty when the answer carries none). */
  readonly quantityBuckets: readonly { readonly orderLineId: string; readonly unitId: string; readonly buckets: QuantityBuckets }[]
}

export interface CreateShipmentRequestBody {
  readonly expectedVersion: string
  readonly quantity: string
  readonly requestedDate: string
  readonly deliveryAddress: string | null
}
export interface ReviseShipmentRequestBody extends CreateShipmentRequestBody { readonly reason: string | null }
export interface WithdrawShipmentRequestBody { readonly expectedVersion: string; readonly reason: string }

type Obj = Record<string, unknown>
const QUANTITY = /^(0|[1-9][0-9]*)(\.[0-9]+)?$/
const SIGNED = /^-?(0|[1-9][0-9]*)(\.[0-9]+)?$/
const VERSION = /^(0|[1-9][0-9]*)$/
const DATE = /^\d{4}-\d{2}-\d{2}$/
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

function exact(value: unknown, keys: readonly string[]): value is Obj {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return false
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => own.includes(key))
}
const isGuid = (value: unknown): value is string => typeof value === 'string' && GUID.test(value)
const isQuantity = (value: unknown): value is string => typeof value === 'string' && QUANTITY.test(value)
const isDate = (value: unknown): value is string => typeof value === 'string' && DATE.test(value)
const isOptionalText = (value: unknown): value is string | null => value === null || (typeof value === 'string' && value.length > 0)
const isPositiveInt = (value: unknown): value is number => typeof value === 'number' && Number.isInteger(value) && value >= 1

function decodeRevision(value: unknown): ShipmentRequestRevision | null {
  if (!exact(value, ['revision', 'quantity', 'delta', 'requestedDate', 'deliveryAddress', 'change', 'recordedBy', 'recordedAtUtc',
    'reason'])) return null
  if (!isPositiveInt(value.revision) || !isQuantity(value.quantity) || typeof value.delta !== 'string' || !SIGNED.test(value.delta)
    || !isDate(value.requestedDate) || !isOptionalText(value.deliveryAddress)
    || !SHIPMENT_REQUEST_CHANGE.includes(value.change as ShipmentRequestChange) || typeof value.recordedBy !== 'string'
    || value.recordedBy.length === 0 || typeof value.recordedAtUtc !== 'string' || Number.isNaN(Date.parse(value.recordedAtUtc))
    || !isOptionalText(value.reason)) return null
  return {
    revision: value.revision, quantity: value.quantity, delta: value.delta, requestedDate: value.requestedDate,
    deliveryAddress: value.deliveryAddress, change: value.change as ShipmentRequestChange, recordedBy: value.recordedBy,
    recordedAtUtc: value.recordedAtUtc, reason: value.reason,
  }
}

function decodeRequest(value: unknown): ShipmentRequest | null {
  if (!exact(value, ['requestId', 'revision', 'quantity', 'shippedQuantity', 'openQuantity', 'requestedDate', 'deliveryAddress',
    'revisions'])) return null
  if (!isGuid(value.requestId) || !isPositiveInt(value.revision) || !isQuantity(value.quantity) || !isQuantity(value.shippedQuantity)
    || !isQuantity(value.openQuantity) || !isDate(value.requestedDate) || !isOptionalText(value.deliveryAddress)
    || !Array.isArray(value.revisions) || value.revisions.length !== value.revision) return null
  const revisions = value.revisions.map(decodeRevision)
  if (revisions.some((item) => item === null)) return null
  return {
    requestId: value.requestId, revision: value.revision, quantity: value.quantity, shippedQuantity: value.shippedQuantity,
    openQuantity: value.openQuantity, requestedDate: value.requestedDate, deliveryAddress: value.deliveryAddress,
    revisions: revisions as ShipmentRequestRevision[],
  }
}

export function decodeLineShipmentRequests(value: unknown, orderId?: string, lineId?: string): LineShipmentRequests | null {
  if (!exact(value, ['orderId', 'orderLineId', 'unitId', 'lineQuantity', 'requestedQuantity', 'openRequestedQuantity',
    'availableToRequest', 'shippedKnown', 'version', 'requests', 'hasUnlinkedLegacyShipment'])) return null
  if (!isGuid(value.orderId) || !isGuid(value.orderLineId) || !isGuid(value.unitId) || !isQuantity(value.lineQuantity)
    || !isQuantity(value.requestedQuantity) || !isQuantity(value.openRequestedQuantity) || !isQuantity(value.availableToRequest)
    || typeof value.shippedKnown !== 'boolean' || typeof value.version !== 'string' || !VERSION.test(value.version)
    || !Array.isArray(value.requests) || typeof value.hasUnlinkedLegacyShipment !== 'boolean') return null
  if (orderId !== undefined && value.orderId.toLowerCase() !== orderId.toLowerCase()) return null
  if (lineId !== undefined && value.orderLineId.toLowerCase() !== lineId.toLowerCase()) return null
  const requests = value.requests.map(decodeRequest)
  if (requests.some((item) => item === null)) return null
  return {
    orderId: value.orderId, orderLineId: value.orderLineId, unitId: value.unitId, lineQuantity: value.lineQuantity,
    requestedQuantity: value.requestedQuantity, openRequestedQuantity: value.openRequestedQuantity,
    availableToRequest: value.availableToRequest, shippedKnown: value.shippedKnown, version: value.version,
    requests: requests as ShipmentRequest[], hasUnlinkedLegacyShipment: value.hasUnlinkedLegacyShipment,
  }
}

export function decodeOrderShipmentRequests(value: unknown, orderId: string): OrderShipmentRequests | null {
  const hasBuckets = typeof value === 'object' && value !== null && 'quantityBuckets' in value
  if (!exact(value, ['orderId', 'lines', 'holds', ...(hasBuckets ? ['quantityBuckets'] : [])]) || !isGuid(value.orderId)
    || value.orderId.toLowerCase() !== orderId.toLowerCase()
    || !Array.isArray(value.lines) || !Array.isArray(value.holds) || (hasBuckets && !Array.isArray(value.quantityBuckets))) return null
  const quantityBuckets = (hasBuckets ? value.quantityBuckets as unknown[] : []).map((item) => {
    if (!exact(item, ['orderLineId', 'unitId', 'buckets']) || !isGuid(item.orderLineId) || !isGuid(item.unitId)) return null
    const buckets = decodeQuantityBuckets(item.buckets)
    return buckets === null ? null : { orderLineId: item.orderLineId, unitId: item.unitId, buckets }
  })
  if (quantityBuckets.some((item) => item === null)) return null
  const lines = value.lines.map((line) => decodeLineShipmentRequests(line, orderId))
  const holds = value.holds.map((item) => exact(item, ['orderLineId', 'hold']) && isGuid(item.orderLineId)
    && SHIPMENT_REQUEST_HOLD.includes(item.hold as ShipmentRequestHold)
    ? { orderLineId: item.orderLineId, hold: item.hold as ShipmentRequestHold } : null)
  if (lines.some((item) => item === null) || holds.some((item) => item === null)) return null
  return {
    orderId: value.orderId, lines: lines as LineShipmentRequests[],
    holds: holds as { readonly orderLineId: string; readonly hold: ShipmentRequestHold }[],
    quantityBuckets: quantityBuckets as { readonly orderLineId: string; readonly unitId: string; readonly buckets: QuantityBuckets }[],
  }
}

export async function fetchOrderShipmentRequests(draftId: string, companyId: string, signal?: AbortSignal):
  Promise<ViewOutcome<OrderShipmentRequests>> {
  const raw = await request(salesShipmentRequestsPath(draftId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const view = decodeOrderShipmentRequests(raw.body, draftId)
  return view === null ? { type: 'malformed' } : { type: 'ok-single', data: view }
}

export interface ShipmentRequestMutation { readonly line: LineShipmentRequests; readonly isReplay: boolean }
export interface ShipmentRequestCommandContext { readonly idempotencyKey: string; readonly companyId: string }

async function command(path: string, body: unknown, draftId: string, lineId: string, context: ShipmentRequestCommandContext,
  signal?: AbortSignal): Promise<OrderCommandOutcome<ShipmentRequestMutation>> {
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
  if (raw.status !== STATE_COMMAND_STATUS) {
    if (raw.status >= 200 && raw.status < 300) return { type: 'malformed' }
    return { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const line = decodeLineShipmentRequests(raw.body, draftId, lineId)
  if (line === null || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: { line, isReplay: raw.replayed } }
}

export const createShipmentRequest = (draftId: string, lineId: string, body: CreateShipmentRequestBody,
  context: ShipmentRequestCommandContext, signal?: AbortSignal) =>
  command(salesLineShipmentRequestsPath(draftId, lineId), {
    expectedVersion: body.expectedVersion, quantity: body.quantity, requestedDate: body.requestedDate,
    deliveryAddress: body.deliveryAddress,
  }, draftId, lineId, context, signal)

export const reviseShipmentRequest = (draftId: string, lineId: string, requestId: string, body: ReviseShipmentRequestBody,
  context: ShipmentRequestCommandContext, signal?: AbortSignal) =>
  command(salesShipmentRequestActionPath(draftId, lineId, requestId, 'revisions'), {
    expectedVersion: body.expectedVersion, quantity: body.quantity, requestedDate: body.requestedDate,
    deliveryAddress: body.deliveryAddress, reason: body.reason,
  }, draftId, lineId, context, signal)

export const withdrawShipmentRequestRemainder = (draftId: string, lineId: string, requestId: string,
  body: WithdrawShipmentRequestBody, context: ShipmentRequestCommandContext, signal?: AbortSignal) =>
  command(salesShipmentRequestActionPath(draftId, lineId, requestId, 'remainder-withdrawal'), {
    expectedVersion: body.expectedVersion, reason: body.reason,
  }, draftId, lineId, context, signal)

/**
 * A10 (AG-110 Option 3, K3 review p2-b): the panel is shown on an approved order AND on a once-approved order whose revision is
 * pending, rejected or being prepared — the lines a revision holds show WHY (the server's hold), the others keep their requests.
 * A never-approved Rev.0 draft has no shipment requests.
 */
export function showsShipmentRequests(draft: Pick<DraftDetail['draft'], 'approvalState' | 'revision'>): boolean {
  return draft.approvalState === APPROVAL_STATE.approved || draft.revision !== REV_0
}
