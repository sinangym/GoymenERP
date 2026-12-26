import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, inventoryHeaders } from './api'
import { isTransferGuid, isTransferVersion } from './transferContract'

/** kural: the server's comparison of a shipment with its subcontract order. The screen shows the figures and calculates none. */
export type SubcontractShipmentOutcome = 'WithinOrder' | 'UnavoidableCoilDifference' | 'OrderRevisionRequired'
export interface SubcontractShipmentProduct {
  readonly productId: string; readonly orderedKg: string; readonly previouslySentKg: string; readonly remainingKg: string
  readonly sendingKg: string; readonly excessKg: string
  /** LOJ-D33: came back unprocessed, was confirmed, and may be sent again. */
  readonly returnedUnprocessedKg: string
}
export interface SubcontractShipmentLabel {
  readonly labelId: string; readonly productId: string; readonly kilograms: string; readonly coilNumber: string | null; readonly isWholeCoil: boolean
}
/** Q06: a customer whose goods are on the shipment; without enough permitted kilograms nothing leaves. */
export interface SubcontractShipmentOwner {
  readonly ownerPartyId: string; readonly permittedKg: string; readonly waitingKg: string; readonly previouslySentKg: string
  readonly sendingKg: string; readonly missingKg: string
}
export interface SubcontractShipment {
  readonly transferId: string; readonly transferVersion: string; readonly subcontractOrderId: string; readonly outcome: SubcontractShipmentOutcome
  readonly excessKg: string; readonly products: readonly SubcontractShipmentProduct[]; readonly labels: readonly SubcontractShipmentLabel[]
  readonly owners: readonly SubcontractShipmentOwner[]
}
export interface WholeCoilExcess {
  readonly excessKg: string; readonly unavoidableCoilDifference: true; readonly excessCanBeKeptApart: true; readonly reason: string
}

const PRODUCT = ['productId', 'orderedKg', 'previouslySentKg', 'remainingKg', 'sendingKg', 'excessKg', 'returnedUnprocessedKg'] as const
const LABEL = ['labelId', 'productId', 'kilograms', 'coilNumber', 'isWholeCoil'] as const
const SHIPMENT = ['transferId', 'transferVersion', 'subcontractOrderId', 'outcome', 'excessKg', 'products', 'labels', 'owners'] as const
const OWNER = ['ownerPartyId', 'permittedKg', 'waitingKg', 'previouslySentKg', 'sendingKg', 'missingKg'] as const
const record = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === 'object' && !Array.isArray(value)
const exact = (value: unknown, fields: readonly string[]): value is Record<string, unknown> => record(value)
  && Object.keys(value).length === fields.length && fields.every((field) => Object.hasOwn(value, field))
export const isKilogramText = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d{0,14})(?:\.\d{0,5}[1-9])?$/.test(value)
const same = (value: unknown, expected: string) => isTransferGuid(value) && value.toLowerCase() === expected.toLowerCase()

export function decodeSubcontractShipment(raw: unknown, transferId: string, orderId: string): SubcontractShipment | null {
  if (!exact(raw, SHIPMENT) || !same(raw.transferId, transferId) || !same(raw.subcontractOrderId, orderId) || !isTransferVersion(raw.transferVersion)
    || !isKilogramText(raw.excessKg) || !Array.isArray(raw.products) || raw.products.length === 0 || !Array.isArray(raw.labels) || raw.labels.length === 0
    || !['WithinOrder', 'UnavoidableCoilDifference', 'OrderRevisionRequired'].includes(raw.outcome as string)
    || (raw.outcome === 'WithinOrder') !== (raw.excessKg === '0')) return null
  const products = raw.products.every((item) => exact(item, PRODUCT) && isTransferGuid(item.productId)
    && PRODUCT.slice(1).every((field) => isKilogramText(item[field])))
  const labels = raw.labels.every((item) => exact(item, LABEL) && isTransferGuid(item.labelId) && isTransferGuid(item.productId) && isKilogramText(item.kilograms)
    && (item.coilNumber === null || typeof item.coilNumber === 'string') && typeof item.isWholeCoil === 'boolean')
  const owners = Array.isArray(raw.owners) && raw.owners.every((item) => exact(item, OWNER) && isTransferGuid(item.ownerPartyId)
    && OWNER.slice(1).every((field) => isKilogramText(item[field])))
  return products && labels && owners ? raw as unknown as SubcontractShipment : null
}

export async function fetchSubcontractShipment(companyId: string, transferId: string, orderId: string, signal?: AbortSignal): Promise<ViewOutcome<SubcontractShipment>> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}/inventory/transfers/${encodeURIComponent(transferId)}/subcontract-orders/${encodeURIComponent(orderId)}/shipment`,
      { headers: inventoryHeaders(companyId), cache: 'no-store', signal })
  } catch { return signal?.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
  let raw: unknown = null; try { raw = await response.json() } catch { /* An unreadable answer shows no figures. */ }
  if (signal?.aborted) return { type: 'fence-stale' }
  if (response.status !== 200) return { type: 'http', status: response.status, body: raw }
  const value = decodeSubcontractShipment(raw, transferId, orderId)
  return value === null ? { type: 'malformed' } : { type: 'ok-single', data: value }
}

/** The statement is sent only when the server says that whole coils exceed the order; both boxes and a reason are then needed. */
export const validWholeCoilExcess = (value: unknown): value is WholeCoilExcess => exact(value, ['excessKg', 'unavoidableCoilDifference', 'excessCanBeKeptApart', 'reason'])
  && isKilogramText(value.excessKg) && value.excessKg !== '0' && value.unavoidableCoilDifference === true && value.excessCanBeKeptApart === true
  && typeof value.reason === 'string' && value.reason !== '' && value.reason === value.reason.trim() && value.reason.length <= 500 && !/\p{Cc}/u.test(value.reason)
