/**
 * AG-038 (DEC-STK-001, URT-D22, YOL-D144): the ready stock chart — the server's whole-report cards drawn per unit (kg, pieces,
 * each base unit; never converted or added across units), four measures each (Fiziksel, Tahsisli, Kullanılabilir, Bloklu), with
 * "our stock" (the company's own goods) and customer / fason / emanet goods as two separate series side by side — never stacked
 * or added into one total. A free (Kullanılabilir) card the server withheld (a label whose free quantity is not calculable)
 * draws no bar and is never shown as 0; the incomplete note names how many labels it lacks, as the server counts them.
 */
import { useMemo, useState } from 'react'
import { barLength, barOption } from '../../shell/homeChartsData'
import { ChartPicker, ReportChartFigure } from '../ReportChart'
import type { ReportTable } from '../reportingContract'
import { REPORTING_TEXT as T } from '../reportingText'
import { MEASURES, SIDES, readyCard, readyIncomplete, readyStockUnits, type Side } from './readyStockData'
import styles from '../Reporting.module.css'

const unitText = (unit: string) => unit === 'Kg' ? T.charts.readyStock.kg : unit === 'Pieces' ? T.charts.readyStock.pieces
  : T.charts.readyStock.baseUnit(unit.slice('Base:'.length))

export function ReadyStockChart({ table }: { readonly table: ReportTable }) {
  const units = readyStockUnits(table)
  const [chosen, setChosen] = useState(units[0])
  const unit = units.includes(chosen) ? chosen : units[0]
  const text = T.charts.readyStock
  return <>
    <p data-testid="report-chart-ready-stock-scope">{text.scope}</p>
    {SIDES.map((side) => {
      const labels = readyIncomplete(table, side)
      return labels === null ? null : <p key={side} role="note" className={styles.note} data-testid={`report-chart-ready-stock-incomplete-${side}`}>
        {text.incomplete(text.series[side], labels)}
      </p>
    })}
    <ChartPicker label={T.charts.unit} value={unit} onChange={setChosen} choices={units.map((id) => ({ value: id, text: unitText(id) }))} />
    <UnitFigure table={table} unit={unit} />
  </>
}

type UnitFigures = readonly { readonly side: Side; readonly values: readonly (string | null)[] }[]

/** One unit's card texts per side; customer / fason / emanet goods are a side only where the server lists their cards. */
const unitKey = (table: ReportTable, unit: string) => JSON.stringify(SIDES
  .map((side) => ({ side, values: MEASURES.map((measure) => readyCard(table, side, measure, unit)) }))
  .filter((entry) => entry.values.some((value) => value !== null)))
const unitFigures = (key: string) => JSON.parse(key) as UnitFigures

/** The drawn option of one unit: the server's card texts as bar lengths; a withheld card draws no bar. */
function unitOption(key: string) {
  return barOption(MEASURES.map((measure) => T.charts.readyStock.measures[measure]), unitFigures(key).map((entry) => ({
    name: T.charts.readyStock.series[entry.side],
    data: entry.values.map((value) => (value === null ? null : barLength(value))),
  })), { stacked: false, counts: false })
}

function UnitFigure({ table, unit }: { readonly table: ReportTable; readonly unit: string }) {
  const text = T.charts.readyStock
  const shown = unitText(unit)
  const key = unitKey(table, unit)
  const option = useMemo(() => unitOption(key), [key])
  const figures = unitFigures(key)
  return <ReportChartFigure testId="report-chart-ready-stock" option={option} description={text.description(shown)} caption={text.caption(shown)}
    headers={[T.charts.figure, ...figures.map((entry) => text.series[entry.side])]}
    rows={MEASURES.map((measure, index) => ({ key: measure, label: text.measures[measure],
      cells: figures.map((entry) => entry.values[index] ?? text.withheld) }))} height={300} />
}
