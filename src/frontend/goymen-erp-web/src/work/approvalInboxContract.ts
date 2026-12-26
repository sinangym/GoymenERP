/**
 * D-05 "Onaylarım" — the Work read of native approvals waiting for the signed-in actor (#639/#644/#645,
 * `GET /api/v1/work/approvals[?kind=&cursor=]` and `GET /api/v1/work/approvals/{kind}/{approvalId}`).
 *
 * Each connected native kind is read on its own: one kind per list request (an omitted kind stays the Finance default
 * of the first pilot; Sales is always asked for explicitly), and every answer is bound to the kind, company and record
 * that were asked for. The Work read is a thin projection of each owner's own pending-approval read — the owner decides
 * who may see a record and owns every decision — so:
 *  - a Finance item is judged by Finance's own pending-batch rules, by mapping it back onto the Finance batch shape;
 *  - a Sales item is the Sales draft awaiting its internal approval (`PendingApproval`), with its document number,
 *    commercial revision and version, and `isOwnDraft` as a FACT the Sales screen's own policy interprets;
 *  - an Inventory item (#667) is a stock-count difference or a stock scrap still awaiting its decision, judged by
 *    Inventory's own count/scrap rules, by mapping it back onto the Inventory view the label screen itself reads.
 *    The two Inventory kinds are read under the Work approval contract 2.0 (#683), which adds the label's own readable
 *    `labelCode` to each item; an Inventory item without a valid one is not an answer to that request.
 * An item of another kind, company or state, a duplicate, or an unknown member is not this contract: the whole answer
 * is refused rather than partly shown.
 */

import {
  decodePendingBatch,
  decodePendingDetail,
  type OfficialInvoicePendingDetail,
} from '../finance/officialInvoiceImportApprovalContract'
import { decodeStockCountView } from '../inventory/stockCountContract'
import { decodeStockScrapView } from '../inventory/stockScrapContract'
import { STOCK_PARTY_KINDS, type StockPartyKind } from '../inventory/stockDisplayContract'
import {
  GM_JOURNAL_REVERSAL_KIND,
  GM_NORMAL_JOURNAL_DRAFT_KIND,
  decodeGmJournalItem,
  type GmJournalApprovalItem,
  type GmJournalApprovalItemOf,
} from './gmJournalDecisionContract'

export const FINANCE_OFFICIAL_INVOICE_IMPORT_KIND = 'finance.official-invoice-import.v1'
export const SALES_ORDER_DRAFT_KIND = 'sales.order-draft.v1'
export const INVENTORY_STOCK_COUNT_KIND = 'inventory.stock-count.v1'
export const INVENTORY_STOCK_SCRAP_KIND = 'inventory.stock-scrap.v1'
export type ApprovalKind =
  | typeof FINANCE_OFFICIAL_INVOICE_IMPORT_KIND
  | typeof SALES_ORDER_DRAFT_KIND
  | typeof INVENTORY_STOCK_COUNT_KIND
  | typeof INVENTORY_STOCK_SCRAP_KIND
  // WRK-03 (KLN-D129): the two General Manager journal kinds, read from the Work inbox and decided row by row.
  | typeof GM_JOURNAL_REVERSAL_KIND
  | typeof GM_NORMAL_JOURNAL_DRAFT_KIND
export const APPROVAL_KINDS: readonly ApprovalKind[] = [
  FINANCE_OFFICIAL_INVOICE_IMPORT_KIND, SALES_ORDER_DRAFT_KIND, INVENTORY_STOCK_COUNT_KIND, INVENTORY_STOCK_SCRAP_KIND,
  GM_JOURNAL_REVERSAL_KIND, GM_NORMAL_JOURNAL_DRAFT_KIND,
]
export const isApprovalKind = (value: unknown): value is ApprovalKind =>
  typeof value === 'string' && (APPROVAL_KINDS as readonly string[]).includes(value)

