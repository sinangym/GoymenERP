/**
 * The Sales order draft contract — the only file that spells a Sales wire name.
 *
 * STATUS: LIVE. The routes are served by `SalesEndpoints` and listed in
 * `contracts/openapi/goymen-erp-v1.json`. The first contract was Sales Backend draft #257
 * @ 2c1239e (`src/backend/Modules/Sales/CONTRACT_V1.md`, `SalesDraftContractsV1.cs`, and the
 * JSON examples copied verbatim into ./examples), on Business #254 @ 6f0cd10.
 *
 * Rules taken from the source rather than assumed:
 *  - request optionality does not make a response member optional: every response
 *    member must be PRESENT, nullable ones as explicit null; unknown members, wrong
 *    case and numbers standing in for decimal/version strings are refused;
 *  - decimal and version text is kept verbatim, never parsed into a JS number;
 *  - `version` (concurrency) and `revision` (commercial, `Rev.0`) are separate facts;
 *  - consumers must check non-empty server ids, positive version text, kind, state,
 *    revision and line identities before treating a response as success.
 *
 * A decoder returns null for anything it cannot vouch for; the caller fails closed.
 */

import type { BuyerTaxRequest, LineTaxChoiceRequest } from './orderTax'
import type { DueTerms } from './headerRevision'
import { unplannedQuantity } from './deliveryPlan'
import { isDateOnly, isReferenceId, isVersionString } from './wirePrimitives'
import { isCertificateRequest, type CertificateRequest } from '../ui/certificateRequest'

export const SALES_DRAFT_PATH = '/sales/drafts'
export const salesDraftDetailPath = (id: string) => `${SALES_DRAFT_PATH}/${encodeURIComponent(id)}`
export const salesDraftCommercialRevisionPath = (id: string) => `${salesDraftDetailPath(id)}/commercial-revision`
export const salesDraftPriceFloorExceptionApprovalPath = (id: string) =>
  `${salesDraftDetailPath(id)}/below-floor-exception-approval`
export const salesDraftRevisionsPath = (id: string) => `${salesDraftDetailPath(id)}/revisions`
/** DEC-SAL-002 / AT-023: the quantity revision (POST, the quantity control's name). */
export const salesDraftQuantityRevisionPath = (id: string) => `${salesDraftDetailPath(id)}/quantity-revision`
/** SAT-D167 (EK24): the line revision (add a line, remove an unshipped line, change an unshipped line's product). */
export const salesDraftLineRevisionPath = (id: string) => `${salesDraftDetailPath(id)}/line-revision`
/** DEC-SAL-003: the delivery-schedule update (POST) and its history (GET). */
export const salesDraftDeliverySchedulePath = (id: string) => `${salesDraftDetailPath(id)}/delivery-schedule`
export const salesDraftDeliverySchedulesPath = (id: string) => `${salesDraftDetailPath(id)}/delivery-schedules`
/** AT-024: per line the delivered and remaining quantity, read from the delivery owner's records (GET). */
export const salesDraftDeliveryProgressPath = (id: string) => `${salesDraftDetailPath(id)}/delivery-progress`
/** H-8 / YOL-D143: GET — per line the API-41 open remainder and the active allocation kg (the Sevkiyat raporu's figures). */
export const salesDraftShipmentStatusPath = (id: string) => `${salesDraftDetailPath(id)}/shipment-status`
/** SAT-D8 / API-10: per line the approved customer-return total, read from the return owner (Logistics) (GET). */
export const salesDraftCustomerReturnsPath = (id: string) => `${salesDraftDetailPath(id)}/customer-returns`
/** DEC-SAL-005: the impact preview of cancelling an approved order (GET, the cancel control's name). */
export const salesDraftCancellationImpactPath = (id: string) => `${salesDraftDetailPath(id)}/cancellation-impact`
/** DEC-SAL-005 / AT-007: the cancel command (POST) and the recorded cancellation (GET, the draft read). */
export const salesDraftCancellationPath = (id: string) => `${salesDraftDetailPath(id)}/cancellation`
/** No 30: the force-close impact preview (GET, the force-close control's name). */
export const salesDraftForceCloseImpactPath = (id: string) => `${salesDraftDetailPath(id)}/force-close-impact`
/** No 30: the force-close command (POST) and the recorded closure (GET, the draft read). */
export const salesDraftForceClosePath = (id: string) => `${salesDraftDetailPath(id)}/force-close`
/** SAT-D32: the user closure of a "kapanmaya hazır" order (POST, the close control's name) and its record (GET, the draft read). */
export const salesDraftUserClosePath = (id: string) => `${salesDraftDetailPath(id)}/close`
/** SAT-D538: POST (convert) and GET (the record) of an approved credit order's conversion to cash. */
export const salesDraftCashConversionPath = (id: string) => `${salesDraftDetailPath(id)}/cash-conversion`
/** SAT-D30: POST — one line's approval-band over-delivery approved at the shipped total the user saw. */
export const salesDraftOverDeliveryApprovalPath = (id: string) => `${salesDraftDetailPath(id)}/over-delivery-approval`
/** SAT-D17: close one under-delivered line short at the shipped total the status read showed (`CloseSalesOrderDraftLineV1`). */
export const salesDraftLineClosurePath = (id: string) => `${salesDraftDetailPath(id)}/line-closure`
/** API-11 (SAT-D252..SAT-D255): GET the order's source plan under the draft read; POST records it. */
export const salesDraftSourcePlanPath = (id: string) => `${salesDraftDetailPath(id)}/source-plan`

/**
 * `SalesDraftApiV1`: a first commit answers 201; the same accepted attempt answers 201 again with
 * `Idempotency-Replayed: true` (and `isReplay` in the body) — ADR-011 §4 replays the persisted
 * result, a delta on #257 which said 200 (decided on #321).
 */
export const CREATED_STATUS = 201
export const REPLAY_HEADER = 'Idempotency-Replayed'
/** The replay's original correlation; on a replay it must equal the body's `originalCorrelationId`. */
export const ORIGINAL_CORRELATION_HEADER = 'Idempotency-Original-Correlation-Id'
export const REV_0 = 'Rev.0'
export const ORDER_KIND = 'Order' as const
export const DRAFT_STATE = 'Draft' as const
/**
 * DEC-SAL-005: the lifecycle `state` of an APPROVED order cancelled after its impact preview — terminal; its approval facts,
 * lines and history stay (AT-007). The approval axis still reads `Approved` (who approved stays who approved).
 */
export const CANCELLED_STATE = 'Cancelled' as const
/**
 * Delegation No 30 / SAT-D12: the lifecycle `state` of an APPROVED order force-closed after its impact preview — terminal;
 * the undelivered remainder is recorded as "iptal edilen kalan", the lines, approval facts and history stay.
 */
export const CLOSED_STATE = 'Closed' as const
export type LifecycleState = typeof DRAFT_STATE | typeof CANCELLED_STATE | typeof CLOSED_STATE

/** A Cancelled or Closed order is terminal: no command of this screen applies to it. */
export const isTerminalState = (state: LifecycleState) => state === CANCELLED_STATE || state === CLOSED_STATE

/** Q9: server-derived stage of the same commercial record; legacy stored command results may omit it. */
export const COMMERCIAL_STAGE = {
  quote: 'Quote',
  order: 'Order',
  unavailable: 'Unavailable',
} as const
export type CommercialStage = (typeof COMMERCIAL_STAGE)[keyof typeof COMMERCIAL_STAGE]

/**
 * SALES-A1: the INTERNAL APPROVAL axis (`InternalApprovalState`), a fourth fact beside the lifecycle
 * `state`, the commercial `revision` and the concurrency `version` — never merged into one status.
 * Preparing → PendingApproval → Approved | Rejected (→ PendingApproval again, same Rev.0).
 * D2 (Sinan 5749046401): Withdrawn — the creator took an unapproved draft back; terminal, nothing deleted.
 */
export const APPROVAL_STATE = {
  preparing: 'Preparing',
  pendingApproval: 'PendingApproval',
  approved: 'Approved',
  rejected: 'Rejected',
  withdrawn: 'Withdrawn',
} as const
export type ApprovalState = (typeof APPROVAL_STATE)[keyof typeof APPROVAL_STATE]
const APPROVAL_STATES: readonly string[] = Object.values(APPROVAL_STATE)

/**
 * SALES-A1: the state commands. Each answers 200 with the draft after the transition (the
 * command's result IS the detail view), and 200 + `Idempotency-Replayed` for the same key again.
 * D2: `withdrawal` is the creator's own command (POST …/{id}/withdrawal, optional `reason`).
 */
export const STATE_COMMAND_STATUS = 200
export type DraftStateCommand = 'submission' | 'approval' | 'rejection' | 'withdrawal' | 'customer-acceptance' | 'customer-rejection'
export const salesDraftCommandPath = (id: string, command: DraftStateCommand) => `${salesDraftDetailPath(id)}/${command}`

/** `SalesDraftStateCommandRequest`: the expected version as text; `reason` on a rejection, a withdrawal or (SAT-D115, required) a customer rejection. */
export interface DraftStateCommandRequest {
  readonly expectedVersion: string
  readonly reason?: string
}

/**
 * K3: every line exactly once, with nullable commercial values retained as text. AT-018 / AT-021 (contract delta): the
 * Product price-list version the line is priced from (ids only — the server re-reads the price), the discount as an
 * amount, and the maturity surcharge (vade farkı) as a percent or an amount.
 */
export interface DraftLineCommercialRequest {
  readonly lineId: string
  readonly unitPrice: string | null
  readonly priceUnitId: string | null
  readonly discountPercent: string | null
  readonly priceReference: { readonly priceListId: string; readonly versionNo: number } | null
  readonly discountAmount: string | null
  readonly surchargePercent: string | null
  readonly surchargeAmount: string | null
  /** MOD-03 → Sales (SAT-D93/D97/D105): the line's tax choice; omitted keeps the current one (re-resolved by the server). */
  readonly tax?: LineTaxChoiceRequest
}

export interface DraftCommercialRevisionRequest {
  readonly expectedVersion: string
  readonly lines: readonly DraftLineCommercialRequest[]
}

export interface DraftPriceFloorExceptionApprovalRequest {
  readonly expectedVersion: string
  readonly lines: readonly { readonly lineId: string; readonly reason: string }[]
}

/** DEC-SAL-002: one line's new ordered quantity, exact decimal text in the line's own order unit. */
export interface DraftLineQuantityRequest {
  readonly lineId: string
  readonly quantity: string
  /** SAT-D556: the line's new certificate request in this revision; omitted = unchanged. */
  readonly certificateRequest?: CertificateRequest
}

/**
 * DEC-SAL-002 / AT-023 (`SalesDraftQuantityRevisionRequest`): every member present — the expected version, the reason (why
 * the order changes; the server refuses a blank one) and every line of the draft exactly once with its new quantity. An
 * approved order is archived and re-enters approval; the unit, product, price and delivery plan do not change here.
 */
export interface DraftQuantityRevisionRequest {
  readonly expectedVersion: string
  readonly reason: string
  readonly lines: readonly DraftLineQuantityRequest[]
}

/**
 * SAT-D167 (EK24, `SalesDraftLineRemovalV1`): one line taken out of the order — it goes passive (never deleted). For a
 * product change `replacedByLineId` names the line added in the same revision that replaces it; otherwise null.
 */
export interface DraftLineRemovalRequest {
  readonly lineId: string
  readonly replacedByLineId: string | null
}

/**
 * SAT-D167 (EK24, `SalesDraftLineRevisionRequest`): every member present — the expected version, the reason, the added lines
 * in the create's line shape (client-minted ids) and the removals. At least one change. An approved order is archived and
 * re-enters approval (Rev+1); every rule (unshipped, the create's line rules, fason, tax) is the server's.
 */
export interface DraftLineRevisionRequest {
  readonly expectedVersion: string
  readonly reason: string
  readonly added: readonly DraftLineRequest[]
  readonly removed: readonly DraftLineRemovalRequest[]
}

/**
 * DEC-SAL-003 (`SalesDraftDeliveryScheduleRequest`): the planner's delivery-date update — every member present. The header
 * and line dates may be null (none); every line of the draft exactly once, each with EVERY slice it already carries
 * (dates only: no quantity, no new or removed slice). No re-approval follows; the server audits the change.
 */
export interface DraftSliceScheduleRequest {
  readonly sliceId: string
  readonly requestedDeliveryDate: string
}

export interface DraftLineScheduleRequest {
  readonly lineId: string
  readonly requestedDeliveryDate: string | null
  readonly slices: readonly DraftSliceScheduleRequest[]
}

export interface DraftDeliveryScheduleRequest {
  readonly expectedVersion: string
  readonly requestedDeliveryDate: string | null
  readonly lines: readonly DraftLineScheduleRequest[]
}

/** DEC-SAL-003 history: schedule 0 is the draft as created (nobody changed it); every later one is a recorded change. */
export interface DeliveryScheduleSlice {
  readonly sliceId: string
  readonly quantity: string
  readonly requestedDeliveryDate: string
}

export interface DeliveryScheduleLine {
  readonly lineId: string
  readonly lineNo: number
  readonly requestedDeliveryDate: string | null
  readonly slices: readonly DeliveryScheduleSlice[]
}

export interface DeliverySchedule {
  readonly scheduleNo: number
  readonly changedBy: string | null
  readonly changedAtUtc: string | null
  readonly requestedDeliveryDate: string | null
  readonly lines: readonly DeliveryScheduleLine[]
}

export interface DeliverySchedules {
  readonly items: readonly DeliverySchedule[]
}

/**
 * AT-024: one line's quantities as exact decimal text in the line's order unit — `ordered` (the line), `shipped` and
 * `delivered` (the delivery owner's recorded totals), `remaining` (ordered − delivered, never below zero) and `excess`
 * (delivered above the order). Facts only: no completion or tolerance state exists (OPEN-004 is open).
 * SAT-S11 (B-33): `shippedBy` — who recorded this line's shipments, as the delivery owner names them: distinct, trimmed
 * and in ordinal order; `[]` exactly when nothing is shipped; `null` when something is shipped but not every shipment
 * names its shipper (shown as unknown, never as a partial list).
 */
export interface DeliveryProgressLine {
  readonly lineId: string
  readonly lineNo: number
  readonly orderUnitId: string
  readonly ordered: string
  readonly shipped: string
  readonly delivered: string
  readonly remaining: string
  readonly excess: string
  readonly shippedBy: readonly string[] | null
  readonly invoiceProgress?: {
    readonly invoiced: string
    readonly deliveredNotInvoiced: string
    readonly sourceVersion: string
  }
}

export interface DeliveryProgress {
  readonly draftVersion: string
  readonly lines: readonly DeliveryProgressLine[]
}

/** H-8: the API-41 state of a line's open remainder (`SalesDraftShipmentRemainingStatesV1`). */
export const SHIPMENT_REMAINING_STATES = ['Measured', 'Unmeasured', 'NotOpen'] as const
export type ShipmentRemainingState = (typeof SHIPMENT_REMAINING_STATES)[number]
/** H-8: why API-41 could not measure a line (`SalesOpenOrderUnmeasuredReasonView`). */
export const SHIPMENT_UNMEASURED_REASONS = ['PendingReapproval', 'TolerancePolicyUnavailable', 'DeliveryAnswerInvalid'] as const
export type ShipmentUnmeasuredReason = (typeof SHIPMENT_UNMEASURED_REASONS)[number]
/** H-8: the allocation ("hazır") state of a line (`SalesOrderReadyAllocationV1`). */
export const SHIPMENT_READY_STATES = ['Allocated', 'None', 'Unreadable', 'Unavailable'] as const
export type ShipmentReadyState = (typeof SHIPMENT_READY_STATES)[number]

/**
 * S17: "Hazır miktar tahsisin kendi birimiyle
 * gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." One unit of a line's "hazır" (`SalesDraftLineReadyQuantityV1`):
 * the Settings unit id and code, the exact quantity in that unit (decimal text, never converted) and how many allocations hold it.
 */
export interface ShipmentReadyQuantity {
  readonly unitId: string
  readonly unitCode: string
  readonly quantity: string
  readonly count: number
}

