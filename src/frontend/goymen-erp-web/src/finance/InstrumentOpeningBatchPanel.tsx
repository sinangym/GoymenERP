import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import {
  isInstrumentOpeningIncomplete,
  type InstrumentOpeningBatchView,
  type InstrumentOpeningDecisionResult,
  type InstrumentOpeningIssue,
  type InstrumentOpeningLines,
  type InstrumentOpeningPendingLines,
  type InstrumentOpeningPreview,
  type InstrumentOpeningQueue,
  type InstrumentOpeningTotal,
} from './InstrumentOpeningBatchContract'
import {
  claimInstrumentOpeningKey,
  decideInstrumentOpeningBatch,
  excludeInstrumentOpeningLines,
  reverseInstrumentOpeningLines,
  fetchInstrumentOpeningBatch,
  fetchInstrumentOpeningLines,
  fetchInstrumentOpeningPendingLines,
  fetchInstrumentOpeningQueue,
  INSTRUMENT_OPENING_LINES_PER_PAGE,
  INSTRUMENT_OPENING_MAXIMUM_FILE_BYTES,
  instrumentOpeningKeyStoreKey,
  instrumentOpeningSubmitFingerprint,
  previewInstrumentOpeningBatch,
  readInstrumentFileAsBase64,
  releaseInstrumentOpeningKey,
  submitInstrumentOpeningBatch,
  type InstrumentOpeningDecision,
  type InstrumentOpeningExclusion,
  type InstrumentOpeningReversal,
  type InstrumentOpeningFile,
  type InstrumentOpeningKeyBinding,
  type InstrumentOpeningUnknownReason,
} from './InstrumentOpeningBatchHttp'
import {
  INSTRUMENT_OPENING_DIRECTION_TEXT,
  INSTRUMENT_OPENING_INSTRUMENT_STATUS_TEXT,
  INSTRUMENT_OPENING_KIND_TEXT,
  INSTRUMENT_OPENING_LINE_STATE_TEXT,
  INSTRUMENT_OPENING_STATUS_TEXT,
  INSTRUMENT_OPENING_TEXT as T,
  instrumentOpeningFieldText,
  instrumentOpeningIssueText,
  instrumentOpeningProblemText,
} from './InstrumentOpeningBatchText'
import { OpeningLateLedgerPanel } from './OpeningLateLedgerPanel'
import { OpeningLateTransferNotice } from './OpeningLateTransferNotice'
import styles from '../cari/CariOpeningBatch.module.css'
import { openingLineExclusionText } from './openingLineExclusion'

/** In-page anchor of the cheque / note opening file section. */
export const INSTRUMENT_OPENING_PANEL_ID = 'instrument-opening-file'

/**
 * P2-f2 (YOL-D51, YOL-D53, YOL-D55, YOL-D103, YOL-D105, FNS-D23): the cheque / note opening file (template v2, `Cek_Senet`)
 * on the opening balances screen. A holder of `finance.opening-balances.propose` previews and submits the file; a holder of
 * `finance.opening-balances.approve` (never the preparer; the server refuses it) reviews the queue, approves or rejects the
 * whole file at the version and hash shown, excludes blocked lines of an incomplete approval with a reason, and reverses
 * recorded instruments entered by mistake (never deleted). Every figure is the server's; nothing is recomputed.
 */
export function InstrumentOpeningBatchPanel({ companyId, namespace, canPrepare, canApprove, sessionBinding, actorId }: {
  readonly companyId: string; readonly namespace: string; readonly canPrepare: boolean; readonly canApprove: boolean
  readonly sessionBinding: string | null; readonly actorId: string
}) {
  if (!canPrepare && !canApprove) return null
  const binding: InstrumentOpeningKeyBinding = { sessionBinding, actorId, companyId }
  return <section id={INSTRUMENT_OPENING_PANEL_ID} aria-label={T.title} className={styles.page} data-panel="instrument-opening">
    <h2>{T.title}</h2>
    <p>{T.intro}</p>
    <OpeningLateTransferNotice companyId={companyId} namespace={namespace} forDecision={!canPrepare} />
    {canPrepare ? <OpeningUpload binding={binding} namespace={namespace} /> : null}
    {canApprove ? <OpeningApprovals binding={binding} namespace={namespace} canPrepare={canPrepare} /> : null}
  </section>
}

