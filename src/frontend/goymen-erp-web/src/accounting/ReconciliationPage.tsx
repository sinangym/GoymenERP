/**
 * İP-08 / M2 — Muhasebe › Mutabakat: the ledger ↔ sub-ledger difference report and its control-account rows.
 *
 * Every figure on this screen is the server's (`GET /accounting/reconciliation`): mizan, alt defter, fark, durum and the
 * stock parts are shown as written, never computed, rounded or converted here. The file download is the server's file of
 * the same read. The control-account tab prepares, requests and approves rows; who may approve is the server's decision
 * (FNS-D140: the preparer cannot) — the screen hides the button for one's own request and shows the server's refusal.
 */

import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { isDateOnly } from '../finance/dateOnly'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { StatusIndicator, type StatusTone } from '../ui/StatusIndicator'
import { shortRef } from './accountingText'
import styles from './Accounting.module.css'
import {
  downloadReconciliation,
  fetchControlAccounts,
  fetchReconciliation,
  sendControlAccountCommand,
  type ControlAccountAttempt,
  type ControlAccountCommand,
  type ControlAccountOutcome,
  type ReconciliationFileFormat,
} from './reconciliationApi'
import {
  formatSignedDecimalTr,
  isReconciliationGuid,
  SUBLEDGER_KINDS,
  type ControlAccount,
  type ReconciliationLine,
  type ReconciliationReport,
  type ReconciliationStatus,
  type StockValuation,
  type SubledgerKind,
} from './reconciliationContract'
import {
  BASIS_LABEL,
  COMMAND_CODE_LABEL,
  KIND_LABEL,
  PART_LABEL,
  REASON_LABEL,
  RECONCILIATION_TEXT as T,
  STATUS_FALLBACK,
  STATUS_LABEL,
} from './reconciliationText'
import {
  pendingControlAccountKey,
  recallPendingControlAccountCommand,
  releasePendingControlAccountCommand,
  reservePendingControlAccountCommand,
} from './pendingReconciliationCommands'

const STATUS_TONE: Record<ReconciliationStatus, StatusTone> = { Equal: 'success', Difference: 'danger', Unavailable: 'warning' }
const amount = (value: string | null) => (value === null ? T.noValue : formatSignedDecimalTr(value))
const reason = (code: string) => REASON_LABEL[code] ?? code
const ref = (id: string | null) => (id === null ? T.noValue : shortRef(id))

export function ReconciliationPage({ canManage = false, canApprove = false }: {
  readonly canManage?: boolean
  readonly canApprove?: boolean
}) {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <Reconciliation key={`${namespace ?? 'no-context'}:${shell.routeEntryGeneration}`} namespace={namespace}
    canManage={canManage} canApprove={canApprove} />
}

function Reconciliation({ namespace, canManage, canApprove }: {
  readonly namespace: string | null
  readonly canManage: boolean
  readonly canApprove: boolean
}) {
  const shell = useShellState()
  const companyId = shell.activeContext?.companyId ?? null
  const single = namespace !== null && companyId !== null && (shell.activeContext?.scopeMode ?? 'single') === 'single'
  const [tab, setTab] = useState<'report' | 'mapping'>('report')
  if (!single) {
    return <Frame><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.noCompany} /></Frame>
  }
  return (
    <Frame>
      <div role="group" aria-label={T.tabsLabel} className={styles.actions}>
        <Button type="button" variant={tab === 'report' ? 'primary' : 'secondary'} aria-pressed={tab === 'report'}
          onClick={() => setTab('report')}>{T.reportTab}</Button>
        <Button type="button" variant={tab === 'mapping' ? 'primary' : 'secondary'} aria-pressed={tab === 'mapping'}
          onClick={() => setTab('mapping')}>{T.mappingTab}</Button>
      </div>
      {tab === 'report'
        ? <ReportSection namespace={namespace} companyId={companyId} />
        : <MappingSection namespace={namespace} companyId={companyId} canManage={canManage} canApprove={canApprove} />}
    </Frame>
  )
}