/**
 * H-8 / YOL-D143: one line's "açık kalan" (API-41's open remainder, decimal text in the line's order unit)
 * and "hazır" (the allocation owner's active physical allocations, each in its own unit) — the same figures as Raporlar → Sevkiyat
 * raporu. `remaining` only with `Measured`; `unmeasuredReason` only with `Unmeasured`; `ready` lists one entry per unit with
 * `Allocated` (S17: never summed across units), is empty with `None` and null otherwise.
 */
export interface ShipmentStatusLine {
  readonly lineId: string
  readonly lineNo: number
  readonly orderUnitId: string
  readonly unitCode: string
  readonly remainingState: ShipmentRemainingState
  readonly remaining: string | null
  readonly unmeasuredReason: ShipmentUnmeasuredReason | null
  readonly readyState: ShipmentReadyState
  readonly ready: readonly ShipmentReadyQuantity[] | null
}

export interface ShipmentStatus {
  readonly draftVersion: string
  readonly lines: readonly ShipmentStatusLine[]
}

/** DEC-SAL-005: GET — every line's loading facts, read by the server from the loading owner (Logistics) (#684). */
export const salesDraftLoadingProgressPath = (id: string) => `${salesDraftDetailPath(id)}/loading-progress`

/**
 * One line's loading facts as exact decimal text in the line's order unit: `ordered` (the line), then what Logistics
 * has instructed, loaded, shipped and delivered for it, and on how many loading-instruction lines. Facts only; a line
 * without an instruction is all zeros, and only because the owner answered so.
 */
export interface LoadingProgressLine {
  readonly lineId: string
  readonly lineNo: number
  readonly orderUnitId: string
  readonly ordered: string
  readonly loadingInstructionLines: number
  readonly instructed: string
  readonly loaded: string
  readonly shipped: string
  readonly delivered: string
}

export interface LoadingProgress {
  readonly draftVersion: string
  readonly lines: readonly LoadingProgressLine[]
}

/**
 * SAT-D8 / API-10 (`SalesDraftLineCustomerReturnV1`): one line's APPROVED customer-return total as exact decimal text in
 * the line's order unit, beside the line's `ordered` quantity. Logistics' port gives only this total per line — no return
 * number, date or status. Facts only: no credit note, invoice, stock or remaining-quantity effect is derived.
 */
export interface CustomerReturnLine {
  readonly lineId: string
  readonly lineNo: number
  readonly orderUnitId: string
  readonly ordered: string
  readonly approvedReturned: string
}

/** SAT-D8 / API-10 (`SalesOrderDraftCustomerReturnsResponse`): every line of the order once, read against `draftVersion`. */
export interface CustomerReturns {
  readonly draftVersion: string
  readonly lines: readonly CustomerReturnLine[]
}

/** The detail a loading-progress answer must describe: its version and each line's identity, unit and quantity text. */
export interface LoadingProgressBinding {
  readonly draftVersion: string
  readonly lines: readonly Pick<DraftLine, 'lineId' | 'lineNo' | 'orderUnitId' | 'quantity'>[]
  /**
   * SAT-D104 (EK13): the detail is above Rev.0 — a loading instruction made under an earlier APPROVED quantity may stand
   * above the current (e.g. a decreased, pending) one, so `instructed ≤ ordered` is not required; the rest of the chain is.
   */
  readonly revised?: boolean
}

/** `SalesDraftApprovalV1`: who submitted / decided and when; null until it happened. Facts, never derived. */
export interface ApprovalFacts {
  readonly submittedBy: string | null
  readonly submittedAtUtc: string | null
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly rejectionReason: string | null
}

/** SAT-D115 (EK14): one recorded customer rejection of a revision — never deleted. */
export interface CustomerRejectionFacts {
  readonly revision: string
  readonly rejectedBy: string
  readonly rejectedAtUtc: string
  readonly reason: string
}

export interface CustomerAcceptanceFacts {
  readonly required: boolean
  readonly acceptedRevision: string | null
  readonly acceptedBy: string | null
  readonly acceptedAtUtc: string | null
  readonly isCurrentRevisionAccepted: boolean
  /** SAT-D115: every revision the customer rejected, oldest first (an additive member; absent = none). */
  readonly rejections: readonly CustomerRejectionFacts[]
}

/** Technical bounds from `SalesDraftJson.ReadCreate`. Not owner scale or precision. */
export const LIMITS = {
  lines: 500,
  slices: 500,
  note: 4000,
  decimalText: 128,
  versionText: 128,
} as const

/* ── Request ──────────────────────────────────────────────────────────────── */

export interface OwnerReference {
  readonly id: string
  readonly expectedVersion: string
}

export interface DeliverySlice {
  /** Client-owned, minted once when the slice is added, preserved on retry. */
  readonly sliceId: string
  readonly orderUnitId: string
  readonly quantity: string
  readonly requestedDeliveryDate: string
}

export interface DraftLineRequest {
  /** Client-owned, minted once when the line is added, preserved on retry. */
  readonly lineId: string
  readonly productId: string
  readonly expectedProductVersion: string
  readonly orderUnitId: string
  readonly quantity: string
  /** A supplied price requires its own `priceUnitId`; null is unknown, `0` is not null. */
  readonly unitPrice: string | null
  readonly priceUnitId: string | null
  readonly requestedDeliveryDate: string | null
  readonly note: string | null
  /** null: unknown plan. []: no planned slices. Neither is a delivery. */
  readonly requestedDeliverySlices: readonly DeliverySlice[] | null
  /** null is unknown, never zero. */
  readonly discountPercent: string | null
  /** YOL-D259 (A8): the old line number of a line carried over; omitted on a normal order. */
  readonly legacyLineNo?: string
  /** SAT-D556: the certificate the line asks for; omitted = "Belirtilmedi". */
  readonly certificateRequest?: CertificateRequest
}

/**
 * `CreateSalesOrderDraftRequest`. Every optional member is SENT, as null when unknown.
 * The source treats missing and null alike on create; sending both forms the same way
 * keeps the frozen snapshot — and so the idempotency comparison — one shape only.
 * No company, actor, version, state or approval: the server's scope owns those.
 */
export interface DraftCreateRequest {
  readonly kind: typeof ORDER_KIND
  readonly partyId: string
  readonly companyAccountId: string
  readonly businessDate: string
  readonly currencyId: string
  readonly lines: readonly DraftLineRequest[]
  readonly requestedDeliveryDate: string | null
  readonly note: string | null
  readonly deliveryAddress: OwnerReference | null
  readonly contact: OwnerReference | null
  readonly responsible: OwnerReference | null
  readonly paymentTerms: OwnerReference | null
  readonly sourceStrategy: OwnerReference | null
  readonly package: OwnerReference | null
  /**
   * SAT-D123 / SAT-D127: the due terms entered by hand at create (`SalesDueTermsV1`), or null ("vade yok"; never defaulted).
   * Each instalment has its own due type, so a mixed plan is one list.
   */
  readonly dueTerms: DueTerms | null
  /**
   * MOD-03 → Sales (SAT-D140/D147/D158): the buyer tax situation chosen for the order; omitted = "Normal" (the server's start
   * value), so a create that keeps the start value is the same content as before the member existed.
   */
  readonly buyerTax?: BuyerTaxRequest
  /**
   * SAT-D175 (EK25): `true` opens an incoming subcontract service ("fason hizmet") order — only service lines (SAT-D176), fixed
   * at create. Omitted for a normal order, so a normal create is the same content as before the member existed.
   */
  readonly subcontractService?: true
  /** YOL-D259 (A8): the old order number of an order carried over on 31 December; omitted on a normal order. */
  readonly legacyOrderNo?: string
}

export const OWNER_REFERENCE_FIELDS = [
  'deliveryAddress',
  'contact',
  'responsible',
  'paymentTerms',
  'sourceStrategy',
  'package',
] as const

/* ── Responses ────────────────────────────────────────────────────────────── */

/** Product-owned display facts stored with the Sales record; never refreshed from the live Product master. */
export interface ProductSnapshot {
  readonly productId: string
  readonly productVersion: string
  readonly productCode: string
  readonly productName: string
  readonly orderUnitId: string
  readonly orderUnitCode: string
}

export interface DraftSummary {
  readonly id: string
  readonly companyId: string
  /** Opaque display text; its format is illustrative in the source. */
  readonly documentNo: string
  readonly kind: typeof ORDER_KIND
  /** The lifecycle axis: `Draft`, or `Cancelled` (DEC-SAL-005) — never merged with the approval axis. */
  readonly state: LifecycleState
  readonly version: string
  readonly revision: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly businessDate: string
  readonly createdAtUtc: string
  readonly lineCount: number
  /** SALES-A1: the internal approval axis. */
  readonly approvalState: ApprovalState
  /** Q9: never inferred by the client; Unavailable means an older stored wire result omitted the additive member. */
  readonly commercialStage: CommercialStage
  /** Additive stored facts. Omitted and explicit null are both normalized to an absent property. */
  readonly productSnapshots?: readonly ProductSnapshot[]
  /** SAT-D175 (EK25, additive): present (`true`) only on an incoming subcontract service ("fason") order. */
  readonly subcontractService?: true
  /** YOL-D259 (A8, additive): the old system's order number of an order carried over on 31 December; absent otherwise. */
  readonly legacyOrderNo?: string
}

export interface DraftLine {
  readonly lineId: string
  readonly lineNo: number
  readonly productId: string
  readonly productVersion: string
  readonly productCode: string
  readonly productName: string
  readonly orderUnitId: string
  /** Additive stored display text. Omitted and explicit null are both normalized to an absent property. */
  readonly orderUnitCode?: string
  readonly quantity: string
  readonly unitPrice: string | null
  readonly priceUnitId: string | null
  readonly requestedDeliveryDate: string | null
  readonly note: string | null
  readonly requestedDeliverySlices: readonly DeliverySlice[] | null
  readonly discountPercent: string | null
  /**
   * K3 P2 (Sinan 5748258299): whether THIS caller may see the line's price, unit and discount. Never absent:
   * a null price cannot be told apart from a price of nothing and from a price the caller may not see, so
   * the server says which. `Withheld` ⇒ the three commercial members are null BECAUSE of it; `Visible` with
   * nulls ⇒ there is none. Decided by the narrow `sales.orders.price.read`; the draft read alone never discloses.
   */
  readonly priceDisclosure: PriceDisclosure
  /** SAT-D167 (EK24, additive): "Rev.N" on a line a line revision added; absent for a line that came with the create. */
  readonly addedInRevision?: string
  /** SAT-D437 (AK-4, additive): the theoretical kg per order unit pinned on a piece line at approval; absent otherwise. */
  readonly theoreticalKilogramsPerUnit?: string
  /** SAT-D474 / SAT-D477 (additive): the kg/m table conflict the pinned figure was resolved from; absent otherwise. */
  readonly theoreticalKilogramsPerUnitConflict?: KilogramsPerUnitTableConflict
  /** YOL-D259 (A8, additive): the old line number of a line carried over from the old system; absent otherwise. */
  readonly legacyLineNo?: string
  /**
   * SAT-D556 (additive): which material certificate the line asks for. A body without the member (a replay stored before it)
   * reads "NotSpecified", which is what such a line holds; any other value refuses the body.
   */
  readonly certificateRequest: CertificateRequest
}

/** SAT-D477: the entered direction's figure was pinned; the reversed one and the signed difference (other − selected) warn. */
export interface KilogramsPerUnitTableConflict {
  readonly selection: 'weight-table:entered-orientation'
  readonly selectedKilogramsPerUnit: string
  readonly otherKilogramsPerUnit: string
  readonly differenceKilogramsPerUnit: string
  readonly selectedKgPerMetre: string
  readonly otherKgPerMetre: string
}

const CONFLICT_KEYS = [
  'selection', 'selectedKilogramsPerUnit', 'otherKilogramsPerUnit', 'differenceKilogramsPerUnit', 'selectedKgPerMetre', 'otherKgPerMetre',
] as const
const SIGNED_DECIMAL_RE = /^-?[0-9]+(?:\.[0-9]+)?$/

/** Strict: exact keys, the one selection, positive figures, a signed non-zero difference; anything else is not this contract. */
function decodeKilogramsPerUnitConflict(value: unknown, pinned: string | undefined): KilogramsPerUnitTableConflict | null {
  const o = exactWithOptional(value, CONFLICT_KEYS, [])
  if (o === null || o.selection !== 'weight-table:entered-orientation' || pinned === undefined) return null
  if (!isDecimal(o.selectedKilogramsPerUnit, true) || !isDecimal(o.otherKilogramsPerUnit, true)
    || !isDecimal(o.selectedKgPerMetre, true) || !isDecimal(o.otherKgPerMetre, true)
    || typeof o.differenceKilogramsPerUnit !== 'string' || o.differenceKilogramsPerUnit.length > LIMITS.decimalText
    || !SIGNED_DECIMAL_RE.test(o.differenceKilogramsPerUnit) || !/[1-9]/.test(o.differenceKilogramsPerUnit)
    || o.selectedKilogramsPerUnit !== pinned || o.selectedKgPerMetre === o.otherKgPerMetre) return null
  return {
    selection: 'weight-table:entered-orientation',
    selectedKilogramsPerUnit: o.selectedKilogramsPerUnit,
    otherKilogramsPerUnit: o.otherKilogramsPerUnit,
    differenceKilogramsPerUnit: o.differenceKilogramsPerUnit,
    selectedKgPerMetre: o.selectedKgPerMetre,
    otherKgPerMetre: o.otherKgPerMetre,
  }
}

/** SAT-D167 (EK24, `SalesOrderDraftRemovedLineV1`): a passive line — out of the order's totals, risk and shipping; history only. */
export interface DraftRemovedLine {
  readonly lineId: string
  readonly lineNo: number
  readonly productId: string
  readonly productCode: string
  readonly productName: string
  readonly quantity: string
  readonly orderUnitCode: string | null
  readonly removedInRevision: string
  /** The line added in the same revision that replaced it (a product change); null for a plain removal. */
  readonly replacedByLineId: string | null
}

export type PriceDisclosure = 'Visible' | 'Withheld'
const PRICE_DISCLOSURES: readonly PriceDisclosure[] = ['Visible', 'Withheld']
const isPriceDisclosure = (v: unknown): v is PriceDisclosure => typeof v === 'string' && (PRICE_DISCLOSURES as readonly string[]).includes(v)

/** The archived wire snapshot has no current product name, delivery plan or mutable fields. */
export interface DraftRevisionLine {
  readonly lineId: string
  readonly lineNo: number
  readonly productId: string
  readonly productVersion: string
  readonly orderUnitId: string
  readonly quantity: string
  readonly unitPrice: string | null
  readonly priceUnitId: string | null
  readonly discountPercent: string | null
  readonly priceDisclosure: PriceDisclosure
  /** SAT-D556: the certificate request as approved in this revision ("NotSpecified" for an archive older than the field). */
  readonly certificateRequest: CertificateRequest
}

export interface DraftRevision {
  readonly revision: string
  readonly submittedBy: string | null
  readonly submittedAtUtc: string | null
  readonly approvedBy: string | null
  readonly approvedAtUtc: string | null
  readonly archivedAtUtc: string
  readonly archivedBy: string
  readonly moneyProfileId: string
  readonly moneyProfileVersion: string
  readonly moneyScale: number
  readonly lines: readonly DraftRevisionLine[]
  /** DEC-SAL-002: why this approved revision was superseded (a quantity revision's reason); null when a price revision archived it. */
  readonly reason: string | null
}

export interface DraftRevisions {
  /** Archived approved snapshots, oldest first; not the current draft. */
  readonly items: readonly DraftRevision[]
}

