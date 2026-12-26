import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import {
  isOpenItemOpeningIncomplete,
  OPEN_ITEM_OPENING_TEMPLATE_KINDS,
  type OpenItemOpeningBatchView,
  type OpenItemOpeningDecisionResult,
  type OpenItemOpeningIssue,
  type OpenItemOpeningLines,
  type OpenItemOpeningPendingLines,
  type OpenItemOpeningPreview,
  type OpenItemOpeningQueue,
  type OpenItemOpeningTemplateKind,
  type OpenItemOpeningTotal,
} from './OpenItemOpeningBatchContract'
import {
  claimOpenItemOpeningKey,
  decideOpenItemOpeningBatch,
  excludeOpenItemOpeningLines,
  fetchOpenItemOpeningBatch,
  fetchOpenItemOpeningLines,
  fetchOpenItemOpeningPendingLines,
  fetchOpenItemOpeningQueue,
  OPEN_ITEM_OPENING_LINES_PER_PAGE,
  OPEN_ITEM_OPENING_MAXIMUM_FILE_BYTES,
  openItemOpeningKeyStoreKey,
  openItemOpeningSubmitFingerprint,
  previewOpenItemOpeningBatch,
  readOpenItemFileAsBase64,
  releaseOpenItemOpeningKey,
  submitOpenItemOpeningBatch,
  type OpenItemOpeningDecision,
  type OpenItemOpeningExclusion,
  type OpenItemOpeningFile,
  type OpenItemOpeningKeyBinding,
  type OpenItemOpeningUnknownReason,
} from './OpenItemOpeningBatchHttp'
import {
  OPEN_ITEM_OPENING_ITEM_KIND_TEXT,
  OPEN_ITEM_OPENING_LINE_STATE_TEXT,
  OPEN_ITEM_OPENING_STATUS_TEXT,
  OPEN_ITEM_OPENING_TEMPLATE_TEXT,
  OPEN_ITEM_OPENING_TEXT as T,
  openItemOpeningFieldText,
  openItemOpeningIssueSentence,
  openItemOpeningIssueText,
  openItemOpeningProblemText,
} from './OpenItemOpeningBatchText'
import { OpeningLateLedgerPanel } from './OpeningLateLedgerPanel'
import { OpeningLateTransferNotice } from './OpeningLateTransferNotice'
import { OpenItemOpeningCompletionAcknowledgement, OpenItemOpeningCompletionFacts } from './OpenItemOpeningCompletionFacts'
import styles from '../cari/CariOpeningBatch.module.css'
import { openingLineExclusionText } from './openingLineExclusion'

/** In-page anchor: the cash/bank opening form links here for party openings. */
export const OPEN_ITEM_OPENING_PANEL_ID = 'open-item-opening-file'

/**
 * P2-e (YOL-D51, YOL-D52, YOL-D55, YOL-D81, FNS-D23): the open receivables (120) and payables (320) opening file on the
 * opening balances screen. A holder of `finance.opening-balances.propose` chooses the template, previews and submits the
 * file; a holder of `finance.opening-balances.approve` (never the preparer; the server refuses it) reviews the queue,
 * approves or rejects the whole file at the version and hash shown, and excludes blocked lines of an incomplete approval with
 * a reason. Every figure is the server's; nothing is recomputed.
 */
export function OpenItemOpeningBatchPanel({ companyId, namespace, canPrepare, canApprove, sessionBinding, actorId }: {
  readonly companyId: string; readonly namespace: string; readonly canPrepare: boolean; readonly canApprove: boolean
  readonly sessionBinding: string | null; readonly actorId: string
}) {
  if (!canPrepare && !canApprove) return null
  const binding: OpenItemOpeningKeyBinding = { sessionBinding, actorId, companyId }
  return <section id={OPEN_ITEM_OPENING_PANEL_ID} aria-label={T.title} className={styles.page} data-panel="open-item-opening">
    <h2>{T.title}</h2>
    <p>{T.intro}</p>
    <OpeningLateTransferNotice companyId={companyId} namespace={namespace} forDecision={!canPrepare} />
    {canPrepare ? <OpeningUpload binding={binding} namespace={namespace} /> : null}
    {canApprove ? <OpeningApprovals binding={binding} namespace={namespace} canPrepare={canPrepare} /> : null}
  </section>
}

function unknownText(reason: OpenItemOpeningUnknownReason): string {
  return reason === 'offline' ? T.offlineOutcome : T.unknownOutcome
}

