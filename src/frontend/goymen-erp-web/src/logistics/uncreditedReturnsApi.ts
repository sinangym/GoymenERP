import { API_BASE, logisticsHeaders } from './api'
import { isReferenceId } from './contract'

const STATUSES = ['NoDocument', 'Unknown', 'AwaitingInspection', 'RejectedGoods', 'SubcontractDelivery', 'Draft', 'PendingApproval', 'Approved', 'Finalized', 'Rejected', 'Cancelled'] as const
export type UncreditedStatus = (typeof STATUSES)[number]

export interface UncreditedReturn {
  readonly customerReturnId: string
  readonly customerPartyId: string
  readonly productId: string
  readonly sourceOrderId: string
  readonly sourceShipmentId: string
  readonly quantity: string
  readonly unit: 'Kilogram' | 'Piece'
  readonly enteredAtUtc: string
  readonly salesReturnStatus: UncreditedStatus
}

/** SAT-D545: returned goods that are not in stock (waiting for a decision, or refused). */
export interface HeldReturn {
  readonly customerReturnId: string
  readonly customerPartyId: string
  readonly productId: string
  readonly sourceOrderId: string
  readonly sourceShipmentId: string
  readonly quantity: string
  readonly unit: 'Kilogram' | 'Piece'
  readonly status: 'Pending' | 'Rejected'
  readonly arrivedAtUtc: string
  readonly waitingDays: number
  readonly heldLocation: string | null
  readonly rejectionReason: string | null
  readonly heldResponsible: string | null
}

export interface UncreditedReturns {
  readonly items: readonly UncreditedReturn[]
  readonly hasMore: boolean
  readonly held: readonly HeldReturn[]
  readonly heldHasMore: boolean
}

const HELD_KEYS = ['customerReturnId', 'customerPartyId', 'productId', 'sourceOrderId', 'sourceShipmentId', 'quantity', 'unit',
  'status', 'arrivedAtUtc', 'waitingDays', 'heldLocation', 'rejectionReason', 'heldResponsible']

function decodeHeld(value: unknown): HeldReturn | null {
  const o = exact(value, HELD_KEYS)
  const text = (member: unknown) => member === null || typeof member === 'string'
  if (o === null || !isReferenceId(o.customerReturnId) || !isReferenceId(o.customerPartyId) || !isReferenceId(o.productId)
    || !isReferenceId(o.sourceOrderId) || !isReferenceId(o.sourceShipmentId)
    || typeof o.quantity !== 'string' || !/^\d+(\.\d+)?$/.test(o.quantity) || (o.unit !== 'Kilogram' && o.unit !== 'Piece')
    || (o.status !== 'Pending' && o.status !== 'Rejected') || typeof o.arrivedAtUtc !== 'string'
    || Number.isNaN(Date.parse(o.arrivedAtUtc)) || !Number.isInteger(o.waitingDays) || (o.waitingDays as number) < 0
    || !text(o.heldLocation) || !text(o.rejectionReason) || !text(o.heldResponsible)) return null
  return o as unknown as HeldReturn
}

const ITEM_KEYS = ['customerReturnId', 'customerPartyId', 'productId', 'sourceOrderId', 'sourceShipmentId', 'quantity', 'unit',
  'enteredAtUtc', 'salesReturnStatus']

function exact(value: unknown, keys: readonly string[]): Record<string, unknown> | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const found = Object.keys(value)
  return found.length === keys.length && keys.every((key) => found.includes(key)) ? (value as Record<string, unknown>) : null
}

function decodeItem(value: unknown): UncreditedReturn | null {
  const o = exact(value, ITEM_KEYS)
  if (o === null || !isReferenceId(o.customerReturnId) || !isReferenceId(o.customerPartyId) || !isReferenceId(o.productId)
    || !isReferenceId(o.sourceOrderId) || !isReferenceId(o.sourceShipmentId)
    || typeof o.quantity !== 'string' || !/^\d+(\.\d+)?$/.test(o.quantity) || (o.unit !== 'Kilogram' && o.unit !== 'Piece')
    || typeof o.enteredAtUtc !== 'string' || Number.isNaN(Date.parse(o.enteredAtUtc))
    || !STATUSES.includes(o.salesReturnStatus as UncreditedStatus)) return null
  return o as unknown as UncreditedReturn
}

export function decodeUncreditedReturns(value: unknown): UncreditedReturns | null {
  const o = exact(value, ['items', 'hasMore', 'held', 'heldHasMore'])
  if (o === null || !Array.isArray(o.items) || o.items.length > 200 || typeof o.hasMore !== 'boolean'
    || !Array.isArray(o.held) || o.held.length > 200 || typeof o.heldHasMore !== 'boolean') return null
  const items = o.items.map(decodeItem)
  const held = o.held.map(decodeHeld)
  return items.includes(null) || held.includes(null) ? null
    : { items: items as UncreditedReturn[], hasMore: o.hasMore, held: held as HeldReturn[], heldHasMore: o.heldHasMore }
}

export async function fetchUncreditedReturns(companyId: string):
  Promise<{ type: 'ok'; data: UncreditedReturns } | { type: 'failed' | 'forbidden' }> {
  try {
    const response = await fetch(`${API_BASE}/logistics/customer-returns/uncredited`,
      { credentials: 'include', headers: { Accept: 'application/json', ...logisticsHeaders(companyId) } })
    if (response.status === 403) return { type: 'forbidden' }
    if (response.status !== 200) return { type: 'failed' }
    const data = decodeUncreditedReturns(await response.json())
    return data === null ? { type: 'failed' } : { type: 'ok', data }
  } catch {
    return { type: 'failed' }
  }
}
