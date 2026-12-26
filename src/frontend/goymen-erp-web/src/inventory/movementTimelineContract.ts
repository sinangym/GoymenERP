/**
 * ST-04 company movement timeline (`GET /api/v1/inventory/movements`, `InventoryMovementTimelinePageV1`).
 *
 * A strict, fail-closed decoder: exact keys, closed enums, canonical kg text, and the same per-kind line shape the
 * owner validates before it answers. It reads Inventory's immutable movements as stored; it infers no reversal, no
 * source-module fact and no label filter.
 */

export const MOVEMENT_KINDS = [
  'Receipt', 'Issue', 'Block', 'Release', 'Return', 'CountAdjustment', 'Scrap', 'TransferDispatch', 'TransferAccept',
  'ManufacturingOutputReversal', 'TransferDispatchCancellation',
  // StockMovementKind 12–16 (B-22c KLN-D21/D24/D23, B-19 SAT-D306, ALS-D86); any other name stays malformed.
  'TransferReceiptShortage', 'TransferReceiptOverage', 'TransferTransitLoss', 'SupplierReturnExit', 'PurchaseAcceptanceReversal',
  // StockMovementKind 17 (AG-081): the stock entry of a cancelled definite shipment.
  'DefiniteShipmentReversal',
  // StockMovementKind 18 (AG-042): the undo of a customer goods receipt line.
  'CustomerGoodsReceiptReversal',
  // StockMovementKind 19–20 (SAT-D322): the weighing difference of a definite shipment and its reversal.
  'WeighingDifferenceEntry', 'WeighingDifferenceEntryReversal',
  // StockMovementKind 21–22 (SAT-D546): rejected customer-return goods sent back, and that sending cancelled.
  'CustomerReturnSendBack', 'CustomerReturnSendBackCancellation',
] as const

/**
 * The writer's line shape per kind (`StockMovement` invariants): exactly the backend's checks, so an answer breaking them is
 * not shown. Shared by the movement timeline and the label detail decoders.
 */
export function movementLinesFitKind(kind: InventoryMovementKind, lines: readonly MovementLineShape[]): boolean {
  switch (kind) {
    case 'Receipt':
    case 'Return':
    case 'TransferAccept':
    case 'TransferDispatchCancellation':
      return lines.every((item) => item.direction === 'In')
    case 'Issue':
      return lines.every((item) => item.direction === 'Out' && item.block === 'Free')
    case 'TransferDispatch':
      return lines.every((item) => item.direction === 'Out')
    case 'Scrap':
    case 'TransferReceiptShortage':
    case 'SupplierReturnExit':
    case 'PurchaseAcceptanceReversal':
      return lines.length === 1 && lines[0].direction === 'Out'
    case 'TransferReceiptOverage':
    case 'DefiniteShipmentReversal':
      return lines.length === 1 && lines[0].direction === 'In'
    case 'TransferTransitLoss':
      // In-then-Out pairs of the same kilograms on the same position: a fact without a balance change.
      return lines.length % 2 === 0 && lines.every((item, index) => index % 2 === 1 || (item.direction === 'In'
        && lines[index + 1].direction === 'Out' && samePosition(item, lines[index + 1]) && item.quantityKg === lines[index + 1].quantityKg))
    case 'ManufacturingOutputReversal':
    case 'CustomerGoodsReceiptReversal':
    case 'WeighingDifferenceEntryReversal':
      return lines.length === 1 && lines[0].direction === 'Out' && lines[0].block === 'Free'
    case 'WeighingDifferenceEntry':
      return lines.length === 1 && lines[0].direction === 'In' && lines[0].block === 'Free'
    case 'CustomerReturnSendBack':
      return lines.length === 1 && lines[0].direction === 'Out' && lines[0].block === 'Blocked'
    case 'CustomerReturnSendBackCancellation':
      return lines.length === 1 && lines[0].direction === 'In' && lines[0].block === 'Blocked'
    case 'CountAdjustment':
      return lines.length === 1
    case 'Block':
    case 'Release':
      return blockChangeFits(kind, lines)
  }
}

