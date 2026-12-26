export const INVENTORY_OPENING_CAPABILITY = 'inventory.opening-stock.record' as const
/** P2-b (YOL-D51): the opening batch approver's own route capability (the server re-measures the name). */
export const INVENTORY_OPENING_BATCH_APPROVE_CAPABILITY = 'inventory.opening-stock.approve' as const
/** Z-05 (YOL-D92): the opening cost file preview, under the existing opening cost submit permission; stores nothing. */
export const INVENTORY_OPENING_COST_FILE_CAPABILITY = 'inventory.opening-cost-files.preview' as const
export const INVENTORY_STOCK_POSITIONS_CAPABILITY = 'inventory.stock-positions.list' as const
export const INVENTORY_PHYSICAL_ALLOCATION_WRITE_CAPABILITY = 'inventory.physical-allocation.write' as const
export const INVENTORY_FUTURE_ALLOCATION_READ_CAPABILITY = 'inventory.future-allocation.read' as const
export const INVENTORY_FUTURE_ALLOCATION_WRITE_CAPABILITY = 'inventory.future-allocation.write' as const
export const INVENTORY_FUTURE_ALLOCATION_ROUTE = '/stok/satis-siparisleri/:salesOrderId/satirlar/:salesOrderLineId/gelecek-ayirmalar' as const
export const inventoryFutureAllocationPath = (salesOrderId: string, salesOrderLineId: string) =>
  INVENTORY_FUTURE_ALLOCATION_ROUTE.replace(':salesOrderId', encodeURIComponent(salesOrderId)).replace(':salesOrderLineId', encodeURIComponent(salesOrderLineId))
/**
 * R19 split/merge: a CONTROL of the ST-02 label detail (no route of its own), shown only when the server
 * advertises it. The backend re-measures `inventory.label-transformation.record` on every command.
 */
export const INVENTORY_LABEL_TRANSFORMATION_CAPABILITY = 'inventory.label-transformation.record' as const
/** Central authority catalogue owns registration/grants; this module only consumes the advertised capability. */
export const INVENTORY_LABEL_CLASSIFICATION_WRITE_CAPABILITY = 'inventory.label-classification.write' as const
/**
 * ST-05 / AT-037 stock count: CONTROLS of the ST-02 label detail, shown only when the server advertises them.
 * Recording a count and deciding its difference are separate names; the backend re-measures each on every command.
 */
export const INVENTORY_STOCK_COUNT_RECORD_CAPABILITY = 'inventory.stock-count.record' as const
export const INVENTORY_STOCK_COUNT_APPROVE_CAPABILITY = 'inventory.stock-count.approve' as const
/**
 * ST-02 scrap write-off: CONTROLS of the ST-02 label detail, shown only when the server advertises them. Recording a
 * scrap and deciding it are separate names; the backend re-measures each on every command.
 */
export const INVENTORY_STOCK_SCRAP_RECORD_CAPABILITY = 'inventory.stock-scrap.record' as const
export const INVENTORY_STOCK_SCRAP_APPROVE_CAPABILITY = 'inventory.stock-scrap.approve' as const

export const INVENTORY_STOCK_POSITIONS_ROUTE = '/stok/pozisyonlar' as const
export const INVENTORY_TRANSFERS_ROUTE = '/stok/transferler' as const
export const INVENTORY_TRANSFER_PLANNING_ROUTE = '/stok/transferler/planla' as const
export const INVENTORY_TRANSFER_PLANNING_CAPABILITY = 'inventory.stock-transfer.write' as const
/** E-10: the planning route's search parameter carrying a label code from an ST-01 row into the plan's label search. */
export const INVENTORY_TRANSFER_PLAN_LABEL_PARAM = 'etiket' as const
/** The longest label code the plan's label search accepts (its own field bound). */
export const INVENTORY_TRANSFER_PLAN_LABEL_MAX_LENGTH = 64
/** A label code the plan's label search accepts (trimmed, bounded, no control character), else null. */
function plannableLabelCode(value: string | null | undefined): string | null {
  const code = value?.trim() ?? ''
  const control = [...code].some((character) => { const unit = character.charCodeAt(0); return unit <= 0x1f || (unit >= 0x7f && unit <= 0x9f) })
  return code === '' || code.length > INVENTORY_TRANSFER_PLAN_LABEL_MAX_LENGTH || control ? null : code
}
/** E-10: the transfer planning screen with the row's label code as the label search; the user still chooses and sends. */
export function inventoryTransferPlanFromLabelPath(labelCode: string): string {
  const code = plannableLabelCode(labelCode)
  return code === null
    ? INVENTORY_TRANSFER_PLANNING_ROUTE
    : `${INVENTORY_TRANSFER_PLANNING_ROUTE}?${new URLSearchParams({ [INVENTORY_TRANSFER_PLAN_LABEL_PARAM]: code }).toString()}`
}
/** The carried label code of the planning route, or null for none / a value the label search would refuse. */
export function parseTransferPlanLabel(search: string): string | null {
  return plannableLabelCode(new URLSearchParams(search).get(INVENTORY_TRANSFER_PLAN_LABEL_PARAM))
}
/** Existing action permissions, reached without granting the stock-position report. */
export const INVENTORY_TRANSFER_ACTION_ROUTE = {
  'inventory.stock-transfer.overage-approve': '/stok/transferler/fazla-kabul-onaylari',
  'inventory.stock-transfer.loss-record': '/stok/transferler/kayip-talepleri',
  'inventory.stock-transfer.loss-approve': '/stok/transferler/kayip-onaylari',
} as const
export const INVENTORY_TRANSFER_CANCEL_CAPABILITY = 'inventory.stock-transfer.cancel' as const

