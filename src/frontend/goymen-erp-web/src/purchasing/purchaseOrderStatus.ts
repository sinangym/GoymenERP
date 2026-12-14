import type { StatusTone } from '../ui/StatusIndicator'
import type { PurchaseOrderReceiptState, PurchaseOrderStatus } from './contract'

/**
 * #932 review P3: the ONE order status tone, shared by the order list (P-03) and the order detail (P-05), so an order never
 * changes colour between the two screens. A Draft waits for approval (warning), an Approved order is live supply (success) and
 * a Cancelled one is closed (neutral). The tone is never the only signal: the text is `PURCHASE_ORDER_STATUS_LABEL`.
 */
export const PURCHASE_ORDER_STATUS_TONE: Readonly<Record<PurchaseOrderStatus, StatusTone>> = {
  Draft: 'warning',
  Approved: 'success',
  Cancelled: 'neutral',
}

/**
 * hubvogal H-12: the receipt badge's tone (main session, 14 Dec 2026; reversible): none neutral, partial informational,
 * complete success, closed short (nothing left to come, but some was cancelled or closed) a warning. The text is
 * `PURCHASE_ORDER_RECEIPT_LABEL`; the tone is never the only signal.
 */
export const PURCHASE_ORDER_RECEIPT_TONE: Readonly<Record<PurchaseOrderReceiptState, StatusTone>> = {
  None: 'neutral',
  Partial: 'info',
  Complete: 'success',
  ClosedShort: 'warning',
}
