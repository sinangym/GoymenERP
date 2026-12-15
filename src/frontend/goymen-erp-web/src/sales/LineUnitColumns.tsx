/**
 * H-9 (hubvogal; S-3 "her birim ayrı değer"): the order's lines with each quantity under its own unit's column — one
 * column per unit the order's lines use, named by the order's own unit code (KG, ADET, MT … as the company defined
 * them). A line fills only its unit's cell. Nothing is converted, added or totalled here: the per-unit total row is the
 * server's `quantityTotals` (#1369), drawn only when the read carries it, and the money totals stay in the totals card
 * (API-03).
 */
import { useId } from 'react'
import { UnitName } from './UnitName'
import type { DraftQuantityTotal } from './contract'
import { ORDER_DETAIL_TEXT } from './salesText'
import styles from './SalesDraftDetailPage.module.css'

const T = ORDER_DETAIL_TEXT.unitColumns

export interface UnitColumnLine {
  readonly lineId: string
  readonly lineNo: number
  readonly productCode: string
  readonly productName: string
  readonly orderUnitId: string
  readonly quantity: string
}

/** The units in the order the lines first use them. */
export function orderUnitColumns(lines: readonly UnitColumnLine[]): readonly string[] {
  return [...new Set(lines.map((line) => line.orderUnitId))]
}

export function LineUnitColumns({ lines, unitCodes, totals }: {
  readonly lines: readonly UnitColumnLine[]
  readonly unitCodes: ReadonlyMap<string, string>
  /** The server's per-unit sums (hubvogal H-9); absent on a read without them, and then no total row is drawn. */
  readonly totals?: readonly DraftQuantityTotal[]
}) {
  const captionId = useId()
  if (lines.length === 0) return null
  const units = orderUnitColumns(lines)
  const totalOf = (unit: string) => totals?.find((total) => total.unitId.toLowerCase() === unit.toLowerCase())
  // A unit the order itself does not name takes the server total's code before falling back to the stored id.
  const codes = new Map(unitCodes)
  for (const total of totals ?? []) if (!codes.has(total.unitId)) codes.set(total.unitId, total.unitCode)
  return (
    <div className={styles.unitColumnsWrap} role="region" aria-labelledby={captionId} tabIndex={0} data-testid="sales-line-unit-columns">
      <table className={styles.table}>
        <caption id={captionId} className={styles.caption}>{T.caption}</caption>
        <thead>
          <tr>
            <th scope="col">{T.line}</th>
            <th scope="col">{T.product}</th>
            {units.map((unit) => (
              <th key={unit} scope="col" className={styles.numeric} data-unit={unit}><UnitName id={unit} unitCodes={codes} /></th>
            ))}
          </tr>
        </thead>
        <tbody>
          {lines.map((line) => (
            <tr key={line.lineId} data-line={line.lineNo}>
              <th scope="row">{line.lineNo}</th>
              <td>{line.productCode} — {line.productName}</td>
              {units.map((unit) => (
                <td key={unit} className={styles.numeric} data-unit={unit}>{unit === line.orderUnitId ? line.quantity : T.empty}</td>
              ))}
            </tr>
          ))}
        </tbody>
        {totals === undefined ? null : (
          <tfoot>
            <tr data-testid="sales-line-unit-totals">
              <th scope="row" colSpan={2}>{T.totalRow}</th>
              {units.map((unit) => (
                <td key={unit} className={styles.numeric} data-unit={unit}>{totalOf(unit)?.quantity ?? T.empty}</td>
              ))}
            </tr>
          </tfoot>
        )}
      </table>
      <p className={styles.muted}>{T.note}</p>
    </div>
  )
}