function unknownText(reason: InstrumentOpeningUnknownReason): string {
  return reason === 'offline' ? T.offlineOutcome : T.unknownOutcome
}

function TotalsTable({ totals }: { readonly totals: readonly InstrumentOpeningTotal[] }) {
  if (totals.length === 0) return null
  return <div className={styles.tableWrap}><table aria-label={T.totalsTitle}><caption>{T.totalsTitle}</caption><thead><tr>
    <th scope="col">{T.directionColumn}</th><th scope="col">{T.instrumentStatusColumn}</th>
    <th scope="col">{T.currencyColumn}</th><th scope="col">{T.linesLabel}</th><th scope="col">{T.totalColumn}</th>
  </tr></thead><tbody>
    {totals.map((item) => <tr key={`${item.direction}|${item.status}|${item.currencyCode}`}>
      <td>{INSTRUMENT_OPENING_DIRECTION_TEXT[item.direction]}</td><td>{INSTRUMENT_OPENING_INSTRUMENT_STATUS_TEXT[item.status]}</td>
      <td>{item.currencyCode}</td><td>{item.lines}</td>
      <td className={styles.mono}>{item.totalAmount}</td>
    </tr>)}
  </tbody></table></div>
}

function IssueTable({ issues, label }: { readonly issues: readonly InstrumentOpeningIssue[]; readonly label: string }) {
  return <div className={styles.tableWrap}><table aria-label={label}><caption>{label}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.reasonColumn}</th>
  </tr></thead><tbody>
    {issues.map((item, index) => <tr key={`${item.lineNumber}:${item.field}:${item.code}:${index}`}>
      <td>{item.lineNumber}</td><td>{instrumentOpeningFieldText(item.field)}</td><td>{instrumentOpeningIssueText(item.code)}</td>
    </tr>)}
  </tbody></table></div>
}

function BatchFacts({ batch }: { readonly batch: InstrumentOpeningBatchView }) {
  return <>
    <dl className={styles.facts}>
      <div><dt>{T.statusLabel}</dt><dd>{INSTRUMENT_OPENING_STATUS_TEXT[batch.status]}</dd></div>
      <div><dt>{T.fileNameLabel}</dt><dd>{batch.fileName}</dd></div>
      <div><dt>{T.linesLabel}</dt><dd>{batch.lineCount}</dd></div>
      <div><dt>{T.warningCountLabel}</dt><dd>{batch.warningCount}</dd></div>
      <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{batch.contentSha256}</dd></div>
      <div><dt>{T.submittedByLabel}</dt><dd className={styles.mono}>{batch.submittedBy}</dd></div>
      <div><dt>{T.submittedAtLabel}</dt><dd>{batch.submittedAtUtc}</dd></div>
      {batch.decidedBy === null ? null : <div><dt>{T.decidedByLabel}</dt><dd className={styles.mono}>{batch.decidedBy}</dd></div>}
      {batch.decidedAtUtc === null ? null : <div><dt>{T.decidedAtLabel}</dt><dd>{batch.decidedAtUtc}</dd></div>}
      {batch.decisionReason === null ? null : <div><dt>{T.reasonLabel}</dt><dd>{batch.decisionReason}</dd></div>}
      {batch.status === 'Approved' ? <div><dt>{T.appliedLabel}</dt><dd>{batch.appliedLines}</dd></div> : null}
      {batch.excludedLines > 0 ? <div><dt>{T.excludedLabel}</dt><dd>{batch.excludedLines}</dd></div> : null}
      {batch.reversedLines > 0 ? <div><dt>{T.reversedLabel}</dt><dd>{batch.reversedLines}</dd></div> : null}
      {batch.applyFailureCode === null ? null
        : <div><dt>{T.applyFailureLabel}</dt><dd>{instrumentOpeningIssueText(batch.applyFailureCode)}</dd></div>}
    </dl>
    <TotalsTable totals={batch.totals} />
  </>
}

