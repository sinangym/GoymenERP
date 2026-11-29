import { MOVEMENT_KINDS, movementLinesFitKind, type InventoryMovementKind } from './movementTimelineContract'

export interface InventoryLabelDocument {
  readonly kind: string
  readonly attachedAtUtc: string
}

export interface InventoryLabelPrint {
  readonly sequence: number
  readonly printedAtUtc: string
  readonly reason: string | null
}

export interface InventoryLabelLot {
  readonly id: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
}

export interface InventoryLabelIdentity {
  readonly labelId: string
  readonly companyId: string
  readonly code: string
  readonly productId: string
  readonly lotId: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly classification: 'Standard' | 'SecondQuality' | 'Scrap' | null
  readonly documentStatus: string
  readonly requiredDocuments: readonly string[]
  readonly documents: readonly InventoryLabelDocument[]
  readonly prints: readonly InventoryLabelPrint[]
  readonly lot: InventoryLabelLot
}

export interface InventoryLabelPosition {
  readonly ownerKind: string
  readonly ownerId: string
  readonly custodianKind: string
  readonly custodianId: string
  readonly locationId: string
  readonly productId: string
  readonly block: string
  readonly quantityKg: string
  /** KLN-D119: the pieces at this position; absent when the label tracks no pieces. */
  readonly pieceCount?: number
}

export interface InventoryLabelBalances {
  readonly labelId: string
  readonly physicalKg: string
  readonly freeKg: string
  readonly blockedKg: string
  readonly positions: readonly InventoryLabelPosition[]
  /** KLN-D119: the label's piece totals; each absent for a label without pieces. */
  readonly physicalPieces?: number
  readonly freePieces?: number
  readonly blockedPieces?: number
}

export interface InventoryLabelGenealogyBaseQuantity {
  readonly unitId: string
  readonly unitProfileId: string
  readonly unitProfileVersion: string
  readonly quantityScale: number
  readonly sourceQuantity: string
  readonly outputQuantity: string
}

export interface InventoryLabelGenealogyEdge {
  readonly transformationId: string
  readonly kind: 'Split' | 'Merge' | 'Manufacturing'
  readonly occurredAtUtc: string
  readonly sourceLabelId: string
  readonly sourceCode: string
  readonly sourceLabelVersion: string
  readonly sourceQuantityKg: string | null
  readonly outputLabelId: string
  readonly outputCode: string
  readonly outputLabelVersion: string
  readonly outputQuantityKg: string | null
  readonly baseQuantity?: InventoryLabelGenealogyBaseQuantity
}

export interface InventoryLabelGenealogy {
  readonly labelId: string
  readonly labelCode: string
  readonly edges: readonly InventoryLabelGenealogyEdge[]
  readonly windowFull: boolean
}

export interface InventoryLabelMovementLine {
  readonly sequence: number
  readonly direction: 'In' | 'Out'
  readonly ownerKind: 'Company' | 'Counterparty'
  readonly ownerId: string
  readonly custodianKind: 'Company' | 'Counterparty'
  readonly custodianId: string
  readonly locationId: string
  readonly productId: string
  readonly block: 'Free' | 'Blocked'
  readonly quantityKg: string
}

export interface InventoryLabelMovement {
  readonly movementId: string
  readonly kind: InventoryMovementKind
  readonly occurredAtUtc: string
  readonly sourceKind: string
  readonly sourceId: string
  readonly sourceLineId: string | null
  readonly sourceGrain: 'Whole' | 'Line'
  readonly lines: readonly InventoryLabelMovementLine[]
}

export interface InventoryLabelMovementTimeline {
  readonly labelId: string
  readonly entries: readonly InventoryLabelMovement[]
  readonly windowFull: boolean
}

export interface InventoryLabelDetail {
  readonly labelVersion: string
  readonly identity: InventoryLabelIdentity
  readonly balances: InventoryLabelBalances
  readonly genealogy: InventoryLabelGenealogy
}

export interface InventoryLabelDetailWithMovementTimeline extends InventoryLabelDetail {
  readonly movementTimeline: InventoryLabelMovementTimeline
}

type JsonObject = Record<string, unknown>
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const DECIMAL = /^(0|[1-9]\d*)(\.\d{0,2}[1-9])?$/
const VERSION = /^[1-9]\d*$/
const MAX_INT64 = 9223372036854775807n

function record(value: unknown): JsonObject | null {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
    ? value as JsonObject
    : null
}

function exact(value: JsonObject, names: readonly string[]): boolean {
  const actual = Object.keys(value).sort()
  const expected = [...names].sort()
  return actual.length === expected.length && actual.every((name, index) => name === expected[index])
}