/**
 * The opt-in selector of the Work approval reads (#683). Under `2.0` the two Inventory kinds publish `labelCode`; the
 * server acknowledges the selection with the same header. Finance and Sales are read without it, as accepted.
 */
export const WORK_APPROVAL_CONTRACT_HEADER = 'X-ERP-Work-Approval-Contract'
export const INVENTORY_LABEL_DISPLAY_CONTRACT = '2.0'
/** Inventory's own bound for a label code (`MaterialLabel.MaximumCodeLength`). */
export const LABEL_CODE_MAX_LENGTH = 64

/** The contract a kind is read under: `2.0` for the two Inventory kinds, none (the legacy read) for every other. */
export function workApprovalContractOf(kind: string): typeof INVENTORY_LABEL_DISPLAY_CONTRACT | null {
  return kind === INVENTORY_STOCK_COUNT_KIND || kind === INVENTORY_STOCK_SCRAP_KIND ? INVENTORY_LABEL_DISPLAY_CONTRACT : null
}

export const WORK_APPROVALS_PATH = '/work/approvals'
export const workApprovalPath = (kind: string, approvalId: string) =>
  `${WORK_APPROVALS_PATH}/${encodeURIComponent(kind)}/${encodeURIComponent(approvalId)}`

export interface FinanceApprovalItem {
  readonly kind: typeof FINANCE_OFFICIAL_INVOICE_IMPORT_KIND
  readonly approvalId: string
  readonly companyId: string
  readonly status: 'Pending'
  readonly version: string
  readonly batchVersion: string
  readonly checksum: string
  readonly templateVersion: string
  readonly itemCount: number
  readonly submittedBy: string
  readonly submittedAtUtc: string
}

export interface SalesApprovalItem {
  readonly kind: typeof SALES_ORDER_DRAFT_KIND
  /** The Sales owner's draft id: the native record opened at `/satis/siparisler/{draftId}`. */
  readonly approvalId: string
  readonly companyId: string
  readonly status: 'PendingApproval'
  readonly version: string
  readonly revision: string
  readonly documentNo: string
  /** A fact about the signed-in caller (they created this draft) — never a decision; the Sales screen applies its policy. */
  readonly isOwnDraft: boolean
  readonly submittedBy: string
  readonly submittedAtUtc: string
}

/** What a stock count and a stock scrap awaiting their decision have in common: the label and its position. */
interface InventoryApprovalFacts {
  /** The Inventory owner's count/scrap id. The record is decided on the label's own screen, `/stok/etiket/{labelId}`. */
  readonly approvalId: string
  readonly companyId: string
  readonly status: 'PendingApproval'
  /** The label's version, as the producer publishes it for both `version` and `labelVersion`. */
  readonly version: string
  readonly labelId: string
  /** The label's readable code, published by Inventory under contract 2.0. Display only: `labelId` stays the binding. */
  readonly labelCode: string
  readonly productId: string
  readonly locationId: string
  readonly labelVersion: string
  readonly ownerKind: StockPartyKind
  readonly ownerId: string
  readonly custodianKind: StockPartyKind
  readonly custodianId: string
  readonly block: 'Free' | 'Blocked'
  /** Canonical kilograms as text; never parsed into a number here. */
  readonly bookKg: string
  readonly reason: string
  readonly submittedBy: string
  readonly submittedAtUtc: string
}

export interface InventoryStockCountApprovalItem extends InventoryApprovalFacts {
  readonly kind: typeof INVENTORY_STOCK_COUNT_KIND
  /** counted − book, signed and never zero: a count without a difference awaits nobody. */
  readonly differenceKg: string
  readonly countedKg: string
}

/**
 * A scrap's quantity in the label's own measure (H, Inventory ebe9bb5b): a kilogram label publishes `bookKg`, `scrapKg` and
 * `remainingKg`; a piece or metre label publishes `baseQuantity` instead, in its unit profile's own scale. Exactly one of the
 * two comes; both or neither is not an answer. Every quantity is the producer's decimal text, never parsed into a number.
 */