function ReportSection({ namespace, companyId }: { readonly namespace: string; readonly companyId: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [date, setDate] = useState('')
  const [asOf, setAsOf] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [invalid, setInvalid] = useState(false)
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'accounting-reconciliation', asOf, attempt],
    enabled: asOf !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchReconciliation(companyId, asOf!, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!isDateOnly(date)) {
      setInvalid(true)
      return
    }
    setInvalid(false)
    setAsOf(date)
    setAttempt((value) => value + 1)
  }
  const state = asOf === null ? null
    : (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<ReconciliationReport>
  return (
    <section aria-label={T.reportTab}>
      <form className={styles.form} onSubmit={submit} noValidate>
        <label className={styles.control}>
          <span>{T.asOf}</span>
          <input type="date" required value={date} aria-invalid={invalid} onChange={(event) => setDate(event.target.value)} />
        </label>
        {invalid ? <p role="alert" className={styles.error}>{T.invalidDate}</p> : null}
        <div className={styles.actions}><Button type="submit" variant="primary">{T.run}</Button></div>
      </form>
      {state === null ? <p className={styles.help}>{T.pickDate}</p>
        : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
          : <ReportResult report={state.data} companyId={companyId} />}
    </section>
  )
}

function ReportResult({ report, companyId }: { readonly report: ReconciliationReport; readonly companyId: string }) {
  if (report.lines.length === 0) {
    return <><StateBlock state={{ kind: 'empty-no-data' }} subject={T.subject} /><p className={styles.help}>{T.emptyReport}</p></>
  }
  const current = report.lines.filter((line) => line.valuationBasis === 'Current')
  return (
    <>
      <p role="status">{T.summary(report.summary.equalCount, report.summary.differenceCount, report.summary.unavailableCount)}</p>
      <p className={styles.help}>{T.currencyNote}</p>
      {current.map((line, index) => (
        <p key={`current-${index}`} className={styles.noticeWarn} role="note">
          {line.subledgerReadAtUtc === null ? T.currentWithoutRead : T.currentWarning(line.subledgerReadAtUtc)}
        </p>
      ))}
      <div className={styles.tableWrap}>
        <table className={styles.table}>
          <caption>{T.tableCaption} — {report.asOf}</caption>
          <thead>
            <tr>
              <th scope="col">{T.kind}</th><th scope="col">{T.accounts}</th><th scope="col">{T.scope}</th>
              <th scope="col">{T.currency}</th><th scope="col" className={styles.amount}>{T.trialBalance}</th>
              <th scope="col" className={styles.amount}>{T.subledger}</th><th scope="col" className={styles.amount}>{T.difference}</th>
              <th scope="col">{T.status}</th><th scope="col">{T.reason}</th><th scope="col">{T.basis}</th>
            </tr>
          </thead>
          <tbody>{report.lines.map((line, index) => <LineRow key={index} line={line} />)}</tbody>
        </table>
      </div>
      {report.lines.map((line, index) => (line.lateAcceptance === null ? null : (
        <p key={`late-${index}`} className={styles.noticeWarn} role="note">
          {KIND_LABEL[line.subledgerKind]} {line.currencyId === null ? '' : shortRef(line.currencyId)}:{' '}
          {T.lateAcceptance(report.asOf, line.lateAcceptance.itemCount, formatSignedDecimalTr(line.lateAcceptance.amount))}
        </p>
      )))}
      {report.lines.map((line, index) => (line.stockDetail === null ? null : <StockDetail key={`stock-${index}`} line={line} />))}
      <dl>
        <dt>{T.evidence}</dt><dd className={styles.mono}>{report.receipt.sourceVersion}</dd>
        <dt>{T.serverAsOf}</dt><dd>{report.receipt.serverAsOfUtc}</dd>
      </dl>
      <Download companyId={companyId} asOf={report.asOf} />
    </>
  )
}

function LineRow({ line }: { readonly line: ReconciliationLine }) {
  return (
    <tr data-status={line.status}>
      <td>{KIND_LABEL[line.subledgerKind]}</td>
      <td>{line.accountCodes.join(', ')}</td>
      <td><span className={styles.mono} title={line.scopeId ?? undefined}>{ref(line.scopeId)}</span></td>
      <td><span className={styles.mono} title={line.currencyId ?? undefined}>{ref(line.currencyId)}</span></td>
      <td className={styles.amount}>{amount(line.trialBalance)}</td>
      <td className={styles.amount}>{amount(line.subledger)}</td>
      <td className={styles.amount}>{amount(line.difference)}</td>
      <td><StatusIndicator tone={STATUS_TONE[line.status]}>{STATUS_LABEL[line.status]}</StatusIndicator></td>
      <td>{line.unavailableReason === null ? '' : reason(line.unavailableReason)}</td>
      <td>{BASIS_LABEL[line.valuationBasis]}</td>
    </tr>
  )
}

