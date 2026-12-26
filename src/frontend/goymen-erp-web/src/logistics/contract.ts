/**
 * The Logistics loading-instruction contract — the only file that spells a Logistics wire name.
 *
 * Pinned to LOG-4a (#350, main): `LogisticsInstructionContractsV1.cs` and `LogisticsEndpoints.cs`.
 *
 *   POST /api/v1/logistics/loading-instructions                 → 201 LoadingInstructionResponse
 *                                                                 (again 201 + `Idempotency-Replayed` on the same attempt)
 *   GET  /api/v1/logistics/loading-instructions?pageSize&cursor&status → LoadingInstructionListResponse
 *   GET  /api/v1/logistics/loading-instructions/{id}            → LoadingInstructionDetailView
 *   POST /api/v1/logistics/loading-instructions/{id}/issue      → 200 LoadingInstructionResponse (Draft → Issued)
 *   (F-020, LOJ-D6…D8: an instruction may also be `Cancelled`. The summary then carries who cancelled it (a user id, as on
 *    the dispatch note — no name lookup), when (UTC) and why; all three are null on any other status. The cancel command
 *    is not sent from here.)
 *   POST /api/v1/logistics/loading-instructions/{id}/unload-weighings → 200 LoadingInstructionResponse (LOJ-D17: the manual
 *    unload weighing of a cancelled instruction with loaded goods; the summary carries `unloadRecord` — `Missing` is the
 *    "indirme kaydı yok" mark — and the detail the `unloadWeighing` record or null)
 *   (F-020: every share also carries `recordedBy` — the user id that recorded it, null for an older share; the detail
 *    screen shows it as the "Kaydeden" column, for a shipped share the ShippedBy of the shipment.)
 *   POST /api/v1/logistics/loading-instructions/{id}/lines/{lineId}/loads → 200 LoadingInstructionResponse
 *   POST /api/v1/logistics/loading-instructions/{id}/dispatch-notes → 200 LoadingInstructionResponse (AT-055 draft)
 *   POST …/{id}/dispatch-notes/{noteId}/approve | cancel | e-dispatch-number → 200 LoadingInstructionResponse
 *   GET  /api/v1/logistics/dispatch-notes?salesOrderId            → SalesOrderDispatchNotesView (AT-055, the S-04 link)
 *
 * Rules taken from the source rather than assumed:
 *  - every response member is PRESENT, nullable ones as explicit null; unknown members, wrong case
 *    and numbers standing in for decimal/version strings are refused;
 *  - every quantity (§7.4 shares and remainders) is exact TEXT, kept verbatim, never a JS number (Ö2);
 *  - the client sends no product: the Sales owner answers the line's product from the APPROVED line;
 *  - nothing here carries a price, a currency or any finance field (Business 5743412166, the
 *    Sevkiyatçı rule); the line picker reads the price-free Logistics approved-order-lines read.
 *
 * A decoder returns null for anything it cannot vouch for; the caller fails closed.
 */

export const LOGISTICS_CONTRACT_STATUS = 'PINNED_SOURCE' as const

export const LOGISTICS_PATH = '/logistics/loading-instructions'
export const instructionDetailPath = (id: string) => `${LOGISTICS_PATH}/${encodeURIComponent(id)}`
export const issuePath = (id: string) => `${instructionDetailPath(id)}/issue`
/** F-020: cancel the instruction itself (LOJ-D6), refused once a shipment is recorded on it (LOJ-D8). */
export const cancelInstructionPath = (id: string) => `${instructionDetailPath(id)}/cancel`
export const closeRemainderPath = (id: string) => `${instructionDetailPath(id)}/close-remainder`
export const loadsPath = (id: string, lineId: string) => `${instructionDetailPath(id)}/lines/${encodeURIComponent(lineId)}/loads`
/** AT-053: the instruction's manual weighbridge record (one per instruction). */
export const weighingsPath = (id: string) => `${instructionDetailPath(id)}/weighings`
/** LOJ-D17: the cancelled instruction's manual unload weighing (indirme tartısı; one per instruction, no stock movement). */
export const unloadWeighingsPath = (id: string) => `${instructionDetailPath(id)}/unload-weighings`
/** AT-055: a dispatch-note (irsaliye) draft from the instruction's definite shipments. */
export const dispatchNotesPath = (id: string) => `${instructionDetailPath(id)}/dispatch-notes`
/** AT-055: one dispatch note of the instruction (approve / cancel / e-İrsaliye number live under it). */
export const dispatchNotePath = (id: string, dispatchNoteId: string) => `${dispatchNotesPath(id)}/${encodeURIComponent(dispatchNoteId)}`
export const approveDispatchNotePath = (id: string, dispatchNoteId: string) => `${dispatchNotePath(id, dispatchNoteId)}/approve`
export const cancelDispatchNotePath = (id: string, dispatchNoteId: string) => `${dispatchNotePath(id, dispatchNoteId)}/cancel`
export const eDispatchNumberPath = (id: string, dispatchNoteId: string) => `${dispatchNotePath(id, dispatchNoteId)}/e-dispatch-number`
/** AT-055: the dispatch-note drafts of one Sales order (the S-04 link), under the instruction read. */
export const SALES_ORDER_DISPATCH_NOTES_PATH = '/logistics/dispatch-notes'

/** `LogisticsApiV1`: a first commit answers 201; its replay 201 + `Idempotency-Replayed: true` (ADR-011 §4). */
export const CREATED_STATUS = 201
/** A transition (issue / load) answers 200 with the instruction after it; the same key again 200 + the replay header. */
export const MUTATION_STATUS = 200
export const REPLAY_HEADER = 'Idempotency-Replayed'
export const ORIGINAL_CORRELATION_HEADER = 'Idempotency-Original-Correlation-Id'

export const INSTRUCTION_STATUS = { draft: 'Draft', issued: 'Issued', cancelled: 'Cancelled' } as const
export type InstructionStatus = (typeof INSTRUCTION_STATUS)[keyof typeof INSTRUCTION_STATUS]
const INSTRUCTION_STATUSES: readonly string[] = Object.values(INSTRUCTION_STATUS)

export const MEASUREMENT = { measured: 'Measured', allocatedFromVehicleWeight: 'AllocatedFromVehicleWeight' } as const
export type Measurement = (typeof MEASUREMENT)[keyof typeof MEASUREMENT]
const MEASUREMENTS: readonly string[] = Object.values(MEASUREMENT)

// AG-081: a definite shipment that was cancelled keeps its row under its own kind.
export const SHARE_KIND = { loaded: 'Loaded', shipped: 'Shipped', delivered: 'Delivered', shipmentCancelled: 'ShipmentCancelled' } as const
export type ShareKind = (typeof SHARE_KIND)[keyof typeof SHARE_KIND]
const SHARE_KINDS: readonly string[] = Object.values(SHARE_KIND)

/** WGT-001's direction metadata: which of the two weighings is the empty vehicle (tare). */
export const WEIGHING_DIRECTION = { tareFirst: 'TareFirst', grossFirst: 'GrossFirst' } as const
export type WeighingDirection = (typeof WEIGHING_DIRECTION)[keyof typeof WEIGHING_DIRECTION]
const WEIGHING_DIRECTIONS: readonly string[] = Object.values(WEIGHING_DIRECTION)

/**
 * LOJ-D17 (3): whether a cancelled instruction's unload is recorded. `Missing` is the "indirme kaydı yok" mark (cancelled, goods
 * were loaded, no unload weighing — the cancel stays valid); `NotApplicable` is every other instruction (not cancelled, or
 * cancelled with nothing loaded). The backend decides it; this client only shows it.
 */
export const UNLOAD_RECORD = { notApplicable: 'NotApplicable', missing: 'Missing', recorded: 'Recorded' } as const
export type UnloadRecord = (typeof UNLOAD_RECORD)[keyof typeof UNLOAD_RECORD]
const UNLOAD_RECORDS: readonly string[] = Object.values(UNLOAD_RECORD)

/** Technical bounds from `LogisticsJson` / the endpoints. Not owner scale or precision. */
export const LIMITS = {
  lines: 500,
  decimalText: 128,
  versionText: 19,
  idempotencyKey: 128,
  cursor: 8192,
  /** Ö2's kilogram cap; the owner's profile may be tighter and the server measures it. */
  kilogramScale: 3,
  /** The decimal(18,3) column: at most 15 integer digits (the #350 P2-1 / P3-2 rule). */
  integerDigits: 15,
} as const

/* ── Requests ─────────────────────────────────────────────────────────────── */