function exactWithOptional(value: JsonObject, names: readonly string[], optional: readonly string[]): boolean {
  return exact(Object.fromEntries(Object.entries(value).filter(([name]) => !optional.includes(name))), names)
}

const INT32_MAX = 2147483647

/** An optional piece member: absent is "no pieces"; present must be a whole number (never null, text or a fraction). */
function optionalPieces(value: unknown): value is number | undefined {
  return value === undefined || (typeof value === 'number' && Number.isInteger(value) && value >= 0 && value <= INT32_MAX)
}

function text(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function guid(value: unknown): value is string {
  return typeof value === 'string' && GUID.test(value) && value.toLowerCase() !== NIL_GUID
}

function nullableText(value: unknown): value is string | null {
  return value === null || text(value)
}

function instant(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0 && Number.isFinite(Date.parse(value))
}

function quantity(value: unknown): value is string {
  return typeof value === 'string' && DECIMAL.test(value)
}

function positiveQuantity(value: unknown): value is string {
  return quantity(value) && value !== '0'
}

function version(value: unknown): value is string {
  return typeof value === 'string' && VERSION.test(value) && value.length <= 19 && BigInt(value) <= MAX_INT64
}

function decimalParts(value: string): readonly [bigint, number] {
  const [whole, fraction = ''] = value.split('.')
  return [BigInt(`${whole}${fraction}`), fraction.length]
}

function decimalSumsEqual(left: readonly string[], right: readonly string[]): boolean {
  const parts = [...left, ...right].map(decimalParts)
  const scale = Math.max(...parts.map(([, digits]) => digits))
  const scaled = ([units, digits]: readonly [bigint, number]) => units * (10n ** BigInt(scale - digits))
  const sum = (values: readonly string[]) => values.map(decimalParts)
    .reduce((total, value) => total + scaled(value), 0n)
  return sum(left) === sum(right)
}

const decimalSumEquals = (total: string, values: readonly string[]): boolean => decimalSumsEqual([total], values)

function document(value: unknown): InventoryLabelDocument | null {
  const source = record(value)
  if (source === null || !exact(source, ['kind', 'attachedAtUtc']) || !text(source.kind) || !instant(source.attachedAtUtc)) return null
  return source as unknown as InventoryLabelDocument
}

function print(value: unknown): InventoryLabelPrint | null {
  const source = record(value)
  if (source === null || !exact(source, ['sequence', 'printedAtUtc', 'reason']) ||
    !Number.isSafeInteger(source.sequence) || (source.sequence as number) < 1 ||
    !instant(source.printedAtUtc) || !nullableText(source.reason)) return null
  return source as unknown as InventoryLabelPrint
}

function lot(value: unknown): InventoryLabelLot | null {
  const source = record(value)
  if (source === null || !exact(source, ['id', 'heatNumber', 'coilNumber']) || !guid(source.id) ||
    !nullableText(source.heatNumber) || !nullableText(source.coilNumber)) return null
  return source as unknown as InventoryLabelLot
}

function position(value: unknown): InventoryLabelPosition | null {
  const source = record(value)
  if (source === null || !exactWithOptional(source, [
    'ownerKind', 'ownerId', 'custodianKind', 'custodianId', 'locationId', 'productId', 'block', 'quantityKg',
  ], ['pieceCount']) || !optionalPieces(source.pieceCount) || !text(source.ownerKind) || !guid(source.ownerId) || !text(source.custodianKind) ||
    !guid(source.custodianId) || !guid(source.locationId) || !guid(source.productId) ||
    (source.block !== 'Free' && source.block !== 'Blocked') || !positiveQuantity(source.quantityKg)) return null
  return source as unknown as InventoryLabelPosition
}

function genealogyEdge(value: unknown): InventoryLabelGenealogyEdge | null {
  const source = record(value)
  if (source === null || !exactWithOptional(source, [
    'transformationId', 'kind', 'occurredAtUtc', 'sourceLabelId', 'sourceCode', 'sourceLabelVersion',
    'sourceQuantityKg', 'outputLabelId', 'outputCode', 'outputLabelVersion', 'outputQuantityKg',
  ], ['baseQuantity']) || !guid(source.transformationId) || (source.kind !== 'Split' && source.kind !== 'Merge' && source.kind !== 'Manufacturing') ||
    !instant(source.occurredAtUtc) || !guid(source.sourceLabelId) || !text(source.sourceCode) ||
    !version(source.sourceLabelVersion) ||
    !guid(source.outputLabelId) || !text(source.outputCode) || !version(source.outputLabelVersion)) return null
  if (Object.hasOwn(source, 'baseQuantity')) {
    const base = record(source.baseQuantity)
    if (source.sourceQuantityKg !== null || source.outputQuantityKg !== null || source.kind === 'Manufacturing'
      || base === null || !exact(base, ['unitId', 'unitProfileId', 'unitProfileVersion', 'quantityScale', 'sourceQuantity', 'outputQuantity'])
      || !guid(base.unitId) || !guid(base.unitProfileId) || !version(base.unitProfileVersion)
      || !Number.isInteger(base.quantityScale) || (base.quantityScale as number) < 0 || (base.quantityScale as number) > 28
      || !positiveQuantity(base.sourceQuantity) || !positiveQuantity(base.outputQuantity)
      || [base.sourceQuantity, base.outputQuantity].some(amount => (amount.split('.')[1]?.length ?? 0) > (base.quantityScale as number))) return null
  } else if (!positiveQuantity(source.sourceQuantityKg) || !positiveQuantity(source.outputQuantityKg)) return null
  return source as unknown as InventoryLabelGenealogyEdge
}

function movementLine(value: unknown): InventoryLabelMovementLine | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'sequence', 'direction', 'ownerKind', 'ownerId', 'custodianKind', 'custodianId',
    'locationId', 'productId', 'block', 'quantityKg',
  ]) || !Number.isSafeInteger(source.sequence) || (source.sequence as number) < 1 ||
    (source.direction !== 'In' && source.direction !== 'Out') ||
    (source.ownerKind !== 'Company' && source.ownerKind !== 'Counterparty') || !guid(source.ownerId) ||
    (source.custodianKind !== 'Company' && source.custodianKind !== 'Counterparty') || !guid(source.custodianId) ||
    !guid(source.locationId) || !guid(source.productId) ||
    (source.block !== 'Free' && source.block !== 'Blocked') || !positiveQuantity(source.quantityKg)) return null
  return source as unknown as InventoryLabelMovementLine
}

