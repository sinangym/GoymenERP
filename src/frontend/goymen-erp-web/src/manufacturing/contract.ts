import { decodePaintSelection, type PlanPaintSelection } from './paintSelectionContract'
/**
 * Wire contract of `GET /api/v1/manufacturing/orders/{orderId}` (`OrderViewV1`, MFG-API #313)
 * and of the fact commands' request bodies.
 *
 * Kilograms travel as lossless invariant TEXT (Ö2): a JSON number would lose digits in a
 * browser. They are decoded as text, displayed as text and sent as text; this layer never
 * turns one into a number, rounds it or pads it.
 *
 * Decoding fails CLOSED: a body that does not match the contract is `null`, and the screen
 * says the answer could not be read. A partially trusted order would put one roll's
 * figures beside another's.
 */

import { decodePlanPreview, type PlanPreview } from './planPreviewContract'

/** The five output classes of DEC-PRDCT-006, by their server names. */
export const OUTPUT_CLASSES = [
  'GoodProduct',
  'SecondQuality',
  'UsableRemnant',
  'Scrap',
  'ProcessLoss',
] as const

export type OutputClass = (typeof OUTPUT_CLASSES)[number]

/** Output classes that create a real Inventory label/movement. ProcessLoss is explicitly non-stock. */
export const INVENTORY_OUTPUT_CLASSES = [
  'GoodProduct',
  'SecondQuality',
  'UsableRemnant',
  'Scrap',
] as const satisfies readonly OutputClass[]

export type InventoryOutputClass = (typeof INVENTORY_OUTPUT_CLASSES)[number]

/**
 * URT-S16 (URT-D43, BS-5, BS-14): the label classifications the operator may choose for a usable remnant. The label
 * keeps this classification and carries the separate UsableRemnant production status; the server holds the fixed
 * output class mapping and refuses anything else. Every other output class sends no choice.
 */
export const REMNANT_CLASSIFICATIONS = ['Standard', 'SecondQuality'] as const

export type RemnantClassification = (typeof REMNANT_CLASSIFICATIONS)[number]

/** BS-14: the screen preselects SecondQuality, the same default the server applies when no choice is sent. */
export const DEFAULT_REMNANT_CLASSIFICATION: RemnantClassification = 'SecondQuality'

/** The stock account an output of ours goes to: semi-finished (151) or finished (152). */
export const OUTPUT_ACCOUNT_CLASSES = ['SemiFinished', 'FinishedProduced'] as const
export type OutputAccountClass = (typeof OUTPUT_ACCOUNT_CLASSES)[number]

/** URT-D43 (2): a new production output starts as a good product. */
export const DEFAULT_OUTPUT_CLASS: InventoryOutputClass = 'GoodProduct'

export interface ManufacturingOutputProductCandidate {
  readonly productId: string
  readonly productVersion: string
  readonly code: string
  readonly name: string
  readonly stockUnitCode: string
  /** URT-D112 (AK-7b): what the output declaration will ask of this product's piece count. */
  readonly pieceCounting: OutputPieceCounting
}

/**
 * URT-D112 (AK-7b): the closed set of `ManufacturingOutputProductCandidateV1.pieceCounting`.
 * `Counted` — declared with a piece count + weighed kg; `NotCounted` — kg only, a piece count is refused;
 * `SourceMissing` — the card names the piece unit but has no theoretical kg/piece source: declared like `Counted`, no deviation;
 * `Unavailable` — could not be read, the server decides.
 */
export const OUTPUT_PIECE_COUNTINGS = ['Counted', 'NotCounted', 'SourceMissing', 'Unavailable'] as const
export type OutputPieceCounting = (typeof OUTPUT_PIECE_COUNTINGS)[number]

/** Whether an output of the product is declared with a piece count. */
export function countsPieces(counting: OutputPieceCounting | undefined): boolean {
  return counting === 'Counted' || counting === 'SourceMissing'
}

export interface ManufacturingOutputProductCandidates {
  readonly items: readonly ManufacturingOutputProductCandidate[]
  readonly searchWindowFull: boolean
}

export interface ManufacturingOutputLocationCandidate {
  readonly locationId: string
  readonly locationCode: string
  readonly locationName: string
  readonly siteId: string
  readonly siteCode: string
  readonly siteName: string
}

export interface ManufacturingOutputLocationCandidates {
  readonly items: readonly ManufacturingOutputLocationCandidate[]
  readonly searchWindowFull: boolean
}

export type OrderStatus = 'Open' | 'Closed' | 'Cancelled'

export interface RollBalance {
  readonly parentRollId: string
  readonly plannedKg: string
  readonly issuedKg: string
  readonly returnedKg: string
  readonly netIssuedKg: string
  readonly outputsKg: Readonly<Record<OutputClass, string>>
  readonly workInProgressKg: string
  /** Signed: never folded into a class, never shown as 0 when it is not. */
  readonly unexplainedKg: string
  readonly isFullyAccounted: boolean
}

/** Only in the basis the plan declared; `basis === null` means unavailable, never 0. */
export interface RemainingTarget {
  readonly basis: string | null
  readonly targetKg: string | null
  readonly achievedKg: string | null
  readonly remainingKg: string | null
}

/** Üretim U2-a: a plan may be Cancelled (kept, never deleted). */
export type PlanStatus = 'Draft' | 'Approved' | 'Cancelled'

export interface CapturedPlanTechnicalSnapshot {
  readonly productId: string
  readonly productVersion: string
  readonly family: { readonly familyId: string; readonly familyCode: string; readonly sourceRevision: string }
  readonly template: {
    readonly templateId: string
    readonly templateVersion: string
    readonly templateCode: string
    readonly sourceRevision: string
  }
  readonly thicknessMm: string
  readonly widthMm: string
  /**
   * The captured Product nominal length, kept as the server's exact decimal text. Null is a captured
   * absence (legacy or no nominal length); never derived from cut lines, a lot or the current Product card.
   */
  readonly lengthMm: string | null
  readonly unitKg: {
    readonly companyId: string
    readonly unitId: string
    readonly unitCode: string
    readonly profileId: string
    readonly profileVersion: string
  }
  readonly effectiveOn: string
}

/** One planned parent roll of a plan: the kilogram is the plan's figure, not a measured one. */
export interface PlannedInput {
  readonly parentRollId: string
  readonly plannedKg: string
  /** Null for a legacy stored plan; never filled from the current Product card by the client. */
  readonly technicalSnapshot: CapturedPlanTechnicalSnapshot | null
}

export interface SlitLineView {
  readonly bandWidthMm: string
  readonly count: number
}

/** Immutable ordered slitting content stored with a Slitting draft. Null also covers legacy omitted JSON. */
export interface SlittingSpecView {
  readonly lines: readonly SlitLineView[]
  readonly windingTargetKg: string | null
  /** Üretim U2-a: the plan-entered net usable width (server millimetre text); null when not entered or legacy JSON. */
  readonly netUsableWidthMm: string | null
}

/**
 * One stored coil-to-sheet cut line (`CutToLengthLineViewV1`). The line id, the explicit signed sequence and the
 * array position are the client's content: kept as read, never renumbered or re-sorted here.
 */
export interface CutToLengthLineView {
  readonly lineId: string
  readonly sequence: number
  /** The server's canonical millimetre text: positive, at most three decimals. */
  readonly lengthMm: string
  readonly count: number
}

/** Ordered cut lines a CutToLength plan carries (`CutToLengthSpecViewV1`). Null also covers legacy omitted JSON. */
export interface CutToLengthSpecView {
  readonly lines: readonly CutToLengthLineView[]
}

/** One captured parameter value (`PlanParameterValueViewV1`): a canonical decimal number or a choice, never both. */
export interface PlanParameterValueView {
  readonly key: string
  readonly unit: string
  readonly number: string | null
  readonly choice: string | null
  /** Üretim U2-a: `Plan` for a value entered on the plan (the line speed, URT-D9); null for the profile's own value. */
  readonly source: 'Plan' | null
}

/** Üretim U2-a: one recorded rejection of a Draft plan (`PlanRejectionViewV1`). */
export interface PlanRejectionView {
  readonly number: number
  readonly reason: string
  readonly rejectedByUserId: string
  readonly rejectedAtUtc: string
  readonly planVersion: number
}

/**
 * Üretim U2-b1 (API-12): the values a Tube / Profile, Paint or Cold Rolling plan entered itself. Measures are lossless
 * positive decimal text; counts are whole numbers from 1. The paint is free text until Product carries paint products.
 */
export interface PlanProcessSpecView {
  readonly packageCount: number | null
  readonly piecesPerPackage: number | null
  readonly pieceLengthMm: string | null
  readonly unitKg: string | null
  readonly perimeterMm: string | null
  readonly targetThicknessMm: string | null
  readonly paintDescription: string | null
  readonly paintColorCode: string | null
  readonly paintSelection?: PlanPaintSelection
}

/** Üretim U2-a: the cancellation of a plan (`PlanCancellationViewV1`). */
export interface PlanCancellationView {
  readonly reason: string
  readonly cancelledByUserId: string
  readonly cancelledAtUtc: string
}

/**
 * The Settings parameter profile captured at plan approval (`PlanParameterSnapshotViewV1`, Üretim U1-b). `Catalog` is the
 * reviewed version 0; `Settings` a published version. The screen shows it; it never recomputes anything from it.
 */
export interface PlanParameterSnapshotView {
  readonly profileId: string
  readonly profileVersion: string
  readonly source: 'Catalog' | 'Settings'
  readonly workCenterId: string | null
  readonly effectiveFrom: string
  readonly effectiveThrough: string | null
  readonly selectedForDate: string
  readonly values: readonly PlanParameterValueView[]
}

/**
 * Wire contract of `GET /api/v1/manufacturing/plans/{planId}` (`PlanViewV1`).
 *
 * The same shape the create and approve answers return — by construction on the server, not by
 * two projections kept in step — so a reopened plan and a just-created one decode identically.
 */
export interface PlanReapprovalView {
  readonly number: number
  readonly reapprovedByUserId: string
  readonly reapprovedAtUtc: string
  readonly planVersion: number
}