export type StockScrapQuantity =
  | { readonly measure: 'kg'; readonly book: string; readonly scrap: string; readonly remaining: string }
  | {
      readonly measure: 'base'; readonly unitId: string
      /** The unit's code as Settings names it ("adet", "m"), published by the server for display; never a computation input. */
      readonly unitCode: string
      readonly unitProfileId: string; readonly unitProfileVersion: string
      readonly quantityScale: number; readonly book: string; readonly scrap: string; readonly remaining: string
    }

export interface InventoryStockScrapApprovalItem extends Omit<InventoryApprovalFacts, 'bookKg'> {
  readonly kind: typeof INVENTORY_STOCK_SCRAP_KIND
  /** book, scrap and remaining (book − scrap), in the label's measure. */
  readonly quantity: StockScrapQuantity
}

export type InventoryApprovalItem = InventoryStockCountApprovalItem | InventoryStockScrapApprovalItem

export type ApprovalItem = FinanceApprovalItem | SalesApprovalItem | InventoryApprovalItem | GmJournalApprovalItem
export type ApprovalItemOf<K extends ApprovalKind> = Extract<ApprovalItem, { readonly kind: K }>

/**
 * An item of a readable page that this client cannot read (proje kuralı: one unknown or malformed item must not stop
 * every approval). It carries no fact and no decision: the screen names it as unreadable and sends the user to the record's
 * own screen. `approvalId` is kept only when it is itself a well-formed id, for a stable row key; nothing is shown from it.
 */
export interface UnreadableApprovalItem {
  readonly position: number
  readonly approvalId: string | null
}

/**
 * The unreadable items of several pages, each once: one whose id is readable is kept once by that id (a page boundary that
 * repeats it shows it once, as a readable row would be); one without a readable id cannot be matched and is kept as it is.
 */
export function mergeUnreadable(shown: readonly UnreadableApprovalItem[], next: readonly UnreadableApprovalItem[]): UnreadableApprovalItem[] {
  const seen = new Set(shown.map((item) => item.approvalId).filter((id): id is string => id !== null))
  const merged = [...shown]
  for (const item of next) {
    if (item.approvalId !== null) {
      if (seen.has(item.approvalId)) continue
      seen.add(item.approvalId)
    }
    merged.push(item)
  }
  return merged
}

export interface ApprovalPage<I extends ApprovalItem = ApprovalItem> {
  readonly companyId: string
  readonly items: readonly I[]
  /** The page's items this client could not read, in wire order. The readable ones are in `items`. */
  readonly unreadable: readonly UnreadableApprovalItem[]
  /** Opaque; null is the end of the queue. */
  readonly nextCursor: string | null
}

export interface FinanceApprovalDetail {
  readonly item: FinanceApprovalItem
  readonly preview: OfficialInvoicePendingDetail['preview']
}

export interface SalesApprovalDetail {
  readonly item: SalesApprovalItem
}

/** Inventory's detail is the item alone: the label screen reads the record, its history and its position afresh. */
export interface InventoryApprovalDetail {
  readonly item: InventoryApprovalItem
}

export type ApprovalDetail = FinanceApprovalDetail | SalesApprovalDetail | InventoryApprovalDetail

const FINANCE_ITEM_KEYS = [
  'kind', 'approvalId', 'companyId', 'status', 'version', 'batchVersion', 'checksum', 'templateVersion', 'itemCount',
  'submittedBy', 'submittedAtUtc',
] as const

const SALES_ITEM_KEYS = [
  'kind', 'approvalId', 'companyId', 'status', 'version', 'revision', 'documentNo', 'isOwnDraft', 'submittedBy',
  'submittedAtUtc',
] as const

