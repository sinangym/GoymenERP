import { useStockStatuses } from './customerReturnStockStatusApi'
import { CUSTOMER_RETURN_STOCK_TEXT, stockStatusLines } from './customerReturnStockStatusText'
import styles from './SalesPool.module.css'

export function CustomerReturnStockStatusSection({ returnId, companyId }: {
  readonly returnId: string
  readonly companyId: string | null
}) {
  const byId = useStockStatuses([returnId], companyId)
  const lines = stockStatusLines(byId === undefined ? undefined : byId.get(returnId))
  return (
    <section className={styles.section} aria-labelledby="customer-return-stock-heading" data-testid="customer-return-stock">
      <h2 id="customer-return-stock-heading" className={styles.subtitle}>
        {CUSTOMER_RETURN_STOCK_TEXT.heading}
      </h2>
      <p className={styles.muted}>{CUSTOMER_RETURN_STOCK_TEXT.note}</p>
      <ul>
        {lines.map((line, index) => (
          <li key={index}>{line}</li>
        ))}
      </ul>
    </section>
  )
}
