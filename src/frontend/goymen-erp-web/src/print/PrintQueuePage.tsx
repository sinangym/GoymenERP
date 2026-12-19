/**
 * AG-112 print queue and history. "Kuyrukta", "Gönderildi" and "Basıldı" are three different facts shown as text, never
 * merged; a failure shows its reason and can be retried; a reprint is a separate, capability-gated act with a reason.
 * The server decides every rule (state moves, idempotency, authority); the screen only shows its answers. Not routed yet:
 * the shell route and capability registry belong to another lane (the hand-off lists the lines).
 */
import { useLayoutEffect, useRef, useState, useSyncExternalStore } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability, type ShellState } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { DOCUMENTS_API_BASE } from '../documents/api'
import { fetchPrintJob, fetchPrintJobs, sendPrintCommand, type PrintCommand } from './printApi'
import { beginPrintFlight, endPrintFlight, printAttempt, refusalSettlesPrintAttempt, startPrintAttempt,
  subscribePrintAttempt } from './printAttempt'
import { PRINT_CAPABILITY, PRINT_STATUSES, type PrintJob, type PrintJobPage, type PrintStatus } from './printContract'
import { PRINT_TEXT as T } from './printText'

export function PrintQueuePage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const company = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  if (key === null || company === null) return <StateBlock subject={T.subject} state={{ kind: 'no-authorized-company' }} />
  if (!hasCapability(shell, PRINT_CAPABILITY.read)) return <StateBlock subject={T.subject} state={{ kind: 'forbidden' }} />
  const namespace = contextKeyString(key)
  return <PrintQueue key={JSON.stringify([namespace, shell.sessionEpoch, shell.routeEntryGeneration])}
    shell={shell} company={company} namespace={namespace} />
}

