import { costClassAbsentOrKnown, type ReceiptCostClass } from './receiptCostClass'
import { decimalFieldInput } from '../ui/decimalInput'
import type { PurchaseOrderDetail, PurchaseOrderLine } from './contract'
import { decodePieceKilograms, type PieceKilograms } from './pieceKilogramsContract'
import { decodeReceiptDeliverySlices, decodeReceiptOverdelivery, overdeliveryAnswersLink, type ReceiptDeliverySlice,
  type ReceiptOverdelivery } from './receiptOverdeliveryContract'

/** Exact server-published capability id used only to fail-closed the receipt control mount. */
export const PURCHASE_GOODS_RECEIPT_CAPABILITY = 'purchasing.goods-receipts.record'

export interface GoodsReceiptRequest {
  readonly expectedPurchaseOrderVersion: string
  readonly expectedProductVersion: string
  readonly acceptanceId: string
  readonly acceptedQuantity: string
  readonly measuredQuantityKg: string
  readonly locationId: string
  readonly lotId: string
  readonly labelId: string
  readonly labelCode: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly movementId: string
  readonly occurredAtUtc: string
  /** AG-177: the chosen delivery slice and its schedule version — both, or both left out (never null). */
  readonly deliverySliceId?: string
  readonly deliveryScheduleVersion?: string
  /** KIM-D128: the counted pieces of a kilogram line whose card has the ADET unit; left out (never null) otherwise. */
  readonly pieceCount?: number
  /** URT-D128: the picked cost class; left out (never null) when not picked. */
  readonly costClass?: ReceiptCostClass
}

export interface GoodsReceipt {
  readonly companyId: string
  readonly acceptanceId: string
  readonly purchaseOrderId: string
  readonly purchaseOrderLineId: string
  readonly purchaseOrderVersion: string
  readonly productId: string
  readonly productVersion: string
  readonly unitId: string
  readonly acceptedQuantity: string
  readonly remainingQuantity: string
  readonly lotId: string
  readonly labelId: string
  readonly labelCode: string
  readonly labelVersion: string
  readonly movementId: string
  readonly locationId: string
  readonly measuredQuantityKg: string
  /** Original receipt state, not today's availability. Historical receipts must not be relabeled. */
  readonly initialBlock: 'Free' | 'Blocked'
  readonly occurredAtUtc: string
  /** KIM-D128: the pieces a kilogram line's label was received with; absent when it was received without a count. */
  readonly pieceCount?: number
  /** URT-D128: the picked cost class; left out (never null) when not picked. */
  readonly costClass?: ReceiptCostClass
}

export interface GoodsReceiptPage { readonly items: readonly GoodsReceipt[]; readonly searchWindowFull: boolean }
export interface ReceiptLocation { readonly locationId: string; readonly locationCode: string; readonly locationName: string; readonly siteName: string }
export interface GoodsReceiptOptions {
  readonly source: { readonly companyId: string; readonly purchaseOrderId: string; readonly purchaseOrderLineId: string;
    readonly purchaseOrderVersion: string; readonly productId: string; readonly productVersion: string; readonly unitId: string; readonly effectiveOn: string }
  readonly locations: readonly ReceiptLocation[]
  readonly searchWindowFull: boolean
  readonly futureSupply: { readonly companyId: string; readonly purchaseOrderId: string; readonly purchaseOrderGeneralLineId: string;
    readonly unitId: string; readonly activeAllocatedQuantity: string }
  /** AG-177: the current schedule's slices; absent when the line has no schedule. */
  readonly deliverySlices?: readonly ReceiptDeliverySlice[]
  /** AG-177: the server's fact about the line's unit; absent in an older answer (then nothing is assumed about it). */
  readonly lineUnitKind?: ReceiptLineUnitKind
  /** KIM-D128: the server's fact that this kilogram line's receipt also names its counted pieces. */
  readonly pieceCountRequired?: boolean
}
export const RECEIPT_LINE_UNIT_KINDS = ['Kilogram', 'Piece', 'Measure'] as const
export type ReceiptLineUnitKind = typeof RECEIPT_LINE_UNIT_KINDS[number]
/** KLN-D94 link failure codes Inventory reports for a released future supply allocation (F-017 STOK §3.5). */
export const FUTURE_SUPPLY_RELEASE_CODES = ['label-blocked', 'unit-conversion-unavailable', 'demand-not-approved',
  'product-mismatch', 'insufficient-label-quantity', 'owner-not-company'] as const
