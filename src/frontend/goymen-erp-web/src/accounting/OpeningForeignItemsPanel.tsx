import { formatDecimalTextTr } from '../finance/decimalText'
import type { OpeningForeignItem, OpeningForeignItems } from './contract'
import { normalSourceRefText } from './accountingText'
import { OPENING_JOURNAL_TEXT as T } from './openingJournalText'
import { RECONCILIATION_TEXT as R } from './reconciliationText'
import styles from './Accounting.module.css'

const shown = (wire: string) => formatDecimalTextTr(wire) ?? wire

/**
 * The foreign open items of the one TL opening, per currency, rate and side, exactly as Finance states them. A person adds each to the
 * voucher and chooses its account; the rate is never typed and nothing is calculated here.
 */
export function OpeningForeignItemsPanel({ items, disabled, written, onAdd }: {
  readonly items: OpeningForeignItems
  readonly disabled: boolean
  readonly written: (item: OpeningForeignItem) => boolean
  readonly onAdd: (item: OpeningForeignItem) => void
}) {
  if (items.status !== 'Read') return <p role="status" className={styles.noticeWarn}>{items.status === 'Denied' ? T.foreignDenied : T.foreignUnavailable}</p>
  if (items.items.length === 0 && items.itemsWithoutRate === 0) return null
  return <section aria-label={T.foreignTitle}>
    <h2>{T.foreignTitle}</h2>
    <p className={styles.help}>{T.foreignHelp}</p>
    {items.itemsWithoutRate > 0 ? <p role="alert" className={styles.noticeWarn}>{T.foreignWithoutRate(items.itemsWithoutRate)}</p> : null}
    {items.items.length === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
      <caption>{T.foreignTitle}</caption>
      <thead><tr><th scope="col">{T.notComparedCurrency}</th><th scope="col">{T.foreignSide}</th><th scope="col" className={styles.amount}>{T.foreignRateHead}</th>
        <th scope="col" className={styles.amount}>{T.foreignAmount}</th><th scope="col" className={styles.amount}>{T.foreignTl}</th><th scope="col">{R.status}</th></tr></thead>
      <tbody>{items.items.map(item => <tr key={`${item.currencyId}:${item.exchangeRate}:${item.side}`}>
        <td>{normalSourceRefText(item.currencyId)}</td><td>{T.foreignSides[item.side]}</td><td className={styles.amount}>{shown(item.exchangeRate)}</td>
        <td className={styles.amount}>{shown(item.amount)}</td><td className={styles.amount}>{shown(item.localAmount)}</td>
        <td>{written(item) ? T.foreignWritten : null} <button type="button" disabled={disabled}
          aria-label={T.foreignAddLabel(shown(item.amount), shown(item.exchangeRate))} onClick={() => onAdd(item)}>{T.foreignAdd}</button></td>
      </tr>)}</tbody>
    </table></div>}
  </section>
}