function TotalsTable({ totals }: { readonly totals: readonly OpenItemOpeningTotal[] }) {
  if (totals.length === 0) return null
  return <div className={styles.tableWrap}><table aria-label={T.totalsTitle}><caption>{T.totalsTitle}</caption><thead><tr>
    <th scope="col">{T.itemKindColumn}</th><th scope="col">{T.currencyColumn}</th><th scope="col">{T.linesLabel}</th>
    <th scope="col">{T.totalColumn}</th>
  </tr></thead><tbody>
    {totals.map((item) => <tr key={`${item.itemKind}|${item.currencyCode}`}>
      <td>{OPEN_ITEM_OPENING_ITEM_KIND_TEXT[item.itemKind]}</td><td>{item.currencyCode}</td><td>{item.lines}</td>
      <td className={styles.mono}>{item.totalOutstanding}</td>
    </tr>)}
  </tbody></table></div>
}

function IssueTable({ issues, label }: { readonly issues: readonly OpenItemOpeningIssue[]; readonly label: string }) {
  return <div className={styles.tableWrap}><table aria-label={label}><caption>{label}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.reasonColumn}</th>
  </tr></thead><tbody>
    {issues.map((item, index) => <tr key={`${item.lineNumber}:${item.field}:${item.code}:${index}`}>
      <td>{item.lineNumber}</td><td>{openItemOpeningFieldText(item.field)}</td><td>{openItemOpeningIssueSentence(item)}</td>
    </tr>)}
  </tbody></table></div>
}

function BatchFacts({ batch }: { readonly batch: OpenItemOpeningBatchView }) {
  return <>
    <dl className={styles.facts}>
      <div><dt>{T.templateKindLabel}</dt><dd>{OPEN_ITEM_OPENING_TEMPLATE_TEXT[batch.templateKind]}</dd></div>
      <div><dt>{T.statusLabel}</dt><dd>{OPEN_ITEM_OPENING_STATUS_TEXT[batch.status]}</dd></div>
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
      {batch.applyFailureCode === null ? null
        : <div><dt>{T.applyFailureLabel}</dt><dd>{openItemOpeningIssueText(batch.applyFailureCode)}</dd></div>}
    </dl>
    <TotalsTable totals={batch.totals} />
  </>
}

type UploadPhase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'previewing' }
  | { readonly kind: 'previewed'; readonly file: OpenItemOpeningFile; readonly preview: OpenItemOpeningPreview }
  | { readonly kind: 'submitting'; readonly file: OpenItemOpeningFile; readonly preview: OpenItemOpeningPreview; readonly key: string }
  | { readonly kind: 'unknown'; readonly file: OpenItemOpeningFile; readonly preview: OpenItemOpeningPreview; readonly key: string }
  | { readonly kind: 'submitted'; readonly batch: OpenItemOpeningBatchView; readonly replayed: boolean }