export type FutureSupplyReleaseCode = typeof FUTURE_SUPPLY_RELEASE_CODES[number]

/** KLN-D94: a future supply allocation released in full because this receipt could not link it to the label. */
export interface FutureSupplyRelease {
  readonly futureAllocationId: string
  /** The whole remainder released, in the purchase unit (not only this receipt's share). */
  readonly releasedQuantity: string
  readonly failureCode: FutureSupplyReleaseCode
}

export interface GoodsReceiptResponse {
  readonly receipt: GoodsReceipt
  readonly isReplay: boolean
  readonly originalCorrelationId: string
  readonly futureSupplyReleases: readonly FutureSupplyRelease[]
  /**
   * AK-3b: on a piece-unit line, the theoretical vs weighed kilograms as the server recorded them at the first attempt (a replay
   * answers that record; it is absent on a kilogram line and on a replay of a receipt older than AK-3b). Never recomputed here.
   */
  readonly pieceKilograms?: PieceKilograms
  /** AG-177: the recorded overdelivery judgement; absent on a replay of a receipt older than it. Never recomputed here. */
  readonly overdelivery?: ReceiptOverdelivery
}

const record = (value: unknown): Record<string, unknown> | null => typeof value === 'object' && value !== null && !Array.isArray(value)
  ? value as Record<string, unknown> : null
/** Exactly the required keys plus, at most, the optional ones: an unknown or a missing key fails the decoder closed. */
const exact = (value: Record<string, unknown>, required: readonly string[], optional: readonly string[] = []) =>
  required.every((key) => Object.hasOwn(value, key)) && Object.keys(value).every((key) => required.includes(key) || optional.includes(key))
const SOURCE_FIELDS = ['companyId', 'purchaseOrderId', 'purchaseOrderLineId', 'purchaseOrderVersion', 'productId', 'productVersion',
  'unitId', 'effectiveOn'] as const
const LOCATION_FIELDS = ['locationId', 'locationCode', 'locationName', 'siteName'] as const
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() === value && value.length > 0
const guid = (value: unknown): value is string => text(value) && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
  && value !== '00000000-0000-0000-0000-000000000000'
const version = (value: unknown): value is string => text(value) && /^[1-9][0-9]{0,18}$/.test(value) && BigInt(value) <= 9223372036854775807n
const quantity = (value: unknown): value is string => text(value) && /^(?:0|[1-9][0-9]{0,14})(?:\.[0-9]{0,2}[1-9])?$/.test(value)

/** A received quantity as typed, read by the shared reader (an ambiguous "12.000" is refused, never read as 12). */
export function receiptQuantityInput(value: string): string | null {
  const result = decimalFieldInput(value, { maxIntegerDigits: 15, maxFractionDigits: 3, allowZero: false })
  return result !== null && quantity(result) ? result : null
}

/** A whole piece count above zero, within the backend's int range. */
const pieces = (value: unknown): value is number => typeof value === 'number' && Number.isInteger(value) && value >= 1 && value <= 2147483647
const RECEIPT_FIELDS = ['companyId', 'acceptanceId', 'purchaseOrderId', 'purchaseOrderLineId', 'purchaseOrderVersion', 'productId',
  'productVersion', 'unitId', 'acceptedQuantity', 'remainingQuantity', 'lotId', 'labelId', 'labelCode', 'labelVersion', 'movementId',
  'locationId', 'measuredQuantityKg', 'initialBlock', 'occurredAtUtc'] as const

export function decodeGoodsReceipt(value: unknown, detail: PurchaseOrderDetail): GoodsReceipt | null {
  const item = record(value)
  if (item === null || !exact(item, RECEIPT_FIELDS, ['pieceCount', 'costClass']) || !costClassAbsentOrKnown(item) || (Object.hasOwn(item, 'pieceCount') && !pieces(item.pieceCount)) || item.companyId !== detail.order.companyId || item.purchaseOrderId !== detail.order.id
    || !guid(item.acceptanceId) || !guid(item.purchaseOrderLineId) || !version(item.purchaseOrderVersion)
    || !guid(item.productId) || !text(item.productVersion) || !guid(item.unitId)
    || !quantity(item.acceptedQuantity) || item.acceptedQuantity === '0' || !quantity(item.remainingQuantity)
    || !guid(item.lotId) || !guid(item.labelId) || !text(item.labelCode) || !version(item.labelVersion)
    || !guid(item.movementId) || !guid(item.locationId) || !quantity(item.measuredQuantityKg) || item.measuredQuantityKg === '0'
    || (item.initialBlock !== 'Free' && item.initialBlock !== 'Blocked')
    || !text(item.occurredAtUtc) || !Number.isFinite(Date.parse(item.occurredAtUtc))) return null
  const line = detail.lines.find((candidate) => candidate.lineId === item.purchaseOrderLineId)
  if (line === undefined || item.productId !== line.productId || item.unitId !== line.unitId) return null
  return item as unknown as GoodsReceipt
}