function movement(value: unknown): InventoryLabelMovement | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'movementId', 'kind', 'occurredAtUtc', 'sourceKind', 'sourceId', 'sourceLineId', 'sourceGrain', 'lines',
  ]) || !guid(source.movementId) ||
    !(MOVEMENT_KINDS as readonly unknown[]).includes(source.kind) ||
    !instant(source.occurredAtUtc) || !text(source.sourceKind) || source.sourceKind !== source.sourceKind.trim() ||
    source.sourceKind.length > 64 || !guid(source.sourceId) ||
    (source.sourceLineId !== null && !guid(source.sourceLineId)) ||
    (source.sourceGrain !== 'Whole' && source.sourceGrain !== 'Line') ||
    (source.sourceGrain === 'Whole') !== (source.sourceLineId === null) || !Array.isArray(source.lines)) return null
  const lines = source.lines.map(movementLine)
  if (lines.length === 0 || lines.some((line) => line === null)) return null
  const decoded = lines as InventoryLabelMovementLine[]
  if (new Set(decoded.map((line) => line.sequence)).size !== decoded.length ||
    decoded.some((line, index) => index > 0 && decoded[index - 1].sequence >= line.sequence) ||
    !movementLinesFitKind(source.kind as InventoryMovementKind, decoded)) return null
  return { ...(source as unknown as InventoryLabelMovement), lines: decoded }
}

interface GenealogyLabelFacts {
  readonly code: string
  readonly version: string
  readonly quantityKg: string
}

function sameGenealogyLabelFacts(
  labels: Map<string, GenealogyLabelFacts>,
  labelId: string,
  code: string,
  versionValue: string,
  quantityKg: string,
): boolean {
  const existing = labels.get(labelId)
  if (existing !== undefined) {
    return existing.code === code && existing.version === versionValue && existing.quantityKg === quantityKg
  }
  labels.set(labelId, { code, version: versionValue, quantityKg })
  return true
}

function sameGenealogyBinding(left: InventoryLabelGenealogyBaseQuantity | undefined, right: InventoryLabelGenealogyBaseQuantity | undefined): boolean {
  return left === undefined || right === undefined ? left === right
    : left.unitId === right.unitId && left.unitProfileId === right.unitProfileId
      && left.unitProfileVersion === right.unitProfileVersion && left.quantityScale === right.quantityScale
}