/**
 * ST-04 company movement timeline. Reached from a label detail, never the sidebar; it rides the existing
 * `inventory.stock-positions.list` capability (labels + balances read, company-wide) and adds no name of its own. The
 * API re-measures both reads on every page.
 */
export const INVENTORY_MOVEMENT_TIMELINE_ROUTE = '/stok/hareketler' as const

/**
 * KLN-D42 dated shortage warning (it replaces minimum stock). Reached from the stock positions page; it rides the
 * existing `inventory.stock-positions.list` capability (labels + balances read, company-wide) and adds no name of its
 * own. The API re-measures both reads on every request.
 */
export const INVENTORY_SHORTAGE_WARNINGS_ROUTE = '/stok/eksik-uyarilari' as const
/** SAT-D337: existing stock-report capability; no new permission or capability name. */
export const INVENTORY_NEGATIVE_STOCK_ATTEMPTS_ROUTE = '/stok/eksi-stok-denemeleri' as const
export function inventoryNegativeStockAttemptPath(productId: string | null = null, locationId: string | null = null): string {
  const search = new URLSearchParams()
  if (productId !== null) search.set('productId', productId)
  if (locationId !== null) search.set('locationId', locationId)
  const suffix = search.toString()
  return suffix === '' ? INVENTORY_NEGATIVE_STOCK_ATTEMPTS_ROUTE : `${INVENTORY_NEGATIVE_STOCK_ATTEMPTS_ROUTE}?${suffix}`
}

/**
 * STK-S33 (KLN-D44, KLN-D41) cross-module label trace and label search. Reached from a label detail, never the sidebar; it
 * rides the existing `inventory.stock-positions.list` capability (labels + balances read, the label-detail permissions)
 * and adds no name of its own. The API re-measures both reads on every request.
 */
export const INVENTORY_LABEL_TRACE_ROUTE = '/stok/etiket-izi' as const
/** URL search parameters of the trace route: the label identity and the direction (`ileri` / `geri`). */
export const LABEL_TRACE_LABEL_PARAM = 'etiket' as const
export const LABEL_TRACE_DIRECTION_PARAM = 'yon' as const
export const LABEL_TRACE_DIRECTION_PARAM_VALUE = { forward: 'ileri', backward: 'geri' } as const

export function inventoryLabelTracePath(labelId: string, direction: 'forward' | 'backward'): string {
  const query = new URLSearchParams({
    [LABEL_TRACE_LABEL_PARAM]: labelId,
    [LABEL_TRACE_DIRECTION_PARAM]: LABEL_TRACE_DIRECTION_PARAM_VALUE[direction],
  })
  return `${INVENTORY_LABEL_TRACE_ROUTE}?${query.toString()}`
}

/** Router state a label detail hands the timeline so its return link reopens the same label (and its ST-01 filter). */
export interface MovementTimelineEntryState {
  readonly movementTimelineFromLabelId: string
  readonly stockPositionsSearch?: string
}

export function movementTimelineEntryState(labelId: string, stockSearch: string | null): MovementTimelineEntryState {
  return stockSearch === null
    ? { movementTimelineFromLabelId: labelId }
    : { movementTimelineFromLabelId: labelId, stockPositionsSearch: stockSearch }
}

export const INVENTORY_OPENING_ROUTE = {
  home: '/stok/acilis',
  create: '/stok/acilis/yeni',
  detail: '/stok/acilis/:countId',
  /** P2-b: the preparer's file upload and the stored batch, under the same record capability. */
  batch: '/stok/acilis/toplu',
  batchStatus: '/stok/acilis/toplu/:batchId',
  /** P2-b: the approver's queue, under its own approve capability. */
  batchApprovals: '/stok/acilis/toplu-onaylar',
  /** Z-05: the opening cost file preview (static, ranked before the count detail). */
  costFile: '/stok/acilis/maliyet-dosyasi',
} as const

export function inventoryOpeningBatchPath(batchId: string): string {
  return `/stok/acilis/toplu/${encodeURIComponent(batchId)}`
}

export function inventoryOpeningDetailPath(countId: string): string {
  return `/stok/acilis/${encodeURIComponent(countId)}`
}

/** URT-D38 (AG-042): the customer goods receipts; recording and undoing are controls under their own grants. */
export const CUSTOMER_RECEIPTS_CAPABILITY = 'inventory.customer-goods-receipts.list' as const
export const CUSTOMER_RECEIPT_RECORD_CAPABILITY = 'inventory.customer-goods-receipt.record' as const
export const CUSTOMER_RECEIPT_REVERSE_CAPABILITY = 'inventory.customer-goods-receipt.reverse' as const
export const CUSTOMER_RECEIPT_ROUTE = {
  list: '/stok/musteri-mali',
  create: '/stok/musteri-mali/yeni',
  arrival: '/stok/musteri-mali/bekleme',
  detail: '/stok/musteri-mali/:receiptId',
} as const

/** The receipt form that completes one waiting record. */
export function customerArrivalReceiptPath(arrivalId: string): string {
  return `${CUSTOMER_RECEIPT_ROUTE.create}?bekleme=${encodeURIComponent(arrivalId)}`
}

export function customerReceiptPath(receiptId: string): string {
  return `/stok/musteri-mali/${encodeURIComponent(receiptId)}`
}

export const INVENTORY_SUBCONTRACT_RELEASE_CAPABILITY = 'inventory.subcontract-allocations.release-unused' as const
export const INVENTORY_SUBCONTRACT_RELEASE_ROUTE = '/stok/fason-ayirma-birak' as const