export interface ProductionPlanView {
  readonly requiresReapproval?: boolean
  readonly reapprovals?: readonly PlanReapprovalView[]
  readonly planId: string
  readonly companyId: string
  readonly workCenterId: string
  readonly process: string
  readonly status: PlanStatus
  /** The version an approval must name as `expectedVersion`. */
  readonly version: number
  readonly inputs: readonly PlannedInput[]
  readonly target: { readonly basis: string; readonly kg: string } | null
  readonly approvedByUserId: string | null
  readonly approvedAtUtc: string | null
  /** Null only when replaying a historical command JSON that predates the additive projection. */
  readonly calculation: PlanPreview | null
  /** Null for plans without a slitting spec and for legacy command JSON that omitted the additive field. */
  readonly slittingSpec: SlittingSpecView | null
  /** M01.2: null for plans without cut lines and for legacy JSON that omitted the additive member. */
  readonly cutToLengthSpec: CutToLengthSpecView | null
  /** U1-b: the profile captured at approval; null for a draft, a pre-U1-b plan or legacy JSON without the member. */
  readonly parameterSnapshot: PlanParameterSnapshotView | null
  /** U2-a: the plan-entered line speed (Slitting, Tube / Profile); null when none or legacy JSON. */
  readonly lineSpeedMetresPerMinute: string | null
  /** U2-a (URT-D1): the one order this plan opened; null when none or legacy JSON. */
  readonly orderId: string | null
  /** U2-a: every recorded rejection, oldest first; empty for legacy JSON. */
  readonly rejections: readonly PlanRejectionView[]
  /** U2-a: the cancellation of a Cancelled plan; null otherwise. */
  readonly cancellation: PlanCancellationView | null
  /** U2-b1: the plan-entered process values; null when none or legacy JSON. */
  readonly processSpec: PlanProcessSpecView | null
  /**
   * U2-d (URT-D2): the actor id of who prepared the current version (its last reviser, else who saved it); that user
   * cannot approve or reject it. Null for a plan stored before U2-d and never revised, and for legacy JSON. An id only,
   * never a name.
   */
  readonly preparedBy: string | null
  /** U2-b / API-16 (SAT-D219): the approved sales order line the plan supplies; null when none or legacy JSON. */
  readonly salesOrderLink: PlanSalesOrderLinkView | null
  /** U2-b: how many times the link was set or removed; the next link request sends it back. 0 for legacy JSON. */
  readonly salesOrderLinkRevision: number
  /**
   * F-010a (URT-D29): the termin a user entered by hand, a calendar day (`yyyy-MM-dd`, no time); never computed. Null
   * when none or legacy JSON.
   */
  readonly requestedDueDate: string | null
  /** F-010a: how many times the termin was set, changed or removed; the next termin request sends it back. 0 for legacy JSON. */
  readonly dueDateRevision: number
  /** URT-D124: the special case of the process the bands make; omitted by the server when there is none. */
  readonly operation?: ManufacturingOperation | null
}

/** U2-b: the sales order line as Sales answered for it when the link was made, and who linked it, when (an id only). */
export interface PlanSalesOrderLinkView {
  readonly salesOrderId: string
  readonly salesOrderLineId: string
  readonly customerPartyId: string
  readonly customerAccountId: string
  readonly productId: string
  readonly lineRevision: number
  readonly linkedBy: string
  readonly linkedAtUtc: string
}

export interface ManufacturingOutputLineReference {
  readonly kind: 'SlitLine' | 'CutLine' | 'ClassLine'
  readonly slitLineSequence: number | null
  readonly cutLineId: string | null
}

export function outputLineKey(line: ManufacturingOutputLineReference): string {
  return `${line.kind}:${line.slitLineSequence ?? line.cutLineId ?? ''}`
}

function decodeOutputLine(value: unknown): ManufacturingOutputLineReference | null {
  if (!isObject(value) || !hasExactKeys(value, ['kind', 'slitLineSequence', 'cutLineId'])) return null
  if (value.kind === 'ClassLine' && value.slitLineSequence === null && value.cutLineId === null)
    return { kind: 'ClassLine', slitLineSequence: null, cutLineId: null }
  if (value.kind === 'SlitLine' && typeof value.slitLineSequence === 'number'
    && Number.isSafeInteger(value.slitLineSequence) && value.slitLineSequence > 0 && value.cutLineId === null)
    return { kind: 'SlitLine', slitLineSequence: value.slitLineSequence, cutLineId: null }
  if (value.kind === 'CutLine' && value.slitLineSequence === null && nonNilGuid(value.cutLineId) !== null)
    return { kind: 'CutLine', slitLineSequence: null, cutLineId: value.cutLineId as string }
  return null
}

export interface OrderReopeningHistory {
  readonly closedOrderVersion: number; readonly closedByUserId: string; readonly closedAtUtc: string
  readonly reopenedOrderVersion: number; readonly reopenedByUserId: string; readonly reopenedAtUtc: string; readonly reason: string
}
export interface ProductionOrderView {
  readonly orderId: string
  readonly companyId: string
  readonly planId: string
  readonly workCenterId: string
  readonly process: string
  readonly status: OrderStatus
  /** The version the next fact must name as `expectedVersion`. */
  readonly version: number
  readonly target: { readonly basis: string; readonly kg: string } | null
  readonly remainingTarget: RemainingTarget
  readonly rolls: readonly RollBalance[]
  /** `NotCalculated` in this slice: a status, never an amount. */
  readonly costStatus: 'NotCalculated'
  readonly closedByUserId: string | null
  readonly closedAtUtc: string | null
  /**
   * URT-D66 (3): the order's own termin, a calendar day (`yyyy-MM-dd`). Copied from the plan when the order opened and
   * changed on the order alone afterwards. Null for an order opened before the copy existed, or legacy JSON.
   */
  readonly dueDate: string | null
  /** URT-D66 (3): how many times the order's termin was changed; the next termin request sends it back. 0 for legacy JSON. */
  readonly dueDateRevision: number
  /** URT-D66 (4): the plan's termin as read with the order. Null when the plan has none, or legacy JSON. */
  readonly planDueDate: string | null
  /** URT-D66 (4): the server's "emir termini plandan farklı" flag; never computed here. False for legacy JSON. */
  readonly dueDateDiffersFromPlan: boolean
  readonly outputLines?: readonly ManufacturingOutputLineReference[]
  readonly cancellationReason?: string | null
  readonly cancelledByUserId?: string | null
  readonly cancelledAtUtc?: string | null
  readonly reopenings?: readonly OrderReopeningHistory[]
  /**
   * AK-7 (URT-D112): the counted outputs with their real/theoretical kg per piece deviation, in declaration order. The
   * server omits the member for an order without a counted output (legacy JSON too): decoded as an empty list.
   */
  readonly outputPieces: readonly OutputPieceView[]
  /** URT-D124: the special case of the process the plan's bands make; the server omits it when there is none. */
  readonly operation?: ManufacturingOperation | null
  /** URT-D124: the widths of the slit rolls; omitted by the server when there is nothing to tell. */
  readonly outputWidths?: readonly OutputWidthView[]
}

/** URT-D124: the closed set of `ManufacturingOperationNamesV1`. */
export type ManufacturingOperation = 'EdgeTrim'

/** URT-D124: `OutputWidthViewV1`. A null planned or parent width is unknown, a null measured one was not measured. */
export interface OutputWidthView {
  readonly outputId: string
  readonly parentRollId: string
  readonly outputClass: InventoryOutputClass
  readonly netKg: string
  readonly parentWidthMm: string | null
  readonly plannedWidthMm: string | null
  readonly measuredWidthMm: string | null
  readonly differenceMm: string | null
}

/**
 * AK-7 (URT-D112): one counted output of the order read (`OutputPieceViewV1`). Every figure is the server's
 * `Text(decimal)`; the deviation figures are null when no net piece is left. `deviationThresholdApplied` is always false
 * (URT-D51 (5) open) and the screen shows no threshold.
 */
export interface OutputPieceView {
  readonly outputId: string
  readonly parentRollId: string
  readonly outputClass: InventoryOutputClass
  readonly declaredPieceCount: number
  readonly netPieceCount: number
  readonly netKg: string
  /** Null when the card gave no kg per piece at declaration: the deviation is then not calculable. */
  readonly theoreticalKgPerPiece: string | null
  readonly realKgPerPiece: string | null
  readonly deviationKgPerPiece: string | null
  readonly deviationPercent: string | null
  readonly formulaVersion: string
  readonly deviationThresholdApplied: false
}

const GUID = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
/** The server's own `Text(decimal)`: invariant, no grouping, no exponent. */
const KG_OUT = /^(0|[1-9][0-9]*)(\.[0-9]*[1-9])?$/
const MM_OUT = /^(0|[1-9][0-9]*)(\.[0-9]{0,2}[1-9])?$/
const INT32_MAX = 2_147_483_647
const INT32_MIN = -2_147_483_648
const SIGNED_KG_OUT = /^-?(0|[1-9][0-9]*)(\.[0-9]*[1-9])?$/
/**
 * The command's input grammar, the same as the server's (`KilogramText`): plain,
 * non-negative, dot decimal. The SCALE is not decided here — the company's kilogram
 * profile is the server's question, and more decimals than it allows are refused
 * there (`manufacturing_mass_scale_exceeded`), never rounded here.
 */
const KG_IN = /^(0|[1-9][0-9]{0,17})(\.[0-9]{1,20})?$/

export function isKilogramText(value: string): boolean {
  return KG_IN.test(value)
}

type Json = Record<string, unknown>

function isObject(value: unknown): value is Json {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Json, keys: readonly string[]): boolean {
  const actual = Object.keys(value).sort()
  const expected = [...keys].sort()
  return actual.length === expected.length && actual.every((key, index) => key === expected[index])
}

function requiredText(value: unknown): value is string {
  return typeof value === 'string' && value.length > 0 && value === value.trim()
}

function boundedSnapshotText(value: unknown, maximumLength: number): value is string {
  return requiredText(value) && value.length <= maximumLength && !/[\u0000-\u001f\u007f-\u009f]/.test(value)
}

function snapshotMeasure(value: unknown): string | null {
  const decoded = kg(value)
  if (decoded === null || decoded === '0') return null
  const separator = decoded.indexOf('.')
  return separator < 0 || decoded.length - separator - 1 <= 3 ? decoded : null
}

/** A real calendar day `yyyy-MM-dd` (no time, not the default 0001-01-01). */
export function calendarDate(value: unknown): value is string {
  if (typeof value !== 'string') return false
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value)
  if (match === null) return false
  const year = Number(match[1])
  const month = Number(match[2])
  const day = Number(match[3])
  if (year < 1 || month < 1 || month > 12 || day < 1 || (year === 1 && month === 1 && day === 1)) return false
  const leap = year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0)
  const days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]
  return day <= days[month - 1]
}

function exactDecimalSum(values: readonly string[]): string {
  const parts = values.map((value) => {
    const [integer, fraction = ''] = value.split('.')
    return { integer, fraction }
  })
  const scale = parts.reduce((maximum, part) => Math.max(maximum, part.fraction.length), 0)
  const factor = 10n ** BigInt(scale)
  const total = parts.reduce((sum, part) =>
    sum + BigInt(part.integer) * factor
      + BigInt((part.fraction + '0'.repeat(scale)).slice(0, scale) || '0'), 0n)
  if (scale === 0) return total.toString()
  const raw = total.toString().padStart(scale + 1, '0')
  const fraction = raw.slice(-scale).replace(/0+$/, '')
  return fraction.length === 0 ? raw.slice(0, -scale) : `${raw.slice(0, -scale)}.${fraction}`
}

function guid(value: unknown): string | null {
  return typeof value === 'string' && GUID.test(value) ? value : null
}

function nonNilGuid(value: unknown): string | null {
  const decoded = guid(value)
  return decoded === null || decoded.toLowerCase() === NIL_GUID ? null : decoded
}

function nullableGuid(value: unknown): string | null | undefined {
  if (value === null) return null
  return guid(value) ?? undefined
}

function kg(value: unknown, signed = false): string | null {
  return typeof value === 'string' && (signed ? SIGNED_KG_OUT : KG_OUT).test(value) ? value : null
}

function nullableKg(value: unknown): string | null | undefined {
  if (value === null) return null
  return kg(value) ?? undefined
}

