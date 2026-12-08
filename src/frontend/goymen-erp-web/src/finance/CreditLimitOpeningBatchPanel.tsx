import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import {
  isCreditLimitOpeningIncomplete,
  type CreditLimitOpeningBatchView,
  type CreditLimitOpeningDecisionResult,
  type CreditLimitOpeningIssue,
  type CreditLimitOpeningLines,
  type CreditLimitOpeningPendingLines,
  type CreditLimitOpeningPreview,
  type CreditLimitOpeningQueue,
  type CreditLimitOpeningTotal,
} from './CreditLimitOpeningBatchContract'
import {
  CREDIT_LIMIT_OPENING_LINES_PER_PAGE,
  CREDIT_LIMIT_OPENING_MAXIMUM_FILE_BYTES,
  decideCreditLimitOpeningBatch,
  excludeCreditLimitOpeningLines,
  fetchCreditLimitOpeningBatch,
  fetchCreditLimitOpeningLines,
  fetchCreditLimitOpeningPendingLines,
  fetchCreditLimitOpeningQueue,
  previewCreditLimitOpeningBatch,
  readCreditLimitFileAsBase64,
  submitCreditLimitOpeningBatch,
  type CreditLimitOpeningDecision,
  type CreditLimitOpeningExclusion,
  type CreditLimitOpeningFile,
} from './CreditLimitOpeningBatchHttp'
import {
  CREDIT_LIMIT_OPENING_LINE_STATE_TEXT,
  CREDIT_LIMIT_OPENING_STATUS_TEXT,
  CREDIT_LIMIT_OPENING_TEXT as T,
  creditLimitOpeningFieldText,
  creditLimitOpeningIssueText,
  creditLimitOpeningProblemText,
} from './CreditLimitOpeningBatchText'
import styles from '../cari/CariOpeningBatch.module.css'

/**
 * YOL-D76 (YOL-D51, YOL-D55, YOL-D78): the customer credit limit opening file on the credit limit screen. A holder of
 * `finance.credit-limits.propose` previews and submits the file; a holder of `finance.credit-limits.approve` (never the
 * preparer; the server refuses it) reviews the queue, approves or rejects the whole file at the version and hash shown, and
 * excludes blocked lines of an incomplete approval with a reason. Every figure is the server's; nothing is recomputed.
 */
export function CreditLimitOpeningBatchPanel({ companyId, namespace, canPrepare, canApprove }: {
  readonly companyId: string; readonly namespace: string; readonly canPrepare: boolean; readonly canApprove: boolean
}) {
  if (!canPrepare && !canApprove) return null
  return <section aria-label={T.title} className={styles.page} data-panel="credit-limit-opening">
    <h2>{T.title}</h2>
    <p>{T.intro}</p>
    {canPrepare ? <OpeningUpload companyId={companyId} /> : null}
    {canApprove ? <OpeningApprovals companyId={companyId} namespace={namespace} /> : null}
  </section>
}

function TotalsTable({ totals }: { readonly totals: readonly CreditLimitOpeningTotal[] }) {
  if (totals.length === 0) return null
  return <div className={styles.tableWrap}><table aria-label={T.totalsTitle}><caption>{T.totalsTitle}</caption><thead><tr>
    <th scope="col">{T.currencyColumn}</th><th scope="col">{T.linesLabel}</th><th scope="col">{T.totalColumn}</th>
  </tr></thead><tbody>
    {totals.map((item) => <tr key={item.currencyCode}>
      <td>{item.currencyCode}</td><td>{item.lines}</td><td className={styles.mono}>{item.totalLimit}</td>
    </tr>)}
  </tbody></table></div>
}

function IssueTable({ issues, label }: { readonly issues: readonly CreditLimitOpeningIssue[]; readonly label: string }) {
  return <div className={styles.tableWrap}><table aria-label={label}><caption>{label}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.reasonColumn}</th>
  </tr></thead><tbody>
    {issues.map((item) => <tr key={`${item.lineNumber}:${item.field}:${item.code}`}>
      <td>{item.lineNumber}</td><td>{creditLimitOpeningFieldText(item.field)}</td><td>{creditLimitOpeningIssueText(item.code)}</td>
    </tr>)}
  </tbody></table></div>
}

