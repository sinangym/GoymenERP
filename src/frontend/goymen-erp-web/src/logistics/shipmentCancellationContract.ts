/** AG-081: the strict shapes of the shipment cancellation endpoints (exact keys, fail closed). */

export const SHIPMENT_CANCELLATIONS_PATH = '/logistics/shipment-cancellations'

export interface ShipmentCancellationView {
  readonly companyId: string
  readonly cancellationId: string
  readonly instructionId: string
  readonly shipmentId: string
  readonly status: 'Pending' | 'Approved' | 'Rejected'
  readonly version: string
  readonly reason: string
  readonly requestedBy: string
  readonly requestedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly note: string | null
  readonly goodsReturn: { readonly verifiedOn: string; readonly reference: string } | null
  readonly officialDocument: { readonly number: string; readonly issuedOn: string } | null
  readonly eDispatchNumbers: readonly string[]
  readonly officialDocumentRequired: boolean
  readonly isReplay: boolean
  readonly originalCorrelationId: string
}

export type ShipmentCancellationCommand =
  | { readonly action: 'request'; readonly instructionId: string; readonly body: {
      readonly cancellationId: string; readonly shipmentId: string; readonly expectedInstructionVersion: string; readonly reason: string } }
  | { readonly action: 'approve'; readonly cancellationId: string; readonly body: {
      readonly expectedVersion: string; readonly inventoryMovementId: string
      readonly goodsReturn: { readonly verifiedOn: string; readonly reference: string }
      readonly officialDocument?: { readonly number: string; readonly issuedOn: string } } }
  | { readonly action: 'reject'; readonly cancellationId: string; readonly body: { readonly expectedVersion: string } }

const VIEW_KEYS = ['companyId', 'cancellationId', 'instructionId', 'shipmentId', 'status', 'version', 'reason', 'requestedBy',
  'requestedAtUtc', 'decidedBy', 'decidedAtUtc', 'note', 'goodsReturn', 'officialDocument', 'eDispatchNumbers',
  'officialDocumentRequired', 'isReplay', 'originalCorrelationId'] as const

type Obj = Record<string, unknown>

function exact(value: unknown, keys: readonly string[]): Obj | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const names = Object.keys(value)
  return names.length === keys.length && keys.every((key) => names.includes(key)) ? (value as Obj) : null
}

const text = (value: unknown): value is string => typeof value === 'string' && value.length > 0
const textOrNull = (value: unknown) => value === null || text(value)

export function decodeShipmentCancellation(value: unknown): ShipmentCancellationView | null {
  const o = exact(value, VIEW_KEYS)
  if (o === null) return null
  const required = ['companyId', 'cancellationId', 'instructionId', 'shipmentId', 'version', 'reason', 'requestedBy', 'requestedAtUtc']
  if (required.some((key) => !text(o[key]))) return null
  if (!['Pending', 'Approved', 'Rejected'].includes(String(o.status))) return null
  if (!textOrNull(o.decidedBy) || !textOrNull(o.decidedAtUtc) || !textOrNull(o.note)) return null
  const back = o.goodsReturn === null ? null : exact(o.goodsReturn, ['verifiedOn', 'reference'])
  if (o.goodsReturn !== null && (back === null || !text(back.verifiedOn) || !text(back.reference))) return null
  const document = o.officialDocument === null ? null : exact(o.officialDocument, ['number', 'issuedOn'])
  if (o.officialDocument !== null && (document === null || !text(document.number) || !text(document.issuedOn))) return null
  if (!Array.isArray(o.eDispatchNumbers) || !o.eDispatchNumbers.every(text)) return null
  if (typeof o.officialDocumentRequired !== 'boolean' || typeof o.isReplay !== 'boolean' || typeof o.originalCorrelationId !== 'string') return null
  return o as unknown as ShipmentCancellationView
}

export function decodeShipmentCancellationList(value: unknown, companyId: string, instructionId: string): readonly ShipmentCancellationView[] | null {
  const o = exact(value, ['companyId', 'instructionId', 'items'])
  if (o === null || o.companyId !== companyId || o.instructionId !== instructionId || !Array.isArray(o.items)) return null
  const items: ShipmentCancellationView[] = []
  for (const entry of o.items) {
    const item = decodeShipmentCancellation(entry)
    if (item === null || item.companyId !== companyId || item.instructionId !== instructionId) return null
    items.push(item)
  }
  return items
}
