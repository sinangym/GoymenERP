/**
 * H-3 (FNS-D204) — Finans → Günlük kasa/banka raporu (route `finance.daily-treasury-report.view`, under
 * `finance.treasury-balance.read`).
 *
 * One business day of every bank and cash account: the opening balance, the day's movements (document number, party or
 * description, kind, side and amount), the incoming and outgoing totals and the closing balance — grouped by account kind
 * (Banka / Kasa) and by currency, with each group's total and the company's total per currency. Every figure is the
 * server's exact text from the H-2 internal treasury ledger, only regrouped for display: this screen adds, subtracts,
 * converts and rounds nothing (FNS-D6), and never puts two currencies in one total.
 *
 * - The first read names no day: the server reports its own business day (Europe/Istanbul) and the picker shows it. A day
 *   chosen afterwards is asked for exactly; an answer for another company or another day is malformed.
 * - One report is one read with one state: loading, empty (no account), forbidden (403), offline, network error, a ledger
 *   the server cannot tell (503, with retry — never zero), a malformed or stale answer, a refused day (400) and a day with
 *   more movements than one answer carries (422 `finance_daily_treasury_report_too_many_movements`, never cut).
 * - A currency code is shown only from Settings' candidates, which only a proposer may read; anyone else sees the
 *   currency's identity, never a guessed code. A party is shown as Cari presents it; otherwise it is not guessed.
 *
 * A company, actor or session change remounts the screen, so no answer of the previous context is drawn.
 */

import { useCallback, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { fetchCashAccountCurrencyCandidates } from './cashAccountHttp'
import type {
  DailyTreasuryAccount,
  DailyTreasuryMovement,
  DailyTreasuryReport,
  DailyTreasuryTotal,
} from './dailyTreasuryReportContract'
import { fetchDailyTreasuryReport, problemCode } from './dailyTreasuryReportHttp'
import { DAILY_TREASURY_REPORT_TEXT as T } from './dailyTreasuryReportText'
import { isDateOnly } from './dateOnly'
import { formatDecimalTextTr } from './decimalText'
import { formatSignedDecimalTr, type TreasuryAccountKind } from './treasuryBalanceContract'
import styles from './Finance.module.css'
import reportStyles from './DailyTreasuryReport.module.css'

const HEADING_ID = 'finance-daily-treasury-report-heading'
const TOO_MANY_MOVEMENTS = 'finance_daily_treasury_report_too_many_movements'

export interface DailyTreasuryReportPageProps {
  /** `finance.cash-accounts.propose`: the caller may read Settings' currency candidates (to name a currency). */
  readonly canReadCurrencyCandidates: boolean
}

function useBinding() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  return {
    shell,
    namespace,
    companyId,
    mountKey: `${namespace ?? 'no-context'}::${shell.routeEntryGeneration}::${shell.sessionBinding ?? 'no-session'}`,
  }
}

export function DailyTreasuryReportPage(props: DailyTreasuryReportPageProps) {
  const { mountKey } = useBinding()
  return <DailyTreasuryReportScreen key={mountKey} {...props} />
}

/** A read that reports 401/403 to the shell boundary, like every Finance screen. */
function useReporter() {
  const boundary = useAuthBoundary()
  return useCallback(async <V,>(read: () => Promise<ViewOutcome<V>>) => {
    const snapshot = boundary.capture()
    const outcome = await read()
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
    return outcome
  }, [boundary])
}

