import { costClassAbsentOrKnown, type ReceiptCostClass } from './receiptCostClass'
import { isPurchasingGuid, isPurchasingInstant, isPurchasingVersion } from './contract'
import { batchKgInput as kgInput } from './purchasingNumberInput'
import { decodeFutureSupplyReleases, type FutureSupplyRelease } from './goodsReceiptContract'
import { decodePieceKilograms, type PieceKilograms } from './pieceKilogramsContract'
import { decodeReceiptOverdelivery, overdeliveryAnswersLink, type ReceiptOverdelivery } from './receiptOverdeliveryContract'

/**
 * F-027 (ALC-S16; KLN-D41, KLN-D43, KLN-D45): GET …/orders/{id}/goods-receipt-batches — the order's bulk goods receipts, each
 * one receipt of one order line with many labels. The total kg, the difference, the variance outcome and the Ayarlar tolerance
 * snapshot are the server's; the screen shows them as received and never recomputes a tolerance or a total.
 */
export type GoodsReceiptBatchStatus = 'PendingApproval' | 'Posted' | 'Rejected'
export type GoodsReceiptVarianceOutcome = 'Exact' | 'WithinTolerance' | 'OutsideTolerance' | 'ToleranceNotSet'
export type GoodsReceiptLabelCodeSource = 'SupplierLabelNumber' | 'Entered' | 'Generated'

/** AG-177 (ALS-D116/ALS-D117): the two separate decisions of a waiting batch, each with its own permission. */
export type GoodsReceiptBatchDecisionKind = 'Variance' | 'Overdelivery'
export interface GoodsReceiptOverdeliveryDecision {
  readonly decidedBy: string
  readonly decidedAtUtc: string
  /** The rejection reason; null on an approval. */
  readonly reason: string | null
}

export interface GoodsReceiptBatchLabel {
  readonly lineNo: number
  readonly acceptanceId: string
  readonly lotId: string
  readonly labelId: string
  readonly movementId: string
  /** Our label code (KLN-D41): the supplier's number, an entered code or a generated one. */
  readonly labelCode: string
  readonly labelCodeSource: GoodsReceiptLabelCodeSource
  /** The supplier's original label number, kept apart and searchable. */
  readonly supplierLabelNumber: string | null
  readonly measuredQuantityKg: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  /** AK-3b (KLN-D119): the label's whole piece count on a piece-unit line; absent on a kilogram line. */
  readonly pieceCount?: number
  /** URT-D128: the picked cost class; left out (never null) when not picked. */
  readonly costClass?: ReceiptCostClass
}

export interface GoodsReceiptBatch {
  readonly companyId: string
  readonly batchId: string
  readonly purchaseOrderId: string
  readonly purchaseOrderLineId: string
  readonly status: GoodsReceiptBatchStatus
  readonly version: string
  readonly expectedQuantityKg: string
  readonly receivedQuantityKg: string
  /** Signed: received − expected. */
  readonly differenceKg: string
  readonly varianceOutcome: GoodsReceiptVarianceOutcome
  /** The Ayarlar tolerance snapshot read at submission; null = not set (every difference needs an approver). */
  readonly tolerancePercent: string | null
  readonly varianceAcknowledged: boolean
  readonly locationId: string
  readonly occurredAtUtc: string
  readonly preparedBy: string
  readonly preparedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionReason: string | null
  readonly labels: readonly GoodsReceiptBatchLabel[]
  /**
   * AK-3b: present only on a bulk receipt of a piece-unit line — the theoretical vs weighed kilograms over the whole batch as
   * recorded at submission. Its kg difference is a warning nobody decides; only an overdelivery makes such a batch wait (AG-177).
   * `expectedQuantityKg` is then the THEORETICAL kg of the received pieces, not the line's remainder.
   */
  readonly pieceKilograms?: PieceKilograms
  /** AG-177: the whole receipt against what was expected, as judged at submission; absent on an older batch. */
  readonly overdelivery?: ReceiptOverdelivery
  /** AG-177: the decisions still missing while the batch waits; absent when nothing is pending (and on an older body). */
  readonly pendingDecisions?: readonly GoodsReceiptBatchDecisionKind[]
  /** AG-177: the overdelivery decision; `decidedBy` and its members stay the kg variance decision. */
  readonly overdeliveryDecision?: GoodsReceiptOverdeliveryDecision
}