/** The members of a movement line both decoders read the shape from. */
export interface MovementLineShape {
  readonly direction: 'In' | 'Out'
  /** Absent on the label detail's lines, which all belong to the one label read. */
  readonly labelId?: string
  readonly labelCode?: string
  readonly ownerKind: string
  readonly ownerId: string
  readonly custodianKind: string
  readonly custodianId: string
  readonly locationId: string
  readonly productId: string
  readonly block: 'Free' | 'Blocked'
  readonly quantityKg: string
}

function samePosition(left: MovementLineShape, right: MovementLineShape): boolean {
  return (left.labelId ?? '').toLowerCase() === (right.labelId ?? '').toLowerCase() && left.labelCode === right.labelCode
    && left.ownerKind === right.ownerKind
    && left.ownerId.toLowerCase() === right.ownerId.toLowerCase() && left.custodianKind === right.custodianKind
    && left.custodianId.toLowerCase() === right.custodianId.toLowerCase() && left.locationId.toLowerCase() === right.locationId.toLowerCase()
    && left.productId.toLowerCase() === right.productId.toLowerCase() && left.block === right.block
}

function blockChangeFits(kind: 'Block' | 'Release', lines: readonly MovementLineShape[]): boolean {
  if (lines.length !== 2) return false
  const from = lines.find((item) => item.direction === 'Out')
  const to = lines.find((item) => item.direction === 'In')
  return from !== undefined && to !== undefined && from.block === (kind === 'Block' ? 'Free' : 'Blocked')
    && to.block === (kind === 'Block' ? 'Blocked' : 'Free') && from.quantityKg === to.quantityKg
    && samePosition(from, { ...to, block: from.block })
}
export type InventoryMovementKind = typeof MOVEMENT_KINDS[number]

export interface InventoryMovementLine {
  readonly sequence: number
  readonly direction: 'In' | 'Out'
  readonly labelId: string
  readonly labelCode: string
  readonly ownerKind: 'Company' | 'Counterparty'
  readonly ownerId: string
  readonly custodianKind: 'Company' | 'Counterparty'
  readonly custodianId: string
  readonly locationId: string
  readonly productId: string
  readonly block: 'Free' | 'Blocked'
  readonly quantityKg: string
}

export interface InventoryMovement {
  readonly movementId: string
  readonly kind: InventoryMovementKind
  readonly occurredAtUtc: string
  readonly sourceKind: string
  readonly sourceId: string
  readonly sourceLineId: string | null
  readonly sourceGrain: 'Whole' | 'Line'
  readonly lines: readonly InventoryMovementLine[]
}

export interface InventoryMovementTimelinePage {
  readonly items: readonly InventoryMovement[]
  readonly nextCursor: string | null
}

/** Owner bounds: `limit` is 1..100 and a cursor is at most 4096 characters. */
export const MOVEMENT_TIMELINE_MAX_LIMIT = 100
const MAX_CURSOR_LENGTH = 4096
const MAX_SOURCE_KIND_LENGTH = 64
const MAX_LABEL_CODE_LENGTH = 64

type JsonObject = Record<string, unknown>
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
/** Canonical positive kg: no leading or trailing zeros, at most 3 decimals (Ö2). `0` is refused separately. */
const CANONICAL_KG = /^(0|[1-9]\d*)(\.\d{0,2}[1-9])?$/
/** UTC instant as the owner writes it: an explicit `Z` or `+00:00` offset. */
const UTC_INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|\+00:00)$/
function hasControl(value: string): boolean {
  for (const character of value) {
    const code = character.codePointAt(0)!
    if (code <= 0x1f || (code >= 0x7f && code <= 0x9f)) return true
  }
  return false
}