function BatchFacts({ batch }: { readonly batch: CreditLimitOpeningBatchView }) {
  return <>
    <dl className={styles.facts}>
      <div><dt>{T.statusLabel}</dt><dd>{CREDIT_LIMIT_OPENING_STATUS_TEXT[batch.status]}</dd></div>
      <div><dt>{T.fileNameLabel}</dt><dd>{batch.fileName}</dd></div>
      <div><dt>{T.linesLabel}</dt><dd>{batch.lineCount}</dd></div>
      <div><dt>{T.zeroLinesLabel}</dt><dd>{batch.zeroLines}</dd></div>
      <div><dt>{T.warningCountLabel}</dt><dd>{batch.warningCount}</dd></div>
      <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{batch.contentSha256}</dd></div>
      <div><dt>{T.submittedByLabel}</dt><dd className={styles.mono}>{batch.submittedBy}</dd></div>
      <div><dt>{T.submittedAtLabel}</dt><dd>{batch.submittedAtUtc}</dd></div>
      {batch.decidedBy === null ? null : <div><dt>{T.decidedByLabel}</dt><dd className={styles.mono}>{batch.decidedBy}</dd></div>}
      {batch.decidedAtUtc === null ? null : <div><dt>{T.decidedAtLabel}</dt><dd>{batch.decidedAtUtc}</dd></div>}
      {batch.decisionReason === null ? null : <div><dt>{T.reasonLabel}</dt><dd>{batch.decisionReason}</dd></div>}
      {batch.status === 'Approved'
        ? <div><dt>{T.appliedLabel}</dt><dd>{batch.appliedLines} / {batch.lineCount - batch.excludedLines - batch.zeroLines}</dd></div>
        : null}
      {batch.excludedLines > 0 ? <div><dt>{T.excludedLabel}</dt><dd>{batch.excludedLines}</dd></div> : null}
      {batch.applyFailureCode === null ? null
        : <div><dt>{T.applyFailureLabel}</dt><dd>{creditLimitOpeningIssueText(batch.applyFailureCode)}</dd></div>}
    </dl>
    <TotalsTable totals={batch.totals} />
  </>
}

type UploadPhase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'previewing' }
  | { readonly kind: 'previewed'; readonly file: CreditLimitOpeningFile; readonly preview: CreditLimitOpeningPreview }
  | { readonly kind: 'submitting'; readonly file: CreditLimitOpeningFile; readonly preview: CreditLimitOpeningPreview; readonly key: string }
  | { readonly kind: 'unknown'; readonly file: CreditLimitOpeningFile; readonly preview: CreditLimitOpeningPreview; readonly key: string }
  | { readonly kind: 'submitted'; readonly batch: CreditLimitOpeningBatchView; readonly replayed: boolean }