export interface GoodsReceiptBatchPage {
  readonly items: readonly GoodsReceiptBatch[]
  readonly searchWindowFull: boolean
}

type JsonObject = Record<string, unknown>

const DECIMAL = /^(0|[1-9]\d*)(\.\d*[1-9])?$/
const SIGNED_DECIMAL = /^-?(0|[1-9]\d*)(\.\d*[1-9])?$/
const STATUSES: readonly string[] = ['PendingApproval', 'Posted', 'Rejected']
const OUTCOMES: readonly string[] = ['Exact', 'WithinTolerance', 'OutsideTolerance', 'ToleranceNotSet']
const SOURCES: readonly string[] = ['SupplierLabelNumber', 'Entered', 'Generated']
const BATCH_FIELDS = ['companyId', 'batchId', 'purchaseOrderId', 'purchaseOrderLineId', 'status', 'version', 'expectedQuantityKg',
  'receivedQuantityKg', 'differenceKg', 'varianceOutcome', 'tolerancePercent', 'varianceAcknowledged', 'locationId', 'occurredAtUtc',
  'preparedBy', 'preparedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionReason', 'labels'] as const
const LABEL_FIELDS = ['lineNo', 'acceptanceId', 'lotId', 'labelId', 'movementId', 'labelCode', 'labelCodeSource', 'supplierLabelNumber',
  'measuredQuantityKg', 'heatNumber', 'coilNumber'] as const

function record(value: unknown): JsonObject | null {
  return typeof value === 'object' && value !== null && !Array.isArray(value) ? value as JsonObject : null
}

function exact(value: JsonObject, names: readonly string[], optional: readonly string[] = []): boolean {
  return names.every((name) => Object.hasOwn(value, name)) && Object.keys(value).every((name) => names.includes(name) || optional.includes(name))
}

function overdeliveryDecision(value: unknown): value is GoodsReceiptOverdeliveryDecision {
  const source = record(value)
  return source !== null && exact(source, ['decidedBy', 'decidedAtUtc', 'reason']) && nonBlank(source.decidedBy)
    && isPurchasingInstant(source.decidedAtUtc) && nullableNonBlank(source.reason)
}

/**
 * AG-177: the state of the two separate decisions agrees with the status. The kg variance decision exists only for a kilogram batch
 * outside its tolerance, the overdelivery decision only for one judged ApprovalRequired. A posted batch has every decision it
 * needed; a pending one names exactly the missing ones; a rejected one has exactly one reason. The preparer decides neither.
 */
function decisionsAgree(source: JsonObject, needsVariance: boolean, needsOverdelivery: boolean): boolean {
  const decision = source.overdeliveryDecision as GoodsReceiptOverdeliveryDecision | undefined
  const varianceDecided = source.decidedBy !== null, overdeliveryDecided = decision !== undefined
  if ((varianceDecided && !needsVariance) || (overdeliveryDecided && !needsOverdelivery)) return false
  if (source.decidedBy === source.preparedBy || decision?.decidedBy === source.preparedBy) return false
  const reasons = (source.decisionReason === null ? 0 : 1) + (decision === undefined || decision.reason === null ? 0 : 1)
  if (source.decisionReason !== null && !varianceDecided) return false
  const missing = [...(needsVariance && !varianceDecided ? ['Variance'] : []), ...(needsOverdelivery && !overdeliveryDecided ? ['Overdelivery'] : [])]
  if (source.status !== 'PendingApproval' && Object.hasOwn(source, 'pendingDecisions')) return false
  if (source.status === 'Rejected') return reasons === 1
  if (reasons !== 0) return false
  if (source.status === 'Posted') return missing.length === 0
  // A body from before AG-177 names nothing; its only decision is the kg variance.
  if (!Object.hasOwn(source, 'pendingDecisions')) return !Object.hasOwn(source, 'overdelivery') && missing.length > 0
  const named = source.pendingDecisions
  return Array.isArray(named) && named.length > 0 && named.length === missing.length && missing.every((kind) => named.includes(kind))
}

function nonBlank(value: unknown): value is string {
  return typeof value === 'string' && value.length > 0 && value.trim() === value
}

function nullableNonBlank(value: unknown): value is string | null {
  return value === null || nonBlank(value)
}

function positive(value: unknown): value is string {
  return typeof value === 'string' && DECIMAL.test(value) && value !== '0'
}