export interface InstructionLineRequest {
  /** Client-owned, minted once when the line is picked, preserved on retry. */
  readonly lineId: string
  readonly sourceOrderId: string
  readonly sourceOrderLineId: string
  readonly unitId: string
  /** Exact decimal text (Ö2), sent as typed after canonicalisation, never a number. */
  readonly quantity: string
  /** S29: the Sales shipment request this line is opened for (never together with `independentShipment`). */
  readonly salesShipmentRequestId?: string
  /** S29: the person declared this line an independent shipment (no request served). */
  readonly independentShipment?: true
}

/** `CreateLoadingInstructionRequest`. No company, actor, product or version: the server's scope and the owners own those. */
export interface CreateInstructionRequest {
  readonly customerPartyId: string
  readonly companyAccountId: string
  readonly effectiveOn: string
  readonly lines: readonly InstructionLineRequest[]
}

/** `IssueLoadingInstructionRequest`: the expected version as text. */
export interface IssueRequest {
  readonly expectedVersion: string
}

/** `RecordLoadRequest`: one loaded share; the load id is the client's and travels with the snapshot. */
export interface RecordLoadRequest {
  readonly expectedVersion: string
  readonly loadId: string
  readonly quantity: string
  readonly measurement: Measurement
  readonly planExcessUses?: readonly import('./planExcessApi').PlanExcessUse[]
  /**
   * AK-4 (KLN-D119): on a piece line `quantity` is whole pieces and this is their physical kg (exact text); the backend requires
   * it there and refuses it on a kg line, so it is sent only for a piece line ({@link isPieceLine}).
   */
  readonly quantityKg?: string
}

/**
 * `RecordWeighingRequest` (AT-053): the two weighings as exact kilogram text in the order taken and the direction.
 * No net, difference, tolerance, operator or time: the backend calculates and stamps them.
 */
export interface RecordWeighingRequest {
  readonly expectedVersion: string
  readonly weighingId: string
  readonly direction: WeighingDirection
  readonly firstWeighingKg: string
  readonly secondWeighingKg: string
}

/**
 * `RecordUnloadWeighingRequest` (LOJ-D17): the two weighings of the unloaded vehicle as exact kilogram text in the order taken
 * and the direction. No net, difference, threshold, operator or time: the backend calculates and stamps them.
 */
export interface RecordUnloadWeighingRequest {
  readonly expectedVersion: string
  readonly weighingId: string
  readonly direction: WeighingDirection
  readonly firstWeighingKg: string
  readonly secondWeighingKg: string
}

/**
 * `CreateDispatchNoteRequest` (AT-055): the definite shipments to put on a dispatch-note DRAFT. No quantity, price, number,
 * date or customer: each line is the recorded shipped quantity, the customer is the instruction's.
 */
export interface CreateDispatchNoteRequest {
  readonly expectedVersion: string
  readonly dispatchNoteId: string
  readonly shipmentIds: readonly string[]
}

/**
 * `CancelInstructionRequest` (F-020, LOJ-D6/D15): cancel a Draft or Issued instruction with no recorded shipment. Only the
 * instruction version and the reason travel; what is released is the server's (its unshipped quantity stops counting).
 */
export interface CancelInstructionRequest {
  readonly expectedVersion: string
  /** Trimmed, 1..500 characters. */
  readonly reason: string
}

/** Approve (finalise) a Draft note: the server assigns the company series number. Only the instruction version is sent. */
export interface ApproveDispatchNoteRequest {
  readonly expectedVersion: string
}

/** Cancel a Draft or Approved note; its shipments are released for a new draft (correction = cancel + new draft). */
export interface CancelDispatchNoteRequest {
  readonly expectedVersion: string
  /** Trimmed, 1..500 characters. */
  readonly reason: string
}

/** The official e-İrsaliye number of an Approved note, entered by hand (GİB 16-character form), set once. */
export interface SetEDispatchNumberRequest {
  readonly expectedVersion: string
  readonly eDispatchNumber: string
}

/** GİB e-document number: 3 letters/digits, then 13 digits (year + sequence). */
export const E_DISPATCH_NUMBER_PATTERN = /^[A-Z0-9]{3}[0-9]{13}$/
export const CANCEL_REASON_MAX = 500

/* ── Responses ────────────────────────────────────────────────────────────── */

export interface InstructionSummary {
  readonly id: string
  readonly companyId: string
  readonly status: InstructionStatus
  readonly version: string
  readonly customerPartyId: string
  readonly companyAccountId: string
  readonly effectiveOn: string
  readonly createdAtUtc: string
  readonly updatedAtUtc: string
  readonly lineCount: number
  /** F-020 (LOJ-D6…D8): the canceller's user id, the UTC instant and the trimmed reason — all three exactly when Cancelled. */
  readonly cancelledBy: string | null
  readonly cancelledAtUtc: string | null
  readonly cancelReason: string | null
  /** SAT-D539: who closed the unshipped remainder, when and why; all null while open. */
  readonly closedBy: string | null
  readonly closedAtUtc: string | null
  readonly closeReason: string | null
  /** LOJ-D17 (3): `Missing` is "indirme kaydı yok"; only a Cancelled instruction is ever `Missing` or `Recorded`. */
  readonly unloadRecord: UnloadRecord
}

/** The four §7.4 shares and the derived remainders, all exact text; the Sales binding (D4). */
export interface InstructionLine {
  readonly lineId: string
  readonly lineNo: number
  readonly sourceOrderId: string
  readonly sourceOrderLineId: string
  readonly sourceOrderRevision: number
  readonly productId: string
  readonly unitId: string
  readonly instructed: string
  readonly loaded: string
  readonly shipped: string
  readonly delivered: string
  readonly remainingToLoad: string
  readonly loadedNotShipped: string
  readonly shippedNotDelivered: string
  readonly isBlocked: boolean
  readonly approvedPlanExcess?: string
  /** SAT-D319: kilograms weighed above the instruction inside the tolerance (no approval). */
  readonly toleratedWeighingExcess?: string
  /**
   * AK-4 (KLN-D119): a piece (non-kg) line's physical kilograms loaded / shipped so far (exact text, "0" is a value). The backend
   * writes both on a piece line and neither on a kg line, whose quantities already are kg — so their presence marks a piece line.
   */
  readonly loadedKg?: string
  readonly shippedKg?: string
  /** S29: the Sales shipment request the line was opened for; absent on a line recorded before the link or with no choice. */
  readonly salesShipmentRequestId?: string
  /** S29: present (true) only when the line was declared an independent shipment. */
  readonly independentShipment?: true
}

/** AK-4: a piece line is one the backend published physical kilograms for; its loads and shipments must send `quantityKg`. */
export const isPieceLine = (line: InstructionLine): boolean => line.loadedKg !== undefined

export interface LoadingShare {
  readonly shareId: string
  readonly lineId: string
  readonly kind: ShareKind
  readonly quantity: string
  readonly measurement: Measurement | null
  readonly sourceShipmentId: string | null
  readonly recordedAtUtc: string
  /**
   * F-020: the server-side user id that recorded the share (for a shipped share, the person who made the shipment; a
   * user id, as on the dispatch note — no name lookup). Null for a share stored before the actor was kept.
   */
  readonly recordedBy: string | null
  /** AK-4: the physical kg of a piece line's load or shipment; absent on a kg line and on a delivery. */
  readonly quantityKg?: string
  readonly pieceCount?: number
}

/**
 * `LoadingInstructionWeighingView` (AT-053): the manual weighbridge record exactly as the backend calculated it —
 * tare / gross / net (WGT-001), the kilograms loaded when it was weighed and the SIGNED difference net − loaded
 * (WGT-002). Facts only: no tolerance verdict exists (OPEN-004), and this client never recomputes any of them.
 */