function record(value: unknown): JsonObject | null {
  return typeof value === 'object' && value !== null && !Array.isArray(value) ? value as JsonObject : null
}

function exact(value: JsonObject, names: readonly string[]): boolean {
  const actual = Object.keys(value).sort()
  const expected = [...names].sort()
  return actual.length === expected.length && actual.every((name, index) => name === expected[index])
}

function guid(value: unknown): value is string {
  return typeof value === 'string' && GUID.test(value) && value.toLowerCase() !== NIL_GUID
}

function trimmedText(value: unknown, max: number): value is string {
  return typeof value === 'string' && value.length > 0 && value.length <= max && value === value.trim() &&
    !hasControl(value)
}

function instant(value: unknown): value is string {
  return typeof value === 'string' && UTC_INSTANT.test(value) && Number.isFinite(Date.parse(value))
}

export function isCanonicalKg(value: unknown): value is string {
  return typeof value === 'string' && CANONICAL_KG.test(value) && value !== '0'
}

function party(value: unknown): value is 'Company' | 'Counterparty' {
  return value === 'Company' || value === 'Counterparty'
}

function line(value: unknown): InventoryMovementLine | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'sequence', 'direction', 'labelId', 'labelCode', 'ownerKind', 'ownerId', 'custodianKind', 'custodianId',
    'locationId', 'productId', 'block', 'quantityKg',
  ]) || !Number.isSafeInteger(source.sequence) || (source.sequence as number) < 1 ||
    (source.direction !== 'In' && source.direction !== 'Out') || !guid(source.labelId) ||
    !trimmedText(source.labelCode, MAX_LABEL_CODE_LENGTH) ||
    !party(source.ownerKind) || !guid(source.ownerId) || !party(source.custodianKind) || !guid(source.custodianId) ||
    !guid(source.locationId) || !guid(source.productId) ||
    (source.block !== 'Free' && source.block !== 'Blocked') || !isCanonicalKg(source.quantityKg)) return null
  return {
    sequence: source.sequence as number,
    direction: source.direction,
    labelId: source.labelId,
    labelCode: source.labelCode,
    ownerKind: source.ownerKind,
    ownerId: source.ownerId,
    custodianKind: source.custodianKind,
    custodianId: source.custodianId,
    locationId: source.locationId,
    productId: source.productId,
    block: source.block,
    quantityKg: source.quantityKg,
  }
}

function movement(value: unknown): InventoryMovement | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'movementId', 'kind', 'occurredAtUtc', 'sourceKind', 'sourceId', 'sourceLineId', 'sourceGrain', 'lines',
  ]) || !guid(source.movementId) || !(MOVEMENT_KINDS as readonly unknown[]).includes(source.kind) ||
    !instant(source.occurredAtUtc) || !trimmedText(source.sourceKind, MAX_SOURCE_KIND_LENGTH) ||
    !guid(source.sourceId) || (source.sourceLineId !== null && !guid(source.sourceLineId)) ||
    (source.sourceGrain !== 'Whole' && source.sourceGrain !== 'Line') ||
    (source.sourceGrain === 'Whole') !== (source.sourceLineId === null) ||
    !Array.isArray(source.lines) || source.lines.length === 0) return null
  const decoded = source.lines.map(line)
  if (decoded.some((item) => item === null)) return null
  const lines = decoded as InventoryMovementLine[]
  if (lines.some((item, index) => index > 0 && lines[index - 1].sequence >= item.sequence)) return null
  const kind = source.kind as InventoryMovementKind
  if (!movementLinesFitKind(kind, lines)) return null
  return {
    movementId: source.movementId,
    kind,
    occurredAtUtc: source.occurredAtUtc,
    sourceKind: source.sourceKind,
    sourceId: source.sourceId,
    sourceLineId: source.sourceLineId as string | null,
    sourceGrain: source.sourceGrain,
    lines,
  }
}