/** A label of a piece batch carries its whole piece count above zero; a kilogram batch's labels all carry one (KIM-D128) or none does. */
function label(value: unknown, expectedLineNo: number, piece: boolean): boolean {
  const source = record(value)
  return source !== null && exact(source, piece ? [...LABEL_FIELDS, 'pieceCount'] : LABEL_FIELDS, ['costClass']) && costClassAbsentOrKnown(source) && source.lineNo === expectedLineNo
    && (!piece || (typeof source.pieceCount === 'number' && Number.isSafeInteger(source.pieceCount) && source.pieceCount >= 1))
    && isPurchasingGuid(source.acceptanceId) && isPurchasingGuid(source.lotId) && isPurchasingGuid(source.labelId)
    && isPurchasingGuid(source.movementId) && nonBlank(source.labelCode) && typeof source.labelCodeSource === 'string'
    && SOURCES.includes(source.labelCodeSource) && nullableNonBlank(source.supplierLabelNumber)
    && (source.labelCodeSource !== 'SupplierLabelNumber' || source.supplierLabelNumber === source.labelCode)
    && positive(source.measuredQuantityKg) && nullableNonBlank(source.heatNumber) && nullableNonBlank(source.coilNumber)
}

/**
 * Strict decoder for one batch, fail closed: exactly its fields; this company and the order asked for; known status, variance
 * outcome and code source names; canonical kg texts; labels numbered 1..n in order. A decided batch carries its decider and time;
 * a rejected one its reason; a pending one neither. A posted batch never shows a variance that needed an approver without one.
 * Anything else is `null` (malformed), never a partial batch.
 */
export function decodeGoodsReceiptBatch(value: unknown, companyId: string, orderId: string): GoodsReceiptBatch | null {
  const source = record(value)
  const piece = source !== null && Object.hasOwn(source, 'pieceKilograms')
  if (source === null || !exact(source, piece ? [...BATCH_FIELDS, 'pieceKilograms'] : BATCH_FIELDS, ['overdelivery', 'pendingDecisions', 'overdeliveryDecision'])
    || !isPurchasingGuid(source.companyId) || source.companyId.toLowerCase() !== companyId.toLowerCase()
    || !isPurchasingGuid(source.batchId) || !isPurchasingGuid(source.purchaseOrderId)
    || source.purchaseOrderId.toLowerCase() !== orderId.toLowerCase() || !isPurchasingGuid(source.purchaseOrderLineId)
    || typeof source.status !== 'string' || !STATUSES.includes(source.status) || !isPurchasingVersion(source.version)
    || !positive(source.expectedQuantityKg) || typeof source.receivedQuantityKg !== 'string' || !DECIMAL.test(source.receivedQuantityKg)
    || typeof source.differenceKg !== 'string' || !SIGNED_DECIMAL.test(source.differenceKg) || source.differenceKg === '-0'
    || typeof source.varianceOutcome !== 'string' || !OUTCOMES.includes(source.varianceOutcome)
    || !(source.tolerancePercent === null || (typeof source.tolerancePercent === 'string' && DECIMAL.test(source.tolerancePercent)))
    || typeof source.varianceAcknowledged !== 'boolean' || !isPurchasingGuid(source.locationId)
    || !isPurchasingInstant(source.occurredAtUtc) || !nonBlank(source.preparedBy) || !isPurchasingInstant(source.preparedAtUtc)
    || !nullableNonBlank(source.decidedBy) || !(source.decidedAtUtc === null || isPurchasingInstant(source.decidedAtUtc))
    || !nullableNonBlank(source.decisionReason) || !Array.isArray(source.labels) || source.labels.length === 0) return null
  if ((source.varianceOutcome === 'Exact') !== (source.differenceKg === '0')) return null
  if ((source.varianceOutcome === 'ToleranceNotSet') !== (source.tolerancePercent === null && source.differenceKg !== '0')) return null
  if ((source.decidedBy !== null) !== (source.decidedAtUtc !== null)) return null
  const judged = Object.hasOwn(source, 'overdelivery') ? decodeReceiptOverdelivery(source.overdelivery) : undefined
  if (judged === null || (Object.hasOwn(source, 'overdeliveryDecision') && !overdeliveryDecision(source.overdeliveryDecision))) return null
  const needsVariance = !piece && (source.varianceOutcome === 'OutsideTolerance' || source.varianceOutcome === 'ToleranceNotSet')
  if (!decisionsAgree(source, needsVariance, judged?.outcome === 'ApprovalRequired')) return null
  if (piece) {
    // AK-3b: nobody decides a piece batch's kg difference; its comparison is the batch's own figures and
    // its piece count the sum of its labels' (a consistency check of what was received, not a recomputation).
    const comparison = decodePieceKilograms(source.pieceKilograms)
    if (comparison === null
      || comparison.theoreticalQuantityKg !== source.expectedQuantityKg || comparison.measuredQuantityKg !== source.receivedQuantityKg
      || comparison.differenceKg !== source.differenceKg || comparison.varianceOutcome !== source.varianceOutcome
      || comparison.tolerancePercent !== source.tolerancePercent) return null
    let pieces = 0
    for (let index = 0; index < source.labels.length; index++) {
      if (!label(source.labels[index], index + 1, true)) return null
      pieces += (source.labels[index] as { pieceCount: number }).pieceCount
    }
    return pieces === comparison.pieceCount ? source as unknown as GoodsReceiptBatch : null
  }
  if (source.varianceOutcome === 'WithinTolerance' && !source.varianceAcknowledged) return null
  const counted = record(source.labels[0]) !== null && Object.hasOwn(source.labels[0] as object, 'pieceCount')
  for (let index = 0; index < source.labels.length; index++) {
    if (!label(source.labels[index], index + 1, counted)) return null
  }
  return source as unknown as GoodsReceiptBatch
}