export interface DraftDetail {
  readonly draft: DraftSummary
  readonly requestedDeliveryDate: string | null
  readonly note: string | null
  readonly lines: readonly DraftLine[]
  readonly deliveryAddress: OwnerReference | null
  readonly contact: OwnerReference | null
  readonly responsible: OwnerReference | null
  readonly paymentTerms: OwnerReference | null
  readonly sourceStrategy: OwnerReference | null
  readonly package: OwnerReference | null
  /** SALES-A1: the approval facts; consistent with `draft.approvalState` or the detail is malformed. */
  readonly approval: ApprovalFacts
  readonly customerAcceptance: CustomerAcceptanceFacts
  /**
   * D2: the RELATIONSHIP "the signed-in caller is this draft's stored creator", computed on the server — never the
   * creator's identity. The screen mirrors it (the withdrawal control); the server refuses regardless.
   */
  readonly isOwnDraft: boolean
  /** D2: true only when this creator is currently in the SALES_SUPPORT persona. */
  readonly isOwnDecisionRestricted: boolean
  /** SAT-D167 (EK24, additive): the lines a line revision removed (passive), in line order; absent when there is none. */
  readonly removedLines?: readonly DraftRemovedLine[]
  /**
   * hubvogal H-9 (additive, the draft READ only): the active lines' quantities summed per order unit by the server, in line
   * order. Different units are never added or converted (S-3); absent on a command answer.
   */
  readonly quantityTotals?: readonly DraftQuantityTotal[]
}

/** hubvogal H-9 (`SalesOrderDraftQuantityTotalV1`): one order unit's summed quantity as exact text. */
export interface DraftQuantityTotal {
  readonly unitId: string
  readonly unitCode: string
  readonly dimensionCode: string
  readonly isKilogram: boolean
  readonly quantity: string
}

export interface DraftMutation {
  readonly detail: DraftDetail
  readonly isReplay: boolean
  readonly originalCorrelationId: string
}

export interface DraftPage {
  readonly items: readonly DraftSummary[]
  /** null is the end of the collection. Opaque; the client never builds one. */
  readonly nextCursor: string | null
}

export interface SalesFieldError {
  readonly field: string
  readonly code: string
}

export interface SalesProblem {
  readonly status: number
  readonly title: string
  readonly code: string | null
  readonly correlationId: string | null
  readonly errors: readonly SalesFieldError[]
}

/** `SalesDraftFieldCodesV1.All`. */
export const SALES_PROBLEM_CODE = {
  validationFailed: 'validation_failed',
  companyMismatch: 'company_mismatch',
  passiveCompanyAccount: 'passive_company_account',
  unsupportedProduct: 'unsupported_product',
  unsupportedUnit: 'unsupported_unit',
  invalidQuantity: 'invalid_quantity',
  invalidDecimalText: 'invalid_decimal_text',
  sameKeyPayloadMismatch: 'same_key_payload_mismatch',
  settingsProviderUnavailable: 'settings_provider_unavailable',
  settingsAccessDenied: 'settings_access_denied',
  // The Sales API slice's own answers (#66 card, decisions 2–4; ADR-011 §3/§7/§8): each one is a
  // contract delta on #257, marked in the backend README. The API's 503s carry only the platform's
  // `service_unavailable`; provider codes never reach the wire. Unknown codes still decode; they
  // only lose their text.
  unsupportedCurrency: 'unsupported_currency',
  accountState: 'account_state',
  versionConflict: 'version_conflict',
  concurrentChange: 'concurrent_change',
  commercialNotAvailable: 'commercial_not_available',
  ownerReferenceUnavailable: 'owner_reference_unavailable',
  // SALES-A2a: a delivery address / contact the Cari owner does not list (or lists inactive) for the
  // draft's party account (422). A stale reference version is the terminal `version_conflict`.
  ownerReferenceInvalid: 'owner_reference_invalid',
  commandMetadataInvalid: 'command_metadata_invalid',
  invalidCursor: 'invalid_cursor',
  // SALES-A1 (contract deltas): the transition is not allowed from the draft's approval state
  // (409, terminal for the key), and a rejection reason over the technical bound (422).
  stateConflict: 'sales_state_conflict',
  approvalReasonTooLong: 'sales_approval_reason_too_long',
  // DEC-SAL-005 (contract deltas): an owner records an effect of the order (the errors name each source) — the fail-closed
  // reading refuses; and the impact no longer is the preview the command named (read it again).
  cancellationBlocked: 'sales_cancellation_blocked',
  cancellationImpactChanged: 'sales_cancellation_impact_changed',
  // DEC-SAL-002 (contract delta): an owner links a record to the order (allocation, loading line) — the quantity revision is
  // refused fail-closed, like the cancellation; the errors name each blocking source.
  revisionBlocked: 'sales_revision_blocked',
  // SAT-D373 (temporary, until the SAT-S8 transfer rule): an active future supply allocation refuses every header revision
  // and the approval of a pending customer/currency change (409, not recorded; field `futureSupplyAllocations`).
  revisionFutureAllocationPresent: 'sales_revision_future_allocation_present',
  // No 30 / SAT-D12: a blocking source (allocation, open loading, unreadable owner) refuses the force-close; the impact no
  // longer is the preview the command named.
  forceCloseBlocked: 'sales_force_close_blocked',
  forceCloseImpactChanged: 'sales_force_close_impact_changed',
  // SAT-D32: the order is not "kapanmaya hazır" — the server recomputed the status axes inside the save (not closed).
  orderNotReadyToClose: 'sales_order_not_ready_to_close',
  // SAT-D538: a vehicle of the order is on its way (409, recorded) / whether one is cannot be read (503, not recorded).
  cashConversionVehicleInTransit: 'sales_cash_conversion_vehicle_in_transit',
  cashConversionVehicleStateUnavailable: 'sales_cash_conversion_vehicle_state_unavailable',
  legacyOrderLineTaken: 'sales_legacy_order_line_taken',
  cashConversionAlreadyCash: 'sales_cash_conversion_already_cash',
  cashConversionTermsUnavailable: 'sales_cash_conversion_terms_unavailable',
  // SAT-D30 / SAT-D213 / SAT-D216: the over-delivery approval's own answers (409 recorded, 422 block band; the 503s are code-less).
  overDeliveryNotAwaitingApproval: 'sales_over_delivery_not_awaiting_approval',
  overDeliveryBlocked: 'sales_over_delivery_blocked',
  overDeliveryShippedChanged: 'sales_over_delivery_shipped_changed',
  overDeliveryShipperUnverified: 'sales_over_delivery_shipper_unverified',
  overDeliverySelfApproval: 'sales_over_delivery_self_approval',
  // SAT-D17 / SAT-D115 / SAT-D216: the line closure's own answers (409 recorded, 422 block band; the 503s are code-less).
  lineClosureNotApplicable: 'sales_line_closure_not_applicable',
  lineClosureBlocked: 'sales_line_closure_blocked',
  lineClosureShippedChanged: 'sales_line_closure_shipped_changed',
  lineClosureShipperUnverified: 'sales_line_closure_shipper_unverified',
  lineClosureSelfClosure: 'sales_line_closure_self_closure',
  lineClosureOpenCommitments: 'sales_line_closure_open_commitments',
  // SAT-D252..SAT-D255 / API-11: the source plan save's own answers (409 recorded, 422 not recorded; the 503s are code-less).
  sourcePlanSumMismatch: 'sales_source_plan_sum_mismatch',
  sourcePlanUnitUnsupported: 'sales_source_plan_unit_unsupported',
  sourcePlanLineLocked: 'sales_source_plan_line_locked',
  sourcePlanLinkedSupplyUnconfirmed: 'sales_source_plan_linked_supply_unconfirmed',
  // SAT-D71 (EK12): the order's business date precedes the SERVER's business day (Europe/Istanbul) — at an order create and
  // at a quote conversion (422 `validation_failed`, field `businessDate`); today or a later date is accepted.
  businessDateBeforeBusinessDay: 'sales_business_date_before_business_day',
  // API-36 (PR #986): the invoice finalization's own answers — a missing official match (409), an open match difference (409,
  // recorded; no workaround), an instalment whose TL split the server refused (422) — and the API's request-context refusals.
  invoiceMatchRequired: 'sales_invoice_match_required',
  invoiceMatchDifferenceOpen: 'sales_invoice_match_difference_open',
  invoiceMatchSourceProofRequired: 'sales_invoice_match_source_proof_required',
  invoiceInstalmentFunctionalInvalid: 'sales_invoice_instalment_functional_invalid',
  companyContextInvalid: 'company_context_invalid',
  correlationMetadataInvalid: 'correlation_metadata_invalid',
  // SAT-D437 (AK-4): a piece line's approval without a theoretical kg/unit from the product card (409, not recorded).
  kilogramsPerUnitUnavailable: 'sales_kg_per_unit_unavailable',
  invoiceExportCustomerBlocked: 'sales_invoice_export_customer_blocked',
  invoiceCustomerCountryMissing: 'sales_invoice_customer_country_missing',
  invoiceCustomerCountryUnreadable: 'sales_invoice_customer_country_unreadable',
} as const

export type SalesProblemCode = (typeof SALES_PROBLEM_CODE)[keyof typeof SALES_PROBLEM_CODE]

/* ── Decoding ─────────────────────────────────────────────────────────────── */

type Obj = Record<string, unknown>

/** Exactly these members, all present. A missing nullable is as wrong as an extra one. */
function exact(value: unknown, keys: readonly string[]): Obj | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const obj = value as Obj
  const own = Object.keys(obj)
  if (own.length !== keys.length) return null
  for (const key of keys) if (!Object.hasOwn(obj, key)) return null
  return obj
}

/** Every required member plus only the named additive members; unknown members still fail closed. */
export function exactWithOptional(value: unknown, required: readonly string[], optional: readonly string[]): Obj | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const obj = value as Obj
  const allowed = new Set([...required, ...optional])
  for (const key of Object.keys(obj)) if (!allowed.has(key)) return null
  for (const key of required) if (!Object.hasOwn(obj, key)) return null
  return obj
}

const DECIMAL_RE = /^[0-9]+(?:\.[0-9]+)?$/
const INSTANT_RE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/
const REVISION_RE = /^Rev\.(?:0|[1-9][0-9]*)$/

const isDecimal = (v: unknown, positive: boolean): v is string =>
  typeof v === 'string' &&
  v.length <= LIMITS.decimalText &&
  DECIMAL_RE.test(v) &&
  (!positive || /[1-9]/.test(v))
const isNullable = <T>(v: unknown, check: (x: unknown) => x is T): v is T | null => v === null || check(v)
const isText = (v: unknown, max: number): v is string => typeof v === 'string' && v.length > 0 && v.length <= max
const isNote = (v: unknown): v is string | null => v === null || (typeof v === 'string' && v.length <= LIMITS.note)
const isOwnerVersion = (v: unknown): v is string =>
  typeof v === 'string' && v.trim().length > 0 && v.length <= LIMITS.versionText
const isPositiveInt = (v: unknown, max: number): v is number =>
  typeof v === 'number' && Number.isInteger(v) && v >= 1 && v <= max

function decodeOwnerReference(value: unknown): OwnerReference | null | undefined {
  if (value === null) return null
  const o = exact(value, ['id', 'expectedVersion'])
  if (o === null || !isReferenceId(o.id) || !isOwnerVersion(o.expectedVersion)) return undefined
  return { id: o.id, expectedVersion: o.expectedVersion }
}

function decodeSlices(value: unknown): readonly DeliverySlice[] | null | undefined {
  if (value === null) return null
  if (!Array.isArray(value) || value.length > LIMITS.slices) return undefined
  const ids = new Set<string>()
  const slices: DeliverySlice[] = []
  for (const entry of value) {
    const o = exact(entry, ['sliceId', 'orderUnitId', 'quantity', 'requestedDeliveryDate'])
    if (
      o === null ||
      !isReferenceId(o.sliceId) ||
      ids.has(o.sliceId) ||
      !isReferenceId(o.orderUnitId) ||
      !isDecimal(o.quantity, true) ||
      !isDateOnly(o.requestedDeliveryDate)
    ) {
      return undefined
    }
    ids.add(o.sliceId)
    slices.push({
      sliceId: o.sliceId,
      orderUnitId: o.orderUnitId,
      quantity: o.quantity,
      requestedDeliveryDate: o.requestedDeliveryDate,
    })
  }
  return slices
}

const SUMMARY_KEYS = [
  'id', 'companyId', 'documentNo', 'kind', 'state', 'version', 'revision', 'partyId',
  'companyAccountId', 'currencyId', 'businessDate', 'createdAtUtc', 'lineCount', 'approvalState',
] as const

const PRODUCT_SNAPSHOT_KEYS = [
  'productId', 'productVersion', 'productCode', 'productName', 'orderUnitId', 'orderUnitCode',
] as const

function decodeProductSnapshots(value: unknown): readonly ProductSnapshot[] | undefined | null {
  if (value === undefined || value === null) return undefined
  if (!Array.isArray(value)) return null
  const snapshots: ProductSnapshot[] = []
  for (const entry of value) {
    const o = exact(entry, PRODUCT_SNAPSHOT_KEYS)
    if (
      o === null ||
      !isReferenceId(o.productId) ||
      !isOwnerVersion(o.productVersion) ||
      !isText(o.productCode, 200) || o.productCode.trim().length === 0 ||
      !isText(o.productName, 500) || o.productName.trim().length === 0 ||
      !isReferenceId(o.orderUnitId) ||
      !isText(o.orderUnitCode, 200) || o.orderUnitCode.trim().length === 0
    ) {
      return null
    }
    snapshots.push({
      productId: o.productId,
      productVersion: o.productVersion,
      productCode: o.productCode,
      productName: o.productName,
      orderUnitId: o.orderUnitId,
      orderUnitCode: o.orderUnitCode,
    })
  }
  return snapshots
}

const isApprovalState = (v: unknown): v is ApprovalState => typeof v === 'string' && APPROVAL_STATES.includes(v)
const isInstant = (v: unknown): v is string => typeof v === 'string' && INSTANT_RE.test(v) && !Number.isNaN(Date.parse(v))
const isActor = (v: unknown): v is string => isText(v, 128)

/**
 * SALES-A1: the approval facts, read exactly and checked against the state the summary carries:
 * Preparing holds none; PendingApproval the submission only; Approved both, no reason; Rejected both.
 * D2: Withdrawn carries the decision (the withdrawer, the time, an optional reason) and a submission
 * that is either whole or absent — withdrawn from Preparing has none.
 * A body that says "approved" without a decision is not shown as approved.
 */
function decodeApproval(value: unknown, state: ApprovalState): ApprovalFacts | null {
  const o = exact(value, ['submittedBy', 'submittedAtUtc', 'decidedBy', 'decidedAtUtc', 'rejectionReason'])
  if (
    o === null ||
    !isNullable(o.submittedBy, isActor) ||
    !isNullable(o.submittedAtUtc, isInstant) ||
    !isNullable(o.decidedBy, isActor) ||
    !isNullable(o.decidedAtUtc, isInstant) ||
    !isNullable(o.rejectionReason, (v): v is string => isText(v, LIMITS.note))
  ) {
    return null
  }
  const submitted = o.submittedBy !== null && o.submittedAtUtc !== null
  const decided = o.decidedBy !== null && o.decidedAtUtc !== null
  const noDecision = o.decidedBy === null && o.decidedAtUtc === null && o.rejectionReason === null
  const consistent =
    state === APPROVAL_STATE.preparing
      ? !submitted && o.submittedBy === null && o.submittedAtUtc === null && noDecision
      : state === APPROVAL_STATE.pendingApproval
        ? submitted && noDecision
        : state === APPROVAL_STATE.approved
          ? submitted && decided && o.rejectionReason === null
          : state === APPROVAL_STATE.rejected
            ? submitted && decided
            : decided && (submitted || (o.submittedBy === null && o.submittedAtUtc === null))
  if (!consistent) return null
  return {
    submittedBy: o.submittedBy,
    submittedAtUtc: o.submittedAtUtc,
    decidedBy: o.decidedBy,
    decidedAtUtc: o.decidedAtUtc,
    rejectionReason: o.rejectionReason,
  }
}