function StockDetail({ line }: { readonly line: ReconciliationLine }) {
  const detail = line.stockDetail!
  return (
    <div className={styles.tableWrap}>
      <table className={styles.table}>
        <caption>{T.stockCaption} — {ref(detail.compared.currencyId)}</caption>
        <thead><tr><th scope="col">{T.stockPart}</th><th scope="col" className={styles.amount}>{T.stockAmount}</th><th scope="col">{T.reason}</th></tr></thead>
        <tbody>
          {detail.compared.parts.map((part) => (
            <tr key={part.part}>
              <th scope="row">{PART_LABEL[part.part]}</th>
              <td className={styles.amount}>{amount(part.amount)}</td>
              <td>{part.unavailableCode === null ? '' : `${reason(part.unavailableCode)} ${T.stockWhere(
                part.unavailableLocationId === null ? null : shortRef(part.unavailableLocationId),
                part.unavailableProductId === null ? null : shortRef(part.unavailableProductId))}`}</td>
            </tr>
          ))}
          <tr><th scope="row">{T.stockExact}</th><td className={styles.amount}>{amount(detail.compared.exactTotal)}</td><td>{gapText(detail.compared)}</td></tr>
          <tr><th scope="row">{T.stockRounded}</th><td className={styles.amount}>{amount(detail.roundedTotal)}</td><td /></tr>
          {detail.parallelValuations.map((valuation) => (
            <tr key={valuation.currencyId}>
              <th scope="row">{T.stockParallel} <span className={styles.mono} title={valuation.currencyId}>{shortRef(valuation.currencyId)}</span></th>
              <td className={styles.amount}>{amount(valuation.exactTotal)}</td><td>{gapText(valuation)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function gapText(valuation: StockValuation): string {
  return valuation.unavailableCode === null ? '' : `${reason(valuation.unavailableCode)} ${T.stockWhere(
    valuation.unavailableLocationId === null ? null : shortRef(valuation.unavailableLocationId),
    valuation.unavailableProductId === null ? null : shortRef(valuation.unavailableProductId))}`
}

function Download({ companyId, asOf }: { readonly companyId: string; readonly asOf: string }) {
  const boundary = useAuthBoundary()
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<{ readonly ok: boolean; readonly text: string } | null>(null)
  const mounted = useRef(true)
  useEffect(() => () => { mounted.current = false }, [])
  const run = async (format: ReconciliationFileFormat) => {
    if (busy) return
    setBusy(true)
    setMessage(null)
    const snapshot = boundary.capture()
    const outcome = await downloadReconciliation(companyId, asOf, format)
    if (outcome.type === 'failed' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
    if (!mounted.current) return
    setBusy(false)
    setMessage(outcome.type === 'saved' ? { ok: true, text: T.downloaded(outcome.fileName) } : { ok: false, text: T.downloadFailed })
  }
  return (
    <div role="group" aria-label={T.download} className={styles.actions}>
      <Button type="button" disabled={busy} onClick={() => void run('csv')}>{T.downloadCsv}</Button>
      <Button type="button" disabled={busy} onClick={() => void run('xlsx')}>{T.downloadXlsx}</Button>
      {busy ? <span role="status">{T.downloading}</span> : null}
      {message === null ? null : <p role={message.ok ? 'status' : 'alert'}>{message.text}</p>}
    </div>
  )
}

function MappingSection({ namespace, companyId, canManage, canApprove }: {
  readonly namespace: string
  readonly companyId: string
  readonly canManage: boolean
  readonly canApprove: boolean
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const actorId = shell.activeContext?.userId ?? null
  const storeKey = pendingControlAccountKey(shell.sessionEpoch, actorId, companyId)
  const [pending, setPending] = useState<ControlAccountAttempt | null>(() => recallPendingControlAccountCommand(storeKey))
  const [outcome, setOutcome] = useState<ControlAccountOutcome | null>(null)
  const [sending, setSending] = useState(false)
  const inFlight = useRef(false)
  const mounted = useRef(true)
  useEffect(() => () => { mounted.current = false }, [])
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'accounting-subledger-control-accounts'],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const answer = await fetchControlAccounts(companyId, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, snapshot)
      return answer
    },
  })
  // An unknown outcome freezes every other command until the same attempt is re-sent and settled.
  const frozen = sending || pending !== null

  const send = async (attempt: ControlAccountAttempt) => {
    if (inFlight.current || actorId === null) return
    inFlight.current = true
    setSending(true)
    setOutcome(null)
    reservePendingControlAccountCommand(storeKey, attempt)
    setPending(attempt)
    const snapshot = boundary.capture()
    const answer = await sendControlAccountCommand(companyId, actorId, attempt)
    inFlight.current = false
    if (answer.type === 'failed' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, snapshot)
    if (answer.type !== 'unknown') releasePendingControlAccountCommand(storeKey, attempt.idempotencyKey)
    if (!mounted.current) return
    setSending(false)
    setOutcome(answer)
    if (answer.type !== 'unknown') {
      setPending(null)
      void query.refetch()
    }
  }
  const start = (command: ControlAccountCommand) => {
    if (pending !== null) return
    void send({ idempotencyKey: crypto.randomUUID(), command })
  }

  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<readonly ControlAccount[]>
  return (
    <section aria-label={T.mappingTab}>
      <p className={styles.help}>{T.mappingIntro}</p>
      {canManage ? <CreateForm disabled={frozen} onCreate={(request) => start({ kind: 'create', request })} /> : null}
      {state.kind !== 'ready'
        ? <StateBlock state={state} subject={T.mappingSubject} onRetry={() => void query.refetch()} />
        : <>
          <div className={styles.actions}><Button type="button" disabled={frozen} onClick={() => void query.refetch()}>{T.refresh}</Button></div>
          {state.data.length === 0
            ? <><StateBlock state={{ kind: 'empty-no-data' }} subject={T.mappingSubject} /><p className={styles.help}>{T.emptyMappings}</p></>
            : <MappingTable rows={state.data} actorId={actorId} canManage={canManage} canApprove={canApprove} disabled={frozen}
              onCommand={start} />}
        </>}
      {sending ? <p role="status">{T.sending}</p> : null}
      {!sending && pending !== null ? (
        <div role="alert" className={styles.noticeWarn}>
          <p>{T.unknown}</p>
          <Button type="button" variant="primary" onClick={() => void send(pending)}>{T.retry}</Button>
        </div>
      ) : null}
      {outcome?.type === 'applied' ? <p role="status" className={styles.noticeOk}>{outcome.replayed ? T.replayed : T.applied}</p> : null}
      {outcome?.type === 'failed' ? (
        <p role="alert" className={styles.noticeError}>
          {T.failed(outcome.status, (outcome.code === null ? undefined : COMMAND_CODE_LABEL[outcome.code]) ?? STATUS_FALLBACK[outcome.status])}
        </p>
      ) : null}
    </section>
  )
}

function MappingTable({ rows, actorId, canManage, canApprove, disabled, onCommand }: {
  readonly rows: readonly ControlAccount[]
  readonly actorId: string | null
  readonly canManage: boolean
  readonly canApprove: boolean
  readonly disabled: boolean
  readonly onCommand: (command: ControlAccountCommand) => void
}) {
  const own = (row: ControlAccount) => actorId !== null && row.requestedByUserId !== null
    && row.requestedByUserId.toLowerCase() === actorId.toLowerCase()
  return (
    <div className={styles.tableWrap}>
      <table className={styles.table}>
        <caption>{T.mappingCaption}</caption>
        <thead>
          <tr>
            <th scope="col">{T.accountCode}</th><th scope="col">{T.subledgerKind}</th><th scope="col">{T.scope}</th>
            <th scope="col">{T.currency}</th><th scope="col">{T.state}</th><th scope="col">{T.pending}</th><th scope="col">{T.actions}</th>
          </tr>
        </thead>
        <tbody>{rows.map((row) => (
          <tr key={row.id}>
            <td>{row.accountCode}</td>
            <td>{KIND_LABEL[row.subledgerKind]}</td>
            <td><span className={styles.mono} title={row.scopeId ?? undefined}>{ref(row.scopeId)}</span></td>
            <td><span className={styles.mono} title={row.currencyId ?? undefined}>{ref(row.currencyId)}</span></td>
            <td><StatusIndicator tone={row.isActive ? 'success' : 'neutral'}>{row.isActive ? T.active : T.passive}</StatusIndicator></td>
            <td>{row.pendingIsActive === null ? T.noPending
              : <StatusIndicator tone="info">{row.pendingIsActive ? T.pendingActivate : T.pendingDeactivate}</StatusIndicator>}</td>
            <td>
              <div className={styles.actions}>
                {canManage && row.pendingIsActive === null ? (
                  <Button type="button" size="sm" disabled={disabled}
                    onClick={() => onCommand({ kind: 'state', id: row.id, request: { expectedVersion: row.version, isActive: !row.isActive } })}>
                    {row.isActive ? T.requestDeactivate : T.requestActivate}
                  </Button>
                ) : null}
                {canManage && row.pendingIsActive !== null && own(row) ? (
                  <Button type="button" size="sm" disabled={disabled}
                    onClick={() => onCommand({ kind: 'state', id: row.id, request: { expectedVersion: row.version, isActive: row.isActive } })}>
                    {T.withdraw}
                  </Button>
                ) : null}
                {canApprove && row.pendingIsActive !== null ? (own(row) ? <span>{T.ownRequest}</span> : (
                  <Button type="button" size="sm" variant="primary" disabled={disabled}
                    onClick={() => onCommand({ kind: 'approve', id: row.id, request: { expectedVersion: row.version } })}>
                    {T.approve}
                  </Button>
                )) : null}
              </div>
            </td>
          </tr>
        ))}</tbody>
      </table>
    </div>
  )
}

function CreateForm({ disabled, onCreate }: {
  readonly disabled: boolean
  readonly onCreate: (request: Extract<ControlAccountCommand, { kind: 'create' }>['request']) => void
}) {
  const [accountId, setAccountId] = useState('')
  const [kind, setKind] = useState<SubledgerKind>('Party')
  const [scopeId, setScopeId] = useState('')
  const [currencyId, setCurrencyId] = useState('')
  const [invalid, setInvalid] = useState(false)
  const scoped = kind === 'Bank' || kind === 'Cash'
  const submit = (event: FormEvent) => {
    event.preventDefault()
    const account = accountId.trim()
    const scope = scopeId.trim()
    const currency = currencyId.trim()
    if (disabled || !isReconciliationGuid(account) || (scoped ? !isReconciliationGuid(scope) : scope !== '')
      || (currency !== '' && !isReconciliationGuid(currency))) {
      setInvalid(true)
      return
    }
    setInvalid(false)
    onCreate({ accountId: account, subledgerKind: kind, scopeId: scoped ? scope : null, currencyId: currency === '' ? null : currency })
  }
  return (
    <form className={styles.form} onSubmit={submit} noValidate>
      <fieldset disabled={disabled}>
        <legend>{T.createLegend}</legend>
        <Field label={T.accountId}><input value={accountId} required onChange={(event) => setAccountId(event.target.value)} /></Field>
        <Field label={T.subledgerKind}>
          <select value={kind} onChange={(event) => setKind(event.target.value as SubledgerKind)}>
            {SUBLEDGER_KINDS.map((item) => <option key={item} value={item}>{KIND_LABEL[item]}</option>)}
          </select>
        </Field>
        {scoped ? <Field label={T.scopeId}><input value={scopeId} required onChange={(event) => setScopeId(event.target.value)} /></Field> : null}
        <Field label={T.currencyId}><input value={currencyId} onChange={(event) => setCurrencyId(event.target.value)} /></Field>
        {invalid ? <p role="alert" className={styles.error}>{T.invalidCreate}</p> : null}
        <div className={styles.actions}><Button type="submit" variant="primary">{T.create}</Button></div>
      </fieldset>
    </form>
  )
}

function Field({ label, children }: { readonly label: string; readonly children: ReactNode }) {
  return <label className={styles.control}><span>{label}</span>{children}</label>
}

function Frame({ children }: { readonly children: ReactNode }) {
  return (
    <section aria-labelledby="accounting-reconciliation-title" className={styles.page}>
      <h1 id="accounting-reconciliation-title">{T.title}</h1>
      <p className={styles.help}>{T.intro}</p>
      {children}
    </section>
  )
}