export interface InstructionWeighing {
  readonly weighingId: string
  readonly direction: WeighingDirection
  readonly firstWeighingKg: string
  readonly secondWeighingKg: string
  readonly tareKg: string
  readonly grossKg: string
  readonly netKg: string
  readonly loadedKgAtWeighing: string
  /** Signed exact text: "-120" lighter than loaded, "120" heavier, "0" equal. */
  readonly differenceKg: string
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

/**
 * `LoadingInstructionUnloadWeighingView` (LOJ-D17): the cancelled instruction's unload weighing exactly as the backend calculated
 * it — tare / gross / net, the kilograms loaded when it was cancelled and the SIGNED difference net − loaded. `differenceWarning`
 * is the backend's warning (no threshold is configured, so every non-zero difference warns); this client never recomputes it.
 */
export interface InstructionUnloadWeighing {
  readonly weighingId: string
  readonly direction: WeighingDirection
  readonly firstWeighingKg: string
  readonly secondWeighingKg: string
  readonly tareKg: string
  readonly grossKg: string
  readonly netKg: string
  readonly loadedKgAtCancel: string
  /** Signed exact text: "-120" lighter than loaded, "120" heavier, "0" equal. */
  readonly differenceKg: string
  readonly differenceWarning: boolean
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

/** Draft → Approved (numbered) → Cancelled; a Draft may be cancelled too. A note is never deleted. */
export const DISPATCH_NOTE_STATUS = { draft: 'Draft', approved: 'Approved', cancelled: 'Cancelled' } as const
const DISPATCH_NOTE_STATUSES: readonly string[] = Object.values(DISPATCH_NOTE_STATUS)
export type DispatchNoteStatus = (typeof DISPATCH_NOTE_STATUS)[keyof typeof DISPATCH_NOTE_STATUS]

/** One line of a dispatch-note draft: one definite shipment and its SHIPPED quantity (exact text), with its line's binding. */
export interface DispatchNoteLine {
  readonly lineNo: number
  readonly shipmentId: string
  readonly instructionLineId: string
  readonly sourceOrderId: string
  readonly sourceOrderLineId: string
  readonly productId: string
  readonly unitId: string
  readonly quantity: string
  /** AK-4: the physical kg of a piece line's shipment (the share's own kg); absent on a kg line. */
  readonly quantityKg?: string
  readonly pieceCount?: number
}

/**
 * `DispatchNoteView` (AT-055): a dispatch note of the instruction. `number` is the ERP series number assigned on approval (kept
 * on a cancelled note that had been approved); `eDispatchNumber` is the separate, hand-entered e-İrsaliye number.
 */
export interface DispatchNote {
  readonly dispatchNoteId: string
  readonly status: DispatchNoteStatus
  readonly number: string | null
  readonly createdBy: string
  readonly createdAtUtc: string
  readonly approvedBy: string | null
  readonly approvedAtUtc: string | null
  readonly cancelledBy: string | null
  readonly cancelledAtUtc: string | null
  readonly cancelReason: string | null
  readonly eDispatchNumber: string | null
  readonly lines: readonly DispatchNoteLine[]
}

export interface InstructionDetail {
  readonly instruction: InstructionSummary
  readonly lines: readonly InstructionLine[]
  readonly shares: readonly LoadingShare[]
  /** null while none is recorded; the member is always present on the wire. */
  readonly weighing: InstructionWeighing | null
  /** AT-055: the dispatch-note drafts made from this instruction's shipments, oldest first (always present, empty when none). */
  readonly dispatchNotes: readonly DispatchNote[]
  /** LOJ-D17: the unload weighing recorded after the cancel; null while none is recorded (always present on the wire). */
  readonly unloadWeighing: InstructionUnloadWeighing | null
}

export interface InstructionMutation {
  readonly detail: InstructionDetail
  readonly isReplay: boolean
  readonly originalCorrelationId: string
}

export interface InstructionPage {
  readonly items: readonly InstructionSummary[]
  /** null is the end of the collection. Opaque; the client never builds one. */
  readonly nextCursor: string | null
}

export interface LogisticsFieldError {
  readonly field: string
  readonly code: string
}

export interface LogisticsProblem {
  readonly status: number
  readonly title: string
  readonly code: string | null
  readonly correlationId: string | null
  readonly errors: readonly LogisticsFieldError[]
  /** Only the server's bounded physical-stock refusal sentence; never an arbitrary problem detail. */
  readonly detail?: string
}

/** `LogisticsProblemCodesV1` plus the shared codes the routes answer. 503s carry only the platform's `service_unavailable`. */
export const LOGISTICS_PROBLEM_CODE = {
  validationFailed: 'validation_failed',
  commandMetadataInvalid: 'command_metadata_invalid',
  invalidCursor: 'invalid_cursor',
  accountState: 'account_state',
  orderLineState: 'order_line_state',
  versionConflict: 'version_conflict',
  instructionState: 'logistics_instruction_state',
  instructionShipped: 'logistics_instruction_shipped',
  loadExceedsInstructed: 'logistics_load_exceeds_instructed',
  lineBlocked: 'logistics_line_blocked',
  duplicateShare: 'logistics_duplicate_share_id',
  weighingAlreadyRecorded: 'logistics_weighing_already_recorded',
  weighingDirectionInconsistent: 'logistics_weighing_direction_inconsistent',
  /** LOJ-D17: the cancelled instruction's unload weighing is already recorded (no second one; its correction is undecided). */
  unloadWeighingAlreadyRecorded: 'logistics_unload_weighing_already_recorded',
  shipmentAlreadyDispatched: 'logistics_shipment_already_dispatched',
  duplicateDispatchNote: 'logistics_duplicate_dispatch_note_id',
  shipmentNotFound: 'logistics_shipment_not_found',
  dispatchNoteState: 'logistics_dispatch_note_state',
  /** ROL-D14 (WP6): the draft's preparer may not approve their own dispatch note (recorded terminal refusal). */
  dispatchNoteSelfApproval: 'logistics_dispatch_note_self_approval',
  eDispatchNumberInUse: 'logistics_e_dispatch_number_in_use',
  /**
   * STK-S27 (L-1..L-7): the Sales owner's customer risk gate stopped the definite shipment. Each is a recorded terminal
   * refusal; the field error `riskException` carries the exception status the gate read. Nothing was shipped.
   */
  shipmentRiskOverLimit: 'logistics_shipment_risk_over_limit',
  shipmentRiskCreditLimitNotSet: 'logistics_shipment_risk_credit_limit_not_set',
  shipmentRiskUnavailable: 'logistics_shipment_risk_unavailable',
  /** STK-S27 (L-4): the order's single-shipment risk exception was already consumed by another definite shipment. */
  shipmentRiskExceptionUsed: 'logistics_shipment_risk_exception_used',
  /**
   * WP4 (SAT-D475): the Sales over-delivery gate stopped the definite shipment — in the order's approval band an over-delivery
   * request was opened (or was already pending) and the shipment waits for its approval; in the block band it never ships.
   * Both are recorded terminal refusals (a new attempt is needed once the request is approved). Nothing was shipped.
   */
  overDeliveryApprovalPending: 'logistics_over_delivery_approval_pending',
  overDeliveryBlocked: 'logistics_over_delivery_blocked',
  /** Existing Logistics owner code: an approved, sufficient plan-excess selection is required. */
  planExcessApprovalRequired: 'logistics_plan_excess_approval_required',
  sameKeyPayloadMismatch: 'same_key_payload_mismatch',
  concurrentChange: 'concurrent_change',
  /** F-017: another command holds the order line right now; nothing was recorded, the same request may be sent again. */
  salesOrderLineBusy: 'sales_order_line_busy',
  /** Inventory owner code on a definite shipment: the label does not hold the weighed kilograms. */
  physicalStockInsufficient: 'inventory_physical_stock_insufficient',
  unsupportedUnit: 'unsupported_unit',
  serviceUnavailable: 'service_unavailable',
} as const

export type LogisticsProblemCode = (typeof LOGISTICS_PROBLEM_CODE)[keyof typeof LOGISTICS_PROBLEM_CODE]

/* ── The price-free approved-order-lines read the line picker uses ───────── */

/**
 * `GET /api/v1/logistics/loading-instructions/approved-order-lines?pageSize&cursor` (LOG-4b), under the
 * EXISTING `logistics.loading-instructions.create` grant: the APPROVED sales lines a loading instruction
 * may be opened on, as the Logistics owner answers them — identity, the customer's NAME from Cari (the trade
 * name, else the legal name; Business 5745076917: ids are not presentation), product name, unit code, the
 * exact quantity text and the requested delivery date. No price, discount or payment member EXISTS in the
 * wire type (Sinan §4, #66 5738113623: the Sevkiyatçı sees orders, never prices). Deny-first here too:
 * the decoder takes exactly these members and refuses a body carrying any other.
 */
export const APPROVED_ORDER_LINES_PATH = `${LOGISTICS_PATH}/approved-order-lines`

export interface ApprovedOrderLine {
  readonly orderId: string
  readonly documentNo: string
  readonly lineId: string
  readonly lineNo: number
  readonly customerPartyId: string
  readonly companyAccountId: string
  /** The Cari party's display name (trade name, else legal name), the Logistics owner's answer; never empty. */
  readonly customerName: string
  readonly productId: string
  readonly productVersion: string
  readonly productCode: string
  readonly productName: string
  readonly unitId: string
  readonly unitCode: string
  readonly quantity: string
  readonly requestedDeliveryDate: string | null
  readonly revision: number
  /**
   * S29: the line's open Sales shipment requests; absent when the server does not compose the request owner. A non-empty list
   * means a new instruction line must name one of them or be declared an independent shipment.
   */
  readonly openShipmentRequests?: readonly OpenShipmentRequest[]
}

/** S29: one open Sales shipment request of an order line (open quantity as exact text). */
export interface OpenShipmentRequest {
  readonly requestId: string
  readonly revision: number
  readonly openQuantity: string
  readonly requestedDate: string
  readonly deliveryAddress: string | null
}

export interface ApprovedOrderLinePage {
  readonly items: readonly ApprovedOrderLine[]
  /** null is the end of the collection. Opaque; the client never builds one. */
  readonly nextCursor: string | null
}

/* ── Primitives ───────────────────────────────────────────────────────────── */

type Obj = Record<string, unknown>

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const DATE_ONLY_RE = /^(\d{4})-(\d{2})-(\d{2})$/
const INSTANT_RE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/
/** The wire's decimal grammar (`LogisticsJson.RequireDecimalShape`): digits, one inner point, a non-zero digit. */
const DECIMAL_RE = /^[0-9]+(?:\.[0-9]+)?$/
const NON_NEGATIVE_DECIMAL_RE = /^[0-9]+(?:\.[0-9]+)?$/

/** A non-empty UUID. The all-zero UUID is not a reference to anything. */
export function isReferenceId(value: unknown): value is string {
  return typeof value === 'string' && UUID_RE.test(value) && /[1-9a-f]/i.test(value)
}

/** `YYYY-MM-DD` naming a day that exists. */
export function isDateOnly(value: unknown): value is string {
  if (typeof value !== 'string') return false
  const match = DATE_ONLY_RE.exec(value)
  if (match === null) return false
  const year = Number(match[1])
  const month = Number(match[2])
  const day = Number(match[3])
  if (year < 1 || month < 1 || month > 12 || day < 1) return false
  return day <= new Date(Date.UTC(year, month, 0)).getUTCDate()
}

/** A concurrency version: a lossless positive integer carried as a string (never a JSON number). */
export function isVersionString(value: unknown): value is string {
  return typeof value === 'string' && /^[1-9][0-9]*$/.test(value) && value.length <= LIMITS.versionText
}

const isInstant = (v: unknown): v is string => typeof v === 'string' && INSTANT_RE.test(v) && !Number.isNaN(Date.parse(v))
const isText = (v: unknown, max: number): v is string => typeof v === 'string' && v.length > 0 && v.length <= max
const isNullable = <T>(v: unknown, check: (x: unknown) => x is T): v is T | null => v === null || check(v)
/** A recorded actor: the user id the server stored (≤ 128, the column), shown as is. */
const isActor = (v: unknown): v is string => isText(v, 128)
/** A cancel reason as stored: trimmed, at most CANCEL_REASON_MAX characters. */
const isReason = (v: unknown): v is string => isText(v, CANCEL_REASON_MAX) && v.trim() === v
const isNonNegativeInt = (v: unknown, max: number): v is number =>
  typeof v === 'number' && Number.isInteger(v) && v >= 0 && v <= max
const isPositiveInt = (v: unknown, max: number): v is number => isNonNegativeInt(v, max) && v >= 1

/** A share or remainder as the server writes it: a non-negative decimal text ("0" is a value). */
export const isQuantityText = (v: unknown): v is string =>
  typeof v === 'string' && v.length <= LIMITS.decimalText && NON_NEGATIVE_DECIMAL_RE.test(v)

/** A quantity the client may send: the wire grammar with a non-zero digit. */
export const isPositiveQuantityText = (v: unknown): v is string =>
  typeof v === 'string' && v.length <= LIMITS.decimalText && DECIMAL_RE.test(v) && /[1-9]/.test(v)

export type QuantityInputError = 'required' | 'invalid' | 'ambiguous-separator' | 'not-positive' | 'scale' | 'too-wide'

export type QuantityInput =
  | { readonly ok: true; readonly value: string }
  | { readonly ok: false; readonly error: QuantityInputError }

/**
 * Read what a person typed into a quantity field, without guessing and without a JS number.
 * `,` and `.` are both accepted as THE decimal separator; `1.000` with a short integer part is
 * refused as ambiguous (one thousand or one?). The client-side scale (≤ 3, Ö2's kg cap) and width
 * (≤ 15 integer digits, the column) checks only spare a round trip: the server decides (#350 P2-1).
 */
export function parseQuantityInput(raw: string): QuantityInput {
  const text = raw.trim()
  if (text.length === 0) return { ok: false, error: 'required' }
  const match = /^([0-9]+)(?:([.,])([0-9]+))?$/.exec(text)
  if (match === null) return { ok: false, error: 'invalid' }
  const integerDigits = match[1]
  const separator = match[2]
  const fractionDigits = match[3] ?? ''
  if (separator === '.' && fractionDigits.length === 3 && integerDigits.length <= 3) {
    return { ok: false, error: 'ambiguous-separator' }
  }
  const integer = integerDigits.replace(/^0+(?=\d)/, '')
  const fraction = fractionDigits.replace(/0+$/, '')
  const value = fraction.length > 0 ? `${integer}.${fraction}` : integer
  if (!/[1-9]/.test(value)) return { ok: false, error: 'not-positive' }
  if (fraction.length > LIMITS.kilogramScale) return { ok: false, error: 'scale' }
  if (integer.replace(/^0+/, '').length > LIMITS.integerDigits) return { ok: false, error: 'too-wide' }
  return { ok: true, value }
}

/** Exactly these members, all present. A missing nullable is as wrong as an extra one. */
function exact(value: unknown, keys: readonly string[]): Obj | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const obj = value as Obj
  const own = Object.keys(obj)
  if (own.length !== keys.length) return null
  for (const key of keys) if (!Object.hasOwn(obj, key)) return null
  return obj
}

/* ── Decoding ─────────────────────────────────────────────────────────────── */

const SUMMARY_KEYS = [
  'id', 'companyId', 'status', 'version', 'customerPartyId', 'companyAccountId', 'effectiveOn',
  'createdAtUtc', 'updatedAtUtc', 'lineCount', 'cancelledBy', 'cancelledAtUtc', 'cancelReason', 'unloadRecord',
  'closedBy', 'closedAtUtc', 'closeReason',
] as const

/**
 * F-020's shape, as the store's check pins it (CK_LoadingInstructions_Cancel): a Cancelled instruction carries its canceller,
 * time and reason; a Draft or Issued one carries none of them. A partial or misplaced cancel record is not shown.
 */
export function decodeInstructionSummary(value: unknown): InstructionSummary | null {
  const o = exact(value, SUMMARY_KEYS)
  if (
    o === null ||
    !isReferenceId(o.id) ||
    !isReferenceId(o.companyId) ||
    typeof o.status !== 'string' ||
    !INSTRUCTION_STATUSES.includes(o.status) ||
    !isVersionString(o.version) ||
    !isReferenceId(o.customerPartyId) ||
    !isReferenceId(o.companyAccountId) ||
    !isDateOnly(o.effectiveOn) ||
    !isInstant(o.createdAtUtc) ||
    !isInstant(o.updatedAtUtc) ||
    !isPositiveInt(o.lineCount, LIMITS.lines) ||
    !isNullable(o.cancelledBy, isActor) ||
    !isNullable(o.cancelledAtUtc, isInstant) ||
    !isNullable(o.cancelReason, isReason) ||
    typeof o.unloadRecord !== 'string' ||
    !UNLOAD_RECORDS.includes(o.unloadRecord) ||
    !isNullable(o.closedBy, isActor) ||
    !isNullable(o.closedAtUtc, isInstant) ||
    !isNullable(o.closeReason, isReason)
  ) {
    return null
  }
  const cancelled = o.cancelledBy !== null && o.cancelledAtUtc !== null && o.cancelReason !== null
  const notCancelled = o.cancelledBy === null && o.cancelledAtUtc === null && o.cancelReason === null
  if (o.status === INSTRUCTION_STATUS.cancelled ? !cancelled : !notCancelled) return null
  // LOJ-D17: only a cancelled instruction has an unload to record.
  if (o.status !== INSTRUCTION_STATUS.cancelled && o.unloadRecord !== UNLOAD_RECORD.notApplicable) return null
  // SAT-D539: the three close marks come together, and only on an Issued instruction.
  const closed = o.closedBy !== null && o.closedAtUtc !== null && o.closeReason !== null
  if (!closed && (o.closedBy !== null || o.closedAtUtc !== null || o.closeReason !== null)) return null
  if (closed && o.status !== INSTRUCTION_STATUS.issued) return null
  return {
    id: o.id,
    companyId: o.companyId,
    status: o.status as InstructionStatus,
    version: o.version,
    customerPartyId: o.customerPartyId,
    companyAccountId: o.companyAccountId,
    effectiveOn: o.effectiveOn,
    createdAtUtc: o.createdAtUtc,
    updatedAtUtc: o.updatedAtUtc,
    lineCount: o.lineCount,
    cancelledBy: o.cancelledBy,
    cancelledAtUtc: o.cancelledAtUtc,
    cancelReason: o.cancelReason,
    unloadRecord: o.unloadRecord as UnloadRecord,
    closedBy: o.closedBy,
    closedAtUtc: o.closedAtUtc,
    closeReason: o.closeReason,
  }
}

const LINE_KEYS = [
  'lineId', 'lineNo', 'sourceOrderId', 'sourceOrderLineId', 'sourceOrderRevision', 'productId', 'unitId',
  'instructed', 'loaded', 'shipped', 'delivered', 'remainingToLoad', 'loadedNotShipped', 'shippedNotDelivered', 'isBlocked',
] as const

/** The optional members present on `value` (`JsonIgnore(WhenWritingNull)` on the server: absent, never null). */
const presentOptional = (value: unknown, keys: readonly string[]): string[] =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? keys.filter((key) => Object.hasOwn(value, key)) : []

function decodeLine(value: unknown): InstructionLine | null {
  const optional = presentOptional(value, ['approvedPlanExcess', 'loadedKg', 'shippedKg', 'salesShipmentRequestId', 'independentShipment',
    'toleratedWeighingExcess'])
  const hasRequest = optional.includes('salesShipmentRequestId')
  const hasIndependent = optional.includes('independentShipment')
  // S29: one request or the independent declaration, never both.
  if (hasRequest && hasIndependent) return null
  const hasExcess = optional.includes('approvedPlanExcess')
  const hasKg = optional.includes('loadedKg')
  const hasTolerated = optional.includes('toleratedWeighingExcess')
  // AK-4: the two physical-kg members travel together (a piece line) or not at all (a kg line).
  if (hasKg !== optional.includes('shippedKg')) return null
  const o = exact(value, [...LINE_KEYS, ...optional])
  if (
    o === null ||
    !isReferenceId(o.lineId) ||
    !isPositiveInt(o.lineNo, LIMITS.lines) ||
    !isReferenceId(o.sourceOrderId) ||
    !isReferenceId(o.sourceOrderLineId) ||
    !isNonNegativeInt(o.sourceOrderRevision, Number.MAX_SAFE_INTEGER) ||
    !isReferenceId(o.productId) ||
    !isReferenceId(o.unitId) ||
    !isPositiveQuantityText(o.instructed) ||
    !isQuantityText(o.loaded) ||
    !isQuantityText(o.shipped) ||
    !isQuantityText(o.delivered) ||
    !isQuantityText(o.remainingToLoad) ||
    !isQuantityText(o.loadedNotShipped) ||
    !isQuantityText(o.shippedNotDelivered) ||
    typeof o.isBlocked !== 'boolean' ||
    hasExcess && !isPositiveQuantityText(o.approvedPlanExcess) ||
    hasTolerated && !isPositiveQuantityText(o.toleratedWeighingExcess) ||
    hasKg && (!isQuantityText(o.loadedKg) || !isQuantityText(o.shippedKg)) ||
    hasRequest && !isReferenceId(o.salesShipmentRequestId) ||
    hasIndependent && o.independentShipment !== true
  ) {
    return null
  }
  return {
    lineId: o.lineId,
    lineNo: o.lineNo,
    sourceOrderId: o.sourceOrderId,
    sourceOrderLineId: o.sourceOrderLineId,
    sourceOrderRevision: o.sourceOrderRevision,
    productId: o.productId,
    unitId: o.unitId,
    instructed: o.instructed,
    loaded: o.loaded,
    shipped: o.shipped,
    delivered: o.delivered,
    remainingToLoad: o.remainingToLoad,
    loadedNotShipped: o.loadedNotShipped,
    shippedNotDelivered: o.shippedNotDelivered,
    isBlocked: o.isBlocked,
    ...(hasExcess ? { approvedPlanExcess: o.approvedPlanExcess as string } : {}),
    ...(hasKg ? { loadedKg: o.loadedKg as string, shippedKg: o.shippedKg as string } : {}),
    ...(hasRequest ? { salesShipmentRequestId: o.salesShipmentRequestId as string } : {}),
    ...(hasIndependent ? { independentShipment: true as const } : {}),
    ...(hasTolerated ? { toleratedWeighingExcess: o.toleratedWeighingExcess as string } : {}),
  }
}

const SHARE_KEYS = [
  'shareId', 'lineId', 'kind', 'quantity', 'measurement', 'sourceShipmentId', 'recordedAtUtc', 'recordedBy',
] as const

function decodeShare(value: unknown): LoadingShare | null {
  const hasKg = presentOptional(value, ['quantityKg']).length > 0
  // KIM-D66: a kg line's shipped pieces.
  const hasPieces = presentOptional(value, ['pieceCount']).length > 0
  const o = exact(value, [...SHARE_KEYS, ...(hasKg ? ['quantityKg'] : []), ...(hasPieces ? ['pieceCount'] : [])])
  if (
    o === null ||
    !isReferenceId(o.shareId) ||
    !isReferenceId(o.lineId) ||
    typeof o.kind !== 'string' ||
    !SHARE_KINDS.includes(o.kind) ||
    !isPositiveQuantityText(o.quantity) ||
    !isNullable(o.measurement, (v): v is string => typeof v === 'string' && MEASUREMENTS.includes(v)) ||
    !isNullable(o.sourceShipmentId, isReferenceId) ||
    !isInstant(o.recordedAtUtc) ||
    !isNullable(o.recordedBy, isActor) ||
    hasKg && !isPositiveQuantityText(o.quantityKg) ||
    hasPieces && (hasKg || !isPositiveInt(o.pieceCount, 2147483647))
  ) {
    return null
  }
  // A load names how it was measured; a shipment names neither; a delivery names its source shipment.
  const kind = o.kind as ShareKind
  if (kind === SHARE_KIND.loaded && (o.measurement === null || o.sourceShipmentId !== null)) return null
  if (kind === SHARE_KIND.shipped && (o.measurement !== null || o.sourceShipmentId !== null)) return null
  if (kind === SHARE_KIND.delivered && (o.measurement !== null || o.sourceShipmentId === null)) return null
  if (kind === SHARE_KIND.shipmentCancelled && (o.measurement !== null || o.sourceShipmentId !== null)) return null
  // AK-4: only a load or a shipment carries physical kg; a delivery never does.
  if (hasKg && kind === SHARE_KIND.delivered) return null
  if (hasPieces && kind !== SHARE_KIND.shipped && kind !== SHARE_KIND.shipmentCancelled) return null
  return {
    shareId: o.shareId,
    lineId: o.lineId,
    kind,
    quantity: o.quantity,
    measurement: o.measurement as Measurement | null,
    sourceShipmentId: o.sourceShipmentId,
    recordedAtUtc: o.recordedAtUtc,
    recordedBy: o.recordedBy,
    ...(hasKg ? { quantityKg: o.quantityKg as string } : {}),
    ...(hasPieces ? { pieceCount: o.pieceCount as number } : {}),
  }
}

const WEIGHING_KEYS = [
  'weighingId', 'direction', 'firstWeighingKg', 'secondWeighingKg', 'tareKg', 'grossKg', 'netKg', 'loadedKgAtWeighing',
  'differenceKg', 'recordedBy', 'recordedAtUtc',
] as const

const SIGNED_QUANTITY_RE = /^-?[0-9]+(?:\.[0-9]+)?$/

/**
 * The weighbridge record, taken as the backend wrote it. The consumer checks are identity checks only — the
 * tare and gross are the first / second weighing the direction names — never a recalculation of net or difference.
 */
export function decodeWeighing(value: unknown): InstructionWeighing | null {
  const o = exact(value, WEIGHING_KEYS)
  if (
    o === null ||
    !isReferenceId(o.weighingId) ||
    typeof o.direction !== 'string' ||
    !WEIGHING_DIRECTIONS.includes(o.direction) ||
    !isPositiveQuantityText(o.firstWeighingKg) ||
    !isPositiveQuantityText(o.secondWeighingKg) ||
    !isPositiveQuantityText(o.tareKg) ||
    !isPositiveQuantityText(o.grossKg) ||
    !isPositiveQuantityText(o.netKg) ||
    !isQuantityText(o.loadedKgAtWeighing) ||
    typeof o.differenceKg !== 'string' ||
    o.differenceKg.length > LIMITS.decimalText ||
    !SIGNED_QUANTITY_RE.test(o.differenceKg) ||
    !isText(o.recordedBy, 128) ||
    !isInstant(o.recordedAtUtc)
  ) {
    return null
  }
  const tareFirst = o.direction === WEIGHING_DIRECTION.tareFirst
  if (o.tareKg !== (tareFirst ? o.firstWeighingKg : o.secondWeighingKg) || o.grossKg !== (tareFirst ? o.secondWeighingKg : o.firstWeighingKg)) {
    return null
  }
  return {
    weighingId: o.weighingId,
    direction: o.direction as WeighingDirection,
    firstWeighingKg: o.firstWeighingKg,
    secondWeighingKg: o.secondWeighingKg,
    tareKg: o.tareKg,
    grossKg: o.grossKg,
    netKg: o.netKg,
    loadedKgAtWeighing: o.loadedKgAtWeighing,
    differenceKg: o.differenceKg,
    recordedBy: o.recordedBy,
    recordedAtUtc: o.recordedAtUtc,
  }
}

const UNLOAD_WEIGHING_KEYS = [
  'weighingId', 'direction', 'firstWeighingKg', 'secondWeighingKg', 'tareKg', 'grossKg', 'netKg', 'loadedKgAtCancel',
  'differenceKg', 'differenceWarning', 'recordedBy', 'recordedAtUtc',
] as const

const ZERO_QUANTITY_RE = /^0+(?:\.0+)?$/

/**
 * The unload weighing (LOJ-D17), taken as the backend wrote it. Identity checks only — the tare and gross are the weighings the
 * direction names, goods were loaded, and the warning is raised exactly when the backend's difference is not zero (no threshold
 * is configured) — never a recalculation of net or difference.
 */
export function decodeUnloadWeighing(value: unknown): InstructionUnloadWeighing | null {
  const o = exact(value, UNLOAD_WEIGHING_KEYS)
  if (
    o === null ||
    !isReferenceId(o.weighingId) ||
    typeof o.direction !== 'string' ||
    !WEIGHING_DIRECTIONS.includes(o.direction) ||
    !isPositiveQuantityText(o.firstWeighingKg) ||
    !isPositiveQuantityText(o.secondWeighingKg) ||
    !isPositiveQuantityText(o.tareKg) ||
    !isPositiveQuantityText(o.grossKg) ||
    !isPositiveQuantityText(o.netKg) ||
    !isPositiveQuantityText(o.loadedKgAtCancel) ||
    typeof o.differenceKg !== 'string' ||
    o.differenceKg.length > LIMITS.decimalText ||
    !SIGNED_QUANTITY_RE.test(o.differenceKg) ||
    typeof o.differenceWarning !== 'boolean' ||
    !isText(o.recordedBy, 128) ||
    !isInstant(o.recordedAtUtc)
  ) {
    return null
  }
  const tareFirst = o.direction === WEIGHING_DIRECTION.tareFirst
  if (o.tareKg !== (tareFirst ? o.firstWeighingKg : o.secondWeighingKg) || o.grossKg !== (tareFirst ? o.secondWeighingKg : o.firstWeighingKg)) {
    return null
  }
  if (o.differenceWarning === ZERO_QUANTITY_RE.test(o.differenceKg.replace(/^-/, ''))) return null
  return {
    weighingId: o.weighingId,
    direction: o.direction as WeighingDirection,
    firstWeighingKg: o.firstWeighingKg,
    secondWeighingKg: o.secondWeighingKg,
    tareKg: o.tareKg,
    grossKg: o.grossKg,
    netKg: o.netKg,
    loadedKgAtCancel: o.loadedKgAtCancel,
    differenceKg: o.differenceKg,
    differenceWarning: o.differenceWarning,
    recordedBy: o.recordedBy,
    recordedAtUtc: o.recordedAtUtc,
  }
}

const DISPATCH_NOTE_LINE_KEYS = [
  'lineNo', 'shipmentId', 'instructionLineId', 'sourceOrderId', 'sourceOrderLineId', 'productId', 'unitId', 'quantity',
] as const

function decodeDispatchNoteLine(value: unknown): DispatchNoteLine | null {
  const hasKg = presentOptional(value, ['quantityKg']).length > 0
  // KIM-D66: a kg line's shipped pieces.
  const hasPieces = presentOptional(value, ['pieceCount']).length > 0
  const o = exact(value, [...DISPATCH_NOTE_LINE_KEYS, ...(hasKg ? ['quantityKg'] : []), ...(hasPieces ? ['pieceCount'] : [])])
  if (
    o === null ||
    !isPositiveInt(o.lineNo, LIMITS.lines) ||
    !isReferenceId(o.shipmentId) ||
    !isReferenceId(o.instructionLineId) ||
    !isReferenceId(o.sourceOrderId) ||
    !isReferenceId(o.sourceOrderLineId) ||
    !isReferenceId(o.productId) ||
    !isReferenceId(o.unitId) ||
    !isPositiveQuantityText(o.quantity) ||
    hasKg && !isPositiveQuantityText(o.quantityKg) ||
    hasPieces && (hasKg || !isPositiveInt(o.pieceCount, 2147483647))
  ) {
    return null
  }
  return {
    lineNo: o.lineNo,
    shipmentId: o.shipmentId,
    instructionLineId: o.instructionLineId,
    sourceOrderId: o.sourceOrderId,
    sourceOrderLineId: o.sourceOrderLineId,
    productId: o.productId,
    unitId: o.unitId,
    quantity: o.quantity,
    ...(hasKg ? { quantityKg: o.quantityKg as string } : {}),
    ...(hasPieces ? { pieceCount: o.pieceCount as number } : {}),
  }
}

const DISPATCH_NOTE_KEYS = [
  'dispatchNoteId', 'status', 'number', 'createdBy', 'createdAtUtc', 'approvedBy', 'approvedAtUtc', 'cancelledBy', 'cancelledAtUtc',
  'cancelReason', 'eDispatchNumber', 'lines',
] as const

const isNumberText = (v: unknown): v is string => isText(v, 32)
const isEDispatchNumber = (v: unknown): v is string => typeof v === 'string' && E_DISPATCH_NUMBER_PATTERN.test(v)

/**
 * The lifecycle shape, member by member: a Draft carries nothing of approval or cancellation; an Approved note has its number,
 * approver and time (and maybe its e-İrsaliye number); a Cancelled note has its canceller, time and reason, and keeps the
 * number / approval / e-İrsaliye number only when it had been approved.
 */
export function decodeDispatchNote(value: unknown): DispatchNote | null {
  const o = exact(value, DISPATCH_NOTE_KEYS)
  if (
    o === null ||
    !isReferenceId(o.dispatchNoteId) ||
    typeof o.status !== 'string' ||
    !DISPATCH_NOTE_STATUSES.includes(o.status) ||
    !isNullable(o.number, isNumberText) ||
    !isActor(o.createdBy) ||
    !isInstant(o.createdAtUtc) ||
    !isNullable(o.approvedBy, isActor) ||
    !isNullable(o.approvedAtUtc, isInstant) ||
    !isNullable(o.cancelledBy, isActor) ||
    !isNullable(o.cancelledAtUtc, isInstant) ||
    !isNullable(o.cancelReason, isReason) ||
    !isNullable(o.eDispatchNumber, isEDispatchNumber) ||
    !Array.isArray(o.lines) ||
    o.lines.length === 0 ||
    o.lines.length > LIMITS.lines
  ) {
    return null
  }
  const approved = o.number !== null && o.approvedBy !== null && o.approvedAtUtc !== null
  const notApproved = o.number === null && o.approvedBy === null && o.approvedAtUtc === null
  const cancelled = o.cancelledBy !== null && o.cancelledAtUtc !== null && o.cancelReason !== null
  const notCancelled = o.cancelledBy === null && o.cancelledAtUtc === null && o.cancelReason === null
  const shapeHolds =
    (approved || notApproved) &&
    (cancelled || notCancelled) &&
    (o.eDispatchNumber === null || approved) &&
    ((o.status === DISPATCH_NOTE_STATUS.draft && notApproved && notCancelled) ||
      (o.status === DISPATCH_NOTE_STATUS.approved && approved && notCancelled) ||
      (o.status === DISPATCH_NOTE_STATUS.cancelled && cancelled))
  if (!shapeHolds) return null
  const lines: DispatchNoteLine[] = []
  for (const [index, entry] of o.lines.entries()) {
    const line = decodeDispatchNoteLine(entry)
    if (line === null || line.lineNo !== index + 1) return null
    lines.push(line)
  }
  return {
    dispatchNoteId: o.dispatchNoteId,
    status: o.status as DispatchNoteStatus,
    number: o.number,
    createdBy: o.createdBy,
    createdAtUtc: o.createdAtUtc,
    approvedBy: o.approvedBy,
    approvedAtUtc: o.approvedAtUtc,
    cancelledBy: o.cancelledBy,
    cancelledAtUtc: o.cancelledAtUtc,
    cancelReason: o.cancelReason,
    eDispatchNumber: o.eDispatchNumber,
    lines,
  }
}

/**
 * The dispatch-note drafts, checked against the instruction they came with (identity checks, never a recalculation): every
 * line names a definite shipment of THIS instruction, on the line and with the quantity text that shipment has, under that
 * line's order binding, product and unit — and no shipment appears twice across the NON-CANCELLED notes (AT-055: a shipment
 * is linked to at most one live dispatch note; a cancelled note released its shipments). An ERP number or an e-İrsaliye number
 * appears on at most one note. An answer breaking any of it is not shown.
 */
function decodeDispatchNotes(value: unknown, lines: readonly InstructionLine[], shares: readonly LoadingShare[]): DispatchNote[] | null {
  if (!Array.isArray(value)) return null
  const notes: DispatchNote[] = []
  const noteIds = new Set<string>()
  const numbers = new Set<string>()
  const linked = new Set<string>()
  for (const entry of value) {
    const note = decodeDispatchNote(entry)
    if (note === null || noteIds.has(note.dispatchNoteId)) return null
    noteIds.add(note.dispatchNoteId)
    for (const number of [note.number === null ? null : `n:${note.number}`, note.eDispatchNumber === null ? null : `e:${note.eDispatchNumber}`]) {
      if (number === null) continue
      if (numbers.has(number)) return null
      numbers.add(number)
    }
    const live = note.status !== DISPATCH_NOTE_STATUS.cancelled
    for (const line of note.lines) {
      const shipment = shares.find((share) => share.shareId === line.shipmentId)
      const source = lines.find((candidate) => candidate.lineId === line.instructionLineId)
      if (
        (live && linked.has(line.shipmentId)) ||
        shipment === undefined ||
        // Only a cancelled note may still name a cancelled shipment.
        (shipment.kind !== SHARE_KIND.shipped && (live || shipment.kind !== SHARE_KIND.shipmentCancelled)) ||
        shipment.lineId !== line.instructionLineId ||
        shipment.quantity !== line.quantity ||
        // AK-4: the note line carries the shipment's own physical kg, nothing else.
        shipment.quantityKg !== line.quantityKg ||
        shipment.pieceCount !== line.pieceCount ||
        source === undefined ||
        source.sourceOrderId !== line.sourceOrderId ||
        source.sourceOrderLineId !== line.sourceOrderLineId ||
        source.productId !== line.productId ||
        source.unitId !== line.unitId
      ) {
        return null
      }
      if (live) linked.add(line.shipmentId)
    }
    notes.push(note)
  }
  return notes
}

/** The live (non-cancelled) dispatch note a shipment is on (AT-055), or null while it is on none — a cancelled note released it. */
export function dispatchNoteOf(detail: InstructionDetail, shipmentId: string): DispatchNote | null {
  return detail.dispatchNotes.find((note) => note.status !== DISPATCH_NOTE_STATUS.cancelled
    && note.lines.some((line) => line.shipmentId === shipmentId)) ?? null
}

/** `expectedId`: the record the caller asked for. A detail of another record is not an answer. */
export function decodeInstructionDetail(value: unknown, expectedId: string | null): InstructionDetail | null {
  const o = exact(value, ['instruction', 'lines', 'shares', 'weighing', 'dispatchNotes', 'unloadWeighing'])
  if (o === null) return null
  const instruction = decodeInstructionSummary(o.instruction)
  if (instruction === null || (expectedId !== null && instruction.id !== expectedId)) return null
  if (!Array.isArray(o.lines) || o.lines.length !== instruction.lineCount || !Array.isArray(o.shares)) return null
  const lines: InstructionLine[] = []
  const lineIds = new Set<string>()
  const lineNos = new Set<number>()
  for (const entry of o.lines) {
    const line = decodeLine(entry)
    if (line === null || lineIds.has(line.lineId) || lineNos.has(line.lineNo)) return null
    lineIds.add(line.lineId)
    lineNos.add(line.lineNo)
    lines.push(line)
  }
  const shares: LoadingShare[] = []
  const shareIds = new Set<string>()
  for (const entry of o.shares) {
    const share = decodeShare(entry)
    // A share of a line the instruction does not have is not this instruction's.
    if (share === null || shareIds.has(share.shareId) || !lineIds.has(share.lineId)) return null
    // AK-4: physical kg belongs to a piece line's shares only; a kg line's share carrying it is not the backend's answer.
    if (share.quantityKg !== undefined && !isPieceLine(lines.find((line) => line.lineId === share.lineId)!)) return null
    shareIds.add(share.shareId)
    shares.push(share)
  }
  let weighing: InstructionWeighing | null = null
  if (o.weighing !== null) {
    weighing = decodeWeighing(o.weighing)
    // A weighbridge record is taken on an issued instruction and is kept when that instruction is cancelled (LOJ-D7); a Draft has none.
    if (weighing === null || instruction.status === INSTRUCTION_STATUS.draft) return null
  }
  // F-020 / LOJ-D8: an instruction with a recorded shipment cannot be cancelled, so a cancelled one carries loads only.
  if (instruction.status === INSTRUCTION_STATUS.cancelled && shares.some((share) => share.kind !== SHARE_KIND.loaded)) return null
  const dispatchNotes = decodeDispatchNotes(o.dispatchNotes, lines, shares)
  if (dispatchNotes === null) return null
  // LOJ-D17: the record is there exactly when the summary says Recorded; Missing / Recorded need loaded goods on a cancelled
  // instruction, and a cancelled instruction with loaded goods is never NotApplicable.
  let unloadWeighing: InstructionUnloadWeighing | null = null
  if (o.unloadWeighing !== null) {
    unloadWeighing = decodeUnloadWeighing(o.unloadWeighing)
    if (unloadWeighing === null) return null
  }
  if ((unloadWeighing !== null) !== (instruction.unloadRecord === UNLOAD_RECORD.recorded)) return null
  const anyLoaded = lines.some((line) => !ZERO_QUANTITY_RE.test(line.loaded))
  if (instruction.status === INSTRUCTION_STATUS.cancelled && anyLoaded !== (instruction.unloadRecord !== UNLOAD_RECORD.notApplicable)) return null
  return { instruction, lines, shares, weighing, dispatchNotes, unloadWeighing }
}

export function decodeInstructionMutation(value: unknown): InstructionMutation | null {
  const o = exact(value, ['detail', 'isReplay', 'originalCorrelationId'])
  if (o === null || typeof o.isReplay !== 'boolean' || !isText(o.originalCorrelationId, 200)) return null
  const detail = decodeInstructionDetail(o.detail, null)
  if (detail === null) return null
  return { detail, isReplay: o.isReplay, originalCorrelationId: o.originalCorrelationId }
}

export function decodeInstructionPage(value: unknown): InstructionPage | null {
  const o = exact(value, ['items', 'nextCursor'])
  if (o === null || !Array.isArray(o.items) || !isNullable(o.nextCursor, (v): v is string => isText(v, LIMITS.cursor))) {
    return null
  }
  const items: InstructionSummary[] = []
  const ids = new Set<string>()
  for (const entry of o.items) {
    const item = decodeInstructionSummary(entry)
    if (item === null || ids.has(item.id)) return null
    ids.add(item.id)
    items.push(item)
  }
  return { items, nextCursor: o.nextCursor }
}

/**
 * A problem body, read leniently: platform 401/403/404 may be plain ProblemDetails with extra
 * members and no `code`. Only what the contract names is taken; a body that is not a problem
 * at all yields null — the status still speaks.
 */
export function decodeProblem(value: unknown, status: number): LogisticsProblem | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const o = value as Obj
  if (o.status !== undefined && o.status !== status) return null
  const errors: LogisticsFieldError[] = []
  if (Array.isArray(o.errors)) {
    for (const entry of o.errors) {
      if (typeof entry !== 'object' || entry === null) continue
      const e = entry as Obj
      if (typeof e.field === 'string' && typeof e.code === 'string') errors.push({ field: e.field, code: e.code })
    }
  }
  const detail = decodePhysicalStockRefusalDetail(o.detail, status)
  return {
    status,
    title: typeof o.title === 'string' ? o.title : '',
    code: typeof o.code === 'string' ? o.code : null,
    correlationId: typeof o.correlationId === 'string' ? o.correlationId : null,
    errors,
    ...(detail === null ? {} : { detail }),
  }
}