type UploadPhase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'previewing' }
  | { readonly kind: 'previewed'; readonly file: InstrumentOpeningFile; readonly preview: InstrumentOpeningPreview }
  | { readonly kind: 'submitting'; readonly file: InstrumentOpeningFile; readonly preview: InstrumentOpeningPreview; readonly key: string }
  | { readonly kind: 'unknown'; readonly file: InstrumentOpeningFile; readonly preview: InstrumentOpeningPreview; readonly key: string }
  | { readonly kind: 'submitted'; readonly batch: InstrumentOpeningBatchView; readonly replayed: boolean }

function OpeningUpload({ binding, namespace }: { readonly binding: InstrumentOpeningKeyBinding; readonly namespace: string }) {
  const boundary = useAuthBoundary()
  const companyId = binding.companyId
  const storeKey = instrumentOpeningKeyStoreKey(binding, 'submit')
  const [chosen, setChosen] = useState<File | null>(null)
  const [phase, setPhase] = useState<UploadPhase>({ kind: 'idle' })
  const [message, setMessage] = useState<string | null>(null)
  const [refusedIssues, setRefusedIssues] = useState<readonly InstrumentOpeningIssue[]>([])

  function reset() {
    setMessage(null)
    setRefusedIssues([])
    if (phase.kind === 'previewed' || phase.kind === 'submitted') setPhase({ kind: 'idle' })
  }

  function choose(file: File | null) {
    setChosen(file)
    reset()
  }

  async function preview() {
    setMessage(null)
    setRefusedIssues([])
    if (chosen === null) { setMessage(T.fileRequired); return }
    if (chosen.size > INSTRUMENT_OPENING_MAXIMUM_FILE_BYTES) { setMessage(T.fileTooLarge); return }
    setPhase({ kind: 'previewing' })
    const snapshot = boundary.capture()
    let contentBase64: string
    try {
      contentBase64 = await readInstrumentFileAsBase64(chosen)
    } catch {
      setPhase({ kind: 'idle' })
      setMessage(T.fileUnreadable)
      return
    }
    const file: InstrumentOpeningFile = { fileName: chosen.name, contentBase64 }
    const outcome = await previewInstrumentOpeningBatch(companyId, file)
    if (outcome.type === 'previewed') { setPhase({ kind: 'previewed', file, preview: outcome.preview }); return }
    setPhase({ kind: 'idle' })
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(instrumentOpeningProblemText(outcome.status, outcome.code))
      return
    }
    setMessage(outcome.reason === 'offline' ? T.offlineOutcome : T.previewUnknown)
  }

  async function submit(file: InstrumentOpeningFile, previewed: InstrumentOpeningPreview, key: string) {
    setMessage(null)
    setRefusedIssues([])
    setPhase({ kind: 'submitting', file, preview: previewed, key })
    const snapshot = boundary.capture()
    const outcome = await submitInstrumentOpeningBatch(companyId, file, previewed.contentSha256, key)
    // The same key is kept for the retry of an unknown outcome: the server answers it once.
    if (outcome.type === 'unknown') {
      setPhase({ kind: 'unknown', file, preview: previewed, key })
      setMessage(unknownText(outcome.reason))
      return
    }
    releaseInstrumentOpeningKey(storeKey, key)
    if (outcome.type === 'applied') { setPhase({ kind: 'submitted', batch: outcome.response, replayed: outcome.replayed }); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setPhase({ kind: 'previewed', file, preview: previewed })
    setRefusedIssues(outcome.issues)
    setMessage(instrumentOpeningProblemText(outcome.status, outcome.code))
  }

  const busy = phase.kind === 'previewing' || phase.kind === 'submitting'
  const locked = busy || phase.kind === 'unknown'
  const shown = phase.kind === 'previewed' || phase.kind === 'submitting' || phase.kind === 'unknown' ? phase : null
  const issues = refusedIssues.length > 0 ? refusedIssues : shown?.preview.issues ?? []

  return <div className={styles.form} data-part="upload">
    <h3>{T.uploadTitle}</h3>
    <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void preview() }}>
      <label>{T.fileLabel}
        <input type="file" accept=".csv,text/csv" disabled={locked} onChange={(event) => choose(event.target.files?.[0] ?? null)} />
      </label>
      <div className={styles.actions}>
        <Button type="submit" variant="primary" disabled={locked}>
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
        <OpeningLateLedgerPanel binding={binding} namespace={namespace} batchKind="instruments" batchId={phase.batch.batchId}
          canPropose canDecide={false} />
      </div>
      : null}
    {shown === null ? null : <div aria-label={T.previewTitle}>
      <h4>{T.previewTitle}</h4>
      <dl className={styles.facts}>
        <div><dt>{T.fileNameLabel}</dt><dd>{shown.preview.fileName}</dd></div>
        <div><dt>{T.linesLabel}</dt><dd>{shown.preview.lineCount}</dd></div>
        <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{shown.preview.contentSha256}</dd></div>
      </dl>
      <TotalsTable totals={shown.preview.totals} />
      {issues.length === 0 ? <p role="status">{T.noIssues}</p> : <IssueTable issues={issues} label={T.issuesTitle} />}
      {shown.preview.warnings.length === 0 ? null : <IssueTable issues={shown.preview.warnings} label={T.warningsTitle} />}
      <div className={styles.actions}>
        {shown.kind === 'unknown'
          ? <Button type="button" variant="primary" onClick={() => void submit(shown.file, shown.preview, shown.key)}>{T.resendAction}</Button>
          : <Button type="button" variant="primary" disabled={shown.kind === 'submitting' || issues.length > 0 || shown.preview.lineCount === 0}
            onClick={() => void submit(shown.file, shown.preview,
              claimInstrumentOpeningKey(storeKey, instrumentOpeningSubmitFingerprint(shown.file, shown.preview.contentSha256)))}>
            {shown.kind === 'submitting' ? T.submitting : T.submitAction}
          </Button>}
      </div>
    </div>}
  </div>
}