export function decodeGoodsReceiptPage(value: unknown, detail: PurchaseOrderDetail): GoodsReceiptPage | null {
  const body = record(value)
  if (body === null || !exact(body, ['items', 'searchWindowFull']) || !Array.isArray(body.items) || body.items.length > 100 || typeof body.searchWindowFull !== 'boolean') return null
  const items: GoodsReceipt[] = []
  for (const raw of body.items) {
    const item = decodeGoodsReceipt(raw, detail)
    if (item === null || items.some((current) => current.acceptanceId === item.acceptanceId)) return null
    items.push(item)
  }
  return { items, searchWindowFull: body.searchWindowFull }
}

/**
 * GET one receipt (`PurchaseGoodsReceiptDetailV1`): exactly `{ receipt }` — not the command answer (`isReplay`,
 * `originalCorrelationId`) and not a page. The receipt must be the one that was asked for, in the order that is open.
 */
export function decodeGoodsReceiptDetail(value: unknown, detail: PurchaseOrderDetail, acceptanceId: string): GoodsReceipt | null {
  const body = record(value)
  if (body === null || Object.keys(body).length !== 1 || !('receipt' in body)) return null
  const receipt = decodeGoodsReceipt(body.receipt, detail)
  return receipt === null || receipt.acceptanceId !== acceptanceId ? null : receipt
}

export function decodeGoodsReceiptOptions(value: unknown, detail: PurchaseOrderDetail, line: PurchaseOrderLine): GoodsReceiptOptions | null {
  const body = record(value)
  const source = record(body?.source)
  const futureSupply = record(body?.futureSupply)
  const generalLineId = line.kind === 'General' ? line.lineId : line.parentLineId
  if (body === null || !exact(body, ['source', 'locations', 'searchWindowFull', 'futureSupply'], ['deliverySlices', 'lineUnitKind', 'pieceCountRequired'])
    || (Object.hasOwn(body, 'pieceCountRequired') && typeof body.pieceCountRequired !== 'boolean') || source === null || !exact(source, SOURCE_FIELDS)
    || source.companyId !== detail.order.companyId || source.purchaseOrderId !== detail.order.id
    || source.purchaseOrderLineId !== line.lineId || source.purchaseOrderVersion !== detail.order.version
    || source.productId !== line.productId || source.productVersion !== line.productVersion || source.unitId !== line.unitId
    || source.effectiveOn !== detail.order.effectiveOn || !Array.isArray(body.locations) || body.locations.length > 100
    || typeof body.searchWindowFull !== 'boolean' || futureSupply === null || Object.keys(futureSupply).length !== 5
    || !guid(generalLineId) || futureSupply.companyId !== detail.order.companyId || futureSupply.purchaseOrderId !== detail.order.id
    || futureSupply.purchaseOrderGeneralLineId !== generalLineId || futureSupply.unitId !== line.unitId
    || !quantity(futureSupply.activeAllocatedQuantity)) return null
  const locations: ReceiptLocation[] = []
  for (const raw of body.locations) {
    const location = record(raw)
    if (location === null || !exact(location, LOCATION_FIELDS) || !guid(location.locationId) || !text(location.locationCode) || !text(location.locationName)
      || !text(location.siteName) || locations.some((item) => item.locationId === location.locationId)) return null
    locations.push(location as unknown as ReceiptLocation)
  }
  const deliverySlices = Object.hasOwn(body, 'deliverySlices') ? decodeReceiptDeliverySlices(body.deliverySlices) : undefined
  if (deliverySlices === null) return null
  const lineUnitKind = Object.hasOwn(body, 'lineUnitKind') ? RECEIPT_LINE_UNIT_KINDS.find((kind) => kind === body.lineUnitKind) ?? null : undefined
  if (lineUnitKind === null) return null
  return { source: source as unknown as GoodsReceiptOptions['source'], locations, searchWindowFull: body.searchWindowFull,
    futureSupply: futureSupply as unknown as GoodsReceiptOptions['futureSupply'],
    ...(deliverySlices === undefined ? {} : { deliverySlices }), ...(lineUnitKind === undefined ? {} : { lineUnitKind }),
    ...(typeof body.pieceCountRequired === 'boolean' ? { pieceCountRequired: body.pieceCountRequired } : {}) }
}

