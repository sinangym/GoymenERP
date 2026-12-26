/**
 * AG-045: the purchase order detail's six tabs. The page keeps the active one in `?sekme=` so a tab can be linked and
 * survives a reload; an unknown or missing value opens the first tab and is never guessed from a near match.
 * The tab order keeps the reading order already pinned: summary, lines, receipt history, documents, approval, goods receipt.
 */
export const PURCHASE_ORDER_TAB = {
  summary: 'ozet',
  lines: 'satirlar',
  receipts: 'kabul',
  returns: 'iade-fatura',
  documents: 'belgeler',
  actions: 'islemler',
} as const
export type PurchaseOrderTab = (typeof PURCHASE_ORDER_TAB)[keyof typeof PURCHASE_ORDER_TAB]

export const PURCHASE_ORDER_TABS: readonly PurchaseOrderTab[] = [
  PURCHASE_ORDER_TAB.summary,
  PURCHASE_ORDER_TAB.lines,
  PURCHASE_ORDER_TAB.receipts,
  PURCHASE_ORDER_TAB.returns,
  PURCHASE_ORDER_TAB.documents,
  PURCHASE_ORDER_TAB.actions,
]

export const PURCHASE_ORDER_TAB_PARAM = 'sekme'

export function parsePurchaseOrderTab(value: string | null): PurchaseOrderTab {
  return PURCHASE_ORDER_TABS.find((tab) => tab === value) ?? PURCHASE_ORDER_TAB.summary
}

/** The order's own Onaylarım decision (the server's inbox item links the same address: kind + order id). */
export function purchaseOrderDecisionPath(orderId: string): string {
  return `/onaylarim/purchasing.order.v1/${encodeURIComponent(orderId)}`
}