export function decodeDraftSummary(value: unknown): DraftSummary | null {
  const o = exactWithOptional(value, SUMMARY_KEYS, ['commercialStage', 'productSnapshots', 'subcontractService', 'legacyOrderNo'])
  // SAT-D175: the server writes the member only as `true`; omitted / null = a normal order; anything else is off-contract.
  const subcontractService = o === null || o.subcontractService === undefined || o.subcontractService === null
    ? false
    : o.subcontractService === true ? true : null
  const hasCommercialStage = o !== null && Object.hasOwn(o, 'commercialStage')
  const commercialStage = !hasCommercialStage || o?.commercialStage === null
    ? COMMERCIAL_STAGE.unavailable
    : o?.commercialStage === COMMERCIAL_STAGE.quote || o?.commercialStage === COMMERCIAL_STAGE.order
      ? o.commercialStage
      : null
  const productSnapshots = decodeProductSnapshots(o?.productSnapshots)
  if (
    o === null ||
    commercialStage === null ||
    productSnapshots === null ||
    subcontractService === null ||
    // YOL-D259: written only as non-blank text (at most 64); anything else is off-contract.
    (o.legacyOrderNo !== undefined && !isText(o.legacyOrderNo, LEGACY_ORDER_NO_MAX)) ||
    !isReferenceId(o.id) ||
    !isReferenceId(o.companyId) ||
    !isText(o.documentNo, 200) ||
    // Goods Orders in Draft, or (DEC-SAL-005) Cancelled — and only an approved order is ever cancelled. Any other kind or
    // state is a meaning this build was not written for, and is not shown as if it were a Draft.
    o.kind !== ORDER_KIND ||
    (o.state !== DRAFT_STATE && o.state !== CANCELLED_STATE && o.state !== CLOSED_STATE) ||
    ((o.state === CANCELLED_STATE || o.state === CLOSED_STATE) && o.approvalState !== APPROVAL_STATE.approved) ||
    !isVersionString(o.version) ||
    (o.version as string).length > LIMITS.versionText ||
    typeof o.revision !== 'string' ||
    !REVISION_RE.test(o.revision) ||
    !isReferenceId(o.partyId) ||
    !isReferenceId(o.companyAccountId) ||
    !isReferenceId(o.currencyId) ||
    !isDateOnly(o.businessDate) ||
    typeof o.createdAtUtc !== 'string' ||
    !INSTANT_RE.test(o.createdAtUtc) ||
    Number.isNaN(Date.parse(o.createdAtUtc)) ||
    !isPositiveInt(o.lineCount, LIMITS.lines) ||
    !isApprovalState(o.approvalState)
  ) {
    return null
  }
  return {
    id: o.id,
    companyId: o.companyId,
    documentNo: o.documentNo,
    kind: ORDER_KIND,
    state: o.state === CANCELLED_STATE ? CANCELLED_STATE : o.state === CLOSED_STATE ? CLOSED_STATE : DRAFT_STATE,
    version: o.version as string,
    revision: o.revision,
    partyId: o.partyId,
    companyAccountId: o.companyAccountId,
    currencyId: o.currencyId,
    businessDate: o.businessDate,
    createdAtUtc: o.createdAtUtc,
    lineCount: o.lineCount,
    approvalState: o.approvalState,
    commercialStage,
    ...(productSnapshots === undefined ? {} : { productSnapshots }),
    ...(subcontractService ? { subcontractService: true as const } : {}),
    ...(typeof o.legacyOrderNo === 'string' ? { legacyOrderNo: o.legacyOrderNo } : {}),
  }
}

/** YOL-D259: the server's bounds of the old order and line numbers (SalesOrderDraft.MaximumLegacyOrderNoLength / LineNoLength). */
export const LEGACY_ORDER_NO_MAX = 64
export const LEGACY_LINE_NO_MAX = 32

const LINE_KEYS = [
  'lineId', 'lineNo', 'productId', 'productVersion', 'productCode', 'productName', 'orderUnitId',
  'quantity', 'unitPrice', 'priceUnitId', 'requestedDeliveryDate', 'note',
  'requestedDeliverySlices', 'discountPercent', 'priceDisclosure',
] as const

function decodeLine(value: unknown): DraftLine | null {
  const o = exactWithOptional(value, LINE_KEYS, ['orderUnitCode', 'addedInRevision', 'theoreticalKilogramsPerUnit',
    'theoreticalKilogramsPerUnitConflict', 'legacyLineNo', 'certificateRequest'])
  if (o === null) return null
  if (o.legacyLineNo !== undefined && !isText(o.legacyLineNo, LEGACY_LINE_NO_MAX)) return null
  const certificateRequest = decodeCertificateRequest(o.certificateRequest)
  if (certificateRequest === null) return null
  // SAT-D437: absent before approval, on a kg line or an older order; otherwise a positive exact decimal.
  if (o.theoreticalKilogramsPerUnit !== undefined && !isDecimal(o.theoreticalKilogramsPerUnit, true)) return null
  // SAT-D477: the conflict names exactly the pinned figure as selected; a conflict without a pinned figure is malformed.
  const conflict = o.theoreticalKilogramsPerUnitConflict === undefined
    ? undefined
    : decodeKilogramsPerUnitConflict(o.theoreticalKilogramsPerUnitConflict,
      typeof o.theoreticalKilogramsPerUnit === 'string' ? o.theoreticalKilogramsPerUnit : undefined)
  if (conflict === null) return null
  const slices = decodeSlices(o.requestedDeliverySlices)
  // SAT-D167: absent (or null) for a line of the create; otherwise the revision text the line was added in.
  if (o.addedInRevision !== undefined && o.addedInRevision !== null
    && (typeof o.addedInRevision !== 'string' || !REVISION_RE.test(o.addedInRevision))) return null
  const orderUnitCode = o.orderUnitCode === undefined || o.orderUnitCode === null
    ? undefined
    : isText(o.orderUnitCode, 200) && o.orderUnitCode.trim().length > 0
      ? o.orderUnitCode
      : null
  if (
    orderUnitCode === null ||
    !isReferenceId(o.lineId) ||
    !isPositiveInt(o.lineNo, LIMITS.lines) ||
    !isReferenceId(o.productId) ||
    !isOwnerVersion(o.productVersion) ||
    !isText(o.productCode, 200) ||
    !isText(o.productName, 500) ||
    !isReferenceId(o.orderUnitId) ||
    !isDecimal(o.quantity, true) ||
    !isNullable(o.unitPrice, (v): v is string => isDecimal(v, false)) ||
    !isNullable(o.priceUnitId, isReferenceId) ||
    // The source pairs them: a price without its unit, or a unit without a price, is refused.
    (o.unitPrice === null) !== (o.priceUnitId === null) ||
    !isNullable(o.requestedDeliveryDate, isDateOnly) ||
    !isNote(o.note) ||
    slices === undefined ||
    !isNullable(o.discountPercent, (v): v is string => isDecimal(v, false)) ||
    !isPriceDisclosure(o.priceDisclosure) ||
    // Withheld means the texts were withheld: a withheld line carrying a price is not this contract.
    (o.priceDisclosure === 'Withheld' && (o.unitPrice !== null || o.priceUnitId !== null || o.discountPercent !== null))
  ) {
    return null
  }
  // A plan the server accepted cannot exceed the line or use another unit.
  if (!unplannedQuantity({ orderUnitId: o.orderUnitId, quantity: o.quantity }, slices).ok) return null
  return {
    lineId: o.lineId,
    lineNo: o.lineNo,
    productId: o.productId,
    productVersion: o.productVersion,
    productCode: o.productCode,
    productName: o.productName,
    orderUnitId: o.orderUnitId,
    ...(orderUnitCode === undefined ? {} : { orderUnitCode }),
    quantity: o.quantity,
    unitPrice: o.unitPrice,
    priceUnitId: o.priceUnitId,
    requestedDeliveryDate: o.requestedDeliveryDate,
    note: o.note,
    requestedDeliverySlices: slices,
    discountPercent: o.discountPercent,
    priceDisclosure: o.priceDisclosure,
    ...(typeof o.addedInRevision === 'string' ? { addedInRevision: o.addedInRevision } : {}),
    ...(typeof o.theoreticalKilogramsPerUnit === 'string' ? { theoreticalKilogramsPerUnit: o.theoreticalKilogramsPerUnit } : {}),
    ...(conflict === undefined ? {} : { theoreticalKilogramsPerUnitConflict: conflict }),
    ...(typeof o.legacyLineNo === 'string' ? { legacyLineNo: o.legacyLineNo } : {}),
    certificateRequest,
  }
}

/** SAT-D556: absent (an older body) reads "NotSpecified"; present, it must be one of the four codes exactly, else null (refuse). */
export function decodeCertificateRequest(value: unknown): CertificateRequest | null {
  if (value === undefined) return 'NotSpecified'
  return isCertificateRequest(value) ? value : null
}

const DETAIL_KEYS = [
  'draft',
  'requestedDeliveryDate',
  'note',
  'lines',
  ...OWNER_REFERENCE_FIELDS,
  'approval',
  'customerAcceptance',
  'isOwnDraft',
  'isOwnDecisionRestricted',
] as const

/** `expectedId`: the record the caller asked for. A detail of another record is not an answer. */
export function decodeDraftDetail(value: unknown, expectedId: string | null): DraftDetail | null {
  const o = exactWithOptional(value, DETAIL_KEYS, ['removedLines', 'quantityTotals'])
  if (o === null) return null
  const draft = decodeDraftSummary(o.draft)
  if (draft === null || (expectedId !== null && draft.id !== expectedId)) return null
  if (!isNullable(o.requestedDeliveryDate, isDateOnly) || !isNote(o.note)) return null
  if (!Array.isArray(o.lines) || o.lines.length !== draft.lineCount) return null
  const lines: DraftLine[] = []
  const lineIds = new Set<string>()
  const lineNos = new Set<number>()
  for (const entry of o.lines) {
    const line = decodeLine(entry)
    if (line === null || lineIds.has(line.lineId) || lineNos.has(line.lineNo)) return null
    lineIds.add(line.lineId)
    lineNos.add(line.lineNo)
    lines.push(line)
  }
  const references: Partial<Record<(typeof OWNER_REFERENCE_FIELDS)[number], OwnerReference | null>> = {}
  for (const field of OWNER_REFERENCE_FIELDS) {
    const reference = decodeOwnerReference(o[field])
    if (reference === undefined) return null
    references[field] = reference
  }
  const approval = decodeApproval(o.approval, draft.approvalState)
  const customerAcceptance = decodeCustomerAcceptance(o.customerAcceptance, draft.revision)
  const removedLines = decodeRemovedLines(o.removedLines, lines, lineIds, lineNos)
  const quantityTotals = decodeQuantityTotals(o.quantityTotals, lines)
  if (
    removedLines === null ||
    quantityTotals === null ||
    approval === null ||
    customerAcceptance === null ||
    typeof o.isOwnDraft !== 'boolean' ||
    typeof o.isOwnDecisionRestricted !== 'boolean'
  ) return null
  return {
    draft,
    requestedDeliveryDate: o.requestedDeliveryDate,
    note: o.note,
    lines,
    deliveryAddress: references.deliveryAddress ?? null,
    contact: references.contact ?? null,
    responsible: references.responsible ?? null,
    paymentTerms: references.paymentTerms ?? null,
    sourceStrategy: references.sourceStrategy ?? null,
    package: references.package ?? null,
    approval,
    customerAcceptance,
    isOwnDraft: o.isOwnDraft,
    isOwnDecisionRestricted: o.isOwnDecisionRestricted,
    ...(removedLines === undefined ? {} : { removedLines }),
    ...(quantityTotals === undefined ? {} : { quantityTotals }),
  }
}

const QUANTITY_TOTAL_KEYS = ['unitId', 'unitCode', 'dimensionCode', 'isKilogram', 'quantity'] as const

/**
 * hubvogal H-9: exactly one entry per order unit the active lines use, each unit once and no other unit; the quantity is the
 * server's exact text, never recomputed here. Absent stays absent; anything malformed fails the whole detail.
 */
function decodeQuantityTotals(value: unknown, lines: readonly DraftLine[]): DraftQuantityTotal[] | undefined | null {
  if (value === undefined) return undefined
  if (!Array.isArray(value)) return null
  const used = new Set(lines.map((line) => line.orderUnitId.toLowerCase()))
  const seen = new Set<string>()
  const totals: DraftQuantityTotal[] = []
  for (const entry of value) {
    const o = exact(entry, QUANTITY_TOTAL_KEYS)
    if (
      o === null || !isReferenceId(o.unitId) || !used.has(o.unitId.toLowerCase()) || seen.has(o.unitId.toLowerCase()) ||
      !isText(o.unitCode, 200) || !isText(o.dimensionCode, 200) || typeof o.isKilogram !== 'boolean' || !isDecimal(o.quantity, false)
    ) return null
    seen.add(o.unitId.toLowerCase())
    totals.push({ unitId: o.unitId, unitCode: o.unitCode, dimensionCode: o.dimensionCode, isKilogram: o.isKilogram, quantity: o.quantity })
  }
  return seen.size === used.size ? totals : null
}

const REMOVED_LINE_KEYS = [
  'lineId', 'lineNo', 'productId', 'productCode', 'productName', 'quantity', 'orderUnitCode', 'removedInRevision', 'replacedByLineId',
] as const

/**
 * SAT-D167: the passive lines — absent (or null) when there is none; otherwise a non-empty list in line order, each line
 * number and id once across the active AND passive lines, each replacement naming a line of the order.
 */
function decodeRemovedLines(
  value: unknown,
  lines: readonly DraftLine[],
  lineIds: ReadonlySet<string>,
  lineNos: ReadonlySet<number>,
): DraftRemovedLine[] | undefined | null {
  if (value === undefined || value === null) return undefined
  if (!Array.isArray(value) || value.length === 0) return null
  const removed: DraftRemovedLine[] = []
  const ids = new Set(lineIds)
  const nos = new Set(lineNos)
  let previous = 0
  for (const entry of value) {
    const o = exact(entry, REMOVED_LINE_KEYS)
    if (
      o === null || !isReferenceId(o.lineId) || ids.has(o.lineId) || !isPositiveInt(o.lineNo, LIMITS.lines) || nos.has(o.lineNo) ||
      o.lineNo <= previous || !isReferenceId(o.productId) || !isText(o.productCode, 200) || !isText(o.productName, 500) ||
      !isDecimal(o.quantity, true) || !isNullable(o.orderUnitCode, (v): v is string => isText(v, 200)) ||
      typeof o.removedInRevision !== 'string' || !REVISION_RE.test(o.removedInRevision) ||
      !isNullable(o.replacedByLineId, isReferenceId)
    ) return null
    ids.add(o.lineId)
    nos.add(o.lineNo)
    previous = o.lineNo
    removed.push({
      lineId: o.lineId, lineNo: o.lineNo, productId: o.productId, productCode: o.productCode, productName: o.productName,
      quantity: o.quantity, orderUnitCode: o.orderUnitCode, removedInRevision: o.removedInRevision, replacedByLineId: o.replacedByLineId,
    })
  }
  // A replacement is a line of the order (the one added in the same revision); it never names the removed line itself.
  const known = new Set([...lines.map((line) => line.lineId), ...removed.map((line) => line.lineId)])
  return removed.every((line) => line.replacedByLineId === null || (line.replacedByLineId !== line.lineId && known.has(line.replacedByLineId)))
    ? removed : null
}

/** SAT-D115: the rejections, oldest first, each of a revision above Rev.0, never the accepted one, never repeated. */
function decodeCustomerRejections(value: unknown, required: boolean, acceptedRevision: string | null): CustomerRejectionFacts[] | null {
  if (value === undefined || value === null) return []
  if (!Array.isArray(value) || (!required && value.length > 0)) return null
  const rejections: CustomerRejectionFacts[] = []
  let previous = 0
  for (const entry of value) {
    const o = exact(entry, ['revision', 'rejectedBy', 'rejectedAtUtc', 'reason'])
    if (
      o === null || typeof o.revision !== 'string' || !REVISION_RE.test(o.revision) || o.revision === acceptedRevision ||
      !isText(o.rejectedBy, 128) || !isInstant(o.rejectedAtUtc) || !isText(o.reason, 4000)
    ) return null
    const number = Number(o.revision.slice(4))
    if (!Number.isSafeInteger(number) || number <= previous) return null
    previous = number
    rejections.push({ revision: o.revision, rejectedBy: o.rejectedBy, rejectedAtUtc: o.rejectedAtUtc, reason: o.reason })
  }
  return rejections
}

