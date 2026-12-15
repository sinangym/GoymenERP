/**
 * Home page charts (#1189 7660186861 md.1 / 7662078536, go-live): three bar charts, every number from a real server read
 * (DEC-GOV-007: no mock KPI). Each card is drawn only for an actor who already holds that read; no new permission.
 *
 * 1. Pending approvals — the Work inbox (`GET /work/inbox?view=awaiting-my-decision`): it gives each item's kind and its
 *    due state (overdue / not overdue / undefined). The screen only COUNTS the items it received; a source the server
 *    cut (`hasMore`) is named on the card, so a cut list is never presented as the whole.
 * 2. Customer receivable aging — the Reporting report `receivable-aging-summary`: one row per currency, buckets and
 *    totals summed by the server. Shown only when the server's catalogue lists the report for this actor.
 * 3. Customer cheque / note risk — Finance's `GET /finance/customer-instruments/risk` company totals, per currency.
 *
 * Money is never added, converted or bucketed here; a currency is shown on its own. A bar's length is drawn from the
 * server's decimal text; every printed number is the server's text.
 */

import { useMemo, useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from './shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from './shellState'
import { useAuthBoundary } from './useAuthBoundary'
import { StateBlock } from './StateBlock'
import { classifyOutcome, type RemoteViewState } from './uiState'
import { HOME_CHARTS_TEXT as T } from './homeChartsText'
import { EChart } from '../ui/charts/EChart'
import { fetchWorkInbox } from '../work/workInboxApi'
import { INBOX_MAX_ITEMS_PER_SOURCE, INBOX_SOURCE_READY, INBOX_SOURCE_UNAVAILABLE } from '../work/workInboxContract'
import { WORK_INBOX_CAPABILITIES } from '../work/workInboxKinds'
import { inboxKindText } from '../work/workInboxText'
import { WORK_ROUTE } from '../work/workText'
import { useReportCatalog } from '../reporting/useReportCatalog'
import { problemCodeOf, reportRoute, type ReportDefinition, type ReportTable } from '../reporting/reportingContract'
import { runReport } from '../reporting/reportingApi'
import { FINANCE_CAPABILITY, FINANCE_ROUTE } from '../finance/capabilities'
import { FinancePortProvider, useFinanceRead } from '../finance/financePort'
import { createHttpFinancePort } from '../finance/httpPort'
import { WithCurrencyCodes, currencyShown, type CurrencyCodes } from '../finance/currencyCodes'
import {
  RISK_BUCKETS, decodeCustomerInstrumentRisk, type CustomerInstrumentRiskBucketName, type CustomerInstrumentRiskTotal,
} from '../finance/customerInstrumentContract'
import { RISK_LABEL, RISK_UNCAPPED_NOTE } from '../finance/customerInstrumentText'
import { amountShown, amountText } from '../finance/sourceView'
import { formatDecimalTextTr } from '../finance/decimalText'
import { istanbulToday } from '../sales/orderDraftForm'
import { AGING_BUCKETS, AGING_CARD_COLUMNS, RECEIVABLE_AGING_REPORT_ID, barLength, barOption, countInbox } from './homeChartsData'
import styles from './ShellHome.module.css'
const AGING_PAGE_SIZE = 500
/** The risk states drawn as bars; the open exposure overlaps them, so it is printed beside the chart, not drawn. */
const RISK_BAR_BUCKETS = RISK_BUCKETS.filter((name) => name !== 'openExposure')

const financePort = createHttpFinancePort()

const decimalShown = (wire: string | null): string => (wire === null ? '—' : formatDecimalTextTr(wire) ?? wire)

export function HomeCharts() {
  const shell = useShellState()
  const { catalog } = useReportCatalog()
  const single = shell.activeContext?.scopeMode === 'single' && shell.activeContext.companyId !== null
  if (!single || capabilityFailClosed(shell)) return null
  const approvals = WORK_INBOX_CAPABILITIES.some((capability) => hasCapability(shell, capability))
  const aging = catalog?.reports.find((report) => report.id === RECEIVABLE_AGING_REPORT_ID) ?? null
  const risk = hasCapability(shell, FINANCE_CAPABILITY.customerInstrumentsList)
  if (!approvals && aging === null && !risk) return null
  return (
    <section className={styles.charts} aria-labelledby="home-charts-heading" data-testid="home-charts">
      <h2 id="home-charts-heading">{T.heading}</h2>
      <FinancePortProvider port={financePort}>
        <div className={styles.chartGrid}>
          {approvals ? <PendingApprovalsCard /> : null}
          {aging !== null ? <ReceivableAgingCard report={aging} /> : null}
          {risk ? <InstrumentRiskCard /> : null}
        </div>
      </FinancePortProvider>
    </section>
  )
}

function ChartCard({ id, title, children }: { readonly id: string; readonly title: string; readonly children: ReactNode }) {
  return (
    <section className={styles.chartCard} aria-labelledby={`${id}-heading`} data-testid={id}>
      <h3 id={`${id}-heading`}>{title}</h3>
      {children}
    </section>
  )
}

function CurrencyPicker({ id, currencies, value, onChange, codes }: {
  readonly id: string; readonly currencies: readonly string[]; readonly value: string; readonly onChange: (value: string) => void
  readonly codes: CurrencyCodes
}) {
  if (currencies.length < 2) return null
  return (
    <label className={styles.chartPicker}>
      <span>{T.currency}</span>
      <select id={id} value={value} onChange={(event) => onChange(event.target.value)}>
        {currencies.map((currency) => <option key={currency} value={currency}>{currencyShown(currency, codes)}</option>)}
      </select>
    </label>
  )
}

// ---- 1. Pending approvals ----------------------------------------------------------------------------------------

function PendingApprovalsCard() {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'home-chart-work-inbox'],
    enabled: namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchWorkInbox(companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const inbox = query.data?.type === 'ok-single' ? query.data.data : null
  const counts = useMemo(() => (inbox === null ? [] : countInbox(inbox)), [inbox])
  const option = useMemo(() => barOption(counts.map((entry) => inboxKindText(entry.kind)), [
    { name: T.approvals.overdue, data: counts.map((entry) => entry.overdue) },
    { name: T.approvals.notOverdue, data: counts.map((entry) => entry.notOverdue) },
    { name: T.approvals.unknown, data: counts.map((entry) => entry.unknown) },
  ], { stacked: true, counts: true }), [counts])

  if (query.data?.type === 'http' && query.data.status === 403) return null
  if (inbox === null) {
    return <ChartCard id="home-chart-approvals" title={T.approvals.title}>
      <StateBlock state={query.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(query.data) as RemoteViewState<unknown>}
        subject={T.approvals.subject} onRetry={() => void query.refetch()} />
    </ChartCard>
  }
  const cut = inbox.sources.filter((source) => source.state === INBOX_SOURCE_READY && source.hasMore).map((source) => inboxKindText(source.kind))
  const unavailable = inbox.sources.filter((source) => source.state === INBOX_SOURCE_UNAVAILABLE).map((source) => inboxKindText(source.kind))
  return (
    <ChartCard id="home-chart-approvals" title={T.approvals.title}>
      {unavailable.length > 0 ? <p role="status" data-testid="home-chart-approvals-unavailable">{T.approvals.unavailable(unavailable)}</p> : null}
      {cut.length > 0 ? <p role="note" data-testid="home-chart-approvals-partial">{T.approvals.partial(INBOX_MAX_ITEMS_PER_SOURCE, cut)}</p> : null}
      {counts.length === 0
        ? <StateBlock state={{ kind: 'empty-no-data' }} subject={T.approvals.subject} />
        : <EChart option={option} description={T.approvals.description(inbox.items.length, counts.length)} testId="home-chart-approvals-chart"
          height={Math.max(160, 48 + counts.length * 36)}>
          <p>{T.approvals.description(inbox.items.length, counts.length)}</p>
          <table>
            <caption>{T.approvals.tableCaption}</caption>
            <thead><tr>
              <th scope="col">{T.approvals.kind}</th><th scope="col">{T.approvals.overdue}</th>
              <th scope="col">{T.approvals.notOverdue}</th><th scope="col">{T.approvals.unknown}</th>
            </tr></thead>
            <tbody>{counts.map((entry) => <tr key={entry.kind} data-kind={entry.kind}>
              <th scope="row">{inboxKindText(entry.kind)}</th><td>{entry.overdue}</td><td>{entry.notOverdue}</td><td>{entry.unknown}</td>
            </tr>)}</tbody>
          </table>
        </EChart>}
      <p><Link to={WORK_ROUTE.queue}>{T.approvals.open}</Link></p>
    </ChartCard>
  )
}

// ---- 2. Customer receivable aging ----------------------------------------------------------------------------------

function ReceivableAgingCard({ report }: { readonly report: ReportDefinition }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const [asOf] = useState(() => istanbulToday())
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'home-chart-receivable-aging', asOf],
    enabled: namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await runReport(companyId as string, report.id, report.columns, { asOf }, 1, AGING_PAGE_SIZE, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const data = query.data
  if (data?.type === 'http' && data.status === 403) return null
  if (data?.type !== 'ok-single') {
    const code = data?.type === 'http' ? problemCodeOf(data.body) : null
    return <ChartCard id="home-chart-aging" title={T.aging.title}>
      {code === 'reporting_source_window_full' ? <p role="status" data-testid="home-chart-aging-window-full">{T.aging.windowFull}</p>
        : code === 'reporting_source_not_connected' ? <p role="status">{T.aging.notConnected}</p>
          : <StateBlock state={data === undefined ? { kind: 'initial-loading' } : classifyOutcome(data) as RemoteViewState<unknown>}
            subject={T.aging.subject} onRetry={() => void query.refetch()} />}
    </ChartCard>
  }
  return (
    <ChartCard id="home-chart-aging" title={T.aging.title}>
      <p>{T.aging.asOf(asOf)}</p>
      {AGING_CARD_COLUMNS.some((column) => !data.data.columns.includes(column))
        ? <StateBlock state={{ kind: 'malformed-response' }} subject={T.aging.subject} onRetry={() => void query.refetch()} />
        : data.data.rows.length === 0
        ? <StateBlock state={{ kind: 'empty-no-data' }} subject={T.aging.subject} />
        : <WithCurrencyCodes>{(codes) => <AgingBody table={data.data} asOf={asOf} codes={codes} />}</WithCurrencyCodes>}
      {data.data.hasMore ? <p role="note">{T.aging.more}</p> : null}
      <p><Link to={reportRoute(report.id)}>{T.aging.open}</Link></p>
    </ChartCard>
  )
}

function AgingBody({ table, asOf, codes }: { readonly table: ReportTable; readonly asOf: string; readonly codes: CurrencyCodes }) {
  const at = (name: string) => table.columns.indexOf(name)
  const rows = table.rows
  const currencies = rows.map((row) => row[at('currencyId')] ?? '')
  const [chosen, setChosen] = useState(currencies[0])
  const selected = rows.find((row) => row[at('currencyId')] === chosen) ?? rows[0]
  const currency = selected[at('currencyId')] ?? ''
  const shown = currencyShown(currency, codes)
  const cells = AGING_BUCKETS.map((name) => selected[at(name)])
  const cellKey = JSON.stringify(cells)
  // SINAN-CEVAP 7662078536 "yığılmış çubuk": one bar for the chosen currency, each aging bucket a segment of it.
  const option = useMemo(() => {
    const lengths = (JSON.parse(cellKey) as (string | null)[]).map(barLength)
    return barOption([shown], AGING_BUCKETS.map((name, index) => ({ name: T.aging.buckets[name], data: [lengths[index]] })),
      { stacked: true, counts: false })
  }, [cellKey, shown])
  return <>
    <CurrencyPicker id="home-chart-aging-currency" currencies={currencies} value={currency} onChange={setChosen} codes={codes} />
    <p data-testid="home-chart-aging-total">{T.aging.totalLine(shown, decimalShown(selected[at('total')]), decimalShown(selected[at('dishonouredAmount')]))}</p>
    <EChart option={option} description={T.aging.description(shown, asOf)} testId="home-chart-aging-chart">
      <p>{T.aging.description(shown, asOf)}</p>
      <table>
        <caption>{T.aging.tableCaption(asOf)}</caption>
        <thead><tr>
          <th scope="col">{T.currency}</th>
          {AGING_BUCKETS.map((name) => <th key={name} scope="col">{T.aging.buckets[name]}</th>)}
          <th scope="col">{T.aging.total}</th><th scope="col">{T.aging.itemCount}</th>
          <th scope="col">{T.aging.dishonoured}</th>
        </tr></thead>
        <tbody>{rows.map((row) => <tr key={row[at('currencyId')]} data-currency={row[at('currencyId')]}>
          <th scope="row">{currencyShown(row[at('currencyId')] ?? '', codes)}</th>
          {AGING_BUCKETS.map((name) => <td key={name}>{decimalShown(row[at(name)])}</td>)}
          <td data-total="">{decimalShown(row[at('total')])}</td><td>{row[at('itemCount')]}</td>
          <td data-dishonoured="">{decimalShown(row[at('dishonouredAmount')])}</td>
        </tr>)}</tbody>
      </table>
    </EChart>
  </>
}

// ---- 3. Customer cheque / note risk --------------------------------------------------------------------------------

function InstrumentRiskCard() {
  const [asOf] = useState(() => istanbulToday())
  const risk = useFinanceRead('customer-instrument-risk', [asOf, null, null],
    (port, scope, signal) => port.customerInstrumentRisk(scope, { asOf, partyId: null, companyAccountId: null }, signal),
    decodeCustomerInstrumentRisk)
  if (risk.state.kind === 'forbidden') return null
  return (
    <ChartCard id="home-chart-risk" title={T.risk.title}>
      {risk.state.kind !== 'ready'
        ? <StateBlock state={risk.state} subject={T.risk.subject} onRetry={risk.refetch} />
        : <>
          <p>{T.risk.asOf(asOf)}</p>
          {risk.state.data.uncappedDishonoured
            ? <p role="note" data-testid="home-chart-risk-uncapped-note">{RISK_UNCAPPED_NOTE}</p>
            : null}
          {risk.state.data.totals.length === 0
            ? <StateBlock state={{ kind: 'empty-no-data' }} subject={T.risk.subject} />
            : <WithCurrencyCodes>{(codes) => <RiskBody totals={risk.state.kind === 'ready' ? risk.state.data.totals : []} codes={codes} />}</WithCurrencyCodes>}
        </>}
      <p><Link to={FINANCE_ROUTE.customerInstrumentsList}>{T.risk.open}</Link></p>
    </ChartCard>
  )
}

function RiskBody({ totals, codes }: { readonly totals: readonly CustomerInstrumentRiskTotal[]; readonly codes: CurrencyCodes }) {
  const currencies = totals.map((total) => total.currencyId)
  const [chosen, setChosen] = useState(currencies[0])
  const selected = totals.find((total) => total.currencyId === chosen) ?? totals[0]
  const shown = currencyShown(selected.currencyId, codes)
  // A bar is the server's amount when every drawn state's amount is disclosed; otherwise the always-visible count.
  const byAmount = RISK_BAR_BUCKETS.every((name) => selected.figures[name].amount.disclosure === 'Visible')
  const value = (name: CustomerInstrumentRiskBucketName) => {
    const amount = selected.figures[name].amount
    return byAmount && amount.disclosure === 'Visible' ? barLength(amount.money.amount) : selected.figures[name].count
  }
  const lengthKey = JSON.stringify(RISK_BAR_BUCKETS.map(value))
  const option = useMemo(() => barOption(RISK_BAR_BUCKETS.map((name) => RISK_LABEL[name]),
    [{ name: shown, data: JSON.parse(lengthKey) as number[] }], { stacked: false, counts: !byAmount }), [lengthKey, shown, byAmount])
  const description = T.risk.description(shown, byAmount ? T.risk.byAmount : T.risk.byCount)
  const exposure = selected.figures.openExposure
  return <>
    <CurrencyPicker id="home-chart-risk-currency" currencies={currencies} value={selected.currencyId} onChange={setChosen} codes={codes} />
    {byAmount ? null : <p role="note" data-testid="home-chart-risk-counts-only">{T.risk.countsOnly}</p>}
    <p data-testid="home-chart-risk-exposure">{T.risk.exposure(exposure.count, amountText(amountShown(exposure.amount)))}</p>
    <EChart option={option} description={description} testId="home-chart-risk-chart" height={380}>
      <p>{description}</p>
      <table>
        <caption>{T.risk.tableCaption(shown)}</caption>
        <thead><tr><th scope="col">{T.risk.status}</th><th scope="col">{T.count}</th><th scope="col">{T.amount}</th></tr></thead>
        <tbody>{RISK_BUCKETS.map((name) => <tr key={name} data-risk-bucket={name}>
          <th scope="row">{RISK_LABEL[name]}</th><td>{selected.figures[name].count}</td>
          <td>{amountText(amountShown(selected.figures[name].amount))}</td>
        </tr>)}</tbody>
      </table>
    </EChart>
  </>
}
