/**
 * AG-010 (G 6b73294b): `GET /api/v1/purchasing/requests/{id}/sourcing` — what is left to order of each line of one purchase
 * request, with the order lines bound to it. A read only, under the request's own read permission. Quantities are the
 * server's, in the request line's unit: ordered = approved + cancelled orders' share (ALS-D68), draft is information only
 * (drafts reserve nothing), remaining = requested − ordered. Nothing is recomputed here. Strict decoder: exact keys, anything
 * off the contract is null (fail closed).
 */

import type { PurchaseOrderStatus } from './contract'

export interface RequestOrderShare {
  readonly orderId: string
  readonly documentNumber: string | null
  readonly orderStatus: PurchaseOrderStatus
  readonly orderLineId: string
  readonly quantity: string
}

export interface RequestLineSourcing {
  readonly lineId: string
  readonly lineNo: number
  readonly productId: string
  readonly unitId: string
  readonly requestedQuantity: string
  readonly orderedQuantity: string
  readonly draftQuantity: string
  readonly remainingQuantity: string
  readonly orders: readonly RequestOrderShare[]
  /**
   * K-46 (A2 11d89896/a383e183): the Product owner's price-free code and name, null when they cannot be read; the version an order
   * line would use when the product is purchasable in the line's unit today, else null with the reason (a stable code).
   */
  readonly productCode: string | null
  readonly productName: string | null
  readonly purchasableProductVersion: string | null
  readonly productUnavailableReason: string | null
}

export interface RequestSourcing {
  readonly requestId: string
  readonly requestStatus: string
  readonly requestVersion: string
  readonly lines: readonly RequestLineSourcing[]
}

export const SOURCING_FIELDS = ['requestId', 'requestStatus', 'requestVersion', 'lines'] as const
export const SOURCING_LINE_FIELDS = ['lineId', 'lineNo', 'productId', 'unitId', 'requestedQuantity', 'orderedQuantity', 'draftQuantity',
  'remainingQuantity', 'orders', 'productCode', 'productName', 'purchasableProductVersion', 'productUnavailableReason'] as const
export const SOURCING_ORDER_FIELDS = ['orderId', 'documentNumber', 'orderStatus', 'orderLineId', 'quantity'] as const
const ORDER_STATUSES: readonly string[] = ['Draft', 'Approved', 'Cancelled']

const object = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === 'object' && !Array.isArray(value)
const exact = (value: Record<string, unknown>, names: readonly string[]) =>
  Object.keys(value).length === names.length && names.every((name) => Object.hasOwn(value, name))
const guid = (value: unknown): value is string => typeof value === 'string'
  && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value) && value !== '00000000-0000-0000-0000-000000000000'
const version = (value: unknown): value is string => typeof value === 'string' && /^[1-9][0-9]{0,18}$/.test(value)
const text = (value: unknown, max: number): value is string => typeof value === 'string' && value.trim() === value
  && value.length > 0 && value.length <= max
/** A stable reason code (ours or the Product owner's refusal code, e.g. not_purchasable); never free text. */
const reasonCode = (value: unknown): value is string => typeof value === 'string' && /^[a-z][a-z0-9_.-]{0,99}$/.test(value)
const nullable = <T,>(value: unknown, check: (candidate: unknown) => candidate is T) => value === null || check(value)

/** The server's decimal text; remaining may be below zero when cancelled orders already took more than was asked. */
const decimal = (value: unknown, signed = false): value is string => typeof value === 'string'
  && (signed ? /^-?(0|[1-9][0-9]{0,27})(\.[0-9]{1,6})?$/ : /^(0|[1-9][0-9]{0,27})(\.[0-9]{1,6})?$/).test(value)

function decodeShare(raw: unknown): RequestOrderShare | null {
  if (!object(raw) || !exact(raw, SOURCING_ORDER_FIELDS) || !guid(raw.orderId) || !(raw.documentNumber === null || text(raw.documentNumber, 64))
    || typeof raw.orderStatus !== 'string' || !ORDER_STATUSES.includes(raw.orderStatus) || !guid(raw.orderLineId) || !decimal(raw.quantity)) return null
  return raw as unknown as RequestOrderShare
}

function decodeLine(raw: unknown): RequestLineSourcing | null {
  if (!object(raw) || !exact(raw, SOURCING_LINE_FIELDS) || !guid(raw.lineId) || typeof raw.lineNo !== 'number'
    || !Number.isSafeInteger(raw.lineNo) || raw.lineNo < 1 || !guid(raw.productId) || !guid(raw.unitId)
    || !decimal(raw.requestedQuantity) || !decimal(raw.orderedQuantity) || !decimal(raw.draftQuantity)
    || !decimal(raw.remainingQuantity, true) || !Array.isArray(raw.orders) || raw.orders.length > 200
    || !nullable(raw.productCode, (v): v is string => text(v, 64)) || !nullable(raw.productName, (v): v is string => text(v, 400))
    || !nullable(raw.purchasableProductVersion, version) || !nullable(raw.productUnavailableReason, reasonCode)
    // A version comes without a reason and a missing version always says why; anything else is not the owner's answer.
    || (raw.purchasableProductVersion === null) !== (raw.productUnavailableReason !== null)) return null
  const orders: RequestOrderShare[] = []
  for (const entry of raw.orders) {
    const share = decodeShare(entry)
    if (share === null) return null
    orders.push(share)
  }
  if (new Set(orders.map((share) => share.orderLineId.toLowerCase())).size !== orders.length) return null
  return { ...(raw as unknown as RequestLineSourcing), orders }
}

/** The sourcing of the request that was asked for; another request's answer is not an answer. */
export function decodeRequestSourcing(raw: unknown, requestId: string): RequestSourcing | null {
  if (!object(raw) || !exact(raw, SOURCING_FIELDS) || !guid(raw.requestId) || raw.requestId.toLowerCase() !== requestId.toLowerCase()
    || !text(raw.requestStatus, 32) || !version(raw.requestVersion) || !Array.isArray(raw.lines) || raw.lines.length > 500) return null
  const lines: RequestLineSourcing[] = []
  for (const entry of raw.lines) {
    const line = decodeLine(entry)
    if (line === null) return null
    lines.push(line)
  }
  if (new Set(lines.map((line) => line.lineId.toLowerCase())).size !== lines.length
    || new Set(lines.map((line) => line.lineNo)).size !== lines.length) return null
  return { requestId: raw.requestId, requestStatus: raw.requestStatus, requestVersion: raw.requestVersion, lines }
}
