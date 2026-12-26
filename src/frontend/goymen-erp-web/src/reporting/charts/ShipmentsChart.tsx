/**
 * AG-036 (YOL-D143, S17): the shipment report's chart — the server's whole-report counts drawn one bar each (open orders, open
 * lines, lines with allocated stock, lines whose allocation could not be read, lines not measured). The counts are the server's
 * summary items, never counted again from the rows (the table is paged). The allocated kilogram total is printed as the server's
 * figure beside the chart (kilograms only; other units are never added or converted). Order quantities are in different units
 * and the server gives no total for them, so they are not drawn.
 */
import { useMemo } from 'react'
import { barLength, barOption } from '../../shell/homeChartsData'
import { ReportChartFigure, type ReportChartSpec } from '../ReportChart'
import { requiredSummary } from '../reportChartData'
import { REPORTING_TEXT as T } from '../reportingText'

export const SHIPMENT_CHART_COUNTS = ['shipmentOrders', 'shipmentLines', 'readyLines', 'readyUnreadableLines', 'unmeasuredLines'] as const
const SHIPMENT_CHART_FIGURES = [...SHIPMENT_CHART_COUNTS, 'readyKgTotal'] as const

export const SHIPMENTS_CHART: ReportChartSpec = {
  readable: (table) => requiredSummary(table, SHIPMENT_CHART_FIGURES) !== null,
  Body: ({ table }) => {
    const values = requiredSummary(table, SHIPMENT_CHART_FIGURES)!
    const key = JSON.stringify(SHIPMENT_CHART_COUNTS.map((id) => values[id]))
    const option = useMemo(() => barOption(SHIPMENT_CHART_COUNTS.map((id) => T.summaryLabels[id]),
      [{ name: T.charts.shipments.series, data: (JSON.parse(key) as string[]).map(barLength) }], { stacked: false, counts: true }), [key])
    const text = T.charts.shipments
    return <>
      <p data-testid="report-chart-shipments-ready-kg">{text.readyKg(values.readyKgTotal)}</p>
      <ReportChartFigure testId="report-chart-shipments" option={option} description={text.description} caption={text.caption}
        headers={[T.charts.figure, T.charts.value]}
        rows={SHIPMENT_CHART_COUNTS.map((id) => ({ key: id, label: T.summaryLabels[id], cells: [values[id]] }))} />
    </>
  },
}