function OpeningUpload({ companyId }: { readonly companyId: string }) {
  const boundary = useAuthBoundary()
  const [chosen, setChosen] = useState<File | null>(null)
  const [phase, setPhase] = useState<UploadPhase>({ kind: 'idle' })
  const [message, setMessage] = useState<string | null>(null)
  const [refusedIssues, setRefusedIssues] = useState<readonly CreditLimitOpeningIssue[]>([])

  function choose(file: File | null) {
    setChosen(file)
    setMessage(null)
    setRefusedIssues([])
    if (phase.kind === 'previewed' || phase.kind === 'submitted') setPhase({ kind: 'idle' })
  }

  async function preview() {
    setMessage(null)
    setRefusedIssues([])
    if (chosen === null) { setMessage(T.fileRequired); return }
    if (chosen.size > CREDIT_LIMIT_OPENING_MAXIMUM_FILE_BYTES) { setMessage(T.fileTooLarge); return }
    setPhase({ kind: 'previewing' })
    const snapshot = boundary.capture()
    let contentBase64: string
    try {
      contentBase64 = await readCreditLimitFileAsBase64(chosen)
    } catch {
      setPhase({ kind: 'idle' })
      setMessage(T.fileUnreadable)
      return
    }
    const file: CreditLimitOpeningFile = { fileName: chosen.name, contentBase64 }
    const outcome = await previewCreditLimitOpeningBatch(companyId, file)
    if (outcome.type === 'previewed') { setPhase({ kind: 'previewed', file, preview: outcome.preview }); return }
    setPhase({ kind: 'idle' })
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(creditLimitOpeningProblemText(outcome.status, outcome.code))
      return
    }
    setMessage(T.unknownOutcome)
  }

  async function submit(file: CreditLimitOpeningFile, previewed: CreditLimitOpeningPreview, key: string) {
    setMessage(null)
    setRefusedIssues([])
    setPhase({ kind: 'submitting', file, preview: previewed, key })
    const snapshot = boundary.capture()
    const outcome = await submitCreditLimitOpeningBatch(companyId, file, previewed.contentSha256, key)
    if (outcome.type === 'applied') { setPhase({ kind: 'submitted', batch: outcome.response, replayed: outcome.replayed }); return }
    // The same key is kept for the retry of an unknown outcome: the server answers it once.
    if (outcome.type === 'unknown') { setPhase({ kind: 'unknown', file, preview: previewed, key }); setMessage(T.unknownOutcome); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setPhase({ kind: 'previewed', file, preview: previewed })
    setRefusedIssues(outcome.issues)
    setMessage(creditLimitOpeningProblemText(outcome.status, outcome.code))
  }

  const busy = phase.kind === 'previewing' || phase.kind === 'submitting'
  const shown = phase.kind === 'previewed' || phase.kind === 'submitting' || phase.kind === 'unknown' ? phase : null
  const issues = refusedIssues.length > 0 ? refusedIssues : shown?.preview.issues ?? []

  return <div className={styles.form} data-part="upload">
    <h3>{T.uploadTitle}</h3>
    <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void preview() }}>
      <label>{T.fileLabel}
        <input type="file" accept=".csv,text/csv" disabled={busy || phase.kind === 'unknown'}
          onChange={(event) => choose(event.target.files?.[0] ?? null)} />
      </label>
      <div className={styles.actions}>
        <Button type="submit" variant="primary" disabled={busy || phase.kind === 'unknown'}>
          {phase.kind === 'previewing' ? T.previewing : T.previewAction}
        </Button>
      </div>
    </form>
    {message === null ? null : <p className={styles.error} role="alert">{message}</p>}
    {phase.kind === 'submitted'
      ? <div className={styles.successCard} role="status">
        <h4>{T.submittedTitle}</h4>
        {phase.replayed ? <p>{T.submittedReplay}</p> : null}
        <BatchFacts batch={phase.batch} />
      </div>
      : null}
    {shown === null ? null : <div aria-label={T.previewTitle}>
      <h4>{T.previewTitle}</h4>
      <dl className={styles.facts}>
        <div><dt>{T.fileNameLabel}</dt><dd>{shown.preview.fileName}</dd></div>
        <div><dt>{T.linesLabel}</dt><dd>{shown.preview.lineCount}</dd></div>
        <div><dt>{T.zeroLinesLabel}</dt><dd>{shown.preview.zeroLines}</dd></div>
        <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{shown.preview.contentSha256}</dd></div>
      </dl>
      <TotalsTable totals={shown.preview.totals} />
      {issues.length === 0 ? <p role="status">{T.noIssues}</p> : <IssueTable issues={issues} label={T.issuesTitle} />}
      {shown.preview.warnings.length === 0 ? null : <IssueTable issues={shown.preview.warnings} label={T.warningsTitle} />}
      <div className={styles.actions}>
        {shown.kind === 'unknown'
          ? <Button type="button" variant="primary" onClick={() => void submit(shown.file, shown.preview, shown.key)}>{T.resendAction}</Button>
          : <Button type="button" variant="primary" disabled={shown.kind === 'submitting' || issues.length > 0 || shown.preview.lineCount === 0}
            onClick={() => void submit(shown.file, shown.preview, globalThis.crypto.randomUUID())}>
            {shown.kind === 'submitting' ? T.submitting : T.submitAction}
          </Button>}
      </div>
    </div>}
  </div>
}