export function decodeManufacturingOutputProductCandidates(
  value: unknown,
): ManufacturingOutputProductCandidates | null {
  if (!isObject(value) || !hasExactKeys(value, ['items', 'searchWindowFull'])
    || !Array.isArray(value.items) || typeof value.searchWindowFull !== 'boolean') return null
  const items: ManufacturingOutputProductCandidate[] = []
  const ids = new Set<string>()
  for (const raw of value.items) {
    if (!isObject(raw)
      || !hasExactKeys(raw, ['productId', 'productVersion', 'code', 'name', 'stockUnitCode', 'pieceCounting'])
      // A value outside the closed set (another string, null, a missing member) fails the whole list closed.
      || !(OUTPUT_PIECE_COUNTINGS as readonly unknown[]).includes(raw.pieceCounting)) {
      return null
    }
    const productId = nonNilGuid(raw.productId)
    if (productId === null || ids.has(productId) || !requiredText(raw.productVersion)
      || !/^[1-9][0-9]*$/.test(raw.productVersion) || !requiredText(raw.code)
      || !requiredText(raw.name) || !requiredText(raw.stockUnitCode)) return null
    ids.add(productId)
    items.push({
      productId,
      productVersion: raw.productVersion,
      code: raw.code,
      name: raw.name,
      stockUnitCode: raw.stockUnitCode,
      pieceCounting: raw.pieceCounting as OutputPieceCounting,
    })
  }
  return { items, searchWindowFull: value.searchWindowFull }
}

export function decodeManufacturingOutputLocationCandidates(
  value: unknown,
): ManufacturingOutputLocationCandidates | null {
  if (!isObject(value) || !hasExactKeys(value, ['items', 'searchWindowFull'])
    || !Array.isArray(value.items) || typeof value.searchWindowFull !== 'boolean') return null
  const items: ManufacturingOutputLocationCandidate[] = []
  const ids = new Set<string>()
  for (const raw of value.items) {
    if (!isObject(raw) || !hasExactKeys(raw, [
      'locationId', 'locationCode', 'locationName', 'siteId', 'siteCode', 'siteName',
    ])) return null
    const locationId = nonNilGuid(raw.locationId)
    const siteId = nonNilGuid(raw.siteId)
    if (locationId === null || siteId === null || ids.has(locationId)
      || !requiredText(raw.locationCode) || !requiredText(raw.locationName)
      || !requiredText(raw.siteCode) || !requiredText(raw.siteName)) return null
    ids.add(locationId)
    items.push({
      locationId,
      locationCode: raw.locationCode,
      locationName: raw.locationName,
      siteId,
      siteCode: raw.siteCode,
      siteName: raw.siteName,
    })
  }
  return { items, searchWindowFull: value.searchWindowFull }
}

function decodeOutputs(value: unknown): Record<OutputClass, string> | null {
  if (!isObject(value)) return null
  const keys = Object.keys(value)
  if (keys.length !== OUTPUT_CLASSES.length) return null
  const outputs = {} as Record<OutputClass, string>
  for (const outputClass of OUTPUT_CLASSES) {
    const mass = kg(value[outputClass])
    if (mass === null) return null
    outputs[outputClass] = mass
  }
  return outputs
}

function decodeRoll(value: unknown): RollBalance | null {
  if (!isObject(value)) return null
  const parentRollId = guid(value.parentRollId)
  const plannedKg = kg(value.plannedKg)
  const issuedKg = kg(value.issuedKg)
  const returnedKg = kg(value.returnedKg)
  const netIssuedKg = kg(value.netIssuedKg)
  const outputsKg = decodeOutputs(value.outputsKg)
  const workInProgressKg = kg(value.workInProgressKg)
  const unexplainedKg = kg(value.unexplainedKg, true)
  if (
    parentRollId === null ||
    plannedKg === null ||
    issuedKg === null ||
    returnedKg === null ||
    netIssuedKg === null ||
    outputsKg === null ||
    workInProgressKg === null ||
    unexplainedKg === null ||
    typeof value.isFullyAccounted !== 'boolean'
  ) {
    return null
  }
  return {
    parentRollId,
    plannedKg,
    issuedKg,
    returnedKg,
    netIssuedKg,
    outputsKg,
    workInProgressKg,
    unexplainedKg,
    isFullyAccounted: value.isFullyAccounted,
  }
}

function decodeRemaining(value: unknown): RemainingTarget | null {
  if (!isObject(value)) return null
  const basis = value.basis
  const targetKg = nullableKg(value.targetKg)
  const achievedKg = nullableKg(value.achievedKg)
  // Remaining may be negative once the target is exceeded; it is the server's figure.
  const remainingKg =
    value.remainingKg === null ? null : (kg(value.remainingKg, true) ?? undefined)
  if (targetKg === undefined || achievedKg === undefined || remainingKg === undefined) return null
  if (basis === null) {
    // Unavailable is all-null: a half-filled answer is not a contract shape.
    return targetKg === null && achievedKg === null && remainingKg === null
      ? { basis: null, targetKg: null, achievedKg: null, remainingKg: null }
      : null
  }
  if (typeof basis !== 'string' || targetKg === null || achievedKg === null || remainingKg === null) {
    return null
  }
  return { basis, targetKg, achievedKg, remainingKg }
}

function decodeTarget(value: unknown): ProductionOrderView['target'] | undefined {
  if (value === null) return null
  if (!isObject(value) || typeof value.basis !== 'string') return undefined
  const mass = kg(value.kg)
  return mass === null ? undefined : { basis: value.basis, kg: mass }
}

function decodeSlittingSpec(value: unknown): SlittingSpecView | null | undefined {
  // The field is additive: an older stored command answer legitimately omits it.
  if (value === undefined || value === null) return null
  if (!isObject(value) || !Array.isArray(value.lines) || value.lines.length === 0) return undefined
  const windingTargetKg = value.windingTargetKg === null
    ? null
    : typeof value.windingTargetKg === 'string' && KG_OUT.test(value.windingTargetKg) && value.windingTargetKg !== '0'
      ? value.windingTargetKg
      : undefined
  if (windingTargetKg === undefined) return undefined
  // U2-a: the additive net usable width; an older answer omits it.
  const netUsableWidthMm = value.netUsableWidthMm === undefined || value.netUsableWidthMm === null
    ? null
    : typeof value.netUsableWidthMm === 'string' && MM_OUT.test(value.netUsableWidthMm) && value.netUsableWidthMm !== '0'
      ? value.netUsableWidthMm
      : undefined
  if (netUsableWidthMm === undefined) return undefined
  const lines: SlitLineView[] = []
  for (const raw of value.lines) {
    if (!isObject(raw)
      || typeof raw.bandWidthMm !== 'string'
      || !MM_OUT.test(raw.bandWidthMm)
      || raw.bandWidthMm === '0'
      || typeof raw.count !== 'number'
      || !Number.isSafeInteger(raw.count)
      || raw.count <= 0
      || raw.count > INT32_MAX) return undefined
    lines.push({ bandWidthMm: raw.bandWidthMm, count: raw.count })
  }
  return { lines, windingTargetKg, netUsableWidthMm }
}

function int32(value: unknown): value is number {
  return typeof value === 'number' && Number.isInteger(value) && value >= INT32_MIN && value <= INT32_MAX
}

const CUT_SPEC_KEYS = ['lines'] as const
const CUT_LINE_KEYS = ['lineId', 'sequence', 'lengthMm', 'count'] as const

/**
 * Strict `CutToLengthSpecViewV1` decoding, shared by the plan read and its history. `null` is the contract's absence
 * (an omitted legacy member or the current explicit null); `undefined` is not this contract and fails the whole read.
 * The server's own rules (CutToLengthSpec/CutToLengthLine) bound what is trusted: at least one line, a non-nil id
 * unique in the plan, any int32 sequence, a positive canonical length with at most three decimals, a positive int32
 * count — and no member the contract does not declare.
 */
export function decodeCutToLengthSpec(value: unknown): CutToLengthSpecView | null | undefined {
  if (value === undefined || value === null) return null
  if (!isObject(value) || !hasExactKeys(value, CUT_SPEC_KEYS)
    || !Array.isArray(value.lines) || value.lines.length === 0) return undefined
  const lines: CutToLengthLineView[] = []
  const ids = new Set<string>()
  for (const raw of value.lines) {
    if (!isObject(raw) || !hasExactKeys(raw, CUT_LINE_KEYS)) return undefined
    const lineId = nonNilGuid(raw.lineId)
    if (lineId === null || ids.has(lineId.toLowerCase())
      || !int32(raw.sequence)
      || typeof raw.lengthMm !== 'string' || !MM_OUT.test(raw.lengthMm) || raw.lengthMm === '0'
      || !int32(raw.count) || raw.count <= 0) return undefined
    ids.add(lineId.toLowerCase())
    lines.push({ lineId, sequence: raw.sequence, lengthMm: raw.lengthMm, count: raw.count })
  }
  return { lines }
}

const PARAMETER_SNAPSHOT_KEYS = [
  'profileId', 'profileVersion', 'source', 'workCenterId', 'effectiveFrom', 'effectiveThrough', 'selectedForDate', 'values',
] as const
const LEGACY_PARAMETER_VALUE_KEYS = ['key', 'unit', 'number', 'choice'] as const
/** Üretim U2-a: the current wire also emits the value's source (`Plan` or null). */
const PARAMETER_VALUE_KEYS = [...LEGACY_PARAMETER_VALUE_KEYS, 'source'] as const
const PARAMETER_KEY = /^[A-Za-z0-9]{1,64}$/
const CANONICAL_DECIMAL = /^-?(0|[1-9]\d*)(\.\d*[1-9])?$/
const PROFILE_VERSION = /^(0|[1-9]\d{0,31})$/

/**
 * Strict `PlanParameterSnapshotViewV1` decoding. `null` is the contract's absence (omitted legacy member or explicit null);
 * `undefined` is not this contract and fails the whole plan read. The server's rules bound what is trusted: catalog is
 * version 0 and a Settings version is positive, the window covers the selected date, at least one value, each key once,
 * each value either a canonical number or a choice.
 */
