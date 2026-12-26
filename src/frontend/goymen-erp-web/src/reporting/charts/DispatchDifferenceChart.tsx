/**
 * AG-032 (YOL-D143 / S-22): the dispatch-note difference report's chart — one chart per unit row of THIS page (KG, Adet, Metre and
 * any other unit each on its own axis; never converted, never added across units). Each bar is one cell of that row as the server
 * wrote it (sales, customer returns, net sales, receipts, receipt corrections, supplier returns, net receipt, difference), plotted
 * one to one; nothing is computed on the screen. The rows are the current page of a paged table, so the chart's heading says it
 * shows only this page's rows (the server gives no total row count, so none is printed). The supplier returns without a quantity in
 * their line's unit are the server's separate kilogram row: printed apart, never drawn on a unit's chart and never added to one.
 */
import { useId, useMemo, useState } from 'react'
import { barLength, barOption } from '../../shell/homeChartsData'
import { ChartPicker, ReportChartFigure } from '../ReportChart'
import type { ReportTable } from '../reportingContract'
import { REPORTING_TEXT as T } from '../reportingText'
import { DISPATCH_FIGURES, dispatchDifferencePage, type DispatchUnitRow } from './dispatchDifferenceData'
import styles from '../Reporting.module.css'

const unitText = (row: DispatchUnitRow) => T.charts.dispatchDifference.unit(T.cellValueLabels['dispatch-difference'].unitKind[row.kind] ?? row.kind, row.unitCode)

export function DispatchDifferenceChart({ table }: { readonly table: ReportTable }) {
  const page = dispatchDifferencePage(table)!
  const [chosen, setChosen] = useState(page.units[0]?.key)
  const heading = useId()
  const text = T.charts.dispatchDifference
  const row = page.units.find((unit) => unit.key === chosen) ?? page.units[0]
  return <section aria-labelledby={heading} data-testid="report-chart-dispatch-difference-section">
    <h3 id={heading} data-testid="report-chart-dispatch-difference-heading">{text.heading(page.pageRows)}</h3>
    <p data-testid="report-chart-dispatch-difference-scope">{text.scope}</p>
    {table.hasMore ? <p role="note" className={styles.note} data-testid="report-chart-dispatch-difference-more">{text.more}</p> : null}
    {row === undefined ? <p className={styles.note} data-testid="report-chart-dispatch-difference-none">{text.none}</p> : <>
      <ChartPicker label={T.charts.unit} value={row.key} onChange={setChosen}
        choices={page.units.map((unit) => ({ value: unit.key, text: unitText(unit) }))} />
      <UnitFigure row={row} />
    </>}
    {page.unmeasured.map((entry) => <p key={entry.key} role="note" className={styles.note} data-testid="report-chart-dispatch-difference-unmeasured">
      {text.unmeasured(entry.kg, entry.lines)}
    </p>)}
  </section>
}

function UnitFigure({ row }: { readonly row: DispatchUnitRow }) {
  const text = T.charts.dispatchDifference
  const shown = unitText(row)
  const key = JSON.stringify(DISPATCH_FIGURES.map((id) => row.values[id]))
  const option = useMemo(() => barOption(DISPATCH_FIGURES.map((id) => T.columnLabels[id]),
    [{ name: text.series, data: (JSON.parse(key) as string[]).map(barLength) }], { stacked: false, counts: false }), [key, text.series])
  return <ReportChartFigure testId="report-chart-dispatch-difference" option={option} description={text.description(shown)} caption={text.caption(shown)}
    headers={[T.charts.figure, T.charts.value]} height={380}
    rows={DISPATCH_FIGURES.map((id) => ({ key: id, label: T.columnLabels[id], cells: [row.values[id]] }))} />
}