/** The producer's exact members under contract 2.0 (#667/#683 `InventoryStockCountNativeApprovalReadItemV1`). */
const INVENTORY_COUNT_ITEM_KEYS = [
  'kind', 'approvalId', 'companyId', 'status', 'version', 'labelId', 'productId', 'locationId', 'differenceKg',
  'submittedBy', 'submittedAtUtc', 'labelVersion', 'ownerKind', 'ownerId', 'custodianKind', 'custodianId', 'block',
  'bookKg', 'countedKg', 'reason', 'labelCode',
] as const

/** The producer's exact members under contract 2.0 (#667/#683 `InventoryStockScrapNativeApprovalReadItemV1`). */
const INVENTORY_SCRAP_ITEM_KEYS = [
  'kind', 'approvalId', 'companyId', 'status', 'version', 'labelId', 'productId', 'locationId', 'scrapKg',
  'submittedBy', 'submittedAtUtc', 'labelVersion', 'ownerKind', 'ownerId', 'custodianKind', 'custodianId', 'block',
  'bookKg', 'remainingKg', 'reason', 'labelCode',
] as const
const SCRAP_KG_KEYS = ['bookKg', 'scrapKg', 'remainingKg'] as const
/** A piece or metre scrap (ebe9bb5b): the same members, the three kilogram ones replaced by `baseQuantity`. */
const INVENTORY_BASE_SCRAP_ITEM_KEYS = [
  ...INVENTORY_SCRAP_ITEM_KEYS.filter((key) => !(SCRAP_KG_KEYS as readonly string[]).includes(key)), 'baseQuantity',
] as const
const BASE_QUANTITY_KEYS = ['unitId', 'unitCode', 'unitProfileId', 'unitProfileVersion', 'quantityScale', 'bookQuantity', 'scrapQuantity',
  'remainingQuantity'] as const
/** A unit code as Settings publishes it: non-empty, untrimmed-free, short, one line. */
const isUnitCode = (value: unknown): value is string => typeof value === 'string' && value.length > 0 && value.length <= 32
  && value.trim() === value && !/[\u0000-\u001f]/.test(value)
/** The highest scale a unit profile carries (the transfer and fiscal-classification readers' bound). */
const MAX_QUANTITY_SCALE = 28

/** Canonical non-negative decimal text within `scale` fraction digits: no sign, no leading or trailing zeros. */
function isScaledQuantity(value: unknown, scale: number): value is string {
  return typeof value === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]*[1-9])?$/.test(value) && value.replace('.', '').length <= 29
    && (value.split('.')[1]?.length ?? 0) <= scale
}
const scaled = (value: string, scale: number): bigint => {
  const [whole, fraction = ''] = value.split('.')
  return BigInt(whole + fraction.padEnd(scale, '0'))
}

/** The base-unit quantity of a piece or metre scrap: positive scrap no larger than the book, remaining = book − scrap exactly. */
function decodeBaseScrapQuantity(value: unknown): StockScrapQuantity | null {
  if (!isObject(value) || !exact(value, BASE_QUANTITY_KEYS) || !isId(value.unitId) || !isUnitCode(value.unitCode)
    || !isId(value.unitProfileId)
    || typeof value.unitProfileVersion !== 'string' || !VERSION.test(value.unitProfileVersion)
    || typeof value.quantityScale !== 'number' || !Number.isSafeInteger(value.quantityScale) || value.quantityScale < 0
    || value.quantityScale > MAX_QUANTITY_SCALE) return null
  const scale = value.quantityScale
  if (!isScaledQuantity(value.bookQuantity, scale) || !isScaledQuantity(value.scrapQuantity, scale)
    || !isScaledQuantity(value.remainingQuantity, scale)) return null
  const book = scaled(value.bookQuantity, scale)
  const scrap = scaled(value.scrapQuantity, scale)
  if (scrap <= 0n || scrap > book || scaled(value.remainingQuantity, scale) !== book - scrap) return null
  return {
    measure: 'base', unitId: value.unitId, unitCode: value.unitCode, unitProfileId: value.unitProfileId, unitProfileVersion: value.unitProfileVersion,
    quantityScale: scale, book: value.bookQuantity, scrap: value.scrapQuantity, remaining: value.remainingQuantity,
  }
}