export function decodeParameterSnapshot(value: unknown): PlanParameterSnapshotView | null | undefined {
  if (value === undefined || value === null) return null
  if (!isObject(value) || !hasExactKeys(value, PARAMETER_SNAPSHOT_KEYS)) return undefined
  const profileId = nonNilGuid(value.profileId)
  const workCenterId = value.workCenterId === null ? null : nonNilGuid(value.workCenterId) ?? undefined
  if (profileId === null || workCenterId === undefined
    || typeof value.profileVersion !== 'string' || !PROFILE_VERSION.test(value.profileVersion)
    || (value.source !== 'Catalog' && value.source !== 'Settings')
    || (value.source === 'Catalog') !== (value.profileVersion === '0')
    || !calendarDate(value.effectiveFrom) || !calendarDate(value.selectedForDate)
    || (value.effectiveThrough !== null && !calendarDate(value.effectiveThrough))
    || value.selectedForDate < value.effectiveFrom
    || (value.effectiveThrough !== null && (value.effectiveThrough < value.effectiveFrom
      || value.selectedForDate > value.effectiveThrough))
    || !Array.isArray(value.values) || value.values.length === 0) return undefined
  const values: PlanParameterValueView[] = []
  const keys = new Set<string>()
  for (const raw of value.values) {
    if (!isObject(raw)
      || (!hasExactKeys(raw, PARAMETER_VALUE_KEYS) && !hasExactKeys(raw, LEGACY_PARAMETER_VALUE_KEYS))
      || (raw.source !== undefined && raw.source !== null && raw.source !== 'Plan')
      || typeof raw.key !== 'string' || !PARAMETER_KEY.test(raw.key) || keys.has(raw.key)
      || typeof raw.unit !== 'string' || raw.unit.length === 0 || raw.unit.length > 16) return undefined
    const isNumber = typeof raw.number === 'string' && CANONICAL_DECIMAL.test(raw.number) && raw.choice === null
    const isChoice = raw.number === null && typeof raw.choice === 'string' && raw.choice.length > 0
      && raw.choice.length <= 32
    if (!isNumber && !isChoice) return undefined
    // A plan-entered value is a number.
    if (raw.source === 'Plan' && !isNumber) return undefined
    keys.add(raw.key)
    values.push({
      key: raw.key,
      unit: raw.unit,
      number: isNumber ? raw.number as string : null,
      choice: isChoice ? raw.choice as string : null,
      source: raw.source === 'Plan' ? 'Plan' : null,
    })
  }
  return {
    profileId,
    profileVersion: value.profileVersion as string,
    source: value.source as 'Catalog' | 'Settings',
    workCenterId,
    effectiveFrom: value.effectiveFrom as string,
    effectiveThrough: value.effectiveThrough as string | null,
    selectedForDate: value.selectedForDate as string,
    values,
  }
}

/** A positive safe integer: the version is compared and sent back, never computed. */
function version(value: unknown): number | null {
  return typeof value === 'number' && Number.isSafeInteger(value) && value > 0 ? value : null
}

/** `undefined` = not a contract value; `null` = the contract's own absent value. */
function nullableInstant(value: unknown): string | null | undefined {
  if (value === null) return null
  return typeof value === 'string' && !Number.isNaN(Date.parse(value)) ? value : undefined
}

function decodePlannedInput(value: unknown): PlannedInput | null {
  if (!isObject(value)) return null
  const parentRollId = guid(value.parentRollId)
  const plannedKg = kg(value.plannedKg)
  const technicalSnapshot = value.technicalSnapshot === undefined || value.technicalSnapshot === null
    ? null
    : decodeTechnicalSnapshot(value.technicalSnapshot)
  return parentRollId === null || plannedKg === null || technicalSnapshot === undefined
    ? null
    : { parentRollId, plannedKg, technicalSnapshot }
}

export function decodeTechnicalSnapshot(value: unknown): CapturedPlanTechnicalSnapshot | undefined {
  if (!isObject(value) || !hasExactKeys(value, [
    'productId', 'productVersion', 'family', 'template', 'thicknessMm', 'widthMm', 'lengthMm', 'unitKg', 'effectiveOn',
  ])) return undefined
  if (!isObject(value.family) || !hasExactKeys(value.family, ['familyId', 'familyCode', 'sourceRevision'])) return undefined
  if (!isObject(value.template) || !hasExactKeys(value.template,
    ['templateId', 'templateVersion', 'templateCode', 'sourceRevision'])) return undefined
  if (!isObject(value.unitKg) || !hasExactKeys(value.unitKg,
    ['companyId', 'unitId', 'unitCode', 'profileId', 'profileVersion'])) return undefined
  const productId = nonNilGuid(value.productId)
  const familyId = nonNilGuid(value.family.familyId)
  const templateId = nonNilGuid(value.template.templateId)
  const companyId = nonNilGuid(value.unitKg.companyId)
  const unitId = nonNilGuid(value.unitKg.unitId)
  const profileId = nonNilGuid(value.unitKg.profileId)
  const thicknessMm = snapshotMeasure(value.thicknessMm)
  const widthMm = snapshotMeasure(value.widthMm)
  const lengthMm = value.lengthMm === null ? null : snapshotMeasure(value.lengthMm) ?? undefined
  if (productId === null || familyId === null || templateId === null || companyId === null
    || unitId === null || profileId === null || thicknessMm === null || widthMm === null || lengthMm === undefined
    || !boundedSnapshotText(value.productVersion, 128)
    || !boundedSnapshotText(value.family.familyCode, 64)
    || !boundedSnapshotText(value.family.sourceRevision, 64)
    || !boundedSnapshotText(value.template.templateVersion, 64)
    || !boundedSnapshotText(value.template.templateCode, 64)
    || !boundedSnapshotText(value.template.sourceRevision, 64)
    || !boundedSnapshotText(value.unitKg.unitCode, 64)
    || !boundedSnapshotText(value.unitKg.profileVersion, 64)
    || !calendarDate(value.effectiveOn)) return undefined
  return {
    productId,
    productVersion: value.productVersion,
    family: { familyId, familyCode: value.family.familyCode, sourceRevision: value.family.sourceRevision },
    template: {
      templateId,
      templateVersion: value.template.templateVersion,
      templateCode: value.template.templateCode,
      sourceRevision: value.template.sourceRevision,
    },
    thicknessMm,
    widthMm,
    lengthMm,
    unitKg: {
      companyId,
      unitId,
      unitCode: value.unitKg.unitCode,
      profileId,
      profileVersion: value.unitKg.profileVersion,
    },
    effectiveOn: value.effectiveOn,
  }
}

/**
 * Fails closed, like {@link decodeOrder}: a body that is not this contract is `null` and the screen
 * says the answer could not be read. A half-trusted plan would show one roll's planned kilogram
 * beside another's.
 *
 * Approval is decoded as a status-bound pair and never half-believed: Draft has neither approval
 * value and Approved has both. Any other combination is not a shape this contract has — the
 * server's own check constraint says status and the pair move together — so it is refused rather
 * than displayed as a contradictory or partial approval.
 */
export function decodePlan(body: unknown): ProductionPlanView | null {
  if (!isObject(body)) return null
  const operation = decodeOperation(body.operation)
  if (operation === undefined) return null
  const planId = guid(body.planId)
  const companyId = guid(body.companyId)
  const workCenterId = guid(body.workCenterId)
  const planVersion = version(body.version)
  const target = decodeTarget(body.target)
  const approvedByUserId = nullableGuid(body.approvedByUserId)
  const approvedAtUtc = nullableInstant(body.approvedAtUtc)
  const calculation = body.calculation === undefined || body.calculation === null
    ? null
    : decodePlanPreview(body.calculation)
  const slittingSpec = decodeSlittingSpec(body.slittingSpec)
  const cutToLengthSpec = decodeCutToLengthSpec(body.cutToLengthSpec)
  const parameterSnapshot = decodeParameterSnapshot(body.parameterSnapshot)
  const lineSpeedMetresPerMinute = body.lineSpeedMetresPerMinute === undefined || body.lineSpeedMetresPerMinute === null
    ? null
    : typeof body.lineSpeedMetresPerMinute === 'string' && CANONICAL_DECIMAL.test(body.lineSpeedMetresPerMinute)
      && !body.lineSpeedMetresPerMinute.startsWith('-') && body.lineSpeedMetresPerMinute !== '0'
      ? body.lineSpeedMetresPerMinute
      : undefined
  const orderId = body.orderId === undefined ? null : nullableGuid(body.orderId)
  const rejections = decodeRejections(body.rejections)
  const cancellation = decodeCancellation(body.cancellation)
  const processSpec = decodePlanProcessSpec(body.processSpec)
  const preparedBy = decodePreparedBy(body.preparedBy)
  const salesOrderLink = decodePlanSalesOrderLink(body.salesOrderLink)
  const salesOrderLinkRevision = body.salesOrderLinkRevision === undefined
    ? 0
    : typeof body.salesOrderLinkRevision === 'number' && Number.isSafeInteger(body.salesOrderLinkRevision)
      && body.salesOrderLinkRevision >= 0
      ? body.salesOrderLinkRevision
      : undefined
  // F-010a (URT-D29): additive members; absent on legacy JSON.
  const requestedDueDate = body.requestedDueDate === undefined || body.requestedDueDate === null
    ? null
    : calendarDate(body.requestedDueDate)
      ? body.requestedDueDate
      : undefined
  const dueDateRevision = body.dueDateRevision === undefined
    ? 0
    : typeof body.dueDateRevision === 'number' && Number.isSafeInteger(body.dueDateRevision) && body.dueDateRevision >= 0
      ? body.dueDateRevision
      : undefined
  if (
    planId === null ||
    companyId === null ||
    workCenterId === null ||
    planVersion === null ||
    target === undefined ||
    approvedByUserId === undefined ||
    approvedAtUtc === undefined ||
    slittingSpec === undefined ||
    cutToLengthSpec === undefined ||
    parameterSnapshot === undefined ||
    lineSpeedMetresPerMinute === undefined ||
    orderId === undefined ||
    rejections === undefined ||
    cancellation === undefined ||
    processSpec === undefined ||
    preparedBy === undefined ||
    salesOrderLink === undefined ||
    salesOrderLinkRevision === undefined ||
    requestedDueDate === undefined ||
    dueDateRevision === undefined ||
    (body.calculation !== undefined && body.calculation !== null && calculation === null) ||
    typeof body.process !== 'string' ||
    (body.status !== 'Draft' && body.status !== 'Approved' && body.status !== 'Cancelled') ||
    !Array.isArray(body.inputs)
  ) {
    return null
  }
  const requiresReapproval = body.requiresReapproval === undefined ? false : body.requiresReapproval
  const rawReapprovals = body.reapprovals === undefined || body.reapprovals === null ? [] : body.reapprovals
  if (typeof requiresReapproval !== 'boolean' || !Array.isArray(rawReapprovals)) return null
  const reapprovals: PlanReapprovalView[] = []
  for (const raw of rawReapprovals) {
    if (!isObject(raw) || !hasExactKeys(raw, ['number', 'reapprovedByUserId', 'reapprovedAtUtc', 'planVersion'])
      || raw.number !== reapprovals.length + 1 || nonNilGuid(raw.reapprovedByUserId) === null
      || typeof raw.reapprovedAtUtc !== 'string' || Number.isNaN(Date.parse(raw.reapprovedAtUtc))
      || version(raw.planVersion) === null || (raw.planVersion as number) > planVersion
      || (reapprovals.length > 0 && (raw.planVersion as number) <= reapprovals[reapprovals.length - 1].planVersion)) return null
    reapprovals.push(raw as unknown as PlanReapprovalView)
  }
  if (requiresReapproval && (body.status !== 'Approved' || orderId !== null)) return null
  // CK_Plans_Approval: Draft has neither value; Approved has both; a Cancelled plan keeps both or neither.
  if ((approvedByUserId === null) !== (approvedAtUtc === null)) return null
  if (body.status === 'Draft' && approvedByUserId !== null) return null
  if (body.status === 'Approved' && approvedByUserId === null) return null
  // A snapshot is captured only by the approval; an order only from an approved plan; a cancellation only when Cancelled.
  if (approvedByUserId === null && parameterSnapshot !== null) return null
  if (body.status !== 'Approved' && orderId !== null) return null
  if ((body.status === 'Cancelled') !== (cancellation !== null)) return null
  // CK_Plans_SalesOrderLinkRevision: a link exists only after at least one link change.
  if (salesOrderLink !== null && salesOrderLinkRevision === 0) return null
  // CK_Plans_DueDateRevision: a termin exists only after at least one termin change.
  if (requestedDueDate !== null && dueDateRevision === 0) return null
  const inputs: PlannedInput[] = []
  for (const raw of body.inputs) {
    const input = decodePlannedInput(raw)
    if (input === null) return null
    inputs.push(input)
  }
  if (inputs.some((input) => input.technicalSnapshot !== null
    && input.technicalSnapshot.unitKg.companyId.toLowerCase() !== companyId.toLowerCase())) return null
  if (calculation !== null) {
    if (calculation.workCenterId.toLowerCase() !== workCenterId.toLowerCase()
      || calculation.process !== body.process || calculation.plannedRollCount !== inputs.length
      || calculation.rolls.length !== inputs.length
      || calculation.plannedInputKg !== exactDecimalSum(inputs.map((input) => input.plannedKg))) return null
    if ((target === null) !== (calculation.target === null)) return null
    if (target !== null && calculation.target !== null
      && (calculation.target.basis !== target.basis || calculation.target.kg !== target.kg)) return null
    for (let index = 0; index < inputs.length; index += 1) {
      if (calculation.rolls[index].parentRollId.toLowerCase() !== inputs[index].parentRollId.toLowerCase()
        || calculation.rolls[index].plannedKg !== inputs[index].plannedKg) return null
    }
  }
  return {
    planId,
    companyId,
    workCenterId,
    process: body.process,
    operation,
    status: body.status,
    version: planVersion,
    inputs,
    target,
    approvedByUserId,
    approvedAtUtc,
    calculation,
    slittingSpec,
    cutToLengthSpec,
    parameterSnapshot,
    lineSpeedMetresPerMinute,
    orderId,
    rejections,
    cancellation,
    processSpec,
    preparedBy,
    salesOrderLink,
    salesOrderLinkRevision,
    requestedDueDate,
    dueDateRevision,
    requiresReapproval,
    reapprovals,
  }
}