function OpeningApprovals({ binding, namespace, canPrepare }: {
  readonly binding: InstrumentOpeningKeyBinding; readonly namespace: string; readonly canPrepare: boolean
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<string | null>(null)
  const queue = useQuery({
    queryKey: ['instrument-opening-queue', namespace, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchInstrumentOpeningQueue(binding.companyId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (queue.isPending ? { kind: 'initial-loading' } : classifyOutcome(queue.data ?? { type: 'malformed' })) as RemoteViewState<InstrumentOpeningQueue>
  return <div className={styles.form} data-part="approvals">
    <h3>{T.queueTitle}</h3>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject={T.subjectQueue} onRetry={() => void queue.refetch()} />
      : state.data.items.length === 0
        ? <p role="status">{T.queueEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.queueTitle}><caption>{T.queueTitle}</caption><thead><tr>
          <th scope="col">{T.fileNameLabel}</th><th scope="col">{T.statusLabel}</th>
          <th scope="col">{T.linesLabel}</th><th scope="col">{T.warningCountLabel}</th><th scope="col">{T.submittedAtLabel}</th>
          <th scope="col">{T.actionColumn}</th>
        </tr></thead><tbody>
          {state.data.items.map((item) => <tr key={item.batchId}>
            <td>{item.fileName}</td>
            <td>{isInstrumentOpeningIncomplete(item) ? T.incompleteTitle : INSTRUMENT_OPENING_STATUS_TEXT[item.status]}</td>
            <td>{item.lineCount}</td><td>{item.warningCount}</td><td>{item.submittedAtUtc}</td>
            <td><Button type="button" size="sm" aria-pressed={selected === item.batchId} onClick={() => setSelected(item.batchId)}>
              {T.reviewAction}
            </Button></td>
          </tr>)}
        </tbody></table></div>}
    {selected === null ? null
      : <OpeningReview key={selected} binding={binding} namespace={namespace} batchId={selected} canPrepare={canPrepare}
        onDecided={() => void queue.refetch()} />}
  </div>
}

type Command =
  | { readonly kind: 'decide'; readonly decision: InstrumentOpeningDecision }
  | { readonly kind: 'exclude'; readonly exclusion: InstrumentOpeningExclusion }
  | { readonly kind: 'reverse'; readonly reversal: InstrumentOpeningReversal }

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly command: Command; readonly key: string }
  | { readonly kind: 'unknown'; readonly command: Command; readonly key: string; readonly reason: InstrumentOpeningUnknownReason }
  | { readonly kind: 'refused'; readonly message: string; readonly issues: readonly InstrumentOpeningIssue[] }
  | { readonly kind: 'decided'; readonly command: Command; readonly result: InstrumentOpeningDecisionResult; readonly replayed: boolean }

function OpeningReview({ binding, namespace, batchId, canPrepare, onDecided }: {
  readonly binding: InstrumentOpeningKeyBinding; readonly namespace: string; readonly batchId: string
  readonly canPrepare: boolean; readonly onDecided: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = binding.companyId
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const review = useQuery({
    queryKey: ['instrument-opening-review', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchInstrumentOpeningBatch(companyId, batchId, true, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (review.isPending ? { kind: 'initial-loading' } : classifyOutcome(review.data ?? { type: 'malformed' })) as RemoteViewState<InstrumentOpeningBatchView>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectBatch} onRetry={() => void review.refetch()} />
  const batch = state.data
  const shownBatch = attempt.kind === 'decided' ? attempt.result.batch : batch
  const incomplete = isInstrumentOpeningIncomplete(batch)

  function storeKeyOf(command: Command): string | null {
    return instrumentOpeningKeyStoreKey(binding, command.kind, batchId)
  }

  async function send(command: Command, key: string) {
    setAttempt({ kind: 'sending', command, key })
    const snapshot = boundary.capture()
    const outcome = command.kind === 'decide'
      ? await decideInstrumentOpeningBatch(companyId, batchId, command.decision, key)
      : command.kind === 'exclude'
        ? await excludeInstrumentOpeningLines(companyId, batchId, command.exclusion, key)
        : await reverseInstrumentOpeningLines(companyId, batchId, command.reversal, key)
    if (outcome.type === 'unknown') { setAttempt({ kind: 'unknown', command, key, reason: outcome.reason }); return }
    releaseInstrumentOpeningKey(storeKeyOf(command), key)
    if (outcome.type === 'applied') {
      setAttempt({ kind: 'decided', command, result: outcome.response, replayed: outcome.replayed })
      onDecided()
      return
    }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setAttempt({ kind: 'refused', message: instrumentOpeningProblemText(outcome.status, outcome.code), issues: outcome.issues })
    // The batch may have changed (an approval that stopped while applying): read it again and refresh the queue.
    void review.refetch()
    onDecided()
  }

  function start(command: Command) {
    const fingerprint = JSON.stringify(command.kind === 'decide' ? command.decision
      : command.kind === 'exclude' ? command.exclusion : command.reversal)
    void send(command, claimInstrumentOpeningKey(storeKeyOf(command), fingerprint))
  }

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    if (!approve && trimmed === '') { setHint(T.rejectNeedsReason); return }
    setHint(null)
    start({ kind: 'decide', decision: { approve, expectedVersion: batch.version, contentSha256: batch.contentSha256,
      reason: trimmed === '' ? null : trimmed } })
  }

  function exclude(lineNumbers: readonly number[], excludeReason: string, version: number) {
    start({ kind: 'exclude', exclusion: { expectedVersion: version, contentSha256: batch.contentSha256,
      lineNumbers, reason: excludeReason } })
  }

  function reverse(lineNumbers: readonly number[], reverseReason: string, version: number) {
    start({ kind: 'reverse', reversal: { expectedVersion: version, contentSha256: batch.contentSha256, lineNumbers,
      reason: reverseReason } })
  }

  const busy = attempt.kind === 'sending' || attempt.kind === 'unknown' || attempt.kind === 'decided'
  return <div aria-label={T.subjectBatch} data-part="review">
    <BatchFacts batch={shownBatch} />
    {attempt.kind === 'decided'
      ? <p className={styles.successCard} role="status">
        {attempt.command.kind === 'reverse' ? T.reversedResult(attempt.result.batch.reversedLines)
          : attempt.result.batch.status === 'Approved'
            ? T.approvedResult(attempt.result.appliedLines, attempt.result.totalLines)
            : attempt.result.batch.status === 'AwaitingPeriodDecision' ? T.awaitingResult : T.rejectedResult}
        {attempt.replayed ? ` ${T.decisionReplay}` : ''}
      </p>
      : incomplete
        ? <div className={styles.warningCard}>
          <h4>{T.incompleteTitle}</h4>
          <p>{T.incompleteDetail(batch.appliedLines, batch.excludedLines, batch.lineCount)}</p>
          <div className={styles.actions}>
            <Button type="button" variant="primary" disabled={busy} onClick={() => decide(true)}>
              {attempt.kind === 'sending' ? T.deciding : T.continueAction}
            </Button>
          </div>
          <PendingLines binding={binding} namespace={namespace} batch={batch} busy={busy} onExclude={exclude} />
          <OpeningLateLedgerPanel binding={binding} namespace={namespace} batchKind="instruments" batchId={batchId}
            canPropose={canPrepare} canDecide onDecided={() => void review.refetch()} />
        </div>
        : batch.status === 'Submitted' || batch.status === 'AwaitingPeriodDecision' ? <>
          <label>{T.approveReasonLabel}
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
      ? <div className={styles.warningCard} role="alert"><p>{unknownText(attempt.reason)}</p>
        <Button type="button" variant="primary" onClick={() => void send(attempt.command, attempt.key)}>{T.resendAction}</Button></div>
      : null}
    {attempt.kind === 'refused' ? <>
      <p className={styles.error} role="alert">{attempt.message}</p>
      {attempt.issues.length === 0 ? null : <IssueTable issues={attempt.issues} label={T.refusedLinesTitle} />}
    </> : null}
    <LinesPanel binding={binding} namespace={namespace} batch={shownBatch}
      canReverse={shownBatch.status === 'Approved' && attempt.kind !== 'decided'} busy={busy} onReverse={reverse} />
  </div>
}

/** YOL-D55: the pending lines of an incomplete approval; only blocked lines can be selected and excluded with a reason. */
function PendingLines({ binding, namespace, batch, busy, onExclude }: {
  readonly binding: InstrumentOpeningKeyBinding; readonly namespace: string; readonly batch: InstrumentOpeningBatchView
  readonly busy: boolean
  readonly onExclude: (lineNumbers: readonly number[], reason: string, version: number) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<readonly number[]>([])
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const pending = useQuery({
    queryKey: ['instrument-opening-pending', namespace, batch.batchId, batch.version, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchInstrumentOpeningPendingLines(binding.companyId, batch.batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (pending.isPending ? { kind: 'initial-loading' } : classifyOutcome(pending.data ?? { type: 'malformed' })) as RemoteViewState<InstrumentOpeningPendingLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectPending} onRetry={() => void pending.refetch()} />
  const lines = state.data
  if (lines.items.length === 0) return <p role="status">{T.pendingEmpty}</p>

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
      <th scope="col">{T.selectColumn}</th><th scope="col">{T.lineColumn}</th><th scope="col">{T.sourceColumn}</th>
      <th scope="col">{T.directionColumn}</th><th scope="col">{T.instrumentStatusColumn}</th><th scope="col">{T.serialColumn}</th>
      <th scope="col">{T.partyColumn}</th><th scope="col">{T.legalNameColumn}</th><th scope="col">{T.amountColumn}</th>
      <th scope="col">{T.blockColumn}</th>
    </tr></thead><tbody>
      {lines.items.map((line) => <tr key={line.lineNumber}>
        <td><input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={selected.includes(line.lineNumber)}
          disabled={busy || line.blocks.length === 0} onChange={() => toggle(line.lineNumber)} /></td>
        <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
        <td>{INSTRUMENT_OPENING_DIRECTION_TEXT[line.direction]}</td><td>{INSTRUMENT_OPENING_INSTRUMENT_STATUS_TEXT[line.status]}</td>
        <td className={styles.mono}>{line.serialNumber}</td>
        <td className={styles.mono}>{line.partyCode}</td><td>{line.legalName}</td>
        <td className={styles.mono}>{`${line.amount} ${line.currencyCode}`}</td>
        <td>{line.blocks.length === 0 ? T.noBlock : <ul>{line.blocks.map((item) => <li key={`${item.field}:${item.code}`}>
          {`${instrumentOpeningFieldText(item.field)}: ${instrumentOpeningIssueText(item.code)}`}
        </li>)}</ul>}</td>
      </tr>)}
    </tbody></table></div>
    <label>{T.excludeReasonLabel}
      <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
    </label>
    {hint ? <p className={styles.error} role="alert">{T.excludeNeedsSelection}</p> : null}
    <div className={styles.actions}>
      <Button type="button" variant="danger" disabled={busy} onClick={() => submit()}>{T.excludeAction}</Button>
    </div>
  </div>
}

/**
 * The batch's lines a page at a time (the approver's review route); a page is never recomputed from another. On an approved
 * batch the approver may select recorded (Applied) lines and reverse their instruments with a reason; the server refuses an
 * instrument that moved since the opening, the preparer and a closed opening period.
 */
function LinesPanel({ binding, namespace, batch, canReverse, busy, onReverse }: {
  readonly binding: InstrumentOpeningKeyBinding; readonly namespace: string; readonly batch: InstrumentOpeningBatchView
  readonly canReverse: boolean; readonly busy: boolean
  readonly onReverse: (lineNumbers: readonly number[], reason: string, version: number) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const [selected, setSelected] = useState<readonly number[]>([])
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const page = useQuery({
    queryKey: ['instrument-opening-lines', namespace, batch.batchId, batch.version, batch.appliedLines, batch.reversedLines, offset,
      shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchInstrumentOpeningLines(binding.companyId, batch.batchId, true, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (page.isPending ? { kind: 'initial-loading' } : classifyOutcome(page.data ?? { type: 'malformed' })) as RemoteViewState<InstrumentOpeningLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectLines} onRetry={() => void page.refetch()} />
  const lines = state.data
  const last = Math.min(lines.offset + lines.items.length, lines.total)
  const reversible = canReverse && lines.items.some((line) => line.state === 'Applied')

  function toggle(line: number) {
    setSelected((current) => current.includes(line) ? current.filter((item) => item !== line) : [...current, line].sort((a, b) => a - b))
  }

  function submitReversal() {
    const trimmed = reason.trim()
    const chosen = selected.filter((number) => lines.items.some((line) => line.lineNumber === number && line.state === 'Applied'))
    if (chosen.length === 0 || trimmed === '') { setHint(true); return }
    setHint(false)
    onReverse(chosen, trimmed, lines.version)
  }

  return <div aria-label={T.linesTitle}>
    <h4>{T.linesTitle}</h4>
    {lines.items.length === 0 ? <p role="status">{T.linesEmpty}</p>
      : <div className={styles.tableWrap}><table aria-label={T.linesTitle}><caption>{T.linesTitle}</caption><thead><tr>
        {reversible ? <th scope="col">{T.selectColumn}</th> : null}
        <th scope="col">{T.lineColumn}</th><th scope="col">{T.sourceColumn}</th><th scope="col">{T.directionColumn}</th>
        <th scope="col">{T.kindColumn}</th><th scope="col">{T.instrumentStatusColumn}</th><th scope="col">{T.serialColumn}</th>
        <th scope="col">{T.drawerColumn}</th><th scope="col">{T.bankColumn}</th><th scope="col">{T.writtenCodeColumn}</th>
        <th scope="col">{T.partyColumn}</th><th scope="col">{T.legalNameColumn}</th><th scope="col">{T.issuedOnColumn}</th>
        <th scope="col">{T.asOfColumn}</th><th scope="col">{T.dueOnColumn}</th><th scope="col">{T.amountColumn}</th>
        <th scope="col">{T.exchangeRateColumn}</th><th scope="col">{T.functionalColumn}</th><th scope="col">{T.mikroFunctionalColumn}</th>
        <th scope="col">{T.bankAccountColumn}</th><th scope="col">{T.endorseeColumn}</th><th scope="col">{T.stateColumn}</th>
        <th scope="col">{T.warningColumn}</th>
      </tr></thead><tbody>
        {lines.items.map((line) => <tr key={line.lineNumber}>
          {reversible ? <td>{line.state === 'Applied'
            ? <input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={selected.includes(line.lineNumber)}
              disabled={busy} onChange={() => toggle(line.lineNumber)} />
            : null}</td> : null}
          <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
          <td>{INSTRUMENT_OPENING_DIRECTION_TEXT[line.direction]}</td><td>{INSTRUMENT_OPENING_KIND_TEXT[line.instrumentKind]}</td>
          <td>{INSTRUMENT_OPENING_INSTRUMENT_STATUS_TEXT[line.status]}</td><td className={styles.mono}>{line.serialNumber}</td>
          <td>{line.drawer ?? T.none}</td>
          <td>{line.bankName === null ? T.none : line.branchName === null ? line.bankName : `${line.bankName} / ${line.branchName}`}</td>
          <td className={styles.mono}>{line.partyCodeAsWritten}</td><td className={styles.mono}>{line.partyCode}</td>
          <td>{line.legalName}</td><td>{line.issuedOrReceivedOn}</td><td>{line.asOfDate}</td><td>{line.dueOn}</td>
          <td className={styles.mono}>{`${line.amount} ${line.currencyCode}`}</td>
          <td className={styles.mono}>{line.exchangeRate ?? T.none}</td>
          <td className={styles.mono}>{line.functionalAmount === null ? T.none : `${line.functionalAmount} TRY`}</td>
          <td className={styles.mono}>{line.mikroFunctionalAmount === null ? T.none : `${line.mikroFunctionalAmount} TRY`}</td>
          <td>{line.bankAccountName ?? T.none}</td>
          <td>{line.endorseePartyCode === null ? T.none
            : line.endorseeLegalName === null ? line.endorseePartyCode : `${line.endorseePartyCode} ${line.endorseeLegalName}`}</td>
          <td>{line.exclusion === null ? INSTRUMENT_OPENING_LINE_STATE_TEXT[line.state] : openingLineExclusionText(line.exclusion)}</td>
          <td>{line.warnings.length === 0 ? T.none : line.warnings.map(instrumentOpeningIssueText).join(' ')}</td>
        </tr>)}
      </tbody></table></div>}
    <div className={styles.pager}>
      <Button type="button" size="sm" disabled={lines.offset === 0}
        onClick={() => setOffset(Math.max(0, lines.offset - INSTRUMENT_OPENING_LINES_PER_PAGE))}>{T.previousPage}</Button>
      <span>{T.pageSummary(lines.items.length === 0 ? 0 : lines.offset + 1, last, lines.total)}</span>
      <Button type="button" size="sm" disabled={last >= lines.total}
        onClick={() => setOffset(lines.offset + INSTRUMENT_OPENING_LINES_PER_PAGE)}>{T.nextPage}</Button>
    </div>
    {reversible ? <div aria-label={T.reverseTitle} data-part="reverse">
      <h4>{T.reverseTitle}</h4>
      <p>{T.reverseIntro}</p>
      <label>{T.reverseReasonLabel}
        <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
      </label>
      {hint ? <p className={styles.error} role="alert">{T.reverseNeedsSelection}</p> : null}
      <div className={styles.actions}>
        <Button type="button" variant="danger" disabled={busy} onClick={submitReversal}>{T.reverseAction}</Button>
      </div>
    </div> : null}
  </div>
}