function OpeningUpload({ binding, namespace }: { readonly binding: OpenItemOpeningKeyBinding; readonly namespace: string }) {
  const boundary = useAuthBoundary()
  const companyId = binding.companyId
  const storeKey = openItemOpeningKeyStoreKey(binding, 'submit')
  const [templateKind, setTemplateKind] = useState<OpenItemOpeningTemplateKind>('receivables')
  const [chosen, setChosen] = useState<File | null>(null)
  const [phase, setPhase] = useState<UploadPhase>({ kind: 'idle' })
  const [message, setMessage] = useState<string | null>(null)
  const [refusedIssues, setRefusedIssues] = useState<readonly OpenItemOpeningIssue[]>([])

  function reset() {
    setMessage(null)
    setRefusedIssues([])
    if (phase.kind === 'previewed' || phase.kind === 'submitted') setPhase({ kind: 'idle' })
  }

  function choose(file: File | null) {
    setChosen(file)
    reset()
  }

  function chooseTemplate(kind: OpenItemOpeningTemplateKind) {
    setTemplateKind(kind)
    reset()
  }

  async function preview() {
    setMessage(null)
    setRefusedIssues([])
    if (chosen === null) { setMessage(T.fileRequired); return }
    if (chosen.size > OPEN_ITEM_OPENING_MAXIMUM_FILE_BYTES) { setMessage(T.fileTooLarge); return }
    setPhase({ kind: 'previewing' })
    const snapshot = boundary.capture()
    let contentBase64: string
    try {
      contentBase64 = await readOpenItemFileAsBase64(chosen)
    } catch {
      setPhase({ kind: 'idle' })
      setMessage(T.fileUnreadable)
      return
    }
    const file: OpenItemOpeningFile = { templateKind, fileName: chosen.name, contentBase64 }
    const outcome = await previewOpenItemOpeningBatch(companyId, file)
    if (outcome.type === 'previewed') { setPhase({ kind: 'previewed', file, preview: outcome.preview }); return }
    setPhase({ kind: 'idle' })
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(openItemOpeningProblemText(outcome.status, outcome.code))
      return
    }
    setMessage(outcome.reason === 'offline' ? T.offlineOutcome : T.previewUnknown)
  }

  async function submit(file: OpenItemOpeningFile, previewed: OpenItemOpeningPreview, key: string) {
    setMessage(null)
    setRefusedIssues([])
    setPhase({ kind: 'submitting', file, preview: previewed, key })
    const snapshot = boundary.capture()
    const outcome = await submitOpenItemOpeningBatch(companyId, file, previewed.contentSha256, key)
    // The same key is kept for the retry of an unknown outcome: the server answers it once.
    if (outcome.type === 'unknown') {
      setPhase({ kind: 'unknown', file, preview: previewed, key })
      setMessage(unknownText(outcome.reason))
      return
    }
    releaseOpenItemOpeningKey(storeKey, key)
    if (outcome.type === 'applied') { setPhase({ kind: 'submitted', batch: outcome.response, replayed: outcome.replayed }); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setPhase({ kind: 'previewed', file, preview: previewed })
    setRefusedIssues(outcome.issues)
    setMessage(openItemOpeningProblemText(outcome.status, outcome.code))
  }

  const busy = phase.kind === 'previewing' || phase.kind === 'submitting'
  const locked = busy || phase.kind === 'unknown'
  const shown = phase.kind === 'previewed' || phase.kind === 'submitting' || phase.kind === 'unknown' ? phase : null
  const issues = refusedIssues.length > 0 ? refusedIssues : shown?.preview.issues ?? []

  return <div className={styles.form} data-part="upload">
    <h3>{T.uploadTitle}</h3>
    <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void preview() }}>
      <label>{T.templateLabel}
        <select value={templateKind} disabled={locked}
          onChange={(event) => chooseTemplate(event.target.value === 'payables' ? 'payables' : 'receivables')}>
          {OPEN_ITEM_OPENING_TEMPLATE_KINDS.map((kind) => <option key={kind} value={kind}>{OPEN_ITEM_OPENING_TEMPLATE_TEXT[kind]}</option>)}
        </select>
      </label>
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
        <OpeningLateLedgerPanel binding={binding} namespace={namespace} batchKind="openItems" batchId={phase.batch.batchId}
          canPropose canDecide={false} />
      </div>
      : null}
    {shown === null ? null : <div aria-label={T.previewTitle}>
      <h4>{T.previewTitle}</h4>
      <dl className={styles.facts}>
        <div><dt>{T.templateKindLabel}</dt><dd>{OPEN_ITEM_OPENING_TEMPLATE_TEXT[shown.preview.templateKind]}</dd></div>
        <div><dt>{T.fileNameLabel}</dt><dd>{shown.preview.fileName}</dd></div>
        <div><dt>{T.linesLabel}</dt><dd>{shown.preview.lineCount}</dd></div>
        <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{shown.preview.contentSha256}</dd></div>
      </dl>
      <TotalsTable totals={shown.preview.totals} />
      {issues.length === 0 ? <p role="status">{T.noIssues}</p> : <IssueTable issues={issues} label={T.issuesTitle} />}
      {shown.preview.warnings.length === 0 ? null : <IssueTable issues={shown.preview.warnings} label={T.warningsTitle} />}
      {shown.preview.completions.length === 0 ? null : <div className={styles.warningCard} role="status" aria-label={T.completionsTitle}>
        <h4>{T.completionsTitle}</h4>
        {shown.preview.completions.map((item) => <OpenItemOpeningCompletionFacts key={item.lineNumber} item={item} />)}
      </div>}
      <div className={styles.actions}>
        {shown.kind === 'unknown'
          ? <Button type="button" variant="primary" onClick={() => void submit(shown.file, shown.preview, shown.key)}>{T.resendAction}</Button>
          : <Button type="button" variant="primary" disabled={shown.kind === 'submitting' || issues.length > 0 || shown.preview.lineCount === 0}
            onClick={() => void submit(shown.file, shown.preview,
              claimOpenItemOpeningKey(storeKey, openItemOpeningSubmitFingerprint(shown.file, shown.preview.contentSha256)))}>
            {shown.kind === 'submitting' ? T.submitting : T.submitAction}
          </Button>}
      </div>
    </div>}
  </div>
}