function decodeCustomerAcceptance(value: unknown, currentRevision: string): CustomerAcceptanceFacts | null {
  const o = exactWithOptional(value, ['required', 'acceptedRevision', 'acceptedBy', 'acceptedAtUtc', 'isCurrentRevisionAccepted'], ['rejections'])
  if (o === null || typeof o.required !== 'boolean' || typeof o.isCurrentRevisionAccepted !== 'boolean') return null
  if (!isNullable(o.acceptedRevision, (v): v is string => typeof v === 'string' && /^Rev\.(0|[1-9][0-9]*)$/.test(v))) return null
  if (!isNullable(o.acceptedBy, (v): v is string => isText(v, 128)) || !isNullable(o.acceptedAtUtc, isInstant)) return null
  const empty = o.acceptedRevision === null && o.acceptedBy === null && o.acceptedAtUtc === null
  const complete = o.acceptedRevision !== null && o.acceptedBy !== null && o.acceptedAtUtc !== null
  const consistent = !o.required
    ? empty && o.isCurrentRevisionAccepted
    : empty
      ? !o.isCurrentRevisionAccepted
      : complete && o.isCurrentRevisionAccepted === (o.acceptedRevision === currentRevision)
  const rejections = consistent ? decodeCustomerRejections(o.rejections, o.required, o.acceptedRevision) : null
  return rejections !== null ? {
    required: o.required,
    acceptedRevision: o.acceptedRevision,
    acceptedBy: o.acceptedBy,
    acceptedAtUtc: o.acceptedAtUtc,
    isCurrentRevisionAccepted: o.isCurrentRevisionAccepted,
    rejections,
  } : null
}

export function decodeDraftMutation(value: unknown): DraftMutation | null {
  const o = exact(value, ['detail', 'isReplay', 'originalCorrelationId'])
  if (o === null || typeof o.isReplay !== 'boolean' || !isText(o.originalCorrelationId, 200)) return null
  const detail = decodeDraftDetail(o.detail, null)
  if (detail === null) return null
  return { detail, isReplay: o.isReplay, originalCorrelationId: o.originalCorrelationId }
}

export function decodeDraftPage(value: unknown): DraftPage | null {
  const o = exact(value, ['items', 'nextCursor'])
  if (o === null || !Array.isArray(o.items) || !isNullable(o.nextCursor, (v): v is string => isText(v, 4096))) {
    return null
  }
  const items: DraftSummary[] = []
  const ids = new Set<string>()
  for (const entry of o.items) {
    const item = decodeDraftSummary(entry)
    if (item === null || ids.has(item.id)) return null
    ids.add(item.id)
    items.push(item)
  }
  return { items, nextCursor: o.nextCursor }
}

/* ── Record-bound Cari display (opt-in read contract, #626) ──────────────── */

/**
 * The Sales-owned read selector of `GET /sales/drafts` and `GET /sales/drafts/{id}`. Without it the server answers the
 * legacy body unchanged; with exactly this value it answers the enriched body AND echoes the value back. Only those two
 * reads send it — create, commands and every other read keep the legacy contract and its decoders.
 */
export const SALES_READ_CONTRACT_HEADER = 'X-ERP-Sales-Read-Contract'
export const SALES_READ_CONTRACT_PARTY_DISPLAY = 'record-party-display-v1'

/**
 * The Cari party the Sales record is bound to, as the Cari owner publishes it for a Sales reader: its own `partyId` (equal
 * to the record's), the Cari code and legal name, and the trade name when the party has one. Never the party's other
 * facts, and never a substitute for the Cari card's own authority.
 */
export interface PartyDisplay {
  readonly partyId: string
  readonly code: string
  readonly legalName: string
  readonly tradeName: string | null
}

export interface DraftSummaryWithParty extends DraftSummary {
  readonly partyDisplay: PartyDisplay
}

export interface DraftPageWithParty {
  readonly items: readonly DraftSummaryWithParty[]
  readonly nextCursor: string | null
}

/**
 * MOD-08: one person the detail already identifies by id (its approval submitter / decider, its customer acceptance
 * recorder), as the Identity user directory shows them in the record's company. `isActiveInCompany` is false for a
 * former member, whose name still stands for the fact they recorded. An id without an entry keeps its raw text.
 */
export interface UserDisplay {
  readonly userId: string
  readonly displayName: string
  readonly isActiveInCompany: boolean
}

export interface DraftDetailWithParty extends DraftDetail {
  readonly partyDisplay: PartyDisplay
  /** MOD-08 (additive): empty when the server names nobody, or answers without the member. */
  readonly userDisplays: readonly UserDisplay[]
}

const PARTY_DISPLAY_KEYS = ['partyId', 'code', 'legalName', 'tradeName'] as const
const isFilledText = (v: unknown, max: number): v is string => isText(v, max) && v.trim().length > 0

/**
 * D list finding: a list page's `parties` — the Cari presentation of the page's customers it presents, or null when the server
 * could not read any name for this caller. A customer the owner does not present (inactive or missing) is simply absent and its row
 * shows the party identity. Returns the names by lower-case party id, null for a null answer, and undefined for an
 * answer that is not this contract (empty, a party not on the page, a repeat, a blank name), which fails the whole page.
 */
export function decodeListParties(value: unknown, partyIds: readonly string[]): ReadonlyMap<string, PartyDisplay> | null | undefined {
  if (value === null) return null
  if (!Array.isArray(value)) return undefined
  const wanted = new Set(partyIds.map((id) => id.toLowerCase()))
  const byId = new Map<string, PartyDisplay>()
  for (const entry of value as unknown[]) {
    const id = typeof entry === 'object' && entry !== null && 'partyId' in entry && isReferenceId(entry.partyId) ? entry.partyId.toLowerCase() : null
    const display = id === null ? null : decodePartyDisplay(entry, id)
    if (id === null || display === null || !wanted.has(id) || byId.has(id)) return undefined
    byId.set(id, display)
  }
  return byId.size > 0 ? byId : undefined
}

/** Exactly the four members, bound to the record's own party; a blank code or name is not a display. */
function decodePartyDisplay(value: unknown, partyId: string): PartyDisplay | null {
  const o = exact(value, PARTY_DISPLAY_KEYS)
  if (
    o === null ||
    !isReferenceId(o.partyId) ||
    o.partyId.toLowerCase() !== partyId.toLowerCase() ||
    !isFilledText(o.code, 200) ||
    !isFilledText(o.legalName, 500) ||
    !isNullable(o.tradeName, (v): v is string => isFilledText(v, 500))
  ) {
    return null
  }
  return { partyId: o.partyId, code: o.code, legalName: o.legalName, tradeName: o.tradeName }
}

/** The members of `value` other than `partyDisplay`, or null when `value` is not an object holding one. */
function withoutPartyDisplay(value: unknown): { readonly rest: Obj; readonly partyDisplay: unknown } | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value) || !Object.hasOwn(value, 'partyDisplay')) return null
  const { partyDisplay, ...rest } = value as Obj
  return { rest, partyDisplay }
}

/** An enriched list row: the legacy summary rules unchanged, plus the required record-bound party display. */
export function decodeDraftSummaryWithParty(value: unknown): DraftSummaryWithParty | null {
  const split = withoutPartyDisplay(value)
  if (split === null) return null
  const summary = decodeDraftSummary(split.rest)
  if (summary === null) return null
  const partyDisplay = decodePartyDisplay(split.partyDisplay, summary.partyId)
  return partyDisplay === null ? null : { ...summary, partyDisplay }
}

export function decodeDraftPageWithParty(value: unknown): DraftPageWithParty | null {
  const o = exact(value, ['items', 'nextCursor'])
  if (o === null || !Array.isArray(o.items) || !isNullable(o.nextCursor, (v): v is string => isText(v, 4096))) {
    return null
  }
  const items: DraftSummaryWithParty[] = []
  const ids = new Set<string>()
  for (const entry of o.items) {
    const item = decodeDraftSummaryWithParty(entry)
    if (item === null || ids.has(item.id)) return null
    ids.add(item.id)
    items.push(item)
  }
  return { items, nextCursor: o.nextCursor }
}

const USER_DISPLAY_KEYS = ['userId', 'displayName', 'isActiveInCompany'] as const

/** The actor ids the detail itself carries; a display may name only these. */
function detailActorIds(detail: DraftDetail): Set<string> {
  const ids = new Set<string>()
  for (const id of [detail.approval.submittedBy, detail.approval.decidedBy, detail.customerAcceptance.acceptedBy,
    ...detail.customerAcceptance.rejections.map((rejection) => rejection.rejectedBy)]) {
    if (id !== null) ids.add(id.toLowerCase())
  }
  return ids
}

/** Record-bound: each entry names one of the detail's own actor ids, once; a blank name is not a display. */
function decodeUserDisplays(value: unknown, detail: DraftDetail): UserDisplay[] | null {
  if (!Array.isArray(value)) return null
  const allowed = detailActorIds(detail)
  const seen = new Set<string>()
  const items: UserDisplay[] = []
  for (const entry of value) {
    const o = exact(entry, USER_DISPLAY_KEYS)
    if (
      o === null ||
      !isReferenceId(o.userId) ||
      !allowed.has(o.userId.toLowerCase()) ||
      seen.has(o.userId.toLowerCase()) ||
      !isFilledText(o.displayName, 200) ||
      typeof o.isActiveInCompany !== 'boolean'
    ) {
      return null
    }
    seen.add(o.userId.toLowerCase())
    items.push({ userId: o.userId, displayName: o.displayName, isActiveInCompany: o.isActiveInCompany })
  }
  return items
}

/** The directory's entry for an actor id the detail carries, or null (the raw id is then shown as it is). */
export function userDisplayFor(displays: readonly UserDisplay[], actorId: string | null): UserDisplay | null {
  if (actorId === null) return null
  const key = actorId.toLowerCase()
  return displays.find((display) => display.userId.toLowerCase() === key) ?? null
}

/**
 * An enriched detail: the legacy detail rules unchanged (its `draft` is the legacy summary and must not carry a display
 * of its own), plus the top-level record-bound party display and (MOD-08, additive) the record-bound user displays.
 */
export function decodeDraftDetailWithParty(value: unknown, expectedId: string | null): DraftDetailWithParty | null {
  const split = withoutPartyDisplay(value)
  if (split === null) return null
  const { userDisplays: rawUserDisplays, ...rest } = split.rest
  const detail = decodeDraftDetail(rest, expectedId)
  if (detail === null) return null
  const partyDisplay = decodePartyDisplay(split.partyDisplay, detail.draft.partyId)
  if (partyDisplay === null) return null
  const userDisplays = Object.hasOwn(split.rest, 'userDisplays') ? decodeUserDisplays(rawUserDisplays, detail) : []
  return userDisplays === null ? null : { ...detail, partyDisplay, userDisplays }
}

/* ── S-04 approved commercial revision history ───────────────────────────── */

const REVISION_KEYS = [
  'revision', 'submittedBy', 'submittedAtUtc', 'approvedBy', 'approvedAtUtc',
  'archivedAtUtc', 'archivedBy', 'moneyProfileId', 'moneyProfileVersion', 'moneyScale', 'lines', 'reason',
] as const
const REVISION_LINE_KEYS = [
  'lineId', 'lineNo', 'productId', 'productVersion', 'orderUnitId', 'quantity',
  'unitPrice', 'priceUnitId', 'discountPercent', 'priceDisclosure',
] as const

// Reuse the Sales primitive shapes; additionally reject trailing line terminators
// ($ in a JavaScript regexp otherwise also matches before a final newline).
const isRevisionId = (v: unknown): v is string => isReferenceId(v) && v.length === 36
const isRevisionDecimal = (v: unknown, positive: boolean): v is string =>
  isDecimal(v, positive) && v.trim() === v
const isRevisionActor = (v: unknown): v is string => isActor(v) && v.trim().length > 0
const isRevisionInstant = (v: unknown): v is string =>
  isInstant(v) && v.trim() === v && isDateOnly(v.slice(0, 10)) &&
  Number(v.slice(11, 13)) < 24 && Number(v.slice(14, 16)) < 60 && Number(v.slice(17, 19)) < 60

function decodeDraftRevisionLine(value: unknown): DraftRevisionLine | null {
  const o = exactWithOptional(value, REVISION_LINE_KEYS, ['certificateRequest'])
  const certificateRequest = o === null ? null : decodeCertificateRequest(o.certificateRequest)
  if (
    certificateRequest === null ||
    o === null || !isRevisionId(o.lineId) || !isPositiveInt(o.lineNo, LIMITS.lines) ||
    !isRevisionId(o.productId) || !isOwnerVersion(o.productVersion) ||
    !isRevisionId(o.orderUnitId) || !isRevisionDecimal(o.quantity, true) ||
    !isNullable(o.unitPrice, (v): v is string => isRevisionDecimal(v, false)) ||
    !isNullable(o.priceUnitId, isRevisionId) ||
    (o.unitPrice === null) !== (o.priceUnitId === null) ||
    !isNullable(o.discountPercent, (v): v is string => isRevisionDecimal(v, false)) ||
    !isPriceDisclosure(o.priceDisclosure) ||
    (o.priceDisclosure === 'Withheld' &&
      (o.unitPrice !== null || o.priceUnitId !== null || o.discountPercent !== null))
  ) return null
  return {
    lineId: o.lineId, lineNo: o.lineNo, productId: o.productId,
    productVersion: o.productVersion, orderUnitId: o.orderUnitId, quantity: o.quantity,
    unitPrice: o.unitPrice, priceUnitId: o.priceUnitId,
    discountPercent: o.discountPercent, priceDisclosure: o.priceDisclosure, certificateRequest,
  }
}

/**
 * SalesOrderDraftRevisionsResponse at the reserved source: every member is
 * required, even when nullable. The server owns disclosure and archival facts;
 * this decoder neither fills in an approval nor calculates money.
 */
export function decodeDraftRevisions(value: unknown): DraftRevisions | null {
  const response = exact(value, ['items'])
  if (response === null || !Array.isArray(response.items)) return null
  const items: DraftRevision[] = []
  let previousDigits: string | null = null
  for (const entry of response.items) {
    const o = exact(entry, REVISION_KEYS)
    if (
      o === null || typeof o.revision !== 'string' ||
      !REVISION_RE.test(o.revision) || o.revision.trim() !== o.revision ||
      !isNullable(o.submittedBy, isRevisionActor) ||
      !isNullable(o.submittedAtUtc, isRevisionInstant) ||
      !isNullable(o.approvedBy, isRevisionActor) ||
      !isNullable(o.approvedAtUtc, isRevisionInstant) ||
      !isRevisionInstant(o.archivedAtUtc) || !isRevisionActor(o.archivedBy) ||
      !isRevisionId(o.moneyProfileId) || !isOwnerVersion(o.moneyProfileVersion) ||
      typeof o.moneyScale !== 'number' || !Number.isInteger(o.moneyScale) ||
      o.moneyScale < 0 || o.moneyScale > 2147483647 ||
      !Array.isArray(o.lines) || o.lines.length < 1 || o.lines.length > LIMITS.lines ||
      !isNullable(o.reason, (v): v is string => isText(v, LIMITS.note) && v.trim().length > 0)
    ) return null
    // Revision is a .NET Int32 on the server. Compare its canonical digits as
    // text: do not lexically sort Rev.10 ahead of Rev.2 or accept duplicate rows.
    const digits = o.revision.slice(4)
    if (digits.length > 10 || (digits.length === 10 && digits > '2147483647')) return null
    if (previousDigits !== null &&
      (digits.length < previousDigits.length ||
        (digits.length === previousDigits.length && digits <= previousDigits))) return null
    previousDigits = digits
    const lines: DraftRevisionLine[] = []
    const ids = new Set<string>()
    const numbers = new Set<number>()
    for (const rawLine of o.lines) {
      const line = decodeDraftRevisionLine(rawLine)
      if (line === null || ids.has(line.lineId.toLowerCase()) || numbers.has(line.lineNo)) return null
      ids.add(line.lineId.toLowerCase())
      numbers.add(line.lineNo)
      lines.push(line)
    }
    items.push({
      revision: o.revision, submittedBy: o.submittedBy, submittedAtUtc: o.submittedAtUtc,
      approvedBy: o.approvedBy, approvedAtUtc: o.approvedAtUtc,
      archivedAtUtc: o.archivedAtUtc, archivedBy: o.archivedBy,
      moneyProfileId: o.moneyProfileId, moneyProfileVersion: o.moneyProfileVersion,
      moneyScale: o.moneyScale, lines, reason: o.reason,
    })
  }
  return { items }
}

