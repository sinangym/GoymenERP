/**
 * hubvogal H-12: the order's quantities as the server totals them per Settings unit (`quantityTotals`) and its receipt
 * badge (`receiptState`). Every figure is the server's exact text; nothing is converted, added or compared here (S-3).
 */
import { useId } from 'react'
import { StatusIndicator } from '../ui/StatusIndicator'
import type { PurchaseOrderQuantityTotal, PurchaseOrderReadSummary, PurchaseOrderReceiptState } from './contract'
import { ORDER_LIST_TEXT, ORDER_QUANTITY_TOTALS_TEXT as T, PURCHASE_ORDER_RECEIPT_LABEL } from './purchasingText'
import { PURCHASE_ORDER_RECEIPT_TONE } from './purchaseOrderStatus'
import styles from './PurchaseOrderQuantities.module.css'

/** The kilogram totals, each on its own (two kilogram units stay two values); "—" when the server sent none. */
export function KilogramTotals({ order }: { readonly order: Pick<PurchaseOrderReadSummary, 'quantityTotals'> }) {
  const kilograms = (order.quantityTotals ?? []).filter((total) => total.unitKind === 'Kilogram')
  if (kilograms.length === 0) return <>{ORDER_LIST_TEXT.quantityUnavailable}</>
  return <>{kilograms.map((total) => total.ordered).join(' · ')}</>
}

export function ReceiptBadge({ state }: { readonly state: PurchaseOrderReceiptState | undefined }) {
  if (state === undefined) return <>{ORDER_LIST_TEXT.quantityUnavailable}</>
  return <StatusIndicator tone={PURCHASE_ORDER_RECEIPT_TONE[state]}>{PURCHASE_ORDER_RECEIPT_LABEL[state]}</StatusIndicator>
}

/** The detail's per-unit table and receipt badge; nothing when the server sent no totals. */
export function PurchaseOrderQuantityTotals({ totals, receiptState }: {
  readonly totals: readonly PurchaseOrderQuantityTotal[] | undefined
  readonly receiptState: PurchaseOrderReceiptState | undefined
}) {
  const captionId = useId()
  if (totals === undefined || receiptState === undefined) return null
  return (
    <section className={styles.section} aria-labelledby={`${captionId}-heading`} data-testid="purchase-order-quantity-totals">
      <h3 id={`${captionId}-heading`}>{T.heading}</h3>
      <p><span className={styles.label}>{T.receipt}:</span> <ReceiptBadge state={receiptState} /></p>
      {totals.length === 0 ? null : (
        <div className={styles.tableWrap} role="region" aria-labelledby={captionId} tabIndex={0}>
          <table className={styles.table}>
            <caption id={captionId}>{T.caption}</caption>
            <thead>
              <tr>
                <th scope="col">{T.unitKind}</th>
                <th scope="col" className={styles.numeric}>{T.ordered}</th>
                <th scope="col" className={styles.numeric}>{T.accepted}</th>
                <th scope="col" className={styles.numeric}>{T.remaining}</th>
              </tr>
            </thead>
            <tbody>
              {totals.map((total) => (
                <tr key={total.unitId} data-unit={total.unitId}>
                  <th scope="row">{T.kind[total.unitKind]}</th>
                  <td className={styles.numeric}>{total.ordered}</td>
                  <td className={styles.numeric}>{total.accepted}</td>
                  <td className={styles.numeric}>{total.remaining}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className={styles.note}>{T.note}</p>
    </section>
  )
}