/** Display authoritative text verbatim. No quantity arithmetic or interpretation of other problem details. */
export function decodePhysicalStockRefusalDetail(value: unknown, status: number): string | null {
  if (status !== 409 || typeof value !== 'string' || value.length > 128) return null
  const match = /^Sistemde (-?(?:0|[1-9][0-9]{0,14})(?:\.[0-9]{0,2}[1-9])?) kg var, ((?:0|[1-9][0-9]{0,14})(?:\.[0-9]{0,2}[1-9])?) kg istendi\.$/u.exec(value)
  return match !== null && match[0] === value && match[1] !== '-0' && match[2] !== '0' ? value : null
}

/* ── The approved-order-lines read ───────────────────────────────────────── */

export const APPROVED_ORDER_LINE_KEYS = [
  'orderId', 'documentNo', 'lineId', 'lineNo', 'customerPartyId', 'companyAccountId', 'customerName', 'productId', 'productVersion',
  'productCode', 'productName', 'unitId', 'unitCode', 'quantity', 'requestedDeliveryDate', 'revision',
] as const

const isOwnerVersion = (v: unknown): v is string => typeof v === 'string' && v.trim().length > 0 && v.length <= 128

/** Exactly the sixteen members; a body with any other member (a price, a discount, a payment term) is refused. */
function decodeOpenShipmentRequest(value: unknown): OpenShipmentRequest | null {
  const o = exact(value, ['requestId', 'revision', 'openQuantity', 'requestedDate', 'deliveryAddress'])
  if (o === null || !isReferenceId(o.requestId) || !isPositiveInt(o.revision, Number.MAX_SAFE_INTEGER)
    || !isPositiveQuantityText(o.openQuantity) || !isDateOnly(o.requestedDate)
    || !isNullable(o.deliveryAddress, (v): v is string => isText(v, 1000))) return null
  return { requestId: o.requestId, revision: o.revision, openQuantity: o.openQuantity, requestedDate: o.requestedDate,
    deliveryAddress: o.deliveryAddress }
}