const SALES_ORDER_LINK_KEYS = [
  'salesOrderId',
  'salesOrderLineId',
  'customerPartyId',
  'customerAccountId',
  'productId',
  'lineRevision',
  'linkedBy',
  'linkedAtUtc',
] as const

/**
 * U2-b / API-16: an omitted member or null is no link (legacy JSON, an unlinked plan). Otherwise exactly these eight keys:
 * non-empty ids, a non-negative line revision, the linking actor id (as the preparer) and an instant. Anything else is
 * `undefined` and refuses the plan.
 */
function decodePlanSalesOrderLink(value: unknown): PlanSalesOrderLinkView | null | undefined {
  if (value === undefined || value === null) return null
  if (!isObject(value) || !hasExactKeys(value, SALES_ORDER_LINK_KEYS)) return undefined
  const salesOrderId = guid(value.salesOrderId)
  const salesOrderLineId = guid(value.salesOrderLineId)
  const customerPartyId = guid(value.customerPartyId)
  const customerAccountId = guid(value.customerAccountId)
  const productId = guid(value.productId)
  const linkedBy = decodePreparedBy(value.linkedBy)
  const linkedAtUtc = nullableInstant(value.linkedAtUtc)
  if (salesOrderId === null || salesOrderLineId === null || customerPartyId === null || customerAccountId === null
    || productId === null || linkedBy === undefined || linkedBy === null || linkedAtUtc === undefined
    || linkedAtUtc === null || typeof value.lineRevision !== 'number' || !Number.isSafeInteger(value.lineRevision)
    || value.lineRevision < 0) return undefined
  return {
    salesOrderId,
    salesOrderLineId,
    customerPartyId,
    customerAccountId,
    productId,
    lineRevision: value.lineRevision,
    linkedBy,
    linkedAtUtc,
  }
}

/** The server actor column's length (`ProductionPlan.PreparedByMaximumLength`). */
const PREPARED_BY_MAXIMUM_LENGTH = 128

/**
 * U2-d: an omitted or null preparer is none (a plan stored before U2-d and never revised, legacy JSON); otherwise a trimmed,
 * non-empty actor
 * id without control characters, at most 128 characters. Anything else is `undefined` and refuses the plan.
 */
function decodePreparedBy(value: unknown): string | null | undefined {
  if (value === undefined || value === null) return null
  if (typeof value !== 'string' || value.length === 0 || value.length > PREPARED_BY_MAXIMUM_LENGTH
    || value.trim() !== value || /\p{Cc}/u.test(value)) return undefined
  return value
}

const PROCESS_SPEC_KEYS = [
  'packageCount',
  'piecesPerPackage',
  'pieceLengthMm',
  'unitKg',
  'perimeterMm',
  'targetThicknessMm',
  'paintDescription',
  'paintColorCode',
] as const

/**
 * Üretim U2-b1: the plan-entered process values. An omitted member or null is none (legacy JSON); any other shape, a
 * non-positive count or measure, or a spec without a single value is not this contract.
 */
export function decodePlanProcessSpec(value: unknown): PlanProcessSpecView | null | undefined {
  if (value === undefined || value === null) return null
  if (!isObject(value) || !hasExactKeys(value, Object.hasOwn(value, 'paintSelection') ? [...PROCESS_SPEC_KEYS, 'paintSelection'] : PROCESS_SPEC_KEYS)) return undefined
  const selection = Object.hasOwn(value, 'paintSelection') ? decodePaintSelection(value.paintSelection) : undefined
  if (Object.hasOwn(value, 'paintSelection') && selection === undefined) return undefined
  const count = (raw: unknown): number | null | undefined =>
    raw === null ? null : typeof raw === 'number' && Number.isSafeInteger(raw) && raw >= 1 ? raw : undefined
  const measure = (raw: unknown): string | null | undefined =>
    raw === null
      ? null
      : typeof raw === 'string' && CANONICAL_DECIMAL.test(raw) && !raw.startsWith('-') && raw !== '0' ? raw : undefined
  const text = (raw: unknown, maximum: number): string | null | undefined =>
    raw === null
      ? null
      : typeof raw === 'string' && raw.trim() === raw && raw.length > 0 && raw.length <= maximum ? raw : undefined
  const spec = {
    packageCount: count(value.packageCount),
    piecesPerPackage: count(value.piecesPerPackage),
    pieceLengthMm: measure(value.pieceLengthMm),
    unitKg: measure(value.unitKg),
    perimeterMm: measure(value.perimeterMm),
    targetThicknessMm: measure(value.targetThicknessMm),
    paintDescription: text(value.paintDescription, 128),
    paintColorCode: text(value.paintColorCode, 32),
  }
  const values = Object.values(spec)
  if (values.some((member) => member === undefined) || selection === undefined && values.every((member) => member === null)) return undefined
  return { ...spec, ...(selection === undefined ? {} : { paintSelection: selection }) } as PlanProcessSpecView
}

const REJECTION_KEYS = ['number', 'reason', 'rejectedByUserId', 'rejectedAtUtc', 'planVersion'] as const
const CANCELLATION_KEYS = ['reason', 'cancelledByUserId', 'cancelledAtUtc'] as const

/** U2-a: the recorded rejections, numbered 1..n in order; an omitted member (legacy JSON) is none. */
function decodeRejections(value: unknown): PlanRejectionView[] | undefined {
  if (value === undefined || value === null) return []
  if (!Array.isArray(value)) return undefined
  const rejections: PlanRejectionView[] = []
  for (const [index, raw] of value.entries()) {
    if (!isObject(raw) || !hasExactKeys(raw, REJECTION_KEYS)) return undefined
    const rejectedByUserId = nonNilGuid(raw.rejectedByUserId)
    const rejectedAtUtc = nullableInstant(raw.rejectedAtUtc)
    const planVersion = version(raw.planVersion)
    if (raw.number !== index + 1 || !requiredText(raw.reason) || rejectedByUserId === null
      || rejectedAtUtc === null || rejectedAtUtc === undefined || planVersion === null || planVersion < 2) return undefined
    rejections.push({ number: index + 1, reason: raw.reason, rejectedByUserId, rejectedAtUtc, planVersion })
  }
  return rejections
}

/** U2-a: the cancellation of a Cancelled plan, or null. */
function decodeCancellation(value: unknown): PlanCancellationView | null | undefined {
  if (value === undefined || value === null) return null
  if (!isObject(value) || !hasExactKeys(value, CANCELLATION_KEYS)) return undefined
  const cancelledByUserId = nonNilGuid(value.cancelledByUserId)
  const cancelledAtUtc = nullableInstant(value.cancelledAtUtc)
  if (!requiredText(value.reason) || cancelledByUserId === null || cancelledAtUtc === null
    || cancelledAtUtc === undefined) return undefined
  return { reason: value.reason, cancelledByUserId, cancelledAtUtc }
}

const OUTPUT_PIECE_KEYS = [
  'outputId', 'parentRollId', 'outputClass', 'declaredPieceCount', 'netPieceCount', 'netKg', 'theoreticalKgPerPiece',
  'realKgPerPiece', 'deviationKgPerPiece', 'deviationPercent', 'formulaVersion', 'deviationThresholdApplied',
] as const

function pieceCountOut(value: unknown, minimum: number): number | null {
  return typeof value === 'number' && Number.isInteger(value) && value >= minimum && value <= INT32_MAX ? value : null
}

/**
 * AK-7: the counted outputs, fail-closed — exact keys, a positive theoretical figure or none, a net count within the
 * declared one, the real figure exactly when a net piece is left, and the two deviation figures exactly when both exist.
 * Absent or null is none.
 */
export function decodeOutputPieces(value: unknown): OutputPieceView[] | null {
  if (value === undefined || value === null) return []
  if (!Array.isArray(value)) return null
  const result: OutputPieceView[] = []
  for (const raw of value) {
    if (!isObject(raw) || !hasExactKeys(raw, OUTPUT_PIECE_KEYS)) return null
    const outputId = nonNilGuid(raw.outputId)
    const parentRollId = nonNilGuid(raw.parentRollId)
    const declared = pieceCountOut(raw.declaredPieceCount, 1)
    const net = pieceCountOut(raw.netPieceCount, 0)
    const netKg = kg(raw.netKg)
    const theoretical = raw.theoreticalKgPerPiece === null ? null : kg(raw.theoreticalKgPerPiece)
    const real = raw.realKgPerPiece === null ? null : kg(raw.realKgPerPiece)
    const deviation = raw.deviationKgPerPiece === null ? null : kg(raw.deviationKgPerPiece, true)
    const percent = raw.deviationPercent === null ? null : kg(raw.deviationPercent, true)
    if (outputId === null || parentRollId === null || declared === null || net === null || net > declared
      || netKg === null || (raw.theoreticalKgPerPiece !== null && theoretical === null) || theoretical === '0'
      || !(INVENTORY_OUTPUT_CLASSES as readonly unknown[]).includes(raw.outputClass)
      || !requiredText(raw.formulaVersion) || raw.deviationThresholdApplied !== false
      || (raw.realKgPerPiece !== null && real === null) || (raw.deviationKgPerPiece !== null && deviation === null)
      || (raw.deviationPercent !== null && percent === null)
      || (net > 0) !== (real !== null)
      || (net > 0 && theoretical !== null) !== (deviation !== null)
      || (net > 0 && theoretical !== null) !== (percent !== null)
      || result.some((entry) => entry.outputId === outputId)) return null
    result.push({
      outputId, parentRollId, outputClass: raw.outputClass as InventoryOutputClass, declaredPieceCount: declared,
      netPieceCount: net, netKg, theoreticalKgPerPiece: theoretical, realKgPerPiece: real, deviationKgPerPiece: deviation,
      deviationPercent: percent, formulaVersion: raw.formulaVersion, deviationThresholdApplied: false,
    })
  }
  return result
}