/** The page decoder: exactly `items` and `searchWindowFull`; every item measured by the batch rule; no batch twice. */
export function decodeGoodsReceiptBatchPage(value: unknown, companyId: string, orderId: string): GoodsReceiptBatchPage | null {
  const source = record(value)
  if (source === null || !exact(source, ['items', 'searchWindowFull']) || !Array.isArray(source.items)
    || typeof source.searchWindowFull !== 'boolean') return null
  const seen = new Set<string>()
  for (const item of source.items) {
    const batch = decodeGoodsReceiptBatch(item, companyId, orderId)
    if (batch === null || seen.has(batch.batchId.toLowerCase())) return null
    seen.add(batch.batchId.toLowerCase())
  }
  return source as unknown as GoodsReceiptBatchPage
}

/**
 * AK-3b (KLN-D119): one label row of a bulk receipt request (`PurchaseGoodsReceiptBatchLabelInputV1`). `acceptedQuantity` is the
 * whole piece count — sent for EVERY label of a piece-unit line and ABSENT (not null, not "") for a kilogram line, whose earlier
 * requests must keep their hash. `measuredQuantityKg` is the weighed kg in both cases.
 */
export interface GoodsReceiptBatchLabelInput {
  readonly acceptanceId: string
  readonly lotId: string
  readonly labelId: string
  readonly movementId: string
  readonly supplierLabelNumber: string | null
  readonly labelCode: string | null
  readonly measuredQuantityKg: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly acceptedQuantity?: string
  /** KIM-D128: the label's counted pieces on a kilogram line whose card has the ADET unit; left out otherwise. */
  readonly pieceCount?: number
  /** URT-D128: the picked cost class; left out (never null) when not picked. */
  readonly costClass?: ReceiptCostClass
}

export interface SubmitGoodsReceiptBatchRequest {
  readonly expectedPurchaseOrderVersion: string
  readonly expectedProductVersion: string
  readonly batchId: string
  readonly locationId: string
  readonly occurredAtUtc: string
  readonly varianceAcknowledged: boolean
  readonly labels: readonly GoodsReceiptBatchLabelInput[]
  /** AG-177: the chosen delivery slice and its schedule version — both, or both left out (never null). */
  readonly deliverySliceId?: string
  readonly deliveryScheduleVersion?: string
}

/** One label row as typed; every member is the raw input text. */
export interface GoodsReceiptBatchLabelDraft {
  readonly supplierLabelNumber: string
  readonly labelCode: string
  readonly measuredQuantityKg: string
  /** Read only for a piece-unit line. */
  readonly pieceCount: string
  readonly heatNumber: string
  readonly coilNumber: string
}

export type GoodsReceiptBatchLabelField = 'measuredQuantityKg' | 'acceptedQuantity' | 'supplierLabelNumber' | 'labelCode' | 'heatNumber' | 'coilNumber'
export interface GoodsReceiptBatchLabelError { readonly index: number; readonly field: GoodsReceiptBatchLabelField }
export type GoodsReceiptBatchLabelsResult =
  | { readonly ok: true; readonly labels: readonly GoodsReceiptBatchLabelInput[]; readonly totalPieces: string | null }
  | { readonly ok: false; readonly errors: readonly GoodsReceiptBatchLabelError[]; readonly exceedsRemaining: boolean }

