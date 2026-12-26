/**
 * AG-032 (Q-05): the reports that carry a chart (report id → chart). A report not listed here has no chart; a chart is shown
 * only on its report's own page, after the report itself was read (no new permission, no second read).
 */
import type { ReportChartSpec } from './ReportChart'
import { SHIPMENTS_CHART } from './charts/ShipmentsChart'
import { PartyBalancesChart } from './charts/PartyBalancesChart'
import { partyBalanceRows } from './charts/partyBalancesData'
import { ReadyStockChart } from './charts/ReadyStockChart'
import { readyStockReadable } from './charts/readyStockData'
import { DispatchDifferenceChart } from './charts/DispatchDifferenceChart'
import { dispatchDifferencePage } from './charts/dispatchDifferenceData'

export const REPORT_CHARTS: Readonly<Record<string, ReportChartSpec | undefined>> = {
  // AG-036: the shipment report.
  shipments: SHIPMENTS_CHART,
  // AG-016: the party balance list (one chart per currency, rows one to one).
  'party-balances': { readable: (table) => partyBalanceRows(table) !== null, Body: PartyBalancesChart },
  // AG-038: the ready stock (own and customer / fason / emanet goods apart, per unit).
  'ready-stock': { readable: readyStockReadable, Body: ReadyStockChart },
  // YOL-D143 / S-22: the dispatch-note difference (this page's unit rows, one chart per unit; the unmeasured returns' kg row apart).
  'dispatch-difference': { readable: (table) => dispatchDifferencePage(table) !== null, Body: DispatchDifferenceChart },
}