/**
 * DEC-SAL-003: `SalesOrderDraftDeliverySchedulesResponse`, read exactly. Schedule 0 first (no actor, no time), then the
 * recorded changes in ascending order without a gap, each attributed; every line once with its slices once. A body that
 * does not fit is not shown as history.
 */
export function decodeDeliverySchedules(value: unknown): DeliverySchedules | null {
  const response = exact(value, ['items'])
  if (response === null || !Array.isArray(response.items) || response.items.length < 1) return null
  const items: DeliverySchedule[] = []
  for (const [index, entry] of response.items.entries()) {
    const o = exact(entry, ['scheduleNo', 'changedBy', 'changedAtUtc', 'requestedDeliveryDate', 'lines'])
    if (
      o === null || o.scheduleNo !== index ||
      !isNullable(o.changedBy, isRevisionActor) || !isNullable(o.changedAtUtc, isRevisionInstant) ||
      (index === 0) !== (o.changedBy === null) || (o.changedBy === null) !== (o.changedAtUtc === null) ||
      !isNullable(o.requestedDeliveryDate, isDateOnly) ||
      !Array.isArray(o.lines) || o.lines.length < 1 || o.lines.length > LIMITS.lines
    ) return null
    const lines: DeliveryScheduleLine[] = []
    const lineIds = new Set<string>()
    for (const rawLine of o.lines) {
      const l = exact(rawLine, ['lineId', 'lineNo', 'requestedDeliveryDate', 'slices'])
      if (
        l === null || !isRevisionId(l.lineId) || lineIds.has(l.lineId.toLowerCase()) ||
        !isPositiveInt(l.lineNo, LIMITS.lines) || !isNullable(l.requestedDeliveryDate, isDateOnly) ||
        !Array.isArray(l.slices) || l.slices.length > LIMITS.slices
      ) return null
      lineIds.add(l.lineId.toLowerCase())
      const slices: DeliveryScheduleSlice[] = []
      const sliceIds = new Set<string>()
      for (const rawSlice of l.slices) {
        const s = exact(rawSlice, ['sliceId', 'quantity', 'requestedDeliveryDate'])
        if (
          s === null || !isRevisionId(s.sliceId) || sliceIds.has(s.sliceId.toLowerCase()) ||
          !isRevisionDecimal(s.quantity, true) || !isDateOnly(s.requestedDeliveryDate)
        ) return null
        sliceIds.add(s.sliceId.toLowerCase())
        slices.push({ sliceId: s.sliceId, quantity: s.quantity, requestedDeliveryDate: s.requestedDeliveryDate })
      }
      lines.push({ lineId: l.lineId, lineNo: l.lineNo, requestedDeliveryDate: l.requestedDeliveryDate, slices })
    }
    items.push({
      scheduleNo: o.scheduleNo, changedBy: o.changedBy, changedAtUtc: o.changedAtUtc,
      requestedDeliveryDate: o.requestedDeliveryDate, lines,
    })
  }
  return { items }
}

/**
 * AT-024: `SalesOrderDraftDeliveryProgressResponse`, read exactly — and only as the progress OF `detail`: the same
 * version, every line of the detail once in its order with its own order unit and quantity text. Decimal text stays
 * text (never parsed into a JS number); `ordered` is positive, the others may be zero. `shippedBy` is `[]` exactly when
 * `shipped` is zero and may be `null` only when it is not; a named list is non-blank, trimmed, distinct and ordinally
 * sorted. A body that does not fit is not shown as quantities.
 */
export function decodeDeliveryProgress(value: unknown, detail: DraftDetail): DeliveryProgress | null {
  const response = exact(value, ['draftVersion', 'lines'])
  if (
    response === null || response.draftVersion !== detail.draft.version ||
    !Array.isArray(response.lines) || response.lines.length !== detail.lines.length
  ) return null
  const lines: DeliveryProgressLine[] = []
  for (const [index, entry] of response.lines.entries()) {
    const o = exactWithOptional(entry, ['lineId', 'lineNo', 'orderUnitId', 'ordered', 'shipped', 'delivered', 'remaining', 'excess', 'shippedBy'], ['invoiceProgress'])
    const line = detail.lines[index]
    if (
      o === null || !isRevisionId(o.lineId) || o.lineId.toLowerCase() !== line.lineId.toLowerCase() ||
      o.lineNo !== line.lineNo || !isRevisionId(o.orderUnitId) ||
      o.orderUnitId.toLowerCase() !== line.orderUnitId.toLowerCase() || o.ordered !== line.quantity ||
      !isRevisionDecimal(o.ordered, true) || !isRevisionDecimal(o.shipped, false) ||
      !isRevisionDecimal(o.delivered, false) || !isRevisionDecimal(o.remaining, false) || !isRevisionDecimal(o.excess, false) ||
      !isShippedByOf(o.shippedBy, compareDecimalText(o.shipped, '0') === 0)
    ) return null
    const invoice = Object.hasOwn(o, 'invoiceProgress')
      ? exact(o.invoiceProgress, ['invoiced', 'deliveredNotInvoiced', 'sourceVersion']) : undefined
    if (invoice !== undefined && (invoice === null || !isRevisionDecimal(invoice.invoiced, false)
      || !isRevisionDecimal(invoice.deliveredNotInvoiced, false) || typeof invoice.sourceVersion !== 'string'
      || !/^sales\.order-invoiced-quantities\.v1\/[a-f0-9]{64}$/.test(invoice.sourceVersion))) return null
    lines.push({
      lineId: o.lineId, lineNo: o.lineNo, orderUnitId: o.orderUnitId, ordered: o.ordered,
      shipped: o.shipped, delivered: o.delivered, remaining: o.remaining, excess: o.excess, shippedBy: o.shippedBy,
      ...(invoice !== undefined && invoice !== null ? { invoiceProgress: {
        invoiced: invoice.invoiced as string, deliveredNotInvoiced: invoice.deliveredNotInvoiced as string,
        sourceVersion: invoice.sourceVersion as string } } : {}),
    })
  }
  return { draftVersion: response.draftVersion, lines }
}

const SHIPMENT_STATUS_LINE_KEYS = ['lineId', 'lineNo', 'orderUnitId', 'unitCode', 'remainingState', 'remaining', 'unmeasuredReason',
  'readyState', 'ready'] as const
const SHIPMENT_READY_QUANTITY_KEYS = ['unitId', 'unitCode', 'quantity', 'count'] as const

/**
 * S17: an Allocated line's units, read exactly — at least one, each a unit id and a trimmed code listed once, a positive decimal
 * text and a positive count. Null when anything else (a unit twice, zero, a number instead of text) is sent.
 */
function decodeReadyQuantities(value: unknown): ShipmentReadyQuantity[] | null {
  if (!Array.isArray(value) || value.length === 0) return null
  const ready: ShipmentReadyQuantity[] = []
  for (const entry of value) {
    const o = exact(entry, SHIPMENT_READY_QUANTITY_KEYS)
    if (
      o === null || !isRevisionId(o.unitId) || typeof o.unitCode !== 'string' || o.unitCode.trim() === '' ||
      o.unitCode.trim() !== o.unitCode || !isRevisionDecimal(o.quantity, true) || !isCountOfLines(o.count) || o.count < 1 ||
      ready.some((seen) => seen.unitId.toLowerCase() === (o.unitId as string).toLowerCase() || seen.unitCode === o.unitCode)
    ) return null
    ready.push({ unitId: o.unitId, unitCode: o.unitCode, quantity: o.quantity as string, count: o.count })
  }
  return ready
}

/**
 * H-8: `SalesOrderDraftShipmentStatusResponse`, read exactly — and only as the status OF `detail`: the same version, every line of
 * the detail once in its order with its own id, number and order unit. Each state carries exactly its own fields (a figure where
 * the state says there is none, or none where it says there is one, refuses the whole answer). Decimal text stays text.
 */
export function decodeShipmentStatus(value: unknown, detail: DraftDetail): ShipmentStatus | null {
  const response = exact(value, ['draftVersion', 'lines'])
  if (
    response === null || response.draftVersion !== detail.draft.version ||
    !Array.isArray(response.lines) || response.lines.length !== detail.lines.length
  ) return null
  const lines: ShipmentStatusLine[] = []
  for (const [index, entry] of response.lines.entries()) {
    const o = exact(entry, SHIPMENT_STATUS_LINE_KEYS)
    const line = detail.lines[index]
    if (
      o === null || !isRevisionId(o.lineId) || o.lineId.toLowerCase() !== line.lineId.toLowerCase() ||
      o.lineNo !== line.lineNo || !isRevisionId(o.orderUnitId) || o.orderUnitId.toLowerCase() !== line.orderUnitId.toLowerCase() ||
      typeof o.unitCode !== 'string' || o.unitCode.trim() === '' || o.unitCode.trim() !== o.unitCode ||
      !isOneOf(o.remainingState, SHIPMENT_REMAINING_STATES) || !isOneOf(o.readyState, SHIPMENT_READY_STATES)
    ) return null
    const measured = o.remainingState === 'Measured'
    const unmeasured = o.remainingState === 'Unmeasured'
    if (
      (measured ? !isRevisionDecimal(o.remaining, false) : o.remaining !== null) ||
      (unmeasured ? !isOneOf(o.unmeasuredReason, SHIPMENT_UNMEASURED_REASONS) : o.unmeasuredReason !== null)
    ) return null
    let ready: ShipmentReadyQuantity[] | null = null
    if (o.readyState === 'Allocated') {
      ready = decodeReadyQuantities(o.ready)
      if (ready === null) return null
    } else if (o.readyState === 'None') {
      if (!Array.isArray(o.ready) || o.ready.length !== 0) return null
      ready = []
    } else if (o.ready !== null) return null
    lines.push({
      lineId: o.lineId, lineNo: o.lineNo, orderUnitId: o.orderUnitId, unitCode: o.unitCode,
      remainingState: o.remainingState, remaining: measured ? o.remaining as string : null,
      unmeasuredReason: unmeasured ? o.unmeasuredReason as ShipmentUnmeasuredReason : null,
      readyState: o.readyState, ready,
    })
  }
  return { draftVersion: response.draftVersion, lines }
}

function isOneOf<T extends string>(v: unknown, values: readonly T[]): v is T {
  return typeof v === 'string' && (values as readonly string[]).includes(v)
}

/**
 * SAT-S11: a line's shippers — `[]` exactly when nothing is shipped, `null` only when something is; otherwise every name
 * a trimmed, non-blank actor, distinct and strictly ordinal (UTF-16 code unit order, as the server's ordinal sort).
 */
function isShippedByOf(v: unknown, nothingShipped: boolean): v is readonly string[] | null {
  if (v === null) return !nothingShipped
  if (!Array.isArray(v) || (v.length === 0) !== nothingShipped) return false
  return v.every((name, index) => isRevisionActor(name) && name.trim() === name &&
    (index === 0 || (v[index - 1] as string) < name))
}

/** Exact decimal text compared as text — never through a JS number. Both sides are already `isRevisionDecimal`. */
function compareDecimalText(a: string, b: string): number {
  const parts = (text: string) => {
    const [whole, fraction = ''] = text.split('.')
    return { whole: whole.replace(/^0+(?=\d)/, ''), fraction }
  }
  const left = parts(a)
  const right = parts(b)
  if (left.whole.length !== right.whole.length) return left.whole.length < right.whole.length ? -1 : 1
  if (left.whole !== right.whole) return left.whole < right.whole ? -1 : 1
  const scale = Math.max(left.fraction.length, right.fraction.length)
  const leftFraction = left.fraction.padEnd(scale, '0')
  const rightFraction = right.fraction.padEnd(scale, '0')
  return leftFraction === rightFraction ? 0 : leftFraction < rightFraction ? -1 : 1
}

/** The wire type is OpenAPI `int32`: a count above its maximum is not this contract. */
const INT32_MAX = 2147483647
const isCountOfLines = (v: unknown): v is number =>
  typeof v === 'number' && Number.isSafeInteger(v) && v >= 0 && v <= INT32_MAX

/**
 * DEC-SAL-005: `SalesOrderDraftLoadingProgressResponse` (#684), read exactly — and only as the loading facts OF the
 * detail on screen: the same version, and every line of that detail exactly once with its own number, order unit and
 * quantity text (a missing, extra, repeated or foreign line refuses the whole answer). Decimal text stays text. The
 * owner's order holds on every line — delivered ≤ shipped ≤ loaded ≤ instructed ≤ ordered (above Rev.0 the last step is not
 * required, SAT-D104: an instruction made under an earlier approved quantity may exceed a decreased one) — and a line has instruction
 * lines exactly when something was instructed. A body that does not fit is not shown as quantities.
 */
export function decodeLoadingProgress(value: unknown, bound: LoadingProgressBinding): LoadingProgress | null {
  const response = exact(value, ['draftVersion', 'lines'])
  if (
    response === null || typeof response.draftVersion !== 'string' || response.draftVersion !== bound.draftVersion ||
    !Array.isArray(response.lines) || response.lines.length !== bound.lines.length
  ) return null
  const answered = new Map<string, LoadingProgressLine>()
  for (const entry of response.lines) {
    const o = exact(entry, ['lineId', 'lineNo', 'orderUnitId', 'ordered', 'loadingInstructionLines', 'instructed',
      'loaded', 'shipped', 'delivered'])
    if (
      o === null || !isRevisionId(o.lineId) || answered.has(o.lineId.toLowerCase()) ||
      typeof o.lineNo !== 'number' || !Number.isSafeInteger(o.lineNo) || o.lineNo < 0 ||
      !isRevisionId(o.orderUnitId) || !isRevisionDecimal(o.ordered, true) || !isCountOfLines(o.loadingInstructionLines) ||
      !isRevisionDecimal(o.instructed, false) || !isRevisionDecimal(o.loaded, false) ||
      !isRevisionDecimal(o.shipped, false) || !isRevisionDecimal(o.delivered, false) ||
      compareDecimalText(o.delivered, o.shipped) > 0 || compareDecimalText(o.shipped, o.loaded) > 0 ||
      compareDecimalText(o.loaded, o.instructed) > 0 || (bound.revised !== true && compareDecimalText(o.instructed, o.ordered) > 0) ||
      // Instruction lines exist exactly when a quantity was instructed.
      (o.loadingInstructionLines === 0) !== !/[1-9]/.test(o.instructed)
    ) return null
    answered.set(o.lineId.toLowerCase(), {
      lineId: o.lineId, lineNo: o.lineNo, orderUnitId: o.orderUnitId, ordered: o.ordered,
      loadingInstructionLines: o.loadingInstructionLines, instructed: o.instructed, loaded: o.loaded,
      shipped: o.shipped, delivered: o.delivered,
    })
  }
  const lines: LoadingProgressLine[] = []
  for (const line of bound.lines) {
    const match = answered.get(line.lineId.toLowerCase())
    if (
      match === undefined || match.lineNo !== line.lineNo ||
      match.orderUnitId.toLowerCase() !== line.orderUnitId.toLowerCase() || match.ordered !== line.quantity
    ) return null
    lines.push(match)
  }
  return { draftVersion: response.draftVersion, lines }
}

