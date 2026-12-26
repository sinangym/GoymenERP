/**
 * AG-032 (YOL-D143 / S-22): the dispatch-note difference chart's figures — this page's rows read as the server wrote them. A unit
 * row's quantities stay in that row's unit (never converted, never added to another unit's); the supplier returns without a
 * quantity in their line's unit are the server's separate kilogram row and stay apart from every unit row. Null when a needed
 * column is missing or a row is malformed (the chart then draws nothing).
 */
import { columnIndex, isDecimalText, summaryDecimal } from '../reportChartData'
import type { ReportTable } from '../reportingContract'

/** The figures drawn for one unit, in the report's column order (sales side, receipt side, then the difference). */
export const DISPATCH_FIGURES = ['salesQuantity', 'customerReturnQuantity', 'salesNetQuantity', 'purchaseAcceptedQuantity', 'purchaseCorrectedQuantity',
  'supplierReturnQuantity', 'purchaseNetQuantity', 'differenceQuantity'] as const
export type DispatchFigure = (typeof DISPATCH_FIGURES)[number]

export const DISPATCH_UNIT_KINDS = ['Kilogram', 'Piece', 'Metre', 'Other'] as const
export const UNMEASURED_SUPPLIER_RETURN = 'UnmeasuredSupplierReturn'

export interface DispatchUnitRow {
  readonly key: string; readonly kind: (typeof DISPATCH_UNIT_KINDS)[number]; readonly unitCode: string
  readonly values: Readonly<Record<DispatchFigure, string>>
}
/** The server's separate row: the kilograms and line count of the supplier returns without a quantity in their line's unit. */
export interface DispatchUnmeasuredRow { readonly key: string; readonly kg: string; readonly lines: string }
export interface DispatchPage {
  readonly units: readonly DispatchUnitRow[]; readonly unmeasured: readonly DispatchUnmeasuredRow[]
  /** The server's own count of this page's rows (`pageRows`). */
  readonly pageRows: string
}

const COLUMNS = ['unitKind', 'unitCode', ...DISPATCH_FIGURES, 'supplierReturnLines'] as const

export function dispatchDifferencePage(table: ReportTable): DispatchPage | null {
  const at = Object.fromEntries(COLUMNS.map((id) => [id, columnIndex(table, id)])) as Record<(typeof COLUMNS)[number], number>
  if (Object.values(at).some((index) => index < 0)) return null
  const pageRows = summaryDecimal(table, 'pageRows')
  // The heading names the server's count of this page's rows; it must be the rows the chart reads.
  if (pageRows === undefined || pageRows === null || pageRows !== `${table.rows.length}`) return null
  const units: DispatchUnitRow[] = []
  const unmeasured: DispatchUnmeasuredRow[] = []
  for (const [index, row] of table.rows.entries()) {
    const kind = row[at.unitKind]
    const unitCode = row[at.unitCode]
    if (unitCode === null || unitCode.trim() === '') return null
    if (kind === UNMEASURED_SUPPLIER_RETURN) {
      const kg = row[at.supplierReturnQuantity]
      const lines = row[at.supplierReturnLines]
      // Only its kilograms and its line count; every unit figure of this row is empty by design.
      if (!isDecimalText(kg) || !isDecimalText(lines) || DISPATCH_FIGURES.some((id) => id !== 'supplierReturnQuantity' && row[at[id]] !== null)) return null
      unmeasured.push({ key: `${index}`, kg, lines })
      continue
    }
    if (!DISPATCH_UNIT_KINDS.includes(kind as DispatchUnitRow['kind'])) return null
    const values = {} as Record<DispatchFigure, string>
    for (const id of DISPATCH_FIGURES) {
      const value = row[at[id]]
      if (!isDecimalText(value)) return null
      values[id] = value
    }
    units.push({ key: `${index}`, kind: kind as DispatchUnitRow['kind'], unitCode, values })
  }
  return { units, unmeasured, pageRows }
}