export function decodeApprovedOrderLine(value: unknown): ApprovedOrderLine | null {
  const hasRequests = presentOptional(value, ['openShipmentRequests']).length > 0
  const o = exact(value, hasRequests ? [...APPROVED_ORDER_LINE_KEYS, 'openShipmentRequests'] : APPROVED_ORDER_LINE_KEYS)
  let openShipmentRequests: OpenShipmentRequest[] | undefined
  if (o !== null && hasRequests) {
    if (!Array.isArray(o.openShipmentRequests)) return null
    openShipmentRequests = []
    for (const entry of o.openShipmentRequests) {
      const request = decodeOpenShipmentRequest(entry)
      if (request === null || openShipmentRequests.some((seen) => seen.requestId === request.requestId)) return null
      openShipmentRequests.push(request)
    }
  }
  if (
    o === null ||
    !isReferenceId(o.orderId) ||
    !isText(o.documentNo, 200) ||
    !isReferenceId(o.lineId) ||
    !isPositiveInt(o.lineNo, LIMITS.lines) ||
    !isReferenceId(o.customerPartyId) ||
    !isReferenceId(o.companyAccountId) ||
    !isText(o.customerName, 400) ||
    !isReferenceId(o.productId) ||
    !isOwnerVersion(o.productVersion) ||
    !isText(o.productCode, 200) ||
    !isText(o.productName, 500) ||
    !isReferenceId(o.unitId) ||
    !isText(o.unitCode, 64) ||
    !isPositiveQuantityText(o.quantity) ||
    !isNullable(o.requestedDeliveryDate, isDateOnly) ||
    !isNonNegativeInt(o.revision, Number.MAX_SAFE_INTEGER)
  ) {
    return null
  }
  return {
    orderId: o.orderId,
    documentNo: o.documentNo,
    lineId: o.lineId,
    lineNo: o.lineNo,
    customerPartyId: o.customerPartyId,
    companyAccountId: o.companyAccountId,
    customerName: o.customerName,
    productId: o.productId,
    productVersion: o.productVersion,
    productCode: o.productCode,
    productName: o.productName,
    unitId: o.unitId,
    unitCode: o.unitCode,
    quantity: o.quantity,
    requestedDeliveryDate: o.requestedDeliveryDate,
    revision: o.revision,
    ...(openShipmentRequests === undefined ? {} : { openShipmentRequests }),
  }
}