function OpeningApprovals({ companyId, namespace }: { readonly companyId: string; readonly namespace: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<string | null>(null)
  const queue = useQuery({
    queryKey: ['credit-limit-opening-queue', namespace, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCreditLimitOpeningQueue(companyId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (queue.isPending ? { kind: 'initial-loading' } : classifyOutcome(queue.data ?? { type: 'malformed' })) as RemoteViewState<CreditLimitOpeningQueue>
  return <div className={styles.form} data-part="approvals">
    <h3>{T.queueTitle}</h3>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject={T.subjectQueue} onRetry={() => void queue.refetch()} />
      : state.data.items.length === 0
        ? <p role="status">{T.queueEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.queueTitle}><caption>{T.queueTitle}</caption><thead><tr>
          <th scope="col">{T.fileNameLabel}</th><th scope="col">{T.statusLabel}</th><th scope="col">{T.linesLabel}</th>
          <th scope="col">{T.warningCountLabel}</th><th scope="col">{T.submittedAtLabel}</th><th scope="col">{T.actionColumn}</th>
        </tr></thead><tbody>
          {state.data.items.map((item) => <tr key={item.batchId}>
            <td>{item.fileName}</td>
            <td>{isCreditLimitOpeningIncomplete(item) ? T.incompleteTitle : CREDIT_LIMIT_OPENING_STATUS_TEXT[item.status]}</td>
            <td>{item.lineCount}</td><td>{item.warningCount}</td><td>{item.submittedAtUtc}</td>
            <td><Button type="button" size="sm" aria-pressed={selected === item.batchId} onClick={() => setSelected(item.batchId)}>
              {T.reviewAction}
            </Button></td>
          </tr>)}
        </tbody></table></div>}
    {selected === null ? null
      : <OpeningReview key={selected} companyId={companyId} namespace={namespace} batchId={selected}
        onDecided={() => void queue.refetch()} />}
  </div>
}

type Command =
  | { readonly kind: 'decide'; readonly decision: CreditLimitOpeningDecision }
  | { readonly kind: 'exclude'; readonly exclusion: CreditLimitOpeningExclusion }

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly command: Command; readonly key: string }
  | { readonly kind: 'unknown'; readonly command: Command; readonly key: string }
  | { readonly kind: 'refused'; readonly message: string; readonly issues: readonly CreditLimitOpeningIssue[] }
  | { readonly kind: 'decided'; readonly result: CreditLimitOpeningDecisionResult; readonly replayed: boolean }

function OpeningReview({ companyId, namespace, batchId, onDecided }: {
  readonly companyId: string; readonly namespace: string; readonly batchId: string; readonly onDecided: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const review = useQuery({
    queryKey: ['credit-limit-opening-review', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCreditLimitOpeningBatch(companyId, batchId, true, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (review.isPending ? { kind: 'initial-loading' } : classifyOutcome(review.data ?? { type: 'malformed' })) as RemoteViewState<CreditLimitOpeningBatchView>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectBatch} onRetry={() => void review.refetch()} />
  const batch = state.data
  const shownBatch = attempt.kind === 'decided' ? attempt.result.batch : batch
  const incomplete = isCreditLimitOpeningIncomplete(batch)

  async function send(command: Command, key: string) {
    setAttempt({ kind: 'sending', command, key })
    const snapshot = boundary.capture()
    const outcome = command.kind === 'decide'
      ? await decideCreditLimitOpeningBatch(companyId, batchId, command.decision, key)
      : await excludeCreditLimitOpeningLines(companyId, batchId, command.exclusion, key)
    if (outcome.type === 'applied') {
      setAttempt({ kind: 'decided', result: outcome.response, replayed: outcome.replayed })
      onDecided()
      return
    }
    if (outcome.type === 'unknown') { setAttempt({ kind: 'unknown', command, key }); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setAttempt({ kind: 'refused', message: creditLimitOpeningProblemText(outcome.status, outcome.code), issues: outcome.issues })
    // The batch may have changed (an approval that stopped while applying): read it again and refresh the queue.
    void review.refetch()
    onDecided()
  }

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    if (!approve && trimmed === '') { setHint(T.rejectNeedsReason); return }
    setHint(null)
    void send({ kind: 'decide', decision: { approve, expectedVersion: batch.version, contentSha256: batch.contentSha256,
      reason: approve ? null : trimmed } }, globalThis.crypto.randomUUID())
  }

  function exclude(lineNumbers: readonly number[], excludeReason: string, version: number) {
    void send({ kind: 'exclude', exclusion: { expectedVersion: version, contentSha256: batch.contentSha256, lineNumbers,
      reason: excludeReason } }, globalThis.crypto.randomUUID())
  }

  const busy = attempt.kind === 'sending' || attempt.kind === 'unknown' || attempt.kind === 'decided'
  return <div aria-label={T.subjectBatch} data-part="review">
    <BatchFacts batch={shownBatch} />
    {attempt.kind === 'decided'
      ? <p className={styles.successCard} role="status">
        {attempt.result.batch.status === 'Approved'
          ? T.approvedResult(attempt.result.appliedLines, attempt.result.totalLines) : T.rejectedResult}
        {attempt.replayed ? ` ${T.decisionReplay}` : ''}
      </p>
      : incomplete
        ? <div className={styles.warningCard}>
          <h4>{T.incompleteTitle}</h4>
          <p>{T.incompleteDetail(batch.appliedLines, batch.lineCount - batch.excludedLines - batch.zeroLines)}</p>
          <div className={styles.actions}>
            <Button type="button" variant="primary" disabled={busy} onClick={() => decide(true)}>
              {attempt.kind === 'sending' ? T.deciding : T.continueAction}
            </Button>
          </div>
          <PendingLines companyId={companyId} namespace={namespace} batch={batch} busy={busy} onExclude={exclude} />
        </div>
        : batch.status === 'Submitted' ? <>
          <label>{T.rejectReasonLabel}
            <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
          </label>
          {hint === null ? null : <p className={styles.error} role="alert">{hint}</p>}
          <div className={styles.actions}>
            <Button type="button" variant="primary" disabled={busy} onClick={() => decide(true)}>{T.approveAction}</Button>
            <Button type="button" variant="danger" disabled={busy} onClick={() => decide(false)}>{T.rejectAction}</Button>
          </div>
        </> : null}
    {attempt.kind === 'sending' ? <p role="status">{T.deciding}</p> : null}
    {attempt.kind === 'unknown'
      ? <div className={styles.warningCard} role="alert"><p>{T.unknownOutcome}</p>
        <Button type="button" variant="primary" onClick={() => void send(attempt.command, attempt.key)}>{T.resendAction}</Button></div>
      : null}
    {attempt.kind === 'refused' ? <>
      <p className={styles.error} role="alert">{attempt.message}</p>
      {attempt.issues.length === 0 ? null : <IssueTable issues={attempt.issues} label={T.refusedLinesTitle} />}
    </> : null}
    <LinesPanel companyId={companyId} namespace={namespace} batch={shownBatch} />
  </div>
}

/** YOL-D55: the pending lines of an incomplete approval; only blocked lines can be selected and excluded with a reason. */
function PendingLines({ companyId, namespace, batch, busy, onExclude }: {
  readonly companyId: string; readonly namespace: string; readonly batch: CreditLimitOpeningBatchView; readonly busy: boolean
  readonly onExclude: (lineNumbers: readonly number[], reason: string, version: number) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<readonly number[]>([])
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const pending = useQuery({
    queryKey: ['credit-limit-opening-pending', namespace, batch.batchId, batch.version, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCreditLimitOpeningPendingLines(companyId, batch.batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (pending.isPending ? { kind: 'initial-loading' } : classifyOutcome(pending.data ?? { type: 'malformed' })) as RemoteViewState<CreditLimitOpeningPendingLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectPending} onRetry={() => void pending.refetch()} />
  const lines = state.data

  function toggle(line: number) {
    setSelected((current) => current.includes(line) ? current.filter((item) => item !== line) : [...current, line].sort((a, b) => a - b))
  }

  function submit() {
    const trimmed = reason.trim()
    const chosen = selected.filter((number) => lines.items.some((line) => line.lineNumber === number && line.blocks.length > 0))
    if (chosen.length === 0 || trimmed === '') { setHint(true); return }
    setHint(false)
    onExclude(chosen, trimmed, lines.version)
  }

  return <div aria-label={T.pendingTitle}>
    <h4>{T.pendingTitle}</h4>
    <p>{T.pendingIntro}</p>
    <div className={styles.tableWrap}><table aria-label={T.pendingTitle}><caption>{T.pendingTitle}</caption><thead><tr>
      <th scope="col">{T.selectColumn}</th><th scope="col">{T.lineColumn}</th><th scope="col">{T.partyColumn}</th>
      <th scope="col">{T.legalNameColumn}</th><th scope="col">{T.limitColumn}</th><th scope="col">{T.blockColumn}</th>
    </tr></thead><tbody>
      {lines.items.map((line) => <tr key={line.lineNumber}>
        <td><input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={selected.includes(line.lineNumber)}
          disabled={busy || line.blocks.length === 0} onChange={() => toggle(line.lineNumber)} /></td>
        <td>{line.lineNumber}</td><td className={styles.mono}>{line.partyCode}</td><td>{line.legalName}</td>
        <td className={styles.mono}>{`${line.limitAmount} ${line.currencyCode}`}</td>
        <td>{line.blocks.length === 0 ? T.noBlock : <ul>{line.blocks.map((block) => <li key={`${block.field}:${block.code}`}>
          {`${creditLimitOpeningFieldText(block.field)}: ${creditLimitOpeningIssueText(block.code)}`}
        </li>)}</ul>}</td>
      </tr>)}
    </tbody></table></div>
    <label>{T.excludeReasonLabel}
      <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
    </label>
    {hint ? <p className={styles.error} role="alert">{T.excludeNeedsSelection}</p> : null}
    <div className={styles.actions}>
      <Button type="button" variant="danger" disabled={busy} onClick={submit}>{T.excludeAction}</Button>
    </div>
  </div>
}

/** The batch's lines a page at a time (the approver's review route); a page is never recomputed from another. */
function LinesPanel({ companyId, namespace, batch }: {
  readonly companyId: string; readonly namespace: string; readonly batch: CreditLimitOpeningBatchView
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const page = useQuery({
    queryKey: ['credit-limit-opening-lines', namespace, batch.batchId, batch.version, batch.appliedLines, offset, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCreditLimitOpeningLines(companyId, batch.batchId, true, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (page.isPending ? { kind: 'initial-loading' } : classifyOutcome(page.data ?? { type: 'malformed' })) as RemoteViewState<CreditLimitOpeningLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectLines} onRetry={() => void page.refetch()} />
  const lines = state.data
  const last = Math.min(lines.offset + lines.items.length, lines.total)
  return <div aria-label={T.linesTitle}>
    <h4>{T.linesTitle}</h4>
    <div className={styles.tableWrap}><table aria-label={T.linesTitle}><caption>{T.linesTitle}</caption><thead><tr>
      <th scope="col">{T.lineColumn}</th><th scope="col">{T.writtenCodeColumn}</th><th scope="col">{T.partyColumn}</th>
      <th scope="col">{T.legalNameColumn}</th><th scope="col">{T.termsColumn}</th><th scope="col">{T.limitColumn}</th>
      <th scope="col">{T.previousColumn}</th><th scope="col">{T.determinedByColumn}</th><th scope="col">{T.stateColumn}</th>
      <th scope="col">{T.warningColumn}</th>
    </tr></thead><tbody>
      {lines.items.map((line) => <tr key={line.lineNumber}>
        <td>{line.lineNumber}</td><td className={styles.mono}>{line.partyCodeAsWritten}</td>
        <td className={styles.mono}>{line.partyCode}</td><td>{line.legalName}</td><td>{line.workingTerms}</td>
        <td className={styles.mono}>{`${line.limitAmount} ${line.currencyCode}`}</td>
        <td className={styles.mono}>{line.previousLimitAmount === null ? T.none : `${line.previousLimitAmount} ${line.previousCurrencyCode ?? ''}`}</td>
        <td>{line.determinedBy ?? T.none}</td><td>{CREDIT_LIMIT_OPENING_LINE_STATE_TEXT[line.state]}</td>
        <td>{line.warnings.length === 0 ? T.none : line.warnings.map(creditLimitOpeningIssueText).join(' ')}</td>
      </tr>)}
    </tbody></table></div>
    <div className={styles.pager}>
      <Button type="button" size="sm" disabled={lines.offset === 0}
        onClick={() => setOffset(Math.max(0, lines.offset - CREDIT_LIMIT_OPENING_LINES_PER_PAGE))}>{T.previousPage}</Button>
      <span>{T.pageSummary(lines.items.length === 0 ? 0 : lines.offset + 1, last, lines.total)}</span>
      <Button type="button" size="sm" disabled={last >= lines.total}
        onClick={() => setOffset(lines.offset + CREDIT_LIMIT_OPENING_LINES_PER_PAGE)}>{T.nextPage}</Button>
    </div>
  </div>
}