type Obj = Record<string, unknown>

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const EMPTY_GUID = '00000000-0000-0000-0000-000000000000'
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/
const REVISION = /^Rev\.(?:0|[1-9][0-9]*)$/
const VERSION = /^[1-9][0-9]*$/

function isObject(value: unknown): value is Obj {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function exact(value: Obj, keys: readonly string[]): boolean {
  const own = Object.keys(value)
  return own.length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}

const isId = (value: unknown): value is string => typeof value === 'string' && GUID.test(value) && value !== EMPTY_GUID
const isFilled = (value: unknown, max: number): value is string =>
  typeof value === 'string' && value.trim().length > 0 && value.length <= max
const isInstant = (value: unknown): value is string =>
  typeof value === 'string' && INSTANT.test(value) && !Number.isNaN(Date.parse(value))

/** The Finance batch this Work item projects; Finance's decoder then judges every member by its own rules. */
function asFinanceBatch(item: Obj): Obj {
  return {
    batchId: item.approvalId,
    companyId: item.companyId,
    batchVersion: item.batchVersion,
    batchChecksum: item.checksum,
    templateVersion: item.templateVersion,
    status: item.status,
    version: item.version,
    rowCount: item.itemCount,
    uploadedBy: item.submittedBy,
    uploadedAtUtc: item.submittedAtUtc,
    approvedBy: null,
    approvedAtUtc: null,
  }
}

function decodeFinanceItem(value: Obj): FinanceApprovalItem | null {
  if (!exact(value, FINANCE_ITEM_KEYS) || value.kind !== FINANCE_OFFICIAL_INVOICE_IMPORT_KIND) return null
  if (!decodePendingBatch(asFinanceBatch(value)).ok) return null
  return {
    kind: FINANCE_OFFICIAL_INVOICE_IMPORT_KIND,
    approvalId: value.approvalId as string,
    companyId: value.companyId as string,
    status: 'Pending',
    version: value.version as string,
    batchVersion: value.batchVersion as string,
    checksum: value.checksum as string,
    templateVersion: value.templateVersion as string,
    itemCount: value.itemCount as number,
    submittedBy: value.submittedBy as string,
    submittedAtUtc: value.submittedAtUtc as string,
  }
}

function decodeSalesItem(value: Obj): SalesApprovalItem | null {
  if (
    !exact(value, SALES_ITEM_KEYS) ||
    value.kind !== SALES_ORDER_DRAFT_KIND ||
    !isId(value.approvalId) ||
    !isId(value.companyId) ||
    value.status !== 'PendingApproval' ||
    typeof value.version !== 'string' || !VERSION.test(value.version) || value.version.length > 64 ||
    typeof value.revision !== 'string' || !REVISION.test(value.revision) ||
    !isFilled(value.documentNo, 200) ||
    typeof value.isOwnDraft !== 'boolean' ||
    !isFilled(value.submittedBy, 128) ||
    !isInstant(value.submittedAtUtc)
  ) {
    return null
  }
  return {
    kind: SALES_ORDER_DRAFT_KIND,
    approvalId: value.approvalId,
    companyId: value.companyId,
    status: 'PendingApproval',
    version: value.version,
    revision: value.revision,
    documentNo: value.documentNo,
    isOwnDraft: value.isOwnDraft,
    submittedBy: value.submittedBy,
    submittedAtUtc: value.submittedAtUtc,
  }
}

/** Inventory's canonical label code: text that is not blank, carries no outer whitespace and fits the owner's bound. */
const isLabelCode = (value: unknown): value is string =>
  typeof value === 'string' && value.length <= LABEL_CODE_MAX_LENGTH && value.trim().length > 0 && value === value.trim()

const isPartyKind = (value: unknown): value is StockPartyKind =>
  typeof value === 'string' && (STOCK_PARTY_KINDS as readonly string[]).includes(value)

/**
 * What a count and a scrap item share, checked here because the Work projection adds it: the kind's own state, the
 * producer's `version` (the label version, published twice), who submitted it and when, and the two closed party
 * kinds, and the label code contract 2.0 adds. Everything else about the label, its position and its kilograms is then
 * judged by the Inventory owner's decoder.
 */
function inventoryFactsHold(value: Obj): boolean {
  return value.status === 'PendingApproval' &&
    isId(value.approvalId) && isId(value.companyId) && isId(value.labelId) && isId(value.productId) &&
    isId(value.locationId) && isId(value.ownerId) && isId(value.custodianId) &&
    typeof value.version === 'string' && VERSION.test(value.version) && value.version === value.labelVersion &&
    isPartyKind(value.ownerKind) && isPartyKind(value.custodianKind) && isLabelCode(value.labelCode) &&
    isFilled(value.submittedBy, 128) && isInstant(value.submittedAtUtc)
}

/**
 * The Inventory count this Work item projects. The item carries one instant (when it was submitted); the owner's view
 * has two, and both are checked as that instant — the owner's rule also requires it to be UTC.
 */
function decodeInventoryCountItem(value: Obj): InventoryStockCountApprovalItem | null {
  if (!exact(value, INVENTORY_COUNT_ITEM_KEYS) || value.kind !== INVENTORY_STOCK_COUNT_KIND || !inventoryFactsHold(value)) return null
  const view = decodeStockCountView({
    countId: value.approvalId, companyId: value.companyId, labelId: value.labelId, labelVersion: value.labelVersion,
    ownerKind: value.ownerKind, ownerId: value.ownerId, custodianKind: value.custodianKind, custodianId: value.custodianId,
    locationId: value.locationId, productId: value.productId, block: value.block, bookKg: value.bookKg,
    countedKg: value.countedKg, differenceKg: value.differenceKg, countedAtUtc: value.submittedAtUtc,
    reason: value.reason, recordedAtUtc: value.submittedAtUtc, status: value.status, decision: null,
  })
  // Inventory's own rule for `PendingApproval`: difference = counted − book, and it is not zero.
  if (view === null || view.status !== 'PendingApproval') return null
  return {
    kind: INVENTORY_STOCK_COUNT_KIND,
    approvalId: view.countId, companyId: view.companyId, status: 'PendingApproval', version: value.version as string,
    labelId: view.labelId, labelCode: value.labelCode as string,
    productId: view.productId, locationId: view.locationId, labelVersion: view.labelVersion,
    ownerKind: value.ownerKind as StockPartyKind, ownerId: view.ownerId,
    custodianKind: value.custodianKind as StockPartyKind, custodianId: view.custodianId,
    block: view.block as 'Free' | 'Blocked', bookKg: view.bookKg, countedKg: view.countedKg,
    differenceKg: view.differenceKg, reason: view.reason,
    submittedBy: value.submittedBy as string, submittedAtUtc: value.submittedAtUtc as string,
  }
}

/** The Inventory scrap this Work item projects, under the same reading of its one instant. */
function decodeInventoryScrapItem(value: Obj): InventoryStockScrapApprovalItem | null {
  if (value.kind !== INVENTORY_STOCK_SCRAP_KIND || !inventoryFactsHold(value)) return null
  // Exactly one measure: the kilogram members (all three) or `baseQuantity`, never both, never neither.
  const kgMembers = SCRAP_KG_KEYS.filter((key) => Object.hasOwn(value, key)).length
  const base = Object.hasOwn(value, 'baseQuantity')
  if (base) return kgMembers === 0 && exact(value, INVENTORY_BASE_SCRAP_ITEM_KEYS) ? decodeInventoryBaseScrapItem(value) : null
  if (!exact(value, INVENTORY_SCRAP_ITEM_KEYS)) return null
  const view = decodeStockScrapView({
    scrapId: value.approvalId, companyId: value.companyId, labelId: value.labelId, labelVersion: value.labelVersion,
    ownerKind: value.ownerKind, ownerId: value.ownerId, custodianKind: value.custodianKind, custodianId: value.custodianId,
    locationId: value.locationId, productId: value.productId, block: value.block, bookKg: value.bookKg,
    scrapKg: value.scrapKg, remainingKg: value.remainingKg, scrappedAtUtc: value.submittedAtUtc,
    reason: value.reason, recordedAtUtc: value.submittedAtUtc, status: value.status, decision: null,
  })
  // Inventory's own rule: a positive scrap no larger than the book, and remaining = book − scrap.
  if (view === null || view.status !== 'PendingApproval') return null
  return {
    kind: INVENTORY_STOCK_SCRAP_KIND,
    approvalId: view.scrapId, companyId: view.companyId, status: 'PendingApproval', version: value.version as string,
    labelId: view.labelId, labelCode: value.labelCode as string,
    productId: view.productId, locationId: view.locationId, labelVersion: view.labelVersion,
    ownerKind: value.ownerKind as StockPartyKind, ownerId: view.ownerId,
    custodianKind: value.custodianKind as StockPartyKind, custodianId: view.custodianId,
    block: view.block as 'Free' | 'Blocked',
    quantity: { measure: 'kg', book: view.bookKg, scrap: view.scrapKg, remaining: view.remainingKg },
    reason: view.reason,
    submittedBy: value.submittedBy as string, submittedAtUtc: value.submittedAtUtc as string,
  }
}

/** A piece or metre scrap: the shared label facts as for kilograms, the quantity in the label's own unit profile. */
function decodeInventoryBaseScrapItem(value: Obj): InventoryStockScrapApprovalItem | null {
  const quantity = decodeBaseScrapQuantity(value.baseQuantity)
  if (quantity === null || (value.block !== 'Free' && value.block !== 'Blocked')
    || typeof value.reason !== 'string' || value.reason.trim().length === 0) return null
  return {
    kind: INVENTORY_STOCK_SCRAP_KIND,
    approvalId: value.approvalId as string, companyId: value.companyId as string, status: 'PendingApproval',
    version: value.version as string, labelId: value.labelId as string, labelCode: value.labelCode as string,
    productId: value.productId as string, locationId: value.locationId as string, labelVersion: value.labelVersion as string,
    ownerKind: value.ownerKind as StockPartyKind, ownerId: value.ownerId as string,
    custodianKind: value.custodianKind as StockPartyKind, custodianId: value.custodianId as string,
    block: value.block, quantity, reason: value.reason,
    submittedBy: value.submittedBy as string, submittedAtUtc: value.submittedAtUtc as string,
  }
}

// WRK-03 (KLN-D129): a General Manager journal item (one Work inbox item of the kind, see gmJournalDecisionContract.ts).
const decodeGeneralManagerJournalItem = <K extends typeof GM_JOURNAL_REVERSAL_KIND | typeof GM_NORMAL_JOURNAL_DRAFT_KIND>(kind: K) =>
  (value: Obj): GmJournalApprovalItemOf<K> | null => {
    const item = decodeGmJournalItem(value)
    return item !== null && item.kind === kind ? item as GmJournalApprovalItemOf<K> : null
  }

const ITEM_DECODERS: { readonly [K in ApprovalKind]: (value: Obj) => ApprovalItemOf<K> | null } = {
  [FINANCE_OFFICIAL_INVOICE_IMPORT_KIND]: decodeFinanceItem,
  [SALES_ORDER_DRAFT_KIND]: decodeSalesItem,
  [INVENTORY_STOCK_COUNT_KIND]: decodeInventoryCountItem,
  [INVENTORY_STOCK_SCRAP_KIND]: decodeInventoryScrapItem,
  [GM_JOURNAL_REVERSAL_KIND]: decodeGeneralManagerJournalItem(GM_JOURNAL_REVERSAL_KIND),
  [GM_NORMAL_JOURNAL_DRAFT_KIND]: decodeGeneralManagerJournalItem(GM_NORMAL_JOURNAL_DRAFT_KIND),
}

/** One item of the kind that was asked for; any other kind is not an answer to that request. */
export function decodeApprovalItem<K extends ApprovalKind>(value: unknown, kind: K): ApprovalItemOf<K> | null {
  // A kind this client does not know has no decoder: it stays closed rather than being read as another kind.
  if (!isObject(value) || !Object.hasOwn(ITEM_DECODERS, kind)) return null
  const item = ITEM_DECODERS[kind](value)
  return item !== null && item.kind === kind ? item : null
}

/** A page of the requested kind, of one company, with no repeated record. */
export function decodeApprovalPage<K extends ApprovalKind>(value: unknown, kind: K): ApprovalPage<ApprovalItemOf<K>> | null {
  // A page of a kind this client does not know is not read at all — not even an empty one.
  if (!isApprovalKind(kind)) return null
  if (!isObject(value) || !exact(value, ['companyId', 'items', 'nextCursor']) || !Array.isArray(value.items)) return null
  if (!isId(value.companyId)) return null
  if (!(value.nextCursor === null || (typeof value.nextCursor === 'string' && value.nextCursor.length > 0))) return null
  const items: ApprovalItemOf<K>[] = []
  const unreadable: UnreadableApprovalItem[] = []
  const ids = new Set<string>()
  const pageCompany = value.companyId.toLowerCase()
  for (const [position, entry] of value.items.entries()) {
    // A repeated id or another company's id is the page's own fault, not one item's: the whole page closes (tenant fence).
    const rawId = isObject(entry) && isId(entry.approvalId) ? entry.approvalId.toLowerCase() : null
    if (rawId !== null && ids.has(rawId)) return null
    if (isObject(entry) && isId(entry.companyId) && entry.companyId.toLowerCase() !== pageCompany) return null
    if (rawId !== null) ids.add(rawId)
    const item = decodeApprovalItem(entry, kind)
    if (item === null) {
      unreadable.push({ position, approvalId: rawId })
      continue
    }
    if (item.companyId.toLowerCase() !== pageCompany) return null
    items.push(item)
  }
  return { companyId: value.companyId, items, unreadable, nextCursor: value.nextCursor }
}

/**
 * `kind` and `expectedId`: the record that was asked for — a detail of another kind or record is not an answer.
 * Finance's detail carries its immutable preview (judged by Finance's own detail rules); Sales' and Inventory's carry
 * only the item — the owner's own screen reads the record itself afresh.
 */
export function decodeApprovalDetail(value: unknown, kind: ApprovalKind, expectedId: string): ApprovalDetail | null {
  if (!isObject(value)) return null
  if (kind === SALES_ORDER_DRAFT_KIND) {
    if (!exact(value, ['item'])) return null
    const item = decodeApprovalItem(value.item, SALES_ORDER_DRAFT_KIND)
    return item !== null && item.approvalId.toLowerCase() === expectedId.toLowerCase() ? { item } : null
  }
  if (kind === INVENTORY_STOCK_COUNT_KIND || kind === INVENTORY_STOCK_SCRAP_KIND) {
    if (!exact(value, ['item'])) return null
    const item: InventoryApprovalItem | null = decodeApprovalItem(value.item, kind)
    return item !== null && item.approvalId.toLowerCase() === expectedId.toLowerCase() ? { item } : null
  }
  if (kind !== FINANCE_OFFICIAL_INVOICE_IMPORT_KIND) return null
  if (!exact(value, ['item', 'preview']) || !isObject(value.item)) return null
  const item = decodeApprovalItem(value.item, FINANCE_OFFICIAL_INVOICE_IMPORT_KIND)
  if (item === null || item.approvalId.toLowerCase() !== expectedId.toLowerCase()) return null
  const finance = decodePendingDetail({ batch: asFinanceBatch(value.item), preview: value.preview })
  return finance.ok ? { item, preview: finance.value.preview } : null
}