function validGenealogyTransformations(edges: readonly InventoryLabelGenealogyEdge[]): boolean {
  const groups = new Map<string, InventoryLabelGenealogyEdge[]>()
  for (const edge of edges) {
    const group = groups.get(edge.transformationId)
    if (group === undefined) groups.set(edge.transformationId, [edge])
    else group.push(edge)
  }

  for (const group of groups.values()) {
    const first = group[0]
    const pairs = new Set<string>()
    const sources = new Map<string, GenealogyLabelFacts>()
    const outputs = new Map<string, GenealogyLabelFacts>()
    for (const edge of group) {
      const pair = `${edge.sourceLabelId}:${edge.outputLabelId}`
      if (edge.kind !== first.kind || edge.occurredAtUtc !== first.occurredAtUtc || pairs.has(pair) ||
        !sameGenealogyBinding(edge.baseQuantity, first.baseQuantity) ||
        !sameGenealogyLabelFacts(sources, edge.sourceLabelId, edge.sourceCode,
          edge.sourceLabelVersion, edge.baseQuantity?.sourceQuantity ?? edge.sourceQuantityKg!) ||
        !sameGenealogyLabelFacts(outputs, edge.outputLabelId, edge.outputCode,
          edge.outputLabelVersion, edge.baseQuantity?.outputQuantity ?? edge.outputQuantityKg!)) return false
      pairs.add(pair)
    }
    if ([...sources.keys()].some((labelId) => outputs.has(labelId)) ||
      (first.kind === 'Split' && (sources.size !== 1 || outputs.size < 2)) ||
      (first.kind === 'Merge' && (sources.size < 2 || outputs.size !== 1)) ||
      // B-03: a Manufacturing edge links one output label to its order's net-issued input labels with raw kilograms;
      // process loss means the totals need not balance, so only split/merge keep the mass-balance check.
      (first.kind === 'Manufacturing' && (sources.size < 1 || outputs.size !== 1)) ||
      (first.kind !== 'Manufacturing' && !decimalSumsEqual(
        [...sources.values()].map((facts) => facts.quantityKg),
        [...outputs.values()].map((facts) => facts.quantityKg),
      ))) return false
  }
  return true
}

export function decodeInventoryLabelIdentity(value: unknown): InventoryLabelIdentity | null {
  const source = record(value)
  if (source === null || !exact(source, [
    'labelId', 'companyId', 'code', 'productId', 'lotId', 'heatNumber', 'coilNumber', 'classification', 'documentStatus',
    'requiredDocuments', 'documents', 'prints', 'lot',
  ]) || !guid(source.labelId) || !guid(source.companyId) || !text(source.code) || !guid(source.productId) ||
    !guid(source.lotId) || !nullableText(source.heatNumber) || !nullableText(source.coilNumber) ||
    (source.classification !== null && source.classification !== 'Standard' &&
      source.classification !== 'SecondQuality' && source.classification !== 'Scrap') ||
    !text(source.documentStatus) || !Array.isArray(source.requiredDocuments) ||
    source.requiredDocuments.some((item) => !text(item)) || !Array.isArray(source.documents) ||
    !Array.isArray(source.prints)) return null

  const decodedLot = lot(source.lot)
  const documents = source.documents.map(document)
  const prints = source.prints.map(print)
  if (decodedLot === null || decodedLot.id !== source.lotId || documents.some((item) => item === null) ||
    prints.some((item) => item === null) || new Set(source.requiredDocuments).size !== source.requiredDocuments.length ||
    new Set((prints as InventoryLabelPrint[]).map((item) => item.sequence)).size !== prints.length) return null

  return {
    ...(source as unknown as InventoryLabelIdentity),
    lot: decodedLot,
    documents: documents as InventoryLabelDocument[],
    prints: prints as InventoryLabelPrint[],
  }
}

export function decodeInventoryLabelBalances(value: unknown): InventoryLabelBalances | null {
  const source = record(value)
  if (source === null || !exactWithOptional(source, ['labelId', 'physicalKg', 'freeKg', 'blockedKg', 'positions'],
    ['physicalPieces', 'freePieces', 'blockedPieces']) || !optionalPieces(source.physicalPieces) ||
    !optionalPieces(source.freePieces) || !optionalPieces(source.blockedPieces) ||
    !guid(source.labelId) || !quantity(source.physicalKg) || !quantity(source.freeKg) ||
    !quantity(source.blockedKg) || !Array.isArray(source.positions)) return null
  const positions = source.positions.map(position)
  if (positions.some((item) => item === null)) return null
  const decoded = positions as InventoryLabelPosition[]
  if (!decimalSumEquals(source.physicalKg, decoded.map((item) => item.quantityKg)) ||
    !decimalSumEquals(source.freeKg, decoded.filter((item) => item.block === 'Free').map((item) => item.quantityKg)) ||
    !decimalSumEquals(source.blockedKg, decoded.filter((item) => item.block === 'Blocked').map((item) => item.quantityKg))) return null
  return { ...(source as unknown as InventoryLabelBalances), positions: decoded }
}