/** The backend's label cap per bulk receipt (`PurchaseGoodsReceiptBatchApiV1.MaximumLabels`). */
export const GOODS_RECEIPT_BATCH_MAXIMUM_LABELS = 200
const MAXIMUM_TOKEN_LENGTH = 64
const MAXIMUM_PIECES = 2147483647n

/** A whole piece count above zero as canonical text ("40"), or null: no fraction, no sign, no separator, within int range. */
export function pieceCountInput(value: string): string | null {
  const trimmed = value.trim()
  if (!/^[0-9]{1,10}$/.test(trimmed)) return null
  const pieces = BigInt(trimmed)
  return pieces >= 1n && pieces <= MAXIMUM_PIECES ? pieces.toString() : null
}


function token(value: string): string | null | undefined {
  const trimmed = value.trim()
  if (trimmed === '') return null
  // eslint-disable-next-line no-control-regex
  return trimmed.length <= MAXIMUM_TOKEN_LENGTH && !/[\u0000-\u001f\u007f-\u009f]/.test(trimmed) ? trimmed : undefined
}

/**
 * Builds the label rows of a bulk receipt request, or names every row that cannot be sent. `pieceLine` must be the SERVER's fact
 * about the order line (never a guess): only then every row needs a whole piece count and carries `acceptedQuantity`; otherwise the
 * member is left out entirely. With `remainingPieces` (the line's remaining quantity as the server's text) the total piece count
 * is checked against it before sending; the server stays the authority (409 `…_batch_exceeds_remaining`). No kg is summed and no
 * tolerance is evaluated here.
 */
export function buildGoodsReceiptBatchLabels(rows: readonly GoodsReceiptBatchLabelDraft[], pieceLine: boolean,
  identity: () => string, remainingPieces?: string): GoodsReceiptBatchLabelsResult {
  const errors: GoodsReceiptBatchLabelError[] = []
  const labels: GoodsReceiptBatchLabelInput[] = []
  let total = 0n
  rows.forEach((row, index) => {
    const measuredQuantityKg = kgInput(row.measuredQuantityKg)
    const acceptedQuantity = pieceLine ? pieceCountInput(row.pieceCount) : null
    const supplierLabelNumber = token(row.supplierLabelNumber), labelCode = token(row.labelCode)
    const heatNumber = token(row.heatNumber), coilNumber = token(row.coilNumber)
    if (measuredQuantityKg === null) errors.push({ index, field: 'measuredQuantityKg' })
    if (pieceLine && acceptedQuantity === null) errors.push({ index, field: 'acceptedQuantity' })
    if (supplierLabelNumber === undefined) errors.push({ index, field: 'supplierLabelNumber' })
    if (labelCode === undefined) errors.push({ index, field: 'labelCode' })
    if (heatNumber === undefined) errors.push({ index, field: 'heatNumber' })
    if (coilNumber === undefined) errors.push({ index, field: 'coilNumber' })
    if (measuredQuantityKg === null || (pieceLine && acceptedQuantity === null) || supplierLabelNumber === undefined
      || labelCode === undefined || heatNumber === undefined || coilNumber === undefined) return
    if (acceptedQuantity !== null) total += BigInt(acceptedQuantity)
    labels.push({ acceptanceId: identity(), lotId: identity(), labelId: identity(), movementId: identity(), supplierLabelNumber, labelCode,
      measuredQuantityKg, heatNumber, coilNumber, ...(acceptedQuantity === null ? {} : { acceptedQuantity }) })
  })
  const exceedsRemaining = pieceLine && remainingPieces !== undefined && /^(?:0|[1-9][0-9]{0,14})$/.test(remainingPieces)
    && total > BigInt(remainingPieces)
  if (rows.length === 0 || rows.length > GOODS_RECEIPT_BATCH_MAXIMUM_LABELS || errors.length > 0 || exceedsRemaining) {
    return { ok: false, errors, exceedsRemaining }
  }
  return { ok: true, labels, totalPieces: pieceLine ? total.toString() : null }
}

export interface GoodsReceiptBatchResponse {
  readonly batch: GoodsReceiptBatch
  readonly isReplay: boolean
  readonly originalCorrelationId: string
  readonly futureSupplyReleases: readonly FutureSupplyRelease[]
}