/**
 * SAT-D8 / API-10: `SalesOrderDraftCustomerReturnsResponse`, read exactly — the two members `draftVersion` and `lines`,
 * and per line exactly `lineId`, `lineNo`, `orderUnitId`, `ordered`, `approvedReturned` (no member more or less) — and
 * only as the returns OF `detail`: the same version, and every line of that detail exactly once with its own number,
 * order unit and quantity text (a missing, extra, repeated or foreign line refuses the whole answer). `lineNo` is a JSON
 * integer (the Sales serializer writes numbers strictly). Decimal text stays text, never parsed into a JS number;
 * `ordered` is positive and `approvedReturned` may be zero (the owner answered: nothing approved). No relation between
 * the two is assumed — whether more may be returned than ordered is not this screen's rule. A body that does not fit is
 * not shown as quantities.
 */
export function decodeCustomerReturns(value: unknown, detail: DraftDetail): CustomerReturns | null {
  const response = exact(value, ['draftVersion', 'lines'])
  if (
    response === null || typeof response.draftVersion !== 'string' || response.draftVersion !== detail.draft.version ||
    !Array.isArray(response.lines) || response.lines.length !== detail.lines.length
  ) return null
  const answered = new Map<string, CustomerReturnLine>()
  for (const entry of response.lines) {
    const o = exact(entry, ['lineId', 'lineNo', 'orderUnitId', 'ordered', 'approvedReturned'])
    if (
      o === null || !isRevisionId(o.lineId) || answered.has(o.lineId.toLowerCase()) ||
      !isPositiveInt(o.lineNo, INT32_MAX) || !isRevisionId(o.orderUnitId) ||
      !isRevisionDecimal(o.ordered, true) || !isRevisionDecimal(o.approvedReturned, false)
    ) return null
    answered.set(o.lineId.toLowerCase(), {
      lineId: o.lineId, lineNo: o.lineNo, orderUnitId: o.orderUnitId, ordered: o.ordered, approvedReturned: o.approvedReturned,
    })
  }
  const lines: CustomerReturnLine[] = []
  for (const line of detail.lines) {
    const match = answered.get(line.lineId.toLowerCase())
    if (
      match === undefined || match.lineNo !== line.lineNo ||
      match.orderUnitId.toLowerCase() !== line.orderUnitId.toLowerCase() || match.ordered !== line.quantity
    ) return null
    lines.push(match)
  }
  return { draftVersion: response.draftVersion, lines }
}

/** Whether a decoded decimal text is above zero — a text test, never a JS number (the text is already exact). */
export const isNonZeroDecimalText = (text: string): boolean => /[1-9]/.test(text)

/* ── DEC-SAL-005 / AT-007: the cancellation of an approved order ────────────── */

/** The six DEC-SAL-005 categories, the decision's order. */
export const CANCELLATION_SOURCE = {
  activeAllocations: 'inventory.active-allocations',
  linkedPurchasing: 'purchasing.linked-orders',
  linkedProduction: 'manufacturing.linked-orders',
  loadingWithoutDispatchNote: 'logistics.loading-without-dispatch-note',
  uninvoicedDispatchNotes: 'invoicing.uninvoiced-dispatch-notes',
  unmatchedAdvances: 'finance.unmatched-advances',
} as const
export type CancellationSource = (typeof CANCELLATION_SOURCE)[keyof typeof CANCELLATION_SOURCE]
const CANCELLATION_SOURCES: readonly string[] = Object.values(CANCELLATION_SOURCE)

/**
 * What the preview knows of one category: the owner answered nothing (`None`) or records (`Present`, blocks); the owner
 * exists but could not be read (`Unreadable`, blocks — never zero); no module on main records this link (`NoSource`).
 */
export const CANCELLATION_STATUS = { none: 'None', present: 'Present', unreadable: 'Unreadable', noSource: 'NoSource' } as const
export type CancellationStatus = (typeof CANCELLATION_STATUS)[keyof typeof CANCELLATION_STATUS]
const CANCELLATION_STATUSES: readonly string[] = Object.values(CANCELLATION_STATUS)

export interface CancellationImpactSource {
  readonly source: CancellationSource
  readonly status: CancellationStatus
}

/** One line of an impact preview; a null member means its owner could not be read — never zero in its place. */
export interface ImpactLineFacts {
  readonly lineId: string
  readonly lineNo: number
  readonly orderUnitId: string
  readonly ordered: string
  readonly activeAllocations: number | null
  readonly allocatedKg: string | null
  readonly loadingInstructionLines: number | null
  readonly instructed: string | null
  readonly loaded: string | null
  readonly shipped: string | null
  readonly delivered: string | null
}

/** One line of the cancellation preview. */
export interface CancellationImpactLine extends ImpactLineFacts {
  /**
   * X1 / KLN-D28 (9): the line's active future supply allocations (the owner's count); the approved cancellation releases them
   * in its own transaction. Null exactly when the allocation owner could not be read.
   */
  readonly futureSupplyAllocations: number | null
}

export interface CancellationImpact {
  readonly draftVersion: string
  readonly revision: string
  readonly cancellable: boolean
  /** The identity of exactly this preview; the cancel command carries it back. */
  readonly impactToken: string
  readonly sources: readonly CancellationImpactSource[]
  readonly lines: readonly CancellationImpactLine[]
}

/** `SalesDraftCancelRequest`: every member present; the reason is required (the server trims and bounds it). */
export interface DraftCancelRequest {
  readonly expectedVersion: string
  readonly reason: string
  readonly impactToken: string
}

/** AT-007: the recorded cancellation — who, when, why, the revision cancelled and the preview it was decided on. */
export interface CancellationRecord {
  readonly revision: string
  readonly cancelledBy: string
  readonly cancelledAtUtc: string
  readonly reason: string
  readonly impactToken: string
  readonly sources: readonly CancellationImpactSource[]
}

export interface CancellationRead {
  readonly cancellation: CancellationRecord | null
}

const IMPACT_TOKEN_RE = /^[0-9a-f]{64}$/
const isCount = (v: unknown): v is number => typeof v === 'number' && Number.isInteger(v) && v >= 0 && v <= 2147483647

function decodeCancellationSources(value: unknown): readonly CancellationImpactSource[] | null {
  if (!Array.isArray(value) || value.length !== CANCELLATION_SOURCES.length) return null
  const sources: CancellationImpactSource[] = []
  for (const [index, entry] of value.entries()) {
    const o = exact(entry, ['source', 'status'])
    // The decision's six categories, each once, in its order; a status this build does not know is not shown.
    if (o === null || o.source !== CANCELLATION_SOURCES[index] || typeof o.status !== 'string' || !CANCELLATION_STATUSES.includes(o.status)) return null
    sources.push({ source: o.source as CancellationSource, status: o.status as CancellationStatus })
  }
  return sources
}

/**
 * DEC-SAL-005: `SalesOrderDraftCancellationImpactResponse`, read exactly and only as the preview OF `detail` (its version and
 * revision, every line once in order with its unit and quantity). An owner's numbers are null together or present together,
 * and null exactly when that owner is Unreadable — a body that does not fit is not shown.
 */
export function decodeCancellationImpact(value: unknown, detail: DraftDetail): CancellationImpact | null {
  const o = exact(value, ['draftVersion', 'revision', 'cancellable', 'impactToken', 'sources', 'lines'])
  if (
    o === null || o.draftVersion !== detail.draft.version || o.revision !== detail.draft.revision ||
    typeof o.cancellable !== 'boolean' || typeof o.impactToken !== 'string' || !IMPACT_TOKEN_RE.test(o.impactToken) ||
    !Array.isArray(o.lines) || o.lines.length !== detail.lines.length
  ) return null
  const sources = decodeCancellationSources(o.sources)
  if (sources === null) return null
  const statusOf = (source: CancellationSource) => sources.find((entry) => entry.source === source)?.status
  const allocationsRead = statusOf(CANCELLATION_SOURCE.activeAllocations) !== CANCELLATION_STATUS.unreadable
  const loadingRead = statusOf(CANCELLATION_SOURCE.loadingWithoutDispatchNote) !== CANCELLATION_STATUS.unreadable
  // URT-D113: linked production may be present on a cancellable order (the planner decides about it); an unreadable one may not.
  const blocked = sources.some((entry) => entry.status === CANCELLATION_STATUS.unreadable ||
    (entry.status === CANCELLATION_STATUS.present && entry.source !== CANCELLATION_SOURCE.linkedProduction))
  if (o.cancellable && blocked) return null
  const lines: CancellationImpactLine[] = []
  for (const [index, entry] of o.lines.entries()) {
    const l = exact(entry, ['lineId', 'lineNo', 'orderUnitId', 'ordered', 'activeAllocations', 'allocatedKg',
      'loadingInstructionLines', 'instructed', 'loaded', 'shipped', 'delivered', 'futureSupplyAllocations'])
    const line = detail.lines[index]
    if (
      l === null || !isRevisionId(l.lineId) || l.lineId.toLowerCase() !== line.lineId.toLowerCase() || l.lineNo !== line.lineNo ||
      !isRevisionId(l.orderUnitId) || l.orderUnitId.toLowerCase() !== line.orderUnitId.toLowerCase() || l.ordered !== line.quantity
    ) return null
    const allocation = [l.activeAllocations, l.allocatedKg, l.futureSupplyAllocations]
    const loading = [l.loadingInstructionLines, l.instructed, l.loaded, l.shipped, l.delivered]
    const allocationOk = allocationsRead
      ? isCount(l.activeAllocations) && isRevisionDecimal(l.allocatedKg, false) && isCount(l.futureSupplyAllocations)
      : allocation.every((member) => member === null)
    const loadingOk = loadingRead
      ? isCount(l.loadingInstructionLines) && [l.instructed, l.loaded, l.shipped, l.delivered].every((member) => isRevisionDecimal(member, false))
      : loading.every((member) => member === null)
    if (!allocationOk || !loadingOk) return null
    lines.push({
      lineId: l.lineId, lineNo: l.lineNo, orderUnitId: l.orderUnitId, ordered: l.ordered as string,
      activeAllocations: l.activeAllocations as number | null, allocatedKg: l.allocatedKg as string | null,
      loadingInstructionLines: l.loadingInstructionLines as number | null, instructed: l.instructed as string | null,
      loaded: l.loaded as string | null, shipped: l.shipped as string | null, delivered: l.delivered as string | null,
      futureSupplyAllocations: l.futureSupplyAllocations as number | null,
    })
  }
  return { draftVersion: o.draftVersion, revision: o.revision, cancellable: o.cancellable, impactToken: o.impactToken, sources, lines }
}

/** AT-007: `SalesOrderDraftCancellationResponse`, read exactly: null, or the recorded facts with the preview's categories. */
export function decodeCancellation(value: unknown): CancellationRead | null {
  const o = exact(value, ['cancellation'])
  if (o === null) return null
  if (o.cancellation === null) return { cancellation: null }
  const c = exact(o.cancellation, ['revision', 'cancelledBy', 'cancelledAtUtc', 'reason', 'impactToken', 'sources'])
  if (
    c === null || typeof c.revision !== 'string' || !REVISION_RE.test(c.revision) || !isRevisionActor(c.cancelledBy) ||
    !isRevisionInstant(c.cancelledAtUtc) || !isText(c.reason, LIMITS.note) || c.reason.trim().length === 0 ||
    typeof c.impactToken !== 'string' || !IMPACT_TOKEN_RE.test(c.impactToken)
  ) return null
  const sources = decodeCancellationSources(c.sources)
  if (sources === null) return null
  return {
    cancellation: {
      revision: c.revision, cancelledBy: c.cancelledBy, cancelledAtUtc: c.cancelledAtUtc, reason: c.reason,
      impactToken: c.impactToken, sources,
    },
  }
}

/* ── No 30 / SAT-D12: force-close of an approved order ─────────────────────── */

/** One category of the force-close preview: the cancellation's status plus whether it blocks the closure. */
export interface ForceCloseImpactSource {
  readonly source: CancellationSource
  readonly status: CancellationStatus
  /** SAT-D12: an uninvoiced dispatch note is shown but does not block; an unreadable owner always blocks. */
  readonly blocks: boolean
}

/** One line of the force-close preview: the cancellation's facts plus the remainder that would be closed. */
export interface ForceCloseImpactLine extends ImpactLineFacts {
  /** Ordered − shipped (exact); null when the loading owner could not be read. */
  readonly closedRemainder: string | null
}

export interface ForceCloseImpact {
  readonly draftVersion: string
  readonly revision: string
  readonly closable: boolean
  readonly impactToken: string
  readonly sources: readonly ForceCloseImpactSource[]
  readonly lines: readonly ForceCloseImpactLine[]
}

/**
 * `SalesDraftOverDeliveryApprovalRequest` (SAT-D30): every member present — the draft version, the line and the shipped total
 * exactly as the status read showed it (SAT-D213: the approval covers that total; another total is refused by the server).
 */
export interface DraftOverDeliveryApprovalRequest {
  readonly expectedVersion: string
  readonly lineId: string
  readonly shipped: string
}

/**
 * `SalesDraftLineClosureRequest` (SAT-D17): every member present — the draft version, the line and the shipped total exactly as
 * the status read showed it. No reason member (SAT-D215): the server refuses an extra member with 400.
 */
export interface DraftLineClosureRequest {
  readonly expectedVersion: string
  readonly lineId: string
  readonly shipped: string
}

/** `SalesDraftForceCloseRequest`: every member present; the reason is required (the server trims and bounds it). */
export interface DraftForceCloseRequest {
  readonly expectedVersion: string
  readonly reason: string
  readonly impactToken: string
}

export interface ForceClosureLine {
  readonly lineId: string
  readonly lineNo: number
  readonly ordered: string
  readonly shipped: string
  readonly closedRemainder: string
}

/** The recorded closure: who, when, why, the revision closed, the preview it was decided on and each line's closed remainder. */
export interface ForceClosureRecord {
  readonly revision: string
  readonly closedBy: string
  readonly closedAtUtc: string
  readonly reason: string
  readonly impactToken: string
  readonly sources: readonly ForceCloseImpactSource[]
  readonly lines: readonly ForceClosureLine[]
}

export interface ForceClosureRead {
  readonly forceClosure: ForceClosureRecord | null
}

/** The closure's own blocking rule, mirrored only to refuse a body that contradicts it (the server decides). */
function forceCloseBlocks(source: CancellationSource, status: CancellationStatus): boolean {
  if (status === CANCELLATION_STATUS.unreadable) return true
  if (status !== CANCELLATION_STATUS.present) return false
  // SAT-D12: the server blocks every present source except the uninvoiced dispatch notes (a warning only).
  return source !== CANCELLATION_SOURCE.uninvoicedDispatchNotes
}

function decodeForceCloseSources(value: unknown): readonly ForceCloseImpactSource[] | null {
  if (!Array.isArray(value) || value.length !== CANCELLATION_SOURCES.length) return null
  const sources: ForceCloseImpactSource[] = []
  for (const [index, entry] of value.entries()) {
    const o = exact(entry, ['source', 'status', 'blocks'])
    if (
      o === null || o.source !== CANCELLATION_SOURCES[index] || typeof o.status !== 'string' ||
      !CANCELLATION_STATUSES.includes(o.status) || typeof o.blocks !== 'boolean' ||
      o.blocks !== forceCloseBlocks(o.source as CancellationSource, o.status as CancellationStatus)
    ) return null
    sources.push({ source: o.source as CancellationSource, status: o.status as CancellationStatus, blocks: o.blocks })
  }
  return sources
}

/**
 * No 30: `SalesOrderDraftForceCloseImpactResponse`, read exactly and only as the preview OF `detail`. An owner's numbers are
 * null together or present together, null exactly when that owner is Unreadable; `closable` never stands beside a blocking
 * source.
 */