function DailyTreasuryReportScreen(props: DailyTreasuryReportPageProps) {
  const { shell, namespace, companyId } = useBinding()
  const scope = [namespace ?? 'no-context', shell.routeEntryGeneration, 'finance-daily-treasury-report'] as const
  const reported = useReporter()
  const enabled = namespace !== null && companyId !== null
  /** null: the server's business day; otherwise the day the user typed (asked for only when it is a real day). */
  const [chosen, setChosen] = useState<string | null>(null)
  const chosenValid = chosen === null || isDateOnly(chosen)

  const report = useQuery({
    queryKey: [...scope, 'report', chosen],
    enabled: enabled && chosenValid,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchDailyTreasuryReport(companyId ?? '', chosen, signal)),
  })
  const currencies = useQuery({
    queryKey: [...scope, 'currency-candidates'],
    enabled: enabled && props.canReadCurrencyCandidates,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchCashAccountCurrencyCandidates(companyId ?? '', signal)),
  })
  const currencyNames: ReadonlyMap<string, string> = new Map(
    currencies.data?.type === 'ok-single'
      ? currencies.data.data.items.map((item) => [item.currencyId.toLowerCase(), item.code])
      : [])
  const currencyName = (currencyId: string) =>
    currencyNames.get(currencyId.toLowerCase()) ?? T.currencyUnnamed(currencyId)

  const ready = report.data?.type === 'ok-single' ? report.data.data : null
  const shownDate = chosen ?? ready?.businessDate ?? ''

  return <section className={styles.list} aria-labelledby={HEADING_ID} data-testid="finance-daily-treasury-report">
    <h1 id={HEADING_ID}>{T.title}</h1>
    <p className={styles.notice}>{T.notice}</p>
    {companyId === null || namespace === null
      ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      : <>
          <div className={reportStyles.toolbar}>
            <Field label={T.date} help={T.dateHelp} error={chosenValid ? undefined : T.dateInvalid}>
              {(control) => <input {...control} type="date" value={shownDate} data-testid="daily-treasury-report-date"
                onChange={(event) => setChosen(event.target.value === '' ? null : event.target.value)} />}
            </Field>
            <span className={reportStyles.noPrint}>
              <Button type="button" variant="ghost" onClick={() => window.print()} disabled={ready === null}>
                {T.print}
              </Button>
            </span>
          </div>
          {chosenValid
            ? <ReportBody outcome={report.data} onRetry={() => void report.refetch()} currencyName={currencyName}
                serverDay={chosen === null} />
            : null}
        </>}
  </section>
}

function ReportBody({ outcome, onRetry, currencyName, serverDay }: {
  readonly outcome: ViewOutcome<DailyTreasuryReport> | undefined
  readonly onRetry: () => void
  readonly currencyName: (currencyId: string) => string
  readonly serverDay: boolean
}) {
  if (outcome === undefined) return <StateBlock state={{ kind: 'initial-loading' }} subject={T.subject} />
  if (outcome.type === 'http' && outcome.status === 400) {
    return <p className={styles.error} role="alert" data-report-state="bad-date">{T.state.badDate}</p>
  }
  if (outcome.type === 'http' && outcome.status === 422 && problemCode(outcome.body) === TOO_MANY_MOVEMENTS) {
    return <p className={styles.error} role="alert" data-report-state="too-many-movements">{T.state.tooManyMovements}</p>
  }
  if (outcome.type !== 'ok-single') {
    return <StateBlock state={classifyOutcome(outcome) as RemoteViewState<unknown>} subject={T.subject} onRetry={onRetry} />
  }
  const report = outcome.data
  if (report.accounts.length === 0) return <StateBlock state={{ kind: 'empty-no-data' }} subject={T.empty} />
  return <div data-report-state="ready" data-business-date={report.businessDate}>
    <p className={styles.hint}>
      {T.reportOf(report.businessDate)}{serverDay ? ` (${T.serverDay})` : ''}
    </p>
    <KindSection kind="bank" report={report} currencyName={currencyName} />
    <KindSection kind="cash" report={report} currencyName={currencyName} />
    <CompanyTotals totals={report.companyTotals} currencyName={currencyName} />
  </div>
}

function KindSection({ kind, report, currencyName }: {
  readonly kind: TreasuryAccountKind
  readonly report: DailyTreasuryReport
  readonly currencyName: (currencyId: string) => string
}) {
  const accounts = report.accounts.filter((account) => account.kind === kind)
  if (accounts.length === 0) return null
  const headingId = `finance-daily-treasury-report-${kind}`
  // The server's order is kept; accounts are only regrouped by currency in the order the currencies first appear.
  const currencies = [...new Set(accounts.map((account) => account.currencyId.toLowerCase()))]
  return <section aria-labelledby={headingId} data-testid={`daily-treasury-report-${kind}`}>
    <h2 id={headingId}>{kind === 'bank' ? T.bankHeading : T.cashHeading}</h2>
    {currencies.map((currency) => {
      const group = accounts.filter((account) => account.currencyId.toLowerCase() === currency)
      const total = report.kindTotals.find((item) => item.kind === kind && item.currencyId.toLowerCase() === currency)
      return <section key={currency} data-currency={currency} className={reportStyles.group}>
        <h3>{T.groupHeading(currencyName(group[0].currencyId))}</h3>
        {group.map((account) => <AccountBlock key={account.accountId} account={account} />)}
        {total === undefined ? null : <TotalsTable caption={T.groupHeading(currencyName(total.currencyId))}
          rows={[total]} label={() => T.groupTotal(total.accountCount)} testId={`daily-treasury-report-total-${kind}`} />}
      </section>
    })}
  </section>
}