/** Absent or null is none; a name this screen does not know is not the contract (`undefined`). */
export function decodeOperation(value: unknown): ManufacturingOperation | null | undefined {
  return value === undefined || value === null ? null : value === 'EdgeTrim' ? value : undefined
}

const OUTPUT_WIDTH_KEYS = [
  'outputId', 'parentRollId', 'outputClass', 'netKg', 'parentWidthMm', 'plannedWidthMm', 'measuredWidthMm', 'differenceMm',
] as const

/** URT-D124: fail-closed — exact keys, positive widths or none, and a difference exactly when both of its figures exist. */
export function decodeOutputWidths(value: unknown): OutputWidthView[] | null {
  if (value === undefined || value === null) return []
  if (!Array.isArray(value)) return null
  const result: OutputWidthView[] = []
  const width = (raw: unknown) => raw === null ? null : kg(raw) ?? undefined
  for (const raw of value) {
    if (!isObject(raw) || !hasExactKeys(raw, OUTPUT_WIDTH_KEYS)) return null
    const outputId = nonNilGuid(raw.outputId)
    const parentRollId = nonNilGuid(raw.parentRollId)
    const netKg = kg(raw.netKg)
    const parentWidthMm = width(raw.parentWidthMm)
    const plannedWidthMm = width(raw.plannedWidthMm)
    const measuredWidthMm = width(raw.measuredWidthMm)
    const differenceMm = raw.differenceMm === null ? null : kg(raw.differenceMm, true) ?? undefined
    if (outputId === null || parentRollId === null || netKg === null || raw.outputClass === 'Scrap'
      || !(INVENTORY_OUTPUT_CLASSES as readonly unknown[]).includes(raw.outputClass)
      || parentWidthMm === undefined || plannedWidthMm === undefined || measuredWidthMm === undefined
      || differenceMm === undefined || [parentWidthMm, plannedWidthMm, measuredWidthMm].includes('0')
      || (differenceMm !== null) !== (plannedWidthMm !== null && measuredWidthMm !== null)
      || result.some((entry) => entry.outputId === outputId)) return null
    result.push({
      outputId, parentRollId, outputClass: raw.outputClass as InventoryOutputClass, netKg, parentWidthMm, plannedWidthMm,
      measuredWidthMm, differenceMm,
    })
  }
  return result
}

export function decodeOrder(body: unknown): ProductionOrderView | null {
  if (!isObject(body)) return null
  const operation = decodeOperation(body.operation)
  const outputWidths = decodeOutputWidths(body.outputWidths)
  if (operation === undefined || outputWidths === null) return null
  const orderId = guid(body.orderId)
  const companyId = guid(body.companyId)
  const planId = guid(body.planId)
  const workCenterId = guid(body.workCenterId)
  const orderVersion = version(body.version)
  const target = decodeTarget(body.target)
  const remainingTarget = decodeRemaining(body.remainingTarget)
  const closedByUserId = nullableGuid(body.closedByUserId)
  const closedAtUtc =
    body.closedAtUtc === null
      ? null
      : typeof body.closedAtUtc === 'string' && !Number.isNaN(Date.parse(body.closedAtUtc))
        ? body.closedAtUtc
        : undefined
  // URT-D66: additive members; absent on legacy JSON.
  const dueDate = optionalCalendarDate(body.dueDate)
  const planDueDate = optionalCalendarDate(body.planDueDate)
  const dueDateRevision = body.dueDateRevision === undefined
    ? 0
    : typeof body.dueDateRevision === 'number' && Number.isSafeInteger(body.dueDateRevision) && body.dueDateRevision >= 0
      ? body.dueDateRevision
      : undefined
  const dueDateDiffersFromPlan = body.dueDateDiffersFromPlan === undefined
    ? false
    : typeof body.dueDateDiffersFromPlan === 'boolean'
      ? body.dueDateDiffersFromPlan
      : undefined
  if (
    orderId === null ||
    companyId === null ||
    planId === null ||
    workCenterId === null ||
    orderVersion === null ||
    target === undefined ||
    remainingTarget === null ||
    closedByUserId === undefined ||
    closedAtUtc === undefined ||
    dueDate === undefined ||
    planDueDate === undefined ||
    dueDateRevision === undefined ||
    dueDateDiffersFromPlan === undefined ||
    typeof body.process !== 'string' ||
    (body.status !== 'Open' && body.status !== 'Closed' && body.status !== 'Cancelled') ||
    body.costStatus !== 'NotCalculated' ||
    !Array.isArray(body.rolls)
  ) {
    return null
  }
  const outputLines = body.outputLines === undefined || body.outputLines === null ? []
    : Array.isArray(body.outputLines) ? body.outputLines.map(decodeOutputLine) : null
  if (outputLines === null || outputLines.some((line) => line === null)
    || new Set(outputLines.map((line) => outputLineKey(line!))).size !== outputLines.length) return null
  // URT-D33: cancellation is retained and cannot be mistaken for an open order.
  const cancellationReason = body.cancellationReason === undefined || body.cancellationReason === null
    ? null : boundedSnapshotText(body.cancellationReason, 256) ? body.cancellationReason : undefined
  const cancelledByUserId = body.cancelledByUserId === undefined ? null : nullableGuid(body.cancelledByUserId)
  const cancelledAtUtc = body.cancelledAtUtc === undefined ? null : nullableInstant(body.cancelledAtUtc)
  if (cancellationReason === undefined || cancelledByUserId === undefined || cancelledAtUtc === undefined) return null
  const cancellationComplete = cancellationReason !== null && cancelledByUserId !== null && cancelledAtUtc !== null
  if (body.status === 'Cancelled' ? !cancellationComplete || closedAtUtc !== null || closedByUserId !== null
    : cancellationReason !== null || cancelledByUserId !== null || cancelledAtUtc !== null) return null
  const reopenings = decodeOrderReopenings(body.reopenings, orderVersion)
  if (reopenings === null) return null
  const outputPieces = decodeOutputPieces(body.outputPieces)
  if (outputPieces === null) return null
  // CK_Orders_DueDateRevision: a termin changed on the order always has a day.
  if (dueDateRevision > 0 && dueDate === null) return null
  // The flag is the server's, but it never contradicts the two days it was computed from.
  if (dueDateDiffersFromPlan !== (dueDate !== null && dueDate !== planDueDate)) return null
  const rolls: RollBalance[] = []
  for (const raw of body.rolls) {
    const roll = decodeRoll(raw)
    if (roll === null) return null
    rolls.push(roll)
  }
  return {
    orderId,
    companyId,
    planId,
    workCenterId,
    process: body.process,
    status: body.status,
    version: orderVersion,
    target,
    remainingTarget,
    rolls,
    costStatus: 'NotCalculated',
    closedByUserId,
    closedAtUtc,
    dueDate,
    dueDateRevision,
    planDueDate,
    dueDateDiffersFromPlan,
    outputLines: outputLines as ManufacturingOutputLineReference[],
    cancellationReason,
    cancelledByUserId,
    cancelledAtUtc,
    reopenings,
    outputPieces,
    operation,
    outputWidths,
  }
}

// Mirrors OrderReopeningViewV1 one-to-one.
const ORDER_REOPENING_KEYS = ['closedOrderVersion', 'closedByUserId', 'closedAtUtc', 'reopenedOrderVersion', 'reopenedByUserId', 'reopenedAtUtc', 'reason'] as const
function decodeOrderReopenings(value: unknown, orderVersion: number): OrderReopeningHistory[] | null {
  if (value === undefined || value === null) return [] // Legacy ADR-011 answers had no reopening member.
  if (!Array.isArray(value)) return null
  const result: OrderReopeningHistory[] = []; let previousVersion = 0
  for (const row of value) {
    if (typeof row !== 'object' || row === null || Array.isArray(row)) return null
    const v = row as Record<string, unknown>
    if (!hasExactKeys(v, ORDER_REOPENING_KEYS) || !Number.isSafeInteger(v.closedOrderVersion) || (v.closedOrderVersion as number) < 2 || (v.closedOrderVersion as number) <= previousVersion
      || v.reopenedOrderVersion !== (v.closedOrderVersion as number) + 1 || (v.reopenedOrderVersion as number) > orderVersion
      || nullableGuid(v.closedByUserId) == null || nullableGuid(v.reopenedByUserId) == null
      || nullableInstant(v.closedAtUtc) == null || nullableInstant(v.reopenedAtUtc) == null
      || !boundedSnapshotText(v.reason, 256)) return null
    result.push(v as unknown as OrderReopeningHistory); previousVersion = v.reopenedOrderVersion as number
  }
  return result
}

/** An absent or null member is null; anything but a calendar day is malformed (undefined). */
function optionalCalendarDate(value: unknown): string | null | undefined {
  if (value === undefined || value === null) return null
  return calendarDate(value) ? value : undefined
}

/**
 * The realization commands this screen can complete from explicit server-backed selections. An output's
 * owner and custodian are never chosen here: they are DERIVED from this order's own immutable
 * `manufacturing.input-issue` trace on the parent label (one complete, untruncated position), shown read-only,
 * and frozen into the command; the server re-checks them against the same trace. The issue admits either the
 * legacy company-owned, company-custodied path or a captured Counterparty owner with the current company as
 * custodian; every other owner, custodian, or context combination is refused. InitialBlock is an explicit user
 * selection, never a client default.
 */
export const FACT_KINDS = [
  'input-issues',
  'input-returns',
  'wip-measurements',
  'process-losses',
  'outputs',
] as const

export type FactKind = (typeof FACT_KINDS)[number]

interface FactSnapshotBase {
  readonly factId: string
  readonly idempotencyKey: string
  readonly expectedVersion: number
  readonly parentRollId: string
  readonly kg: string
  /** ISO-8601 UTC (`Z`): the server requires a UTC fact time. */
  readonly occurredAtUtc: string
}

/**
 * One fact as the caller froze it at submit. Every owner id, movement id, label version and
 * Idempotency-Key is chosen/read once and re-sent unchanged after an unknown outcome.
 */
