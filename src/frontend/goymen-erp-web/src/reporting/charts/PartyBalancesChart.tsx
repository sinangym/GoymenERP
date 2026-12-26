/**
 * AG-016 (YOL-D143): the party balance list's chart — one chart per currency (never two currencies on one axis, never converted
 * and never added). Each bar is ONE row's own balance as the server wrote it, plotted one to one in the row's order; its side
 * (Borç / Alacak / Sıfır) is the server's side, a separate series. The server gives no per-currency total and the table is paged,
 * so no total is drawn or printed (rows of another page are not read, nothing is summed). A row without a currency (an account
 * with no movement, or not calculated) has no figure and is not drawn; the TL figure is informative and not drawn.
 */
import { useMemo, useState } from 'react'
import { barLength, barOption } from '../../shell/homeChartsData'
import { currencyFallback } from '../../finance/bankAccountText'
import { ChartPicker, ReportChartFigure } from '../ReportChart'
import type { ReportTable } from '../reportingContract'
import { summaryDecimal } from '../reportChartData'
import { SIDES, partyBalanceRows, type BalanceRow, type Side } from './partyBalancesData'
import { REPORTING_TEXT as T } from '../reportingText'
import styles from '../Reporting.module.css'

export function PartyBalancesChart({ table }: { readonly table: ReportTable }) {
  const rows = partyBalanceRows(table)!
  const currencies = [...new Set(rows.map((row) => row.currency))]
  const [chosen, setChosen] = useState(currencies[0])
  const text = T.charts.partyBalances
  if (rows.length === 0) return <p className={styles.note} data-testid="report-chart-party-balances-none">{text.none}</p>
  const currency = currencies.includes(chosen) ? chosen : currencies[0]
  // proje kuralı (22 Ara): the heading says this is one page only; when the list is paged it names the server's whole-report
  // account count ("accounts"), so the chart never reads as a report total. A missing or malformed count is simply not printed.
  const paged = table.page > 1 || table.hasMore
  const accounts = paged ? summaryDecimal(table, 'accounts') ?? null : null
  return <>
    <p data-testid="report-chart-party-balances-scope">{text.scope}</p>
    <ChartPicker label={T.charts.currency} value={currency} onChange={setChosen}
      choices={currencies.map((id) => ({ value: id, text: currencyFallback(id) }))} />
    <CurrencyFigure rows={rows.filter((row) => row.currency === currency)} currency={currency} accounts={accounts} />
  </>
}

function CurrencyFigure({ rows, currency, accounts }: {
  readonly rows: readonly BalanceRow[]; readonly currency: string; readonly accounts: string | null
}) {
  const text = T.charts.partyBalances
  const shown = currencyFallback(currency)
  const pageNote = text.pageOnly(shown, rows.length, accounts)
  const key = JSON.stringify(rows.map((row) => [row.balance, row.side]))
  const categories = JSON.stringify(rows.map((row) => row.party))
  // One series per side; a row's bar sits in its own side's series only (the others draw nothing for it). Stacked, so each row is
  // one bar; nothing is added: a row has a value in exactly one series.
  const option = useMemo(() => {
    const figures = JSON.parse(key) as [string, Side][]
    return barOption(JSON.parse(categories) as string[], SIDES.map((side) => ({
      name: T.cellValueLabels['party-balances'].balanceSide[side],
      data: figures.map(([balance, rowSide]) => (rowSide === side ? barLength(balance) : null)),
    })), { stacked: true, counts: false })
  }, [key, categories])
  return <>
    <p className={styles.note} data-testid="report-chart-party-balances-page"><strong>{pageNote}</strong></p>
    <ReportChartFigure testId="report-chart-party-balances" option={option} description={`${pageNote}. ${text.description(shown, rows.length)}`}
    caption={pageNote} headers={[T.columnLabels.partyCode, T.columnLabels.balance, T.columnLabels.balanceSide]}
    rows={rows.map((row) => ({ key: row.key, label: row.party, cells: [row.balance, T.cellValueLabels['party-balances'].balanceSide[row.side]] }))} />
  </>
}