function AccountBlock({ account }: { readonly account: DailyTreasuryAccount }) {
  return <article className={reportStyles.account} data-account={account.accountId} data-kind={account.kind}>
    <table>
      <caption>{T.accountCaption(account.displayName)}</caption>
      <thead><tr>
        <th scope="col">{T.column.opening}</th>
        <th scope="col">{T.column.incoming}</th>
        <th scope="col">{T.column.outgoing}</th>
        <th scope="col">{T.column.closing}</th>
      </tr></thead>
      <tbody><tr>
        <td data-figure="opening" data-value={account.openingBalance}>{signed(account.openingBalance)}</td>
        <td data-figure="incoming" data-value={account.incomingTotal}>{plain(account.incomingTotal)}</td>
        <td data-figure="outgoing" data-value={account.outgoingTotal}>{plain(account.outgoingTotal)}</td>
        <td data-figure="closing" data-value={account.closingBalance}>{signed(account.closingBalance)}</td>
      </tr></tbody>
    </table>
    {account.movements.length === 0
      ? <p className={styles.hint} data-movements="none">{T.noMovements}</p>
      : <table>
          <caption>{T.movementsCaption(account.displayName)}</caption>
          <thead><tr>
            <th scope="col">{T.column.documentNumber}</th>
            <th scope="col">{T.column.counterparty}</th>
            <th scope="col">{T.column.source}</th>
            <th scope="col">{T.column.direction}</th>
            <th scope="col">{T.column.amount}</th>
          </tr></thead>
          <tbody>
            {account.movements.map((movement, index) => <MovementRow key={`${movement.source}:${movement.sourceId}:${index}`}
              movement={movement} />)}
          </tbody>
        </table>}
  </article>
}

function MovementRow({ movement }: { readonly movement: DailyTreasuryMovement }) {
  const party = movement.partyDisplay !== null
    ? `${movement.partyDisplay.code} — ${movement.partyDisplay.tradeName ?? movement.partyDisplay.legalName}`
    : movement.partyId !== null ? T.partyUnnamed : null
  const who = [party, movement.description].filter((part): part is string => part !== null).join(' · ')
  return <tr data-source={movement.source} data-direction={movement.direction}>
    <td>{movement.documentNumber ?? T.noDocumentNumber}</td>
    <td>{who === '' ? T.noCounterparty : who}</td>
    <td>{T.source[movement.source]}</td>
    <td>{T.direction[movement.direction]}</td>
    <td data-value={movement.amount}>{plain(movement.amount)}</td>
  </tr>
}

function CompanyTotals({ totals, currencyName }: {
  readonly totals: readonly DailyTreasuryTotal[]
  readonly currencyName: (currencyId: string) => string
}) {
  if (totals.length === 0) return null
  return <section aria-labelledby="finance-daily-treasury-report-company" data-testid="daily-treasury-report-company">
    <h2 id="finance-daily-treasury-report-company">{T.companyHeading}</h2>
    <TotalsTable caption={T.companyCaption} rows={totals} label={(total) => currencyName(total.currencyId)}
      testId="daily-treasury-report-company-totals" />
  </section>
}

function TotalsTable({ caption, rows, label, testId }: {
  readonly caption: string
  readonly rows: readonly DailyTreasuryTotal[]
  readonly label: (total: DailyTreasuryTotal) => string
  readonly testId: string
}) {
  return <table data-testid={testId}>
    <caption>{caption}</caption>
    <thead><tr>
      <th scope="col">{T.column.currency}</th>
      <th scope="col">{T.column.opening}</th>
      <th scope="col">{T.column.incoming}</th>
      <th scope="col">{T.column.outgoing}</th>
      <th scope="col">{T.column.closing}</th>
    </tr></thead>
    <tbody>
      {rows.map((total) => <tr key={`${total.kind ?? 'all'}:${total.currencyId}`} data-currency={total.currencyId.toLowerCase()}>
        <th scope="row">{label(total)}</th>
        <td data-figure="opening" data-value={total.openingBalance}>{signed(total.openingBalance)}</td>
        <td data-figure="incoming" data-value={total.incomingTotal}>{plain(total.incomingTotal)}</td>
        <td data-figure="outgoing" data-value={total.outgoingTotal}>{plain(total.outgoingTotal)}</td>
        <td data-figure="closing" data-value={total.closingBalance}>{signed(total.closingBalance)}</td>
      </tr>)}
    </tbody>
  </table>
}

/** The decoder admitted only the server grammar, so the tr-TR regrouping cannot fail; the wire text is the fallback. */
function signed(wire: string): string {
  return formatSignedDecimalTr(wire) ?? wire
}

function plain(wire: string): string {
  return formatDecimalTextTr(wire) ?? wire
}