/**
 * The submit answer (`PurchaseGoodsReceiptBatchResponseV1`), fail closed: exactly its members; the batch measured by the batch
 * rule and the one that was sent — same batch, line and location, the same labels in order with their identities and weighed kg.
 * A request with piece counts is answered by a piece batch carrying the same counts; a request without them never is.
 */
export function decodeGoodsReceiptBatchResponse(value: unknown, companyId: string, orderId: string, lineId: string,
  sent: SubmitGoodsReceiptBatchRequest, replayHeader: boolean): GoodsReceiptBatchResponse | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'isReplay', 'originalCorrelationId'], ['futureSupplyReleases', 'pieceKilograms'])
    || source.isReplay !== replayHeader || !nonBlank(source.originalCorrelationId)) return null
  const batch = decodeGoodsReceiptBatch(source.batch, companyId, orderId)
  const futureSupplyReleases = decodeFutureSupplyReleases(source.futureSupplyReleases)
  if (batch === null || futureSupplyReleases === null || batch.batchId.toLowerCase() !== sent.batchId.toLowerCase()
    || batch.purchaseOrderLineId.toLowerCase() !== lineId.toLowerCase() || batch.locationId.toLowerCase() !== sent.locationId.toLowerCase()
    || batch.labels.length !== sent.labels.length || !overdeliveryAnswersLink(batch.overdelivery, sent)) return null
  const pieceRequest = sent.labels.some((item) => item.acceptedQuantity !== undefined)
  if (pieceRequest !== (batch.pieceKilograms !== undefined)) return null
  // KIM-D128: a kilogram line's own comparison, in the first answer only and only about a request that counted its pieces.
  if (Object.hasOwn(source, 'pieceKilograms') && (pieceRequest || replayHeader || sent.labels.some((item) => item.pieceCount === undefined)
    || decodePieceKilograms(source.pieceKilograms) === null)) return null
  for (let index = 0; index < sent.labels.length; index++) {
    const asked = sent.labels[index], answered = batch.labels[index]
    if (answered.acceptanceId.toLowerCase() !== asked.acceptanceId.toLowerCase() || answered.lotId.toLowerCase() !== asked.lotId.toLowerCase()
      || answered.labelId.toLowerCase() !== asked.labelId.toLowerCase() || answered.movementId.toLowerCase() !== asked.movementId.toLowerCase()
      || answered.measuredQuantityKg !== asked.measuredQuantityKg || answered.costClass !== asked.costClass
      || (answered.pieceCount === undefined ? asked.acceptedQuantity !== undefined || asked.pieceCount !== undefined
        : String(answered.pieceCount) !== (asked.acceptedQuantity ?? String(asked.pieceCount)))) return null
  }
  return { batch, isReplay: replayHeader, originalCorrelationId: source.originalCorrelationId, futureSupplyReleases }
}

/**
 * AG-177: the answer of an overdelivery approval or rejection — the same body as a submission, about the batch that was decided,
 * one version later and carrying the decision. An approved batch may still wait for the separate kg variance decision.
 */
export function decodeGoodsReceiptOverdeliveryDecisionResponse(value: unknown, companyId: string, orderId: string, batchId: string,
  expectedVersion: string, approve: boolean, replayHeader: boolean): GoodsReceiptBatch | null {
  const source = record(value)
  if (source === null || !exact(source, ['batch', 'isReplay', 'originalCorrelationId'], ['futureSupplyReleases'])
    || source.isReplay !== replayHeader || !nonBlank(source.originalCorrelationId)
    || decodeFutureSupplyReleases(source.futureSupplyReleases) === null) return null
  const batch = decodeGoodsReceiptBatch(source.batch, companyId, orderId)
  if (batch === null || batch.batchId.toLowerCase() !== batchId.toLowerCase() || BigInt(batch.version) <= BigInt(expectedVersion)
    || batch.overdeliveryDecision === undefined || (batch.overdeliveryDecision.reason === null) !== approve) return null
  return batch
}

/** The quantity of a bulk receipt in the order line's unit: pieces on a piece line, the weighed kg otherwise. */
export function receivedQuantityOf(batch: GoodsReceiptBatch): string {
  return batch.pieceKilograms === undefined ? batch.receivedQuantityKg : String(batch.pieceKilograms.pieceCount)
}