export function decodeApprovedOrderLinePage(value: unknown): ApprovedOrderLinePage | null {
  const o = exact(value, ['items', 'nextCursor'])
  if (o === null || !Array.isArray(o.items) || !isNullable(o.nextCursor, (v): v is string => isText(v, LIMITS.cursor))) {
    return null
  }
  const items: ApprovedOrderLine[] = []
  const ids = new Set<string>()
  for (const entry of o.items) {
    const item = decodeApprovedOrderLine(entry)
    if (item === null || ids.has(item.lineId)) return null
    ids.add(item.lineId)
    items.push(item)
  }
  return { items, nextCursor: o.nextCursor }
}

/* ── AT-055: the dispatch-note drafts of one Sales order (the S-04 link) ─── */

export interface SalesOrderDispatchNoteLine {
  readonly lineNo: number
  readonly sourceOrderLineId: string
  readonly shipmentId: string
  readonly unitId: string
  readonly quantity: string
}

export interface SalesOrderDispatchNote {
  readonly dispatchNoteId: string
  readonly instructionId: string
  readonly status: DispatchNoteStatus
  readonly number: string | null
  readonly eDispatchNumber: string | null
  readonly createdAtUtc: string
  readonly lines: readonly SalesOrderDispatchNoteLine[]
}