const INSTANT_PARTS = /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?(?:Z|\+00:00)$/
const TICKS_PER_MILLISECOND = 10_000n

/** The exact instant in 100 ns ticks; `Date.parse` alone would fold sub-millisecond instants together. */
function instantTicks(value: string): bigint {
  const [, seconds, fraction = ''] = INSTANT_PARTS.exec(value)!
  return BigInt(Date.parse(`${seconds}Z`)) * TICKS_PER_MILLISECOND + BigInt(fraction.padEnd(7, '0'))
}

/**
 * SQL Server `uniqueidentifier` order (`SqlGuid.CompareTo`): bytes of `Guid.ToByteArray()` compared in the order
 * 10..15, 8, 9, 6, 7, 4, 5, 0..3. Expressed over the canonical text's byte positions, that is the last group left to
 * right, then the fourth group, then the third, second and first groups with their bytes taken right to left.
 */
const SQL_GUID_TEXT_BYTE_ORDER = [10, 11, 12, 13, 14, 15, 8, 9, 7, 6, 5, 4, 3, 2, 1, 0] as const

function textBytes(value: string): number[] {
  const hex = value.replace(/-/g, '')
  return Array.from({ length: 16 }, (_, index) => Number.parseInt(hex.slice(index * 2, index * 2 + 2), 16))
}

export function compareSqlServerUniqueIdentifiers(left: string, right: string): number {
  const a = textBytes(left)
  const b = textBytes(right)
  for (const index of SQL_GUID_TEXT_BYTE_ORDER) {
    if (a[index] !== b[index]) return a[index] < b[index] ? -1 : 1
  }
  return 0
}

/**
 * The owner's newest-first key, exactly as `InventoryMovementTimelineService` enforces it: a strictly earlier instant,
 * or the same instant with a strictly smaller SQL Server `uniqueidentifier`.
 */
export function followsInTimeline(previous: InventoryMovement, current: InventoryMovement): boolean {
  const before = instantTicks(previous.occurredAtUtc)
  const after = instantTicks(current.occurredAtUtc)
  return after < before ||
    (after === before && compareSqlServerUniqueIdentifiers(current.movementId, previous.movementId) < 0)
}

/**
 * One owner page. `limit` is the limit the request asked for: a page longer than it, a duplicate movement, an entry
 * out of the owner's (time, SQL Server uniqueidentifier) descending order, or a continuation without any item is
 * refused as malformed.
 */
export function decodeInventoryMovementTimelinePage(value: unknown, limit: number): InventoryMovementTimelinePage | null {
  const source = record(value)
  if (source === null || !exact(source, ['items', 'nextCursor']) || !Array.isArray(source.items) ||
    source.items.length > limit ||
    (source.nextCursor !== null && !trimmedText(source.nextCursor, MAX_CURSOR_LENGTH)) ||
    (source.nextCursor !== null && source.items.length === 0)) return null
  const decoded = source.items.map(movement)
  if (decoded.some((item) => item === null)) return null
  const items = decoded as InventoryMovement[]
  if (new Set(items.map((item) => item.movementId.toLowerCase())).size !== items.length ||
    items.some((item, index) => index > 0 && !followsInTimeline(items[index - 1], item))) return null
  return { items, nextCursor: source.nextCursor as string | null }
}

/**
 * A continuation must extend the pages already shown: no movement twice, and its first movement strictly after the
 * last one shown in the owner's (time, SQL Server uniqueidentifier) descending order. Returns false when the owner's
 * answer cannot honestly follow what is on screen.
 */
export function continuesTimeline(
  shown: readonly InventoryMovement[],
  next: readonly InventoryMovement[],
): boolean {
  if (shown.length === 0 || next.length === 0) return true
  const seen = new Set(shown.map((item) => item.movementId.toLowerCase()))
  return next.every((item) => !seen.has(item.movementId.toLowerCase())) &&
    followsInTimeline(shown[shown.length - 1], next[0])
}