function OpeningApprovals({ binding, namespace, canPrepare }: {
  readonly binding: OpenItemOpeningKeyBinding; readonly namespace: string; readonly canPrepare: boolean
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<string | null>(null)
  const queue = useQuery({
    queryKey: ['open-item-opening-queue', namespace, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpenItemOpeningQueue(binding.companyId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (queue.isPending ? { kind: 'initial-loading' } : classifyOutcome(queue.data ?? { type: 'malformed' })) as RemoteViewState<OpenItemOpeningQueue>
  return <div className={styles.form} data-part="approvals">
    <h3>{T.queueTitle}</h3>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject={T.subjectQueue} onRetry={() => void queue.refetch()} />
      : state.data.items.length === 0
        ? <p role="status">{T.queueEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.queueTitle}><caption>{T.queueTitle}</caption><thead><tr>
          <th scope="col">{T.templateKindLabel}</th><th scope="col">{T.fileNameLabel}</th><th scope="col">{T.statusLabel}</th>
          <th scope="col">{T.linesLabel}</th><th scope="col">{T.warningCountLabel}</th><th scope="col">{T.submittedAtLabel}</th>
          <th scope="col">{T.actionColumn}</th>
        </tr></thead><tbody>
          {state.data.items.map((item) => <tr key={item.batchId}>
            <td>{OPEN_ITEM_OPENING_TEMPLATE_TEXT[item.templateKind]}</td>
            <td>{item.fileName}</td>
            <td>{isOpenItemOpeningIncomplete(item) ? T.incompleteTitle : OPEN_ITEM_OPENING_STATUS_TEXT[item.status]}</td>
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
  | { readonly kind: 'decide'; readonly decision: OpenItemOpeningDecision }
  | { readonly kind: 'exclude'; readonly exclusion: OpenItemOpeningExclusion }

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly command: Command; readonly key: string }
  | { readonly kind: 'unknown'; readonly command: Command; readonly key: string; readonly reason: OpenItemOpeningUnknownReason }
  | { readonly kind: 'refused'; readonly message: string; readonly issues: readonly OpenItemOpeningIssue[] }
  | { readonly kind: 'decided'; readonly result: OpenItemOpeningDecisionResult; readonly replayed: boolean }

function OpeningReview({ binding, namespace, batchId, canPrepare, onDecided }: {
  readonly binding: OpenItemOpeningKeyBinding; readonly namespace: string; readonly batchId: string
  readonly canPrepare: boolean; readonly onDecided: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = binding.companyId
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  // kural (rule B): every completion line of the batch and the ones the approver acknowledged one by one.
  const [acknowledgement, setAcknowledgement] = useState<{ readonly all: readonly number[]; readonly checked: readonly number[] }>(
    { all: [], checked: [] })
  const review = useQuery({
    queryKey: ['open-item-opening-review', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpenItemOpeningBatch(companyId, batchId, true, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (review.isPending ? { kind: 'initial-loading' } : classifyOutcome(review.data ?? { type: 'malformed' })) as RemoteViewState<OpenItemOpeningBatchView>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectBatch} onRetry={() => void review.refetch()} />
  const batch = state.data
  const shownBatch = attempt.kind === 'decided' ? attempt.result.batch : batch
  const incomplete = isOpenItemOpeningIncomplete(batch)

  function storeKeyOf(command: Command): string | null {
    return openItemOpeningKeyStoreKey(binding, command.kind, batchId)
  }

  async function send(command: Command, key: string) {
    setAttempt({ kind: 'sending', command, key })
    const snapshot = boundary.capture()
    const outcome = command.kind === 'decide'
      ? await decideOpenItemOpeningBatch(companyId, batchId, command.decision, key)
      : await excludeOpenItemOpeningLines(companyId, batchId, command.exclusion, key)
    if (outcome.type === 'unknown') { setAttempt({ kind: 'unknown', command, key, reason: outcome.reason }); return }
    releaseOpenItemOpeningKey(storeKeyOf(command), key)
    if (outcome.type === 'applied') {
      setAttempt({ kind: 'decided', result: outcome.response, replayed: outcome.replayed })
      onDecided()
      return
    }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setAttempt({ kind: 'refused', message: openItemOpeningProblemText(outcome.status, outcome.code), issues: outcome.issues })
    // The batch may have changed (an approval that stopped while applying): read it again and refresh the queue.
    void review.refetch()
    onDecided()
  }

  function start(command: Command) {
    const fingerprint = JSON.stringify(command.kind === 'decide' ? command.decision : command.exclusion)
    void send(command, claimOpenItemOpeningKey(storeKeyOf(command), fingerprint))
  }

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    if (!approve && trimmed === '') { setHint(T.rejectNeedsReason); return }
    const acknowledging = approve && acknowledgement.all.length > 0
    if (acknowledging && acknowledgement.all.some((number) => !acknowledgement.checked.includes(number))) {
      setHint(T.ackNeedsAll)
      return
    }
    setHint(null)
    // kural: the reason travels with an approval too (mandatory for a late batch; the server decides which one is late).
    start({ kind: 'decide', decision: { approve, expectedVersion: batch.version, contentSha256: batch.contentSha256,
      reason: trimmed === '' ? null : trimmed,
      ...(acknowledging ? { acknowledgedCompletionLines: acknowledgement.checked } : {}) } })
  }

  function exclude(lineNumbers: readonly number[], excludeReason: string, version: number) {
    start({ kind: 'exclude', exclusion: { expectedVersion: version, contentSha256: batch.contentSha256,
      lineNumbers, reason: excludeReason } })
  }

  const busy = attempt.kind === 'sending' || attempt.kind === 'unknown' || attempt.kind === 'decided'
  return <div aria-label={T.subjectBatch} data-part="review">
    <BatchFacts batch={shownBatch} />
    {attempt.kind === 'decided'
      ? <p className={styles.successCard} role="status">
        {attempt.result.batch.status === 'Approved'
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
          <OpeningLateLedgerPanel binding={binding} namespace={namespace} batchKind="openItems" batchId={batchId}
            canPropose={canPrepare} canDecide onDecided={() => void review.refetch()} />
        </div>
        : batch.status === 'Submitted' || batch.status === 'AwaitingPeriodDecision' ? <>
          <OpenItemOpeningCompletionAcknowledgement companyId={companyId} namespace={namespace} batchId={batchId}
            checked={acknowledgement.checked} busy={busy} onChange={(all, checked) => setAcknowledgement({ all, checked })} />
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
    <LinesPanel binding={binding} namespace={namespace} batch={shownBatch} />
  </div>
}

/** YOL-D55: the pending lines of an incomplete approval; only blocked lines can be selected and excluded with a reason. */
function PendingLines({ binding, namespace, batch, busy, onExclude }: {
  readonly binding: OpenItemOpeningKeyBinding; readonly namespace: string; readonly batch: OpenItemOpeningBatchView
  readonly busy: boolean
  readonly onExclude: (lineNumbers: readonly number[], reason: string, version: number) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<readonly number[]>([])
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const pending = useQuery({
    queryKey: ['open-item-opening-pending', namespace, batch.batchId, batch.version, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpenItemOpeningPendingLines(binding.companyId, batch.batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (pending.isPending ? { kind: 'initial-loading' } : classifyOutcome(pending.data ?? { type: 'malformed' })) as RemoteViewState<OpenItemOpeningPendingLines>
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
      <th scope="col">{T.partyColumn}</th><th scope="col">{T.legalNameColumn}</th><th scope="col">{T.itemKindColumn}</th>
      <th scope="col">{T.documentColumn}</th><th scope="col">{T.outstandingColumn}</th><th scope="col">{T.blockColumn}</th>
    </tr></thead><tbody>
      {lines.items.map((line) => <tr key={line.lineNumber}>
        <td><input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={selected.includes(line.lineNumber)}
          disabled={busy || line.blocks.length === 0} onChange={() => toggle(line.lineNumber)} /></td>
        <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
        <td className={styles.mono}>{line.partyCode}</td><td>{line.legalName}</td>
        <td>{OPEN_ITEM_OPENING_ITEM_KIND_TEXT[line.itemKind]}</td><td className={styles.mono}>{line.documentNumber}</td>
        <td className={styles.mono}>{`${line.outstandingAmount} ${line.currencyCode}`}</td>
        <td>{line.blocks.length === 0 ? T.noBlock : <ul>{line.blocks.map((item) => <li key={`${item.field}:${item.code}`}>
          {`${openItemOpeningFieldText(item.field)}: ${openItemOpeningIssueText(item.code)}`}
        </li>)}</ul>}
        {line.completion === null ? null : <OpenItemOpeningCompletionFacts item={line.completion} />}</td>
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

/** The batch's lines a page at a time (the approver's review route); a page is never recomputed from another. */
function LinesPanel({ binding, namespace, batch }: {
  readonly binding: OpenItemOpeningKeyBinding; readonly namespace: string; readonly batch: OpenItemOpeningBatchView
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const page = useQuery({
    queryKey: ['open-item-opening-lines', namespace, batch.batchId, batch.version, batch.appliedLines, offset, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpenItemOpeningLines(binding.companyId, batch.batchId, true, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (page.isPending ? { kind: 'initial-loading' } : classifyOutcome(page.data ?? { type: 'malformed' })) as RemoteViewState<OpenItemOpeningLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectLines} onRetry={() => void page.refetch()} />
  const lines = state.data
  const last = Math.min(lines.offset + lines.items.length, lines.total)
  return <div aria-label={T.linesTitle}>
    <h4>{T.linesTitle}</h4>
    {lines.items.length === 0 ? <p role="status">{T.linesEmpty}</p>
      : <div className={styles.tableWrap}><table aria-label={T.linesTitle}><caption>{T.linesTitle}</caption><thead><tr>
        <th scope="col">{T.lineColumn}</th><th scope="col">{T.sourceColumn}</th><th scope="col">{T.writtenCodeColumn}</th>
        <th scope="col">{T.partyColumn}</th><th scope="col">{T.legalNameColumn}</th><th scope="col">{T.itemKindColumn}</th>
        <th scope="col">{T.documentColumn}</th><th scope="col">{T.documentDateColumn}</th><th scope="col">{T.dueOnColumn}</th>
        <th scope="col">{T.originalColumn}</th><th scope="col">{T.outstandingColumn}</th><th scope="col">{T.exchangeRateColumn}</th>
        <th scope="col">{T.functionalColumn}</th><th scope="col">{T.mikroFunctionalColumn}</th><th scope="col">{T.stateColumn}</th>
        <th scope="col">{T.warningColumn}</th>
      </tr></thead><tbody>
        {lines.items.map((line) => <tr key={line.lineNumber}>
          <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
          <td className={styles.mono}>{line.partyCodeAsWritten}</td><td className={styles.mono}>{line.partyCode}</td>
          <td>{line.legalName}</td><td>{OPEN_ITEM_OPENING_ITEM_KIND_TEXT[line.itemKind]}</td>
          <td className={styles.mono}>{line.documentNumber}</td><td>{line.documentDate}</td><td>{line.dueOn ?? T.none}</td>
          <td className={styles.mono}>{`${line.originalAmount} ${line.currencyCode}`}</td>
          <td className={styles.mono}>{`${line.outstandingAmount} ${line.currencyCode}`}</td>
          <td className={styles.mono}>{line.exchangeRate ?? T.none}</td>
          <td className={styles.mono}>{line.functionalAmount === null ? T.none : `${line.functionalAmount} TRY`}</td>
          <td className={styles.mono}>{line.mikroFunctionalAmount === null ? T.none : `${line.mikroFunctionalAmount} TRY`}</td>
          <td>{line.exclusion === null ? OPEN_ITEM_OPENING_LINE_STATE_TEXT[line.state] : openingLineExclusionText(line.exclusion)}</td>
          <td>{line.warnings.length === 0 ? T.none : line.warnings.map(openItemOpeningIssueText).join(' ')}
            {line.completion === null ? null : <OpenItemOpeningCompletionFacts item={line.completion} />}</td>
        </tr>)}
      </tbody></table></div>}
    <div className={styles.pager}>
      <Button type="button" size="sm" disabled={lines.offset === 0}
        onClick={() => setOffset(Math.max(0, lines.offset - OPEN_ITEM_OPENING_LINES_PER_PAGE))}>{T.previousPage}</Button>
      <span>{T.pageSummary(lines.items.length === 0 ? 0 : lines.offset + 1, last, lines.total)}</span>
      <Button type="button" size="sm" disabled={last >= lines.total}
        onClick={() => setOffset(lines.offset + OPEN_ITEM_OPENING_LINES_PER_PAGE)}>{T.nextPage}</Button>
    </div>
  </div>
}