function PrintQueue({ shell, company, namespace }: {
  readonly shell: ShellState; readonly company: string; readonly namespace: string
}) {
  const boundary = useAuthBoundary()
  const binding = JSON.stringify([DOCUMENTS_API_BASE, 'printing', namespace, shell.activeContext?.userId, shell.sessionEpoch, company])
  const pending = useSyncExternalStore(subscribePrintAttempt, () => printAttempt(binding), () => null)
  const alive = useRef(false)
  useLayoutEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  const [status, setStatus] = useState<PrintStatus | null>(null)
  const [cursor, setCursor] = useState<string | null>(null)
  const [expanded, setExpanded] = useState<string | null>(null)
  const [reprinting, setReprinting] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [message, setMessage] = useState<string | null>(pending === null ? null : T.unknown)
  const [commandState, setCommandState] = useState<RemoteViewState<never> | null>(null)
  const query = useQuery({
    queryKey: [namespace, 'printing-jobs', status, cursor, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchPrintJobs(company, status, cursor, signal)
      if (result.type === 'http') boundary.report(result.status, snapshot)
      return result
    },
  })
  const page: PrintJobPage | null = query.data?.type === 'ok-single' ? query.data.data : null
  const locked = pending !== null || query.isFetching
  const canRetry = hasCapability(shell, PRINT_CAPABILITY.retry)
  const canReprint = hasCapability(shell, PRINT_CAPABILITY.reprint)
  const canConfirm = hasCapability(shell, PRINT_CAPABILITY.confirm)

  async function execute() {
    const attempt = beginPrintFlight(binding)
    if (attempt === null) return
    const snapshot = boundary.capture()
    if (alive.current) { setCommandState(null); setMessage(null) }
    const result = await sendPrintCommand(company, attempt.key, attempt.command)
    endPrintFlight(binding, result.type === 'applied'
      || result.type === 'refused' && refusalSettlesPrintAttempt(attempt, result.status, result.code))
    if (!alive.current) return
    if (result.type === 'applied') {
      setReprinting(null); setReason('')
      setMessage(result.result.isReplay ? T.replayed : T.applied)
      void query.refetch()
    } else if (result.type === 'unknown') {
      setCommandState({ kind: result.reason }); setMessage(T.unknown)
    } else {
      boundary.report(result.status, snapshot)
      if (result.status === 401 || result.status === 403 || result.status === 404) {
        setCommandState({ kind: result.status === 401 ? 'unauthenticated' : result.status === 403 ? 'forbidden' : 'not-found' })
      } else {
        setMessage((result.code === null ? undefined : T.refused[result.code]) ?? T.refusedUnknown)
        if (result.status === 409) void query.refetch()
      }
    }
  }

  function begin(command: PrintCommand) {
    if (locked) return
    if (startPrintAttempt(binding, command) === null) return
    void execute()
  }

  function reprint(job: PrintJob) {
    const trimmed = reason.trim()
    if (trimmed.length < 3 || trimmed.length > 500 || /[\u0000-\u001f\u007f-\u009f]/.test(trimmed)) {
      setMessage(T.reprintReasonInvalid)
      return
    }
    begin({ kind: 'reprint', jobId: job.id, expectedVersion: job.version, reason: trimmed })
  }

  const columns: readonly DataTableColumn<PrintJob>[] = [
    { key: 'queuedAt', header: T.columns.queuedAt, cell: (job) => job.queuedAtUtc },
    { key: 'status', header: T.columns.status, cell: (job) => <span data-status={job.status}>
      {T.status[job.status]}
      {job.status === 'Failed' ? <> — {(job.failureCode === null ? undefined : T.failure[job.failureCode]) ?? T.failureUnknown}</> : null}
      {job.dispatchPending ? <> — {T.dispatchPending}</> : null}
    </span> },
    { key: 'origin', header: T.columns.origin, cell: (job) => <>
      {T.origin[job.origin]}{job.reprintReason === null ? null : <> — {job.reprintReason}</>}
    </> },
    { key: 'document', header: T.columns.document, cell: (job) => `${job.documentId} · ${T.documentVersion} ${job.documentVersion}` },
    { key: 'attempts', header: T.columns.attempts, align: 'end', cell: (job) => job.attemptCount },
    { key: 'actions', header: T.columns.actions, cell: (job) => <>
      {canRetry && (job.status === 'Failed' || job.status === 'Queued' && job.dispatchPending)
        ? <Button type="button" disabled={locked} onClick={() => begin({ kind: 'retry', jobId: job.id, expectedVersion: job.version })}>{T.retry}</Button>
        : null}
      {canConfirm && job.status === 'Sent' ? <>
        <Button type="button" disabled={locked} onClick={() => begin({ kind: 'physical-outcome', jobId: job.id, expectedVersion: job.version, printed: true })}>{T.confirmPrinted}</Button>
        <Button type="button" variant="secondary" disabled={locked} onClick={() => begin({ kind: 'physical-outcome', jobId: job.id, expectedVersion: job.version, printed: false })}>{T.confirmNotPrinted}</Button>
      </> : null}
      {canReprint ? <Button type="button" variant="secondary" disabled={locked}
        onClick={() => { setReprinting(reprinting === job.id ? null : job.id); setReason('') }}>{T.reprint}</Button> : null}
      <Button type="button" variant="secondary" onClick={() => setExpanded(expanded === job.id ? null : job.id)}>{T.history}</Button>
    </> },
  ]

  const reprintJob = page?.items.find((job) => job.id === reprinting) ?? null
  const expandedJob = page?.items.find((job) => job.id === expanded) ?? null
  return <section aria-labelledby="print-queue-title">
    <h1 id="print-queue-title">{T.title}</h1>
    <p>{T.description}</p>
    <Field label={T.filter}>{(control) => <select {...control} value={status ?? ''} disabled={locked}
      onChange={(event) => { setCursor(null); setStatus(event.target.value === '' ? null : event.target.value as PrintStatus) }}>
      <option value="">{T.filterAll}</option>
      {PRINT_STATUSES.map((value) => <option key={value} value={value}>{T.status[value]}</option>)}
    </select>}</Field>
    {query.isLoading ? <StateBlock subject={T.subject} state={{ kind: 'initial-loading' }} />
      : page === null ? <StateBlock subject={T.subject}
        state={query.data === undefined ? { kind: 'service-unavailable' } : classifyOutcome<PrintJobPage>(query.data)}
        onRetry={() => void query.refetch()} />
        : page.items.length === 0 ? <StateBlock subject={T.subject} state={{ kind: status === null ? 'empty-no-data' : 'empty-filtered' }} />
          : <DataTable label={T.caption} columns={columns} rows={page.items} rowKey={(job) => job.id}
            rowAttributes={(job) => ({ 'data-job-status': job.status })} />}
    {page?.nextCursor == null ? null
      : <Button type="button" variant="secondary" disabled={locked} onClick={() => setCursor(page.nextCursor)}>{T.more}</Button>}
    {reprintJob === null ? null : <fieldset disabled={locked}>
      <legend>{T.reprint}</legend>
      <Field label={T.reprintReason}>{(control) => <textarea {...control} value={reason} maxLength={500}
        onChange={(event) => setReason(event.target.value)} />}</Field>
      <Button type="button" onClick={() => reprint(reprintJob)}>{T.reprint}</Button>
    </fieldset>}
    {expandedJob === null ? null : <PrintJobHistory key={expandedJob.id + expandedJob.version} company={company}
      namespace={namespace} job={expandedJob} generation={shell.routeEntryGeneration} />}
    {pending === null ? null : <Button type="button" disabled={pending.sending} onClick={() => void execute()}>
      {pending.sending ? T.busy : T.sameKeyRetry}</Button>}
    <Button type="button" variant="secondary" disabled={locked} onClick={() => void query.refetch()}>{T.refresh}</Button>
    {commandState === null ? null : <StateBlock subject={T.subject} state={commandState} />}
    {message === null ? null : <p role="status">{message}</p>}
  </section>
}

function PrintJobHistory({ company, namespace, job, generation }: {
  readonly company: string; readonly namespace: string; readonly job: PrintJob; readonly generation: number
}) {
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace, 'printing-job', job.id, job.version, generation],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchPrintJob(company, job.id, signal)
      if (result.type === 'http') boundary.report(result.status, snapshot)
      return result
    },
  })
  if (query.isLoading) return <StateBlock subject={T.history} state={{ kind: 'initial-loading' }} />
  if (query.data?.type !== 'ok-single') return <StateBlock subject={T.history}
    state={query.data === undefined ? { kind: 'service-unavailable' } : classifyOutcome(query.data)}
    onRetry={() => void query.refetch()} />
  return <DataTable label={T.historyCaption} rows={query.data.data.history} rowKey={(step) => String(step.sequence)} columns={[
    { key: 'at', header: T.historyColumns.at, cell: (step) => step.atUtc },
    { key: 'kind', header: T.historyColumns.kind, cell: (step) => T.eventKind[step.kind] },
    { key: 'actor', header: T.historyColumns.actor, cell: (step) => step.actorId },
    { key: 'detail', header: T.historyColumns.detail, cell: (step) => step.detail === null ? '—'
      : step.kind === 'Failed' ? T.failure[step.detail] ?? T.failureUnknown : step.detail },
  ]} />
}