export interface SalesOrderDispatchNotes {
  readonly salesOrderId: string
  readonly items: readonly SalesOrderDispatchNote[]
  /** true: the list stopped at the server's cap (never a silent cut). */
  readonly hasMore: boolean
}

/** `expectedOrderId`: the order asked for; an answer about another order is not this one's. */
export function decodeSalesOrderDispatchNotes(value: unknown, expectedOrderId: string): SalesOrderDispatchNotes | null {
  const o = exact(value, ['salesOrderId', 'items', 'hasMore'])
  if (o === null || o.salesOrderId !== expectedOrderId || !Array.isArray(o.items) || typeof o.hasMore !== 'boolean') return null
  const items: SalesOrderDispatchNote[] = []
  const ids = new Set<string>()
  for (const entry of o.items) {
    const item = exact(entry, ['dispatchNoteId', 'instructionId', 'status', 'number', 'eDispatchNumber', 'createdAtUtc', 'lines'])
    if (
      item === null ||
      !isReferenceId(item.dispatchNoteId) ||
      ids.has(item.dispatchNoteId) ||
      !isReferenceId(item.instructionId) ||
      typeof item.status !== 'string' ||
      !DISPATCH_NOTE_STATUSES.includes(item.status) ||
      !isNullable(item.number, isNumberText) ||
      !isNullable(item.eDispatchNumber, isEDispatchNumber) ||
      (item.status === DISPATCH_NOTE_STATUS.draft && item.number !== null) ||
      (item.status === DISPATCH_NOTE_STATUS.approved && item.number === null) ||
      (item.eDispatchNumber !== null && item.number === null) ||
      !isInstant(item.createdAtUtc) ||
      !Array.isArray(item.lines) ||
      item.lines.length === 0
    ) {
      return null
    }
    const lines: SalesOrderDispatchNoteLine[] = []
    for (const raw of item.lines) {
      const line = exact(raw, ['lineNo', 'sourceOrderLineId', 'shipmentId', 'unitId', 'quantity'])
      if (
        line === null ||
        !isPositiveInt(line.lineNo, LIMITS.lines) ||
        !isReferenceId(line.sourceOrderLineId) ||
        !isReferenceId(line.shipmentId) ||
        !isReferenceId(line.unitId) ||
        !isPositiveQuantityText(line.quantity)
      ) {
        return null
      }
      lines.push({ lineNo: line.lineNo, sourceOrderLineId: line.sourceOrderLineId, shipmentId: line.shipmentId, unitId: line.unitId, quantity: line.quantity })
    }
    ids.add(item.dispatchNoteId)
    items.push({ dispatchNoteId: item.dispatchNoteId, instructionId: item.instructionId, status: item.status as DispatchNoteStatus,
      number: item.number, eDispatchNumber: item.eDispatchNumber, createdAtUtc: item.createdAtUtc, lines })
  }
  return { salesOrderId: o.salesOrderId, items, hasMore: o.hasMore }
}

/** Exact decimal text → scaled BigInt (no JS number, Ö2); null when the text is not a plain decimal. */
function scaledDecimal(text: string, scale: number): bigint | null {
  const match = /^([0-9]+)(?:\.([0-9]+))?$/.exec(text)
  if (match === null || (match[2] ?? '').length > scale) return null
  return BigInt(match[1] + (match[2] ?? '').padEnd(scale, '0'))
}

/** S29: how much the entered quantity is above the chosen request's open remainder, as exact text; null when not above. */
export function requestExcessText(entered: string, open: string): string | null {
  const scale = Math.max(entered.split('.')[1]?.length ?? 0, open.split('.')[1]?.length ?? 0)
  const a = scaledDecimal(entered, scale)
  const b = scaledDecimal(open, scale)
  if (a === null || b === null || a <= b) return null
  const digits = (a - b).toString().padStart(scale + 1, '0')
  const whole = digits.slice(0, digits.length - scale)
  const fraction = scale === 0 ? '' : digits.slice(digits.length - scale).replace(/0+$/, '')
  return fraction === '' ? whole : `${whole}.${fraction}`
}