export function decodeForceCloseImpact(value: unknown, detail: DraftDetail): ForceCloseImpact | null {
  const o = exact(value, ['draftVersion', 'revision', 'closable', 'impactToken', 'sources', 'lines'])
  if (
    o === null || o.draftVersion !== detail.draft.version || o.revision !== detail.draft.revision ||
    typeof o.closable !== 'boolean' || typeof o.impactToken !== 'string' || !IMPACT_TOKEN_RE.test(o.impactToken) ||
    !Array.isArray(o.lines) || o.lines.length !== detail.lines.length
  ) return null
  const sources = decodeForceCloseSources(o.sources)
  if (sources === null) return null
  if (o.closable && sources.some((entry) => entry.blocks)) return null
  const statusOf = (source: CancellationSource) => sources.find((entry) => entry.source === source)?.status
  const allocationsRead = statusOf(CANCELLATION_SOURCE.activeAllocations) !== CANCELLATION_STATUS.unreadable
  const loadingRead = statusOf(CANCELLATION_SOURCE.loadingWithoutDispatchNote) !== CANCELLATION_STATUS.unreadable
  const lines: ForceCloseImpactLine[] = []
  for (const [index, entry] of o.lines.entries()) {
    const l = exact(entry, ['lineId', 'lineNo', 'orderUnitId', 'ordered', 'activeAllocations', 'allocatedKg',
      'loadingInstructionLines', 'instructed', 'loaded', 'shipped', 'delivered', 'closedRemainder'])
    const line = detail.lines[index]
    if (
      l === null || !isRevisionId(l.lineId) || l.lineId.toLowerCase() !== line.lineId.toLowerCase() || l.lineNo !== line.lineNo ||
      !isRevisionId(l.orderUnitId) || l.orderUnitId.toLowerCase() !== line.orderUnitId.toLowerCase() || l.ordered !== line.quantity
    ) return null
    const allocationOk = allocationsRead
      ? isCount(l.activeAllocations) && isRevisionDecimal(l.allocatedKg, false)
      : l.activeAllocations === null && l.allocatedKg === null
    const loadingOk = loadingRead
      ? isCount(l.loadingInstructionLines) &&
        [l.instructed, l.loaded, l.shipped, l.delivered, l.closedRemainder].every((member) => isRevisionDecimal(member, false))
      : [l.loadingInstructionLines, l.instructed, l.loaded, l.shipped, l.delivered, l.closedRemainder].every((member) => member === null)
    if (!allocationOk || !loadingOk) return null
    lines.push({
      lineId: l.lineId, lineNo: l.lineNo, orderUnitId: l.orderUnitId, ordered: l.ordered as string,
      activeAllocations: l.activeAllocations as number | null, allocatedKg: l.allocatedKg as string | null,
      loadingInstructionLines: l.loadingInstructionLines as number | null, instructed: l.instructed as string | null,
      loaded: l.loaded as string | null, shipped: l.shipped as string | null, delivered: l.delivered as string | null,
      closedRemainder: l.closedRemainder as string | null,
    })
  }
  return { draftVersion: o.draftVersion, revision: o.revision, closable: o.closable, impactToken: o.impactToken, sources, lines }
}

/** SAT-D32 / SAT-D215: `SalesDraftCloseRequest` — the expected version only; no reason. */
export interface DraftCloseRequest {
  readonly expectedVersion: string
}

/** SAT-D32: the recorded user closure — the revision closed, who closed it and when (no reason, no remainder). */
export interface UserClosureRecord {
  readonly revision: string
  readonly closedBy: string
  readonly closedAtUtc: string
}

export interface UserClosureRead {
  readonly userClosure: UserClosureRecord | null
}

/** SAT-D32: `SalesOrderDraftUserClosureResponse`, read exactly: null, or the recorded facts. */
export function decodeUserClosure(value: unknown): UserClosureRead | null {
  const o = exact(value, ['userClosure'])
  if (o === null) return null
  if (o.userClosure === null) return { userClosure: null }
  const c = exact(o.userClosure, ['revision', 'closedBy', 'closedAtUtc'])
  if (
    c === null || typeof c.revision !== 'string' || !REVISION_RE.test(c.revision) || !isRevisionActor(c.closedBy) ||
    !isRevisionInstant(c.closedAtUtc)
  ) return null
  return { userClosure: { revision: c.revision, closedBy: c.closedBy, closedAtUtc: c.closedAtUtc } }
}

/** SAT-D538: `SalesDraftCashConversionRequest` — the expected version and the required reason (the server's rules decide). */
export interface DraftCashConversionRequest {
  readonly expectedVersion: string
  readonly reason: string
}

/** SAT-D538: the recorded conversion to cash — the revision it was converted at, who, when and why. */
export interface CashConversionRecord {
  readonly revision: string
  readonly convertedBy: string
  readonly convertedAtUtc: string
  readonly reason: string
}

export interface CashConversionRead {
  readonly cashConversion: CashConversionRecord | null
}

/** SAT-D538: `SalesOrderDraftCashConversionResponse`, read exactly: null, or the recorded facts with a non-blank reason. */
export function decodeCashConversion(value: unknown): CashConversionRead | null {
  const o = exact(value, ['cashConversion'])
  if (o === null) return null
  if (o.cashConversion === null) return { cashConversion: null }
  const c = exact(o.cashConversion, ['revision', 'convertedBy', 'convertedAtUtc', 'reason'])
  if (
    c === null || typeof c.revision !== 'string' || !REVISION_RE.test(c.revision) || !isRevisionActor(c.convertedBy) ||
    !isRevisionInstant(c.convertedAtUtc) || !isText(c.reason, LIMITS.note) || c.reason.trim().length === 0
  ) return null
  return { cashConversion: { revision: c.revision, convertedBy: c.convertedBy, convertedAtUtc: c.convertedAtUtc, reason: c.reason } }
}

/** No 30: `SalesOrderDraftForceClosureResponse`, read exactly: null, or the recorded facts. */
export function decodeForceClosure(value: unknown): ForceClosureRead | null {
  const o = exact(value, ['forceClosure'])
  if (o === null) return null
  if (o.forceClosure === null) return { forceClosure: null }
  const c = exact(o.forceClosure, ['revision', 'closedBy', 'closedAtUtc', 'reason', 'impactToken', 'sources', 'lines'])
  if (
    c === null || typeof c.revision !== 'string' || !REVISION_RE.test(c.revision) || !isRevisionActor(c.closedBy) ||
    !isRevisionInstant(c.closedAtUtc) || !isText(c.reason, LIMITS.note) || c.reason.trim().length === 0 ||
    typeof c.impactToken !== 'string' || !IMPACT_TOKEN_RE.test(c.impactToken) || !Array.isArray(c.lines)
  ) return null
  const sources = decodeForceCloseSources(c.sources)
  if (sources === null) return null
  const lines: ForceClosureLine[] = []
  for (const entry of c.lines) {
    const l = exact(entry, ['lineId', 'lineNo', 'ordered', 'shipped', 'closedRemainder'])
    if (
      l === null || !isRevisionId(l.lineId) || !isPositiveInt(l.lineNo, LIMITS.lines) ||
      ![l.ordered, l.shipped, l.closedRemainder].every((member) => isRevisionDecimal(member, false))
    ) return null
    lines.push({ lineId: l.lineId, lineNo: l.lineNo as number, ordered: l.ordered as string, shipped: l.shipped as string,
      closedRemainder: l.closedRemainder as string })
  }
  return {
    forceClosure: {
      revision: c.revision, closedBy: c.closedBy, closedAtUtc: c.closedAtUtc, reason: c.reason,
      impactToken: c.impactToken, sources, lines,
    },
  }
}

/**
 * A problem body, read leniently: platform 401/403/404 may be plain ProblemDetails
 * with extra members and no `code`. Only what the contract names is taken, and a
 * body that is not a problem at all yields null — the status still speaks.
 */
export function decodeProblem(value: unknown, status: number): SalesProblem | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const o = value as Obj
  if (o.status !== undefined && o.status !== status) return null
  const errors: SalesFieldError[] = []
  if (Array.isArray(o.errors)) {
    for (const entry of o.errors) {
      if (typeof entry !== 'object' || entry === null) continue
      const e = entry as Obj
      if (typeof e.field === 'string' && typeof e.code === 'string') errors.push({ field: e.field, code: e.code })
    }
  }
  return {
    status,
    title: typeof o.title === 'string' ? o.title : '',
    code: typeof o.code === 'string' ? o.code : null,
    correlationId: typeof o.correlationId === 'string' ? o.correlationId : null,
    errors,
  }
}

/* ── SALES-A2a: the two reference LIST reads of the create form's selects ────── */

/**
 * `GET /api/v1/sales/references/currencies?effectiveOn=` → `SalesCurrencyOptionsV1`: the Settings owner's
 * currency candidates of the company, each revalidated for the Sales operation on the date, as
 * `SalesCurrencyReferenceV1` rows. The code is a label; `currencyId` is the only identity sent back.
 */
export interface CurrencyOption {
  readonly currencyId: string
  readonly code: string
  readonly profileId: string
  readonly profileVersion: string
}

/**
 * `GET /api/v1/sales/references/contact-information?partyId=&companyAccountId=` →
 * `SalesContactInformationOptionsV1`: the Cari owner's ACTIVE delivery addresses and contact persons of
 * one party account, with the owner's versions — what a draft stores as `{id, expectedVersion}`.
 * `text` is the owner's address joined for display; no channel, phone or e-mail crosses into Sales.
 */
export interface AddressOption {
  readonly id: string
  readonly version: string
  readonly purpose: string
  readonly text: string
}

export interface ContactOption {
  readonly id: string
  readonly version: string
  readonly displayName: string
  readonly jobTitle: string | null
  readonly purpose: string
}

export interface ContactInformationOptions {
  readonly partyId: string
  readonly companyAccountId: string
  readonly accountVersion: string
  readonly addresses: readonly AddressOption[]
  readonly contacts: readonly ContactOption[]
}

/**
 * No price, discount, amount or payment member has any place on these reads (Sinan §4 #66
 * 5738113623: a reference read never carries a price). A body that names one anywhere — even
 * unused — is not the contract this build was written for, and is refused as malformed.
 */
const PRICE_LIKE_KEY = /price|discount|amount|payment|fiyat|iskonto|tutar/i

export function hasPriceLikeKey(value: unknown): boolean {
  if (Array.isArray(value)) return value.some(hasPriceLikeKey)
  if (typeof value !== 'object' || value === null) return false
  return Object.entries(value as Obj).some(([key, member]) => PRICE_LIKE_KEY.test(key) || hasPriceLikeKey(member))
}

const CURRENCY_OPTION_KEYS = ['companyId', 'effectiveOn', 'currencyId', 'code', 'label', 'profileId', 'profileVersion'] as const
const isNullableText = (v: unknown, max: number): v is string | null => v === null || isText(v, max)

/** The list bound to the company and date it was read for; any row of another company or date fails the whole read. */
export function decodeCurrencyOptions(value: unknown, companyId: string, effectiveOn: string): readonly CurrencyOption[] | null {
  if (hasPriceLikeKey(value)) return null
  const o = exact(value, ['companyId', 'effectiveOn', 'currencies'])
  if (o === null || o.companyId !== companyId || o.effectiveOn !== effectiveOn || !Array.isArray(o.currencies)) return null
  const currencies: CurrencyOption[] = []
  const ids = new Set<string>()
  for (const entry of o.currencies) {
    const c = exact(entry, CURRENCY_OPTION_KEYS)
    if (
      c === null ||
      c.companyId !== companyId ||
      c.effectiveOn !== effectiveOn ||
      !isReferenceId(c.currencyId) ||
      ids.has(c.currencyId) ||
      !isText(c.code, 64) ||
      !isText(c.label, 200) ||
      !isReferenceId(c.profileId) ||
      !isOwnerVersion(c.profileVersion)
    ) {
      return null
    }
    ids.add(c.currencyId)
    currencies.push({ currencyId: c.currencyId, code: c.code, profileId: c.profileId, profileVersion: c.profileVersion })
  }
  return currencies
}

const ADDRESS_OPTION_KEYS = ['id', 'version', 'purpose', 'text', 'countryCode', 'line1', 'line2', 'city', 'district', 'postalCode'] as const
const CONTACT_OPTION_KEYS = ['id', 'version', 'displayName', 'jobTitle', 'purpose'] as const

/** The options bound to the company and the party account they were read for. */
export function decodeContactInformationOptions(
  value: unknown,
  companyId: string,
  partyId: string,
  companyAccountId: string,
): ContactInformationOptions | null {
  if (hasPriceLikeKey(value)) return null
  const o = exact(value, ['companyId', 'partyId', 'companyAccountId', 'accountVersion', 'addresses', 'contacts'])
  if (
    o === null ||
    o.companyId !== companyId ||
    o.partyId !== partyId ||
    o.companyAccountId !== companyAccountId ||
    !isOwnerVersion(o.accountVersion) ||
    !Array.isArray(o.addresses) ||
    !Array.isArray(o.contacts)
  ) {
    return null
  }
  const addresses: AddressOption[] = []
  const addressIds = new Set<string>()
  for (const entry of o.addresses) {
    const a = exact(entry, ADDRESS_OPTION_KEYS)
    if (
      a === null ||
      !isReferenceId(a.id) ||
      addressIds.has(a.id) ||
      !isOwnerVersion(a.version) ||
      !isText(a.purpose, 64) ||
      !isText(a.text, 1000) ||
      !isText(a.countryCode, 8) ||
      !isText(a.line1, 500) ||
      !isNullableText(a.line2, 500) ||
      !isNullableText(a.city, 200) ||
      !isNullableText(a.district, 200) ||
      !isNullableText(a.postalCode, 32)
    ) {
      return null
    }
    addressIds.add(a.id)
    addresses.push({ id: a.id, version: a.version, purpose: a.purpose, text: a.text })
  }
  const contacts: ContactOption[] = []
  const contactIds = new Set<string>()
  for (const entry of o.contacts) {
    const c = exact(entry, CONTACT_OPTION_KEYS)
    if (
      c === null ||
      !isReferenceId(c.id) ||
      contactIds.has(c.id) ||
      !isOwnerVersion(c.version) ||
      !isText(c.displayName, 200) ||
      !isNullableText(c.jobTitle, 200) ||
      !isText(c.purpose, 64)
    ) {
      return null
    }
    contactIds.add(c.id)
    contacts.push({ id: c.id, version: c.version, displayName: c.displayName, jobTitle: c.jobTitle, purpose: c.purpose })
  }
  return { partyId, companyAccountId, accountVersion: o.accountVersion, addresses, contacts }
}

/**
 * `GET /api/v1/sales/references/account-default-currency?partyId=&companyAccountId=` → `SalesAccountDefaultCurrencyV1`
 * (#1189 7657376509 item 7): the currency a new order or quote of the chosen customer account starts in — the customer's
 * single credit-limit currency (`CustomerCreditLimit`) or, without one, the company's functional currency
 * (`CompanyFunctionalCurrency`). A suggestion only; never an amount.
 */
export type AccountDefaultCurrencySource = 'CustomerCreditLimit' | 'CompanyFunctionalCurrency'

export interface AccountDefaultCurrency {
  readonly partyId: string
  readonly companyAccountId: string
  readonly currencyId: string
  readonly source: AccountDefaultCurrencySource
}

const ACCOUNT_DEFAULT_CURRENCY_KEYS = ['companyId', 'partyId', 'companyAccountId', 'currencyId', 'source'] as const
const isAccountDefaultCurrencySource = (v: unknown): v is AccountDefaultCurrencySource =>
  v === 'CustomerCreditLimit' || v === 'CompanyFunctionalCurrency'

/** Bound to the company and party account it was read for; any other key, source or identity is malformed (null). */
export function decodeAccountDefaultCurrency(
  value: unknown,
  companyId: string,
  partyId: string,
  companyAccountId: string,
): AccountDefaultCurrency | null {
  const o = exact(value, ACCOUNT_DEFAULT_CURRENCY_KEYS)
  if (
    o === null ||
    o.companyId !== companyId ||
    o.partyId !== partyId ||
    o.companyAccountId !== companyAccountId ||
    !isReferenceId(o.currencyId) ||
    !isAccountDefaultCurrencySource(o.source)
  ) {
    return null
  }
  return { partyId, companyAccountId, currencyId: o.currencyId, source: o.source }
}

/** SAT-D115: the customer's rejection of the CURRENT revision, or null. */
export function currentRevisionRejection(detail: DraftDetail): CustomerRejectionFacts | null {
  return detail.customerAcceptance.rejections.find((rejection) => rejection.revision === detail.draft.revision) ?? null
}