export function decodeInventoryLabelGenealogy(
  value: unknown,
  expectedLabelId: string,
  expectedLabelCode: string,
): InventoryLabelGenealogy | null {
  const source = record(value)
  if (source === null || !exact(source, ['labelId', 'labelCode', 'edges', 'windowFull']) ||
    source.labelId !== expectedLabelId || source.labelCode !== expectedLabelCode ||
    !Array.isArray(source.edges) || typeof source.windowFull !== 'boolean') return null
  const edges = source.edges.map(genealogyEdge)
  if (edges.some((item) => item === null)) return null
  const decoded = edges as InventoryLabelGenealogyEdge[]
  if (!validGenealogyTransformations(decoded)) return null
  const connected = new Set([expectedLabelId])
  const remaining = [...decoded]
  while (remaining.length > 0) {
    const index = remaining.findIndex((edge) => connected.has(edge.sourceLabelId) || connected.has(edge.outputLabelId))
    if (index < 0) return null
    const [edge] = remaining.splice(index, 1)
    connected.add(edge.sourceLabelId)
    connected.add(edge.outputLabelId)
  }
  return { ...(source as unknown as InventoryLabelGenealogy), edges: decoded }
}

export function decodeInventoryLabelMovementTimeline(
  value: unknown,
  expectedLabelId: string,
): InventoryLabelMovementTimeline | null {
  const source = record(value)
  if (source === null || !exact(source, ['labelId', 'entries', 'windowFull']) ||
    source.labelId !== expectedLabelId || !Array.isArray(source.entries) || source.entries.length > 100 ||
    typeof source.windowFull !== 'boolean') return null
  const entries = source.entries.map(movement)
  if (entries.some((entry) => entry === null)) return null
  const decoded = entries as InventoryLabelMovement[]
  if (new Set(decoded.map((entry) => entry.movementId)).size !== decoded.length ||
    decoded.some((entry, index) => index > 0 && Date.parse(decoded[index - 1].occurredAtUtc) < Date.parse(entry.occurredAtUtc))) return null
  return { ...(source as unknown as InventoryLabelMovementTimeline), entries: decoded }
}

export function combineInventoryLabelDetail(
  labelVersion: string,
  identity: InventoryLabelIdentity,
  balances: InventoryLabelBalances,
  genealogy: InventoryLabelGenealogy,
  movementTimeline: InventoryLabelMovementTimeline,
  expectedCompanyId: string,
  expectedLabelId: string,
): InventoryLabelDetailWithMovementTimeline | null {
  if (!version(labelVersion) ||
    identity.companyId !== expectedCompanyId || identity.labelId !== expectedLabelId ||
    balances.labelId !== expectedLabelId || genealogy.labelId !== expectedLabelId ||
    movementTimeline.labelId !== expectedLabelId ||
    genealogy.labelCode !== identity.code || genealogy.edges.some(edge => edge.baseQuantity !== undefined) ||
    balances.positions.some((item) => item.productId !== identity.productId) ||
    movementTimeline.entries.some((entry) => entry.lines.some((line) => line.productId !== identity.productId))) return null
  return { labelVersion, identity, balances, genealogy, movementTimeline }
}

export function decodeInventoryLabelDetail(
  value: unknown,
  expectedCompanyId: string,
  expectedLabelId: string,
): InventoryLabelDetailWithMovementTimeline | null {
  const source = record(value)
  if (source === null || !exact(source, ['labelVersion', 'identity', 'balances', 'genealogy', 'movementTimeline']) ||
    typeof source.labelVersion !== 'string') return null
  const identity = decodeInventoryLabelIdentity(source.identity)
  const balances = decodeInventoryLabelBalances(source.balances)
  const genealogy = identity === null
    ? null
    : decodeInventoryLabelGenealogy(source.genealogy, expectedLabelId, identity.code)
  const movementTimeline = decodeInventoryLabelMovementTimeline(source.movementTimeline, expectedLabelId)
  return identity === null || balances === null || genealogy === null || movementTimeline === null
    ? null
    : combineInventoryLabelDetail(
      source.labelVersion,
      identity,
      balances,
      genealogy,
      movementTimeline,
      expectedCompanyId,
      expectedLabelId,
    )
}