export type FactSnapshot =
  | (FactSnapshotBase & {
      readonly kind: 'input-issues'
      readonly movementId: string
      readonly expectedParentLabelVersion: null
      readonly pieceCount?: number | null
    })
  | (FactSnapshotBase & {
      readonly kind: 'input-returns'
      readonly movementId: string
      readonly expectedParentLabelVersion: string
      readonly sourceIssueMovementId?: string | null
      readonly pieceCount?: number | null
    })
  | (FactSnapshotBase & {
      readonly kind: 'wip-measurements'
      readonly movementId: null
      readonly expectedParentLabelVersion: null
    })
  | (FactSnapshotBase & {
      readonly kind: 'process-losses'
      readonly movementId: null
      readonly expectedParentLabelVersion: null
    })
  | (FactSnapshotBase & {
      readonly kind: 'outputs'
      readonly movementId: string
      readonly expectedParentLabelVersion: string
      readonly outputClass: InventoryOutputClass
      readonly outputLine?: ManufacturingOutputLineReference | null
      /** Only for UsableRemnant (null otherwise); sent only with that class. */
      readonly remnantClassification: RemnantClassification | null
      /** Null or missing: nothing is sent and the server asks the product card. */
      readonly accountClass?: OutputAccountClass | null
      readonly productId: string
      readonly expectedProductVersion: string
      readonly lotId: string
      readonly labelId: string
      /** URT-S21 (URT-D62): null lets the server give the output label the next number of the Ayarlar format. */
      readonly labelCode: string | null
      readonly heatNumber: string | null
      readonly coilNumber: string | null
      readonly requiredDocuments: readonly string[]
      readonly ownerKind: 'Company' | 'Counterparty'
      readonly ownerId: string
      readonly custodianKind: 'Company' | 'Counterparty'
      readonly custodianId: string
      readonly locationId: string
      readonly initialBlock: 'Free' | 'Blocked'
      /** URT-D124: the measured width of a slit roll; null or missing sends none. */
      readonly widthMm?: string | null
      /** AK-7 (URT-D112): the counted pieces with the weighed kg; null (not sent) for an uncounted product. */
      readonly pieceCount?: number | null
    })

/** The exact strict request body selected by the route segment. */
export function factBody(snapshot: FactSnapshot): Record<string, unknown> {
  const common = {
    expectedVersion: snapshot.expectedVersion,
    parentRollId: snapshot.parentRollId,
    kg: snapshot.kg,
    occurredAtUtc: snapshot.occurredAtUtc,
  }
  if (snapshot.kind === 'input-issues') {
    return { issueId: snapshot.factId, ...common, movementId: snapshot.movementId,
      ...(snapshot.pieceCount == null ? {} : { pieceCount: snapshot.pieceCount }) }
  }
  if (snapshot.kind === 'input-returns') {
    return {
      returnId: snapshot.factId,
      ...common,
      expectedParentLabelVersion: snapshot.expectedParentLabelVersion,
      movementId: snapshot.movementId,
      ...(snapshot.sourceIssueMovementId == null ? {} : { sourceIssueMovementId: snapshot.sourceIssueMovementId }),
      ...(snapshot.pieceCount == null ? {} : { pieceCount: snapshot.pieceCount }),
    }
  }
  if (snapshot.kind === 'outputs') {
    return {
      outputId: snapshot.factId,
      ...common,
      expectedParentLabelVersion: snapshot.expectedParentLabelVersion,
      outputClass: snapshot.outputClass,
      ...(snapshot.outputLine == null ? {} : { outputLine: snapshot.outputLine }),
      ...(snapshot.outputClass === 'UsableRemnant' && snapshot.remnantClassification !== null
        ? { remnantClassification: snapshot.remnantClassification }
        : {}),
      ...(snapshot.accountClass == null || snapshot.ownerKind !== 'Company' || snapshot.outputClass === 'Scrap'
        ? {} : { accountClass: snapshot.accountClass }),
      productId: snapshot.productId,
      expectedProductVersion: snapshot.expectedProductVersion,
      lotId: snapshot.lotId,
      labelId: snapshot.labelId,
      labelCode: snapshot.labelCode,
      heatNumber: snapshot.heatNumber,
      coilNumber: snapshot.coilNumber,
      requiredDocuments: snapshot.requiredDocuments,
      ownerKind: snapshot.ownerKind,
      ownerId: snapshot.ownerId,
      custodianKind: snapshot.custodianKind,
      custodianId: snapshot.custodianId,
      locationId: snapshot.locationId,
      initialBlock: snapshot.initialBlock,
      movementId: snapshot.movementId,
      ...(snapshot.pieceCount == null ? {} : { pieceCount: snapshot.pieceCount }),
      ...(snapshot.widthMm == null ? {} : { widthMm: snapshot.widthMm }),
    }
  }
  return { factId: snapshot.factId, ...common }
}

/** One output of a list: the single output's snapshot without the parts the whole list shares (its key and the order version). */
export type OutputBatchRowSnapshot = Omit<Extract<FactSnapshot, { readonly kind: 'outputs' }>, 'idempotencyKey' | 'expectedVersion'>

/** Outputs of one order recorded together (all or none), frozen once under one key and re-sent unchanged after an unknown outcome. */
export interface OutputBatchSnapshot {
  readonly idempotencyKey: string
  /** The order's version before the first row. */
  readonly expectedVersion: number
  readonly rows: readonly OutputBatchRowSnapshot[]
}

/** The server's bound on one list (`DeclareInventoryOutputsRequestV1.MaximumRows`). */
export const OUTPUT_BATCH_MAXIMUM_ROWS = 100

export function outputBatchBody(snapshot: OutputBatchSnapshot): Record<string, unknown> {
  return {
    expectedVersion: snapshot.expectedVersion,
    outputs: snapshot.rows.map((row) => {
      const body = factBody({ ...row, idempotencyKey: snapshot.idempotencyKey, expectedVersion: snapshot.expectedVersion })
      delete body.expectedVersion
      return body
    }),
  }
}

// ---- SAT-D318: the input issue's physical-stock refusal (`ManufacturingStockShortfallViewV1`) ------------------

/**
 * SAT-D318 (owner decision of 2026-11-13): an input issue refused because it would take physical stock below zero
 * names the refused issue, its parent label with the product, the stored place of the label's stock, the requested
 * kilograms and, by the owner's answer SINAN-CEVAP (8) question 5 on Issue #66, the usable kilograms the issue could
 * have taken there. It is an OPTIONAL member of that one 409 (`stockShortfall`): absent on every other code, on a
 * replayed answer and from an older server. Reserved kilograms are not part of it, so the screen never shows or
 * guesses one; the usable kilograms are shown as the server computed them, never recomputed here.
 */
export interface StockShortfallView {
  readonly movementKind: 'Issue'
  readonly sourceKind: 'manufacturing.input-issue'
  /** The order the issue was posted to. */
  readonly sourceId: string
  /** The refused issue: the fact id the screen sent. */
  readonly sourceLineId: string
  /** The parent roll's label. */
  readonly labelId: string
  readonly productId: string
  /** Where the label's stock lies; null when the label holds no stock anywhere. */
  readonly locationId: string | null
  /** The server's lossless invariant kilogram text (`KG_OUT`). */
  readonly requestedKg: string
  /**
   * The usable kilograms the issue could have taken there, in the same text: the server's free physical kilograms
   * less other demands' active reservations, never negative and always less than `requestedKg`.
   */
  readonly availableKg: string
}

const STOCK_SHORTFALL_FIELDS = [
  'movementKind',
  'sourceKind',
  'sourceId',
  'sourceLineId',
  'labelId',
  'productId',
  'locationId',
  'requestedKg',
  'availableKg',
] as const

/** The input issue the screen sent: a shortfall is used only when it names exactly this issue. */
export interface StockShortfallExpectation {
  readonly orderId: string
  readonly issueId: string
  readonly labelId: string
  /** The kilogram text the command sent (`KG_IN`); compared with the server's by value, never by spelling. */
  readonly kg: string
}

/**
 * Decodes `stockShortfall` against the issue the screen sent. A missing or extra member, a nil or malformed id,
 * another movement or source kind, another order, issue or label, another quantity, or usable kilograms that are not
 * less than the requested ones (that would be no shortfall) is null: the caller keeps the definite refusal without
 * the detail, because a detail that does not name this issue, or contradicts itself, says nothing about it.
 */
export function decodeStockShortfall(
  value: unknown,
  expected: StockShortfallExpectation,
): StockShortfallView | null {
  if (!isObject(value) || !hasExactKeys(value, STOCK_SHORTFALL_FIELDS)) return null
  if (value.movementKind !== 'Issue' || value.sourceKind !== 'manufacturing.input-issue') return null
  const sourceId = nonNilGuid(value.sourceId)
  const sourceLineId = nonNilGuid(value.sourceLineId)
  const labelId = nonNilGuid(value.labelId)
  const productId = nonNilGuid(value.productId)
  const locationId = value.locationId === null ? null : nonNilGuid(value.locationId)
  const requestedKg = kg(value.requestedKg)
  const availableKg = kg(value.availableKg)
  if (
    sourceId === null ||
    sourceLineId === null ||
    labelId === null ||
    productId === null ||
    (value.locationId !== null && locationId === null) ||
    requestedKg === null ||
    requestedKg === '0' ||
    availableKg === null ||
    compareKg(availableKg, requestedKg) >= 0
  ) {
    return null
  }
  if (
    !sameId(sourceId, expected.orderId) ||
    !sameId(sourceLineId, expected.issueId) ||
    !sameId(labelId, expected.labelId) ||
    requestedKg !== canonicalKg(expected.kg)
  ) {
    return null
  }
  return {
    movementKind: 'Issue',
    sourceKind: 'manufacturing.input-issue',
    sourceId,
    sourceLineId,
    labelId,
    productId,
    locationId,
    requestedKg,
    availableKg,
  }
}

function sameId(left: string, right: string): boolean {
  return left.toLowerCase() === right.toLowerCase()
}

/** Compares two of the server's kilogram texts (`KG_OUT`) by value, exactly: -1, 0 or 1, never through a float. */
function compareKg(left: string, right: string): number {
  const [leftInteger, leftFraction = ''] = left.split('.')
  const [rightInteger, rightFraction = ''] = right.split('.')
  const scale = Math.max(leftFraction.length, rightFraction.length)
  const difference =
    BigInt(leftInteger + leftFraction.padEnd(scale, '0')) - BigInt(rightInteger + rightFraction.padEnd(scale, '0'))
  return difference < 0n ? -1 : difference > 0n ? 1 : 0
}

/** The server's `Text(decimal)` of the kilograms a command sent: 250.50, 250.5 and 250.500 are all "250.5". */
function canonicalKg(value: string): string | null {
  if (!KG_IN.test(value)) return null
  if (!value.includes('.')) return value
  const trimmed = value.replace(/0+$/, '')
  return trimmed.endsWith('.') ? trimmed.slice(0, -1) : trimmed
}

// ---- GDC-BAL/1: `GET /api/v1/manufacturing/orders/{orderId}/mass-balance` (MassBalanceViewV1) ----------------

export type EngineOutcome = 'Computed' | 'Unavailable' | 'Refused'

/**
 * One engine answer exactly as the server gave it. `Unavailable` names every missing input and carries no number;
 * the screen shows that, never a 0 or an estimate. `value` is lossless text (unrounded, the server's `Text`).
 */
export interface EngineAnswer {
  readonly outcome: EngineOutcome
  readonly value: string | null
  readonly missingParameters: readonly string[]
  readonly refusalCode: string | null
  readonly refusedParameter: string | null
}

/** BAL-003 of one parent roll: the actual input, what the categories account for, and the SIGNED difference. */
export interface MassDifference {
  readonly actualInputKg: string
  readonly accountedKg: string
  readonly differenceKg: string
  readonly isFullyAccounted: boolean
}

export interface RollMassBalance {
  readonly parentRollId: string
  readonly difference: MassDifference
  /** BAL-004 (fire %). */
  readonly scrapPercent: EngineAnswer
  /** BAL-006 (actual unit kg). */
  readonly actualUnitKg: EngineAnswer
}