export function decodeGoodsReceiptResponse(value: unknown, detail: PurchaseOrderDetail, lineId: string,
  sent: GoodsReceiptRequest, replayHeader: boolean): GoodsReceiptResponse | null {
  const body = record(value)
  const receipt = body === null ? null : decodeGoodsReceipt(body.receipt, detail)
  if (body === null || !exact(body, ['receipt', 'isReplay', 'originalCorrelationId'], ['futureSupplyReleases', 'pieceKilograms', 'overdelivery'])
    || receipt === null || body.isReplay !== replayHeader || !text(body.originalCorrelationId)
    || (!replayHeader && receipt.initialBlock !== 'Free')
    || receipt.purchaseOrderLineId !== lineId || receipt.acceptanceId !== sent.acceptanceId
    || receipt.productVersion !== sent.expectedProductVersion || receipt.acceptedQuantity !== sent.acceptedQuantity
    || receipt.measuredQuantityKg !== sent.measuredQuantityKg || receipt.lotId !== sent.lotId || receipt.labelId !== sent.labelId
    || receipt.pieceCount !== sent.pieceCount || receipt.costClass !== sent.costClass || receipt.labelCode !== sent.labelCode || receipt.locationId !== sent.locationId || receipt.movementId !== sent.movementId
    || !version(sent.expectedPurchaseOrderVersion)
    || BigInt(receipt.purchaseOrderVersion) !== BigInt(sent.expectedPurchaseOrderVersion) + 1n
    || Date.parse(receipt.occurredAtUtc) !== Date.parse(sent.occurredAtUtc)) return null
  const futureSupplyReleases = decodeFutureSupplyReleases(body.futureSupplyReleases)
  if (futureSupplyReleases === null) return null
  // AG-177: a posted single receipt is never one that needs the overdelivery approval, and its judgement is about the slice sent.
  const overdelivery = Object.hasOwn(body, 'overdelivery') ? decodeReceiptOverdelivery(body.overdelivery) : undefined
  if (overdelivery === null || overdelivery?.outcome === 'ApprovalRequired' || !overdeliveryAnswersLink(overdelivery, sent)) return null
  const judged = overdelivery === undefined ? {} : { overdelivery }
  // AK-3b: absent = no comparison (kilograms only / older receipt). Present = exact, and about THIS receipt: its piece count is
  // the counted pieces of a kilogram line (KIM-D128) or a piece line's accepted quantity, and its weighed kg the receipt's. A malformed comparison refuses the whole answer, never a partial one.
  if (!Object.hasOwn(body, 'pieceKilograms')) {
    return { receipt, isReplay: replayHeader, originalCorrelationId: body.originalCorrelationId, futureSupplyReleases, ...judged }
  }
  const pieceKilograms = decodePieceKilograms(body.pieceKilograms)
  if (pieceKilograms === null || String(pieceKilograms.pieceCount) !== (sent.pieceCount === undefined ? receipt.acceptedQuantity : String(sent.pieceCount))
    || pieceKilograms.measuredQuantityKg !== receipt.measuredQuantityKg) return null
  return { receipt, isReplay: replayHeader, originalCorrelationId: body.originalCorrelationId, futureSupplyReleases, pieceKilograms, ...judged }
}

/**
 * KLN-D94: an absent list means nothing was released (older answers); a present list must be exact. A malformed list is not
 * shown as a partial warning: the whole answer is refused so a dropped Sales reservation is never hidden.
 */
export function decodeFutureSupplyReleases(value: unknown): readonly FutureSupplyRelease[] | null {
  if (value === undefined) return []
  if (!Array.isArray(value) || value.length > 100) return null
  const releases: FutureSupplyRelease[] = []
  for (const raw of value) {
    const item = record(raw)
    if (item === null || Object.keys(item).length !== 3 || !guid(item.futureAllocationId)
      || !quantity(item.releasedQuantity) || item.releasedQuantity === '0'
      || !FUTURE_SUPPLY_RELEASE_CODES.some((code) => code === item.failureCode)
      || releases.some((current) => current.futureAllocationId === item.futureAllocationId)) return null
    releases.push(item as unknown as FutureSupplyRelease)
  }
  return releases
}