export interface MassBalanceView {
  readonly orderId: string
  readonly version: number
  readonly formulaVersion: string
  readonly rolls: readonly RollMassBalance[]
}

/** The server's `Text(decimal)` of an unrounded engine value (a percent may carry many decimals). */
const DECIMAL_OUT = /^-?(0|[1-9][0-9]*)(\.[0-9]*[1-9])?$/

function nullableText(value: unknown): string | null | undefined {
  if (value === null) return null
  return typeof value === 'string' && value.length > 0 ? value : undefined
}

function decodeAnswer(value: unknown): EngineAnswer | null {
  if (!isObject(value)) return null
  const outcome = value.outcome
  if (outcome !== 'Computed' && outcome !== 'Unavailable' && outcome !== 'Refused') return null
  const answerValue = value.value === null ? null : typeof value.value === 'string' && DECIMAL_OUT.test(value.value) ? value.value : undefined
  const refusalCode = nullableText(value.refusalCode)
  const refusedParameter = nullableText(value.refusedParameter)
  const missing = value.missingParameters
  if (
    answerValue === undefined ||
    refusalCode === undefined ||
    refusedParameter === undefined ||
    !Array.isArray(missing) ||
    !missing.every((name) => typeof name === 'string' && name.length > 0)
  ) {
    return null
  }
  // The outcome and its payload must agree: a number only when computed, a name list only when unavailable.
  if ((outcome === 'Computed') !== (answerValue !== null)) return null
  if ((outcome === 'Unavailable') !== (missing.length > 0)) return null
  if ((outcome === 'Refused') !== (refusalCode !== null)) return null
  return { outcome, value: answerValue, missingParameters: missing as string[], refusalCode, refusedParameter }
}

function decodeDifference(value: unknown): MassDifference | null {
  if (!isObject(value)) return null
  const actualInputKg = kg(value.actualInputKg)
  const accountedKg = kg(value.accountedKg, true)
  const differenceKg = kg(value.differenceKg, true)
  if (actualInputKg === null || accountedKg === null || differenceKg === null || typeof value.isFullyAccounted !== 'boolean') {
    return null
  }
  return { actualInputKg, accountedKg, differenceKg, isFullyAccounted: value.isFullyAccounted }
}

/** Fails CLOSED like {@link decodeOrder}: a body that is not the contract is `null`, never a partial balance. */
export function decodeMassBalance(body: unknown): MassBalanceView | null {
  if (!isObject(body)) return null
  const orderId = guid(body.orderId)
  const balanceVersion = version(body.version)
  if (
    orderId === null ||
    balanceVersion === null ||
    typeof body.formulaVersion !== 'string' ||
    body.formulaVersion.length === 0 ||
    !Array.isArray(body.rolls)
  ) {
    return null
  }
  const rolls: RollMassBalance[] = []
  for (const raw of body.rolls) {
    if (!isObject(raw)) return null
    const parentRollId = guid(raw.parentRollId)
    const difference = decodeDifference(raw.difference)
    const scrapPercent = decodeAnswer(raw.scrapPercent)
    const actualUnitKg = decodeAnswer(raw.actualUnitKg)
    if (parentRollId === null || difference === null || scrapPercent === null || actualUnitKg === null) return null
    rolls.push({ parentRollId, difference, scrapPercent, actualUnitKg })
  }
  return { orderId, version: balanceVersion, formulaVersion: body.formulaVersion, rolls }
}

// ---- MFG-ORD: `GET /api/v1/manufacturing/orders` (OrderListViewV1) and the close command ----------------------

/**
 * One order in the list, exactly as the server summarises it: the stored row and its input
 * snapshot. No balance and no difference — those are the order read's, roll by roll — and no roll
 * label: the label is Inventory's read (ÜRÜN / T15), not this module's, so the list shows none.
 */
export interface OrderSummary {
  readonly orderId: string
  readonly planId: string
  readonly workCenterId: string
  readonly process: string
  readonly status: OrderStatus
  readonly version: number
  readonly plannedRollCount: number
  readonly plannedInputKg: string
  readonly target: { readonly basis: string; readonly kg: string } | null
  readonly createdAtUtc: string
  readonly closedAtUtc: string | null
  /** URT-D124. */
  readonly operation?: ManufacturingOperation | null
}

/** `nextCursor === null` is the end of the list; the cursor is opaque and is sent back unchanged. */
export interface OrderListView {
  readonly orders: readonly OrderSummary[]
  readonly nextCursor: string | null
}

/** A non-negative safe integer count. */
function count(value: unknown): number | null {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0 ? value : null
}

function utc(value: unknown): string | null | undefined {
  if (value === null) return null
  return typeof value === 'string' && !Number.isNaN(Date.parse(value)) ? value : undefined
}

function decodeSummary(value: unknown): OrderSummary | null {
  if (!isObject(value)) return null
  const operation = decodeOperation(value.operation)
  if (operation === undefined) return null
  const orderId = guid(value.orderId)
  const planId = guid(value.planId)
  const workCenterId = guid(value.workCenterId)
  const orderVersion = version(value.version)
  const plannedRollCount = count(value.plannedRollCount)
  const plannedInputKg = kg(value.plannedInputKg)
  const target = decodeTarget(value.target)
  const createdAtUtc = utc(value.createdAtUtc)
  const closedAtUtc = utc(value.closedAtUtc)
  if (
    orderId === null ||
    planId === null ||
    workCenterId === null ||
    orderVersion === null ||
    plannedRollCount === null ||
    plannedInputKg === null ||
    target === undefined ||
    createdAtUtc === undefined ||
    createdAtUtc === null ||
    closedAtUtc === undefined ||
    typeof value.process !== 'string' ||
    (value.status !== 'Open' && value.status !== 'Closed' && value.status !== 'Cancelled')
  ) {
    return null
  }
  // A closed order carries its close time and an open one carries none: a half-told status is not
  // a contract shape, and the screen never infers one from the other.
  if ((value.status === 'Closed') !== (closedAtUtc !== null)) return null
  return {
    orderId,
    planId,
    workCenterId,
    process: value.process,
    status: value.status,
    version: orderVersion,
    plannedRollCount,
    plannedInputKg,
    target,
    createdAtUtc,
    closedAtUtc,
    operation,
  }
}

export function decodeOrderList(body: unknown): OrderListView | null {
  if (!isObject(body) || !Array.isArray(body.orders)) return null
  const nextCursor =
    body.nextCursor === null
      ? null
      : typeof body.nextCursor === 'string' && body.nextCursor.length > 0
        ? body.nextCursor
        : undefined
  if (nextCursor === undefined) return null
  const orders: OrderSummary[] = []
  for (const raw of body.orders) {
    const summary = decodeSummary(raw)
    if (summary === null) return null
    orders.push(summary)
  }
  return { orders, nextCursor }
}

/**
 * One close as the caller froze it: the version the screen read and the key that names this
 * attempt. Re-sending the SAME snapshot sends both unchanged, so the server answers it as the
 * same command (ADR-011 §4) instead of closing twice.
 */
export interface CloseSnapshot {
  readonly idempotencyKey: string
  readonly expectedVersion: number
  /** Present only after the server requires a dedicated, reasoned exception approval. */
  readonly exceptionReason?: string | null
}

/**
 * URT-D66 (3): one order termin change, frozen once with its key. `expectedDueDateRevision` is the order's termin
 * revision as this screen read it; the order's version is not sent (a termin is no fact of the order).
 */
export interface OrderDueDateSnapshot {
  readonly idempotencyKey: string
  readonly expectedDueDateRevision: number
  /** A calendar day, `yyyy-MM-dd`; a termin is changed on the order, never removed. */
  readonly dueDate: string
}

/** The request body exactly as `ChangeOrderDueDateRequestV1` names it. */
export function orderDueDateBody(snapshot: OrderDueDateSnapshot): Record<string, unknown> {
  return {
    expectedDueDateRevision: snapshot.expectedDueDateRevision,
    dueDate: snapshot.dueDate,
  }
}

/** The request body exactly as `CloseOrderRequestV1` names it. */
export function closeBody(snapshot: CloseSnapshot): Record<string, unknown> {
  return {
    expectedVersion: snapshot.expectedVersion,
    exceptionReason: snapshot.exceptionReason ?? null,
  }
}

/**
 * F-009 D3/D6 (API-25, UI-14): one output correction as the caller froze it. The reversal fact id, Inventory's
 * reversal movement id and the key are minted once; re-sending the SAME snapshot sends all three unchanged, so the
 * server answers it as the same command (ADR-011) and never takes the mass back twice. `outputId` is the declaration
 * being corrected (the path's fact id); `labelId` / `expectedLabelVersion` are its output label as Inventory's detail
 * read it. The kilograms stay text (Ö2); the server's kg profile decides the scale.
 */
export interface OutputCorrectionSnapshot {
  readonly idempotencyKey: string
  readonly outputId: string
  readonly reversalId: string
  readonly movementId: string
  readonly expectedVersion: number
  readonly labelId: string
  /** Inventory's label version as its detail read sent it: a positive invariant integer text. */
  readonly expectedLabelVersion: string
  readonly kg: string
  readonly reason: string
  /** UTC instant (`…Z`) the user named for the correction. */
  readonly occurredAtUtc: string
  /** AK-7 (URT-D112): the pieces taken back from a counted output (0 allowed); null (not sent) for an uncounted one. */
  readonly pieceCount?: number | null
}

/** The request body exactly as `CorrectOutputRequestV1` names it; the declaration's id travels in the path. */
export function outputCorrectionBody(snapshot: OutputCorrectionSnapshot): Record<string, unknown> {
  return {
    reversalId: snapshot.reversalId,
    expectedVersion: snapshot.expectedVersion,
    labelId: snapshot.labelId,
    expectedLabelVersion: snapshot.expectedLabelVersion,
    movementId: snapshot.movementId,
    kg: snapshot.kg,
    reason: snapshot.reason,
    occurredAtUtc: snapshot.occurredAtUtc,
    ...(snapshot.pieceCount == null ? {} : { pieceCount: snapshot.pieceCount }),
  }
}

/**
 * F-009 D5/D6 (URT-D33): one order cancel as the caller froze it — the order version this screen read, a required
 * reason and the key. The cancel endpoint is URT-S4's; until its contract is merged this body is a draft
 * (`expectedVersion`, `reason`) and the control that sends it is behind a capability no provider publishes.
 */
export interface OrderCancelSnapshot {
  readonly idempotencyKey: string
  readonly expectedVersion: number
  readonly reason: string
}

/** The draft request body of the order cancel (URT-S4); see {@link OrderCancelSnapshot}. */
export function orderCancelBody(snapshot: OrderCancelSnapshot): Record<string, unknown> {
  return {
    expectedVersion: snapshot.expectedVersion,
    reason: snapshot.reason,
  }
}

/**
 * A piece count as typed: empty is none (null); a whole number of at least `minimum` (no sign, no leading zero, within
 * int32) is the count; anything else is invalid (undefined) and nothing is sent.
 */
export function parsePieceCount(text: string, minimum: number): number | null | undefined {
  const trimmed = text.trim()
  if (trimmed.length === 0) return null
  if (!/^(0|[1-9][0-9]{0,9})$/.test(trimmed)) return undefined
  const value = Number(trimmed)
  return value >= minimum && value <= INT32_MAX ? value : undefined
}
