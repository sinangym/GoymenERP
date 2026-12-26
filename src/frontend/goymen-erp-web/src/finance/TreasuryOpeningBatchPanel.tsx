import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import {
  isTreasuryOpeningIncomplete,
  type TreasuryOpeningBatchView,
  type TreasuryOpeningDecisionResult,
  type TreasuryOpeningIssue,
  type TreasuryOpeningLines,
  type TreasuryOpeningPendingLines,
  type TreasuryOpeningPreview,
  type TreasuryOpeningQueue,
  type TreasuryOpeningResolvedLine,
  type TreasuryOpeningTotal,
} from './TreasuryOpeningBatchContract'
import {
  claimTreasuryOpeningKey,
  decideTreasuryOpeningBatch,
  excludeTreasuryOpeningLines,
  fetchTreasuryOpeningBatch,
  fetchTreasuryOpeningLines,
  fetchTreasuryOpeningPendingLines,
  fetchTreasuryOpeningQueue,
  previewTreasuryOpeningBatch,
  readTreasuryFileAsBase64,
  releaseTreasuryOpeningKey,
  submitTreasuryOpeningBatch,
  TREASURY_OPENING_LINES_PER_PAGE,
  TREASURY_OPENING_MAXIMUM_FILE_BYTES,
  treasuryOpeningKeyStoreKey,
  treasuryOpeningSubmitFingerprint,
  type TreasuryOpeningDecision,
  type TreasuryOpeningExclusion,
  type TreasuryOpeningFile,
  type TreasuryOpeningKeyBinding,
  type TreasuryOpeningUnknownReason,
} from './TreasuryOpeningBatchHttp'
import {
  TREASURY_OPENING_KIND_TEXT,
  TREASURY_OPENING_LINE_STATE_TEXT,
  TREASURY_OPENING_STATUS_TEXT,
  TREASURY_OPENING_TEXT as T,
  treasuryOpeningDecisionProblemText,
  treasuryOpeningFieldText,
  treasuryOpeningIssueText,
  treasuryOpeningProblemText,
} from './TreasuryOpeningBatchText'
import styles from '../cari/CariOpeningBatch.module.css'

/** In-page anchor of the cash / bank opening file section. */
export const TREASURY_OPENING_PANEL_ID = 'treasury-opening-file'

/**
 * Q-04 B (YOL-D51, YOL-D55, YOL-D61, YOL-D83, YOL-D93, FNS-D23, FNS-D84, FNS-D85): the cash / bank opening file on the opening
 * balances screen. A holder of `finance.opening-balances.propose` previews and submits the file; a holder of
 * `finance.opening-balances.approve` reviews the queue, approves or rejects the whole file at the version and hash shown and
 * excludes blocked lines of an incomplete approval with a reason. The decision controls are not hidden from the preparer: the
 * server refuses the preparer's decision and its answer is shown. Every figure is the server's; nothing is recomputed.
 */
export function TreasuryOpeningBatchPanel({ companyId, namespace, canPrepare, canApprove, sessionBinding, actorId }: {
  readonly companyId: string; readonly namespace: string; readonly canPrepare: boolean; readonly canApprove: boolean
  readonly sessionBinding: string | null; readonly actorId: string
}) {
  if (!canPrepare && !canApprove) return null
  const binding: TreasuryOpeningKeyBinding = { sessionBinding, actorId, companyId }
  return <section id={TREASURY_OPENING_PANEL_ID} aria-label={T.title} className={styles.page} data-panel="treasury-opening">
    <h2>{T.title}</h2>
    <p>{T.intro}</p>
    <p>{T.separationHint}</p>
    <p data-part="wrong-file">{T.wrongFileHint}</p>
    {canPrepare ? <OpeningUpload binding={binding} /> : null}
    {canApprove ? <OpeningApprovals binding={binding} namespace={namespace} /> : null}
  </section>
}

function unknownText(reason: TreasuryOpeningUnknownReason): string {
  return reason === 'offline' ? T.offlineOutcome : T.unknownOutcome
}

/** The server's per kind and currency totals as given; the screen adds nothing up. */
function TotalsTable({ totals }: { readonly totals: readonly TreasuryOpeningTotal[] }) {
  if (totals.length === 0) return null
  return <div className={styles.tableWrap}><table aria-label={T.totalsTitle}><caption>{T.totalsTitle}</caption><thead><tr>
    <th scope="col">{T.kindColumn}</th><th scope="col">{T.currencyColumn}</th><th scope="col">{T.linesLabel}</th>
    <th scope="col">{T.totalColumn}</th>
  </tr></thead><tbody>
    {totals.map((item) => <tr key={`${item.targetKind}|${item.currencyCode}`}>
      <td>{TREASURY_OPENING_KIND_TEXT[item.targetKind]}</td><td>{item.currencyCode}</td><td>{item.lines}</td>
      <td className={styles.mono}>{item.totalAmount}</td>
    </tr>)}
  </tbody></table></div>
}

function IssueTable({ issues, label }: { readonly issues: readonly TreasuryOpeningIssue[]; readonly label: string }) {
  return <div className={styles.tableWrap}><table aria-label={label}><caption>{label}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.reasonColumn}</th>
  </tr></thead><tbody>
    {issues.map((item, index) => <tr key={`${item.lineNumber}:${item.field}:${item.code}:${index}`}>
      <td>{item.lineNumber}</td><td>{treasuryOpeningFieldText(item.field)}</td><td>{treasuryOpeningIssueText(item.code)}</td>
    </tr>)}
  </tbody></table></div>
}

/** The written code (bank) or name (cash) with the cash note: a cash line is matched by its exact display name. */
function WrittenCode({ kind, written }: { readonly kind: 'Cash' | 'Bank'; readonly written: string }) {
  return <td><span className={styles.mono}>{written}</span>{kind === 'Cash' ? <><br /><small>{T.cashNameNote}</small></> : null}</td>
}

/** The previewed file's lines as the server resolved them, with the issues of each line by its line number in the file. */
function ResolvedLines({ lines, issues }: {
  readonly lines: readonly TreasuryOpeningResolvedLine[]; readonly issues: readonly TreasuryOpeningIssue[]
}) {
  if (lines.length === 0) return <p role="status">{T.resolvedEmpty}</p>
  return <div className={styles.tableWrap}><table aria-label={T.resolvedTitle}><caption>{T.resolvedTitle}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.sourceColumn}</th><th scope="col">{T.kindColumn}</th>
    <th scope="col">{T.writtenCodeColumn}</th><th scope="col">{T.accountColumn}</th><th scope="col">{T.accountSuffixColumn}</th>
    <th scope="col">{T.currencyColumn}</th><th scope="col">{T.amountColumn}</th><th scope="col">{T.asOfColumn}</th>
    <th scope="col">{T.reasonColumn}</th>
  </tr></thead><tbody>
    {lines.map((line) => {
      const own = issues.filter((item) => item.lineNumber === line.lineNumber)
      return <tr key={line.lineNumber}>
        <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
        <td>{TREASURY_OPENING_KIND_TEXT[line.targetKind]}</td>
        <WrittenCode kind={line.targetKind} written={line.accountCodeAsWritten} />
        <td>{line.accountName}</td><td className={styles.mono}>{T.accountSuffix(line.accountIdSuffix)}</td>
        <td>{line.currencyCode}</td><td className={styles.mono}>{line.amount}</td><td>{line.asOfDate}</td>
        <td>{own.length === 0 ? T.none : <ul>{own.map((item) => <li key={`${item.field}:${item.code}`}>
          {`${treasuryOpeningFieldText(item.field)}: ${treasuryOpeningIssueText(item.code)}`}
        </li>)}</ul>}</td>
      </tr>
    })}
  </tbody></table></div>
}

function BatchFacts({ batch }: { readonly batch: TreasuryOpeningBatchView }) {
  return <>
    <dl className={styles.facts}>
      <div><dt>{T.statusLabel}</dt><dd>{TREASURY_OPENING_STATUS_TEXT[batch.status]}</dd></div>
      <div><dt>{T.fileNameLabel}</dt><dd>{batch.fileName}</dd></div>
      <div><dt>{T.linesLabel}</dt><dd>{batch.lineCount}</dd></div>
      <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{batch.contentSha256}</dd></div>
      <div><dt>{T.submittedByLabel}</dt><dd className={styles.mono}>{batch.submittedBy}</dd></div>
      <div><dt>{T.submittedAtLabel}</dt><dd>{batch.submittedAtUtc}</dd></div>
      {batch.decidedBy === null ? null : <div><dt>{T.decidedByLabel}</dt><dd className={styles.mono}>{batch.decidedBy}</dd></div>}
      {batch.decidedAtUtc === null ? null : <div><dt>{T.decidedAtLabel}</dt><dd>{batch.decidedAtUtc}</dd></div>}
      {batch.decisionReason === null ? null : <div><dt>{T.reasonLabel}</dt><dd>{batch.decisionReason}</dd></div>}
      {batch.status === 'Approved' ? <div><dt>{T.appliedLabel}</dt><dd>{batch.appliedLines}</dd></div> : null}
      {batch.excludedLines > 0 ? <div><dt>{T.excludedLabel}</dt><dd>{batch.excludedLines}</dd></div> : null}
      {batch.applyFailureCode === null ? null
        : <div><dt>{T.applyFailureLabel}</dt><dd>{treasuryOpeningIssueText(batch.applyFailureCode)}</dd></div>}
    </dl>
    <TotalsTable totals={batch.totals} />
  </>
}

type UploadPhase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'previewing' }
  | { readonly kind: 'previewed'; readonly file: TreasuryOpeningFile; readonly preview: TreasuryOpeningPreview }
  | { readonly kind: 'submitting'; readonly file: TreasuryOpeningFile; readonly preview: TreasuryOpeningPreview; readonly key: string }
  | { readonly kind: 'unknown'; readonly file: TreasuryOpeningFile; readonly preview: TreasuryOpeningPreview; readonly key: string }
  | { readonly kind: 'submitted'; readonly batch: TreasuryOpeningBatchView; readonly replayed: boolean }

function OpeningUpload({ binding }: { readonly binding: TreasuryOpeningKeyBinding }) {
  const boundary = useAuthBoundary()
  const companyId = binding.companyId
  const storeKey = treasuryOpeningKeyStoreKey(binding, 'submit')
  const [chosen, setChosen] = useState<File | null>(null)
  const [phase, setPhase] = useState<UploadPhase>({ kind: 'idle' })
  const [message, setMessage] = useState<string | null>(null)
  const [refusedIssues, setRefusedIssues] = useState<readonly TreasuryOpeningIssue[]>([])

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
    if (chosen.size > TREASURY_OPENING_MAXIMUM_FILE_BYTES) { setMessage(T.fileTooLarge); return }
    setPhase({ kind: 'previewing' })
    const snapshot = boundary.capture()
    let contentBase64: string
    try {
      contentBase64 = await readTreasuryFileAsBase64(chosen)
    } catch {
      setPhase({ kind: 'idle' })
      setMessage(T.fileUnreadable)
      return
    }
    const file: TreasuryOpeningFile = { fileName: chosen.name, contentBase64 }
    const outcome = await previewTreasuryOpeningBatch(companyId, file)
    if (outcome.type === 'previewed') { setPhase({ kind: 'previewed', file, preview: outcome.preview }); return }
    setPhase({ kind: 'idle' })
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(treasuryOpeningProblemText(outcome.status, outcome.code))
      return
    }
    setMessage(outcome.reason === 'offline' ? T.offlineOutcome : T.previewUnknown)
  }

  async function submit(file: TreasuryOpeningFile, previewed: TreasuryOpeningPreview, key: string) {
    setMessage(null)
    setRefusedIssues([])
    setPhase({ kind: 'submitting', file, preview: previewed, key })
    const snapshot = boundary.capture()
    const outcome = await submitTreasuryOpeningBatch(companyId, file, previewed.contentSha256, key)
    // The same key is kept for the retry of an unknown outcome: the server answers it once.
    if (outcome.type === 'unknown') {
      setPhase({ kind: 'unknown', file, preview: previewed, key })
      setMessage(unknownText(outcome.reason))
      return
    }
    releaseTreasuryOpeningKey(storeKey, key)
    if (outcome.type === 'applied') { setPhase({ kind: 'submitted', batch: outcome.response, replayed: outcome.replayed }); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setPhase({ kind: 'previewed', file, preview: previewed })
    setRefusedIssues(outcome.issues)
    setMessage(treasuryOpeningProblemText(outcome.status, outcome.code))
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
      <ResolvedLines lines={shown.preview.lines} issues={issues} />
      <div className={styles.actions}>
        {shown.kind === 'unknown'
          ? <Button type="button" variant="primary" onClick={() => void submit(shown.file, shown.preview, shown.key)}>{T.resendAction}</Button>
          : <Button type="button" variant="primary" disabled={shown.kind === 'submitting' || issues.length > 0}
            onClick={() => void submit(shown.file, shown.preview,
              claimTreasuryOpeningKey(storeKey, treasuryOpeningSubmitFingerprint(shown.file, shown.preview.contentSha256)))}>
            {shown.kind === 'submitting' ? T.submitting : T.submitAction}
          </Button>}
      </div>
    </div>}
  </div>
}

function OpeningApprovals({ binding, namespace }: { readonly binding: TreasuryOpeningKeyBinding; readonly namespace: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<string | null>(null)
  const queue = useQuery({
    queryKey: ['treasury-opening-queue', namespace, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchTreasuryOpeningQueue(binding.companyId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (queue.isPending ? { kind: 'initial-loading' } : classifyOutcome(queue.data ?? { type: 'malformed' })) as RemoteViewState<TreasuryOpeningQueue>
  return <div className={styles.form} data-part="approvals">
    <h3>{T.queueTitle}</h3>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject={T.subjectQueue} onRetry={() => void queue.refetch()} />
      : state.data.items.length === 0
        ? <p role="status">{T.queueEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.queueTitle}><caption>{T.queueTitle}</caption><thead><tr>
          <th scope="col">{T.fileNameLabel}</th><th scope="col">{T.statusLabel}</th><th scope="col">{T.linesLabel}</th>
          <th scope="col">{T.submittedByLabel}</th><th scope="col">{T.submittedAtLabel}</th><th scope="col">{T.actionColumn}</th>
        </tr></thead><tbody>
          {state.data.items.map((item) => <tr key={item.batchId}>
            <td>{item.fileName}</td>
            <td>{isTreasuryOpeningIncomplete(item) ? T.incompleteTitle : TREASURY_OPENING_STATUS_TEXT[item.status]}</td>
            <td>{item.lineCount}</td><td className={styles.mono}>{item.submittedBy}</td><td>{item.submittedAtUtc}</td>
            <td><Button type="button" size="sm" aria-pressed={selected === item.batchId} onClick={() => setSelected(item.batchId)}>
              {T.reviewAction}
            </Button></td>
          </tr>)}
        </tbody></table></div>}
    {selected === null ? null
      : <OpeningReview key={selected} binding={binding} namespace={namespace} batchId={selected}
        onDecided={() => void queue.refetch()} />}
  </div>
}

type Command =
  | { readonly kind: 'decide'; readonly decision: TreasuryOpeningDecision }
  | { readonly kind: 'exclude'; readonly exclusion: TreasuryOpeningExclusion }

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly command: Command; readonly key: string }
  | { readonly kind: 'unknown'; readonly command: Command; readonly key: string; readonly reason: TreasuryOpeningUnknownReason }
  | { readonly kind: 'refused'; readonly message: string; readonly issues: readonly TreasuryOpeningIssue[] }
  | { readonly kind: 'decided'; readonly command: Command; readonly result: TreasuryOpeningDecisionResult; readonly replayed: boolean }

function OpeningReview({ binding, namespace, batchId, onDecided }: {
  readonly binding: TreasuryOpeningKeyBinding; readonly namespace: string; readonly batchId: string; readonly onDecided: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = binding.companyId
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const review = useQuery({
    queryKey: ['treasury-opening-review', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchTreasuryOpeningBatch(companyId, batchId, true, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (review.isPending ? { kind: 'initial-loading' } : classifyOutcome(review.data ?? { type: 'malformed' })) as RemoteViewState<TreasuryOpeningBatchView>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectBatch} onRetry={() => void review.refetch()} />
  const batch = state.data
  const shownBatch = attempt.kind === 'decided' ? attempt.result.batch : batch
  const incomplete = isTreasuryOpeningIncomplete(batch)

  function storeKeyOf(command: Command): string | null {
    return treasuryOpeningKeyStoreKey(binding, command.kind, batchId)
  }

  async function send(command: Command, key: string) {
    setAttempt({ kind: 'sending', command, key })
    const snapshot = boundary.capture()
    const outcome = command.kind === 'decide'
      ? await decideTreasuryOpeningBatch(companyId, batchId, command.decision, key)
      : await excludeTreasuryOpeningLines(companyId, batchId, command.exclusion, key)
    if (outcome.type === 'unknown') { setAttempt({ kind: 'unknown', command, key, reason: outcome.reason }); return }
    releaseTreasuryOpeningKey(storeKeyOf(command), key)
    if (outcome.type === 'applied') {
      setAttempt({ kind: 'decided', command, result: outcome.response, replayed: outcome.replayed })
      onDecided()
      return
    }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setAttempt({ kind: 'refused', message: treasuryOpeningDecisionProblemText(outcome.status, outcome.code), issues: outcome.issues })
    // The batch may have changed (an approval that stopped while applying): read it again and refresh the queue.
    void review.refetch()
    onDecided()
  }

  function start(command: Command) {
    const fingerprint = JSON.stringify(command.kind === 'decide' ? command.decision : command.exclusion)
    void send(command, claimTreasuryOpeningKey(storeKeyOf(command), fingerprint))
  }

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    if (!approve && trimmed === '') { setHint(T.rejectNeedsReason); return }
    setHint(null)
    start({ kind: 'decide', decision: { approve, expectedVersion: batch.version, contentSha256: batch.contentSha256,
      reason: approve ? null : trimmed } })
  }

  function exclude(lineNumbers: readonly number[], excludeReason: string, version: number) {
    start({ kind: 'exclude', exclusion: { expectedVersion: version, contentSha256: batch.contentSha256, lineNumbers,
      reason: excludeReason } })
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
          <p>{T.incompleteDetail(batch.appliedLines, batch.excludedLines, batch.lineCount)}</p>
          <div className={styles.actions}>
            <Button type="button" variant="primary" disabled={busy} onClick={() => decide(true)}>
              {attempt.kind === 'sending' ? T.deciding : T.continueAction}
            </Button>
          </div>
          <PendingLines binding={binding} namespace={namespace} batch={batch} busy={busy} onExclude={exclude} />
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
  readonly binding: TreasuryOpeningKeyBinding; readonly namespace: string; readonly batch: TreasuryOpeningBatchView
  readonly busy: boolean; readonly onExclude: (lineNumbers: readonly number[], reason: string, version: number) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<readonly number[]>([])
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const pending = useQuery({
    queryKey: ['treasury-opening-pending', namespace, batch.batchId, batch.version, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchTreasuryOpeningPendingLines(binding.companyId, batch.batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (pending.isPending ? { kind: 'initial-loading' } : classifyOutcome(pending.data ?? { type: 'malformed' })) as RemoteViewState<TreasuryOpeningPendingLines>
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
      <th scope="col">{T.kindColumn}</th><th scope="col">{T.writtenCodeColumn}</th><th scope="col">{T.accountColumn}</th>
      <th scope="col">{T.amountColumn}</th><th scope="col">{T.blockColumn}</th>
    </tr></thead><tbody>
      {lines.items.map((line) => <tr key={line.lineNumber}>
        <td><input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={selected.includes(line.lineNumber)}
          disabled={busy || line.blocks.length === 0} onChange={() => toggle(line.lineNumber)} /></td>
        <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
        <td>{TREASURY_OPENING_KIND_TEXT[line.targetKind]}</td>
        <WrittenCode kind={line.targetKind} written={line.accountCodeAsWritten} />
        <td>{line.accountName}</td>
        <td className={styles.mono}>{`${line.amount} ${line.currencyCode}`}</td>
        <td>{line.blocks.length === 0 ? T.noBlock : <ul>{line.blocks.map((item) => <li key={`${item.field}:${item.code}`}>
          {`${treasuryOpeningFieldText(item.field)}: ${treasuryOpeningIssueText(item.code)}`}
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

/** The batch's stored lines a page at a time (the approver's review route); a page is never recomputed from another. */
function LinesPanel({ binding, namespace, batch }: {
  readonly binding: TreasuryOpeningKeyBinding; readonly namespace: string; readonly batch: TreasuryOpeningBatchView
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const page = useQuery({
    queryKey: ['treasury-opening-lines', namespace, batch.batchId, batch.version, batch.appliedLines, offset,
      shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchTreasuryOpeningLines(binding.companyId, batch.batchId, true, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (page.isPending ? { kind: 'initial-loading' } : classifyOutcome(page.data ?? { type: 'malformed' })) as RemoteViewState<TreasuryOpeningLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.subjectLines} onRetry={() => void page.refetch()} />
  const lines = state.data
  const last = Math.min(lines.offset + lines.items.length, lines.total)

  return <div aria-label={T.linesTitle}>
    <h4>{T.linesTitle}</h4>
    {lines.items.length === 0 ? <p role="status">{T.linesEmpty}</p>
      : <div className={styles.tableWrap}><table aria-label={T.linesTitle}><caption>{T.linesTitle}</caption><thead><tr>
        <th scope="col">{T.lineColumn}</th><th scope="col">{T.sourceColumn}</th><th scope="col">{T.kindColumn}</th>
        <th scope="col">{T.writtenCodeColumn}</th><th scope="col">{T.accountColumn}</th><th scope="col">{T.accountSuffixColumn}</th>
        <th scope="col">{T.amountColumn}</th><th scope="col">{T.asOfColumn}</th><th scope="col">{T.stateColumn}</th>
      </tr></thead><tbody>
        {lines.items.map((line) => <tr key={line.lineNumber}>
          <td>{line.lineNumber}</td><td className={styles.mono}>{`${line.sourceSystem} / ${line.sourceId}`}</td>
          <td>{TREASURY_OPENING_KIND_TEXT[line.targetKind]}</td>
          <WrittenCode kind={line.targetKind} written={line.accountCodeAsWritten} />
          <td>{line.accountName}</td><td className={styles.mono}>{T.accountSuffix(line.accountIdSuffix)}</td>
          <td className={styles.mono}>{`${line.amount} ${line.currencyCode}`}</td><td>{line.asOfDate}</td>
          <td>{TREASURY_OPENING_LINE_STATE_TEXT[line.state]}</td>
        </tr>)}
      </tbody></table></div>}
    <div className={styles.pager}>
      <Button type="button" size="sm" disabled={lines.offset === 0}
        onClick={() => setOffset(Math.max(0, lines.offset - TREASURY_OPENING_LINES_PER_PAGE))}>{T.previousPage}</Button>
      <span>{T.pageSummary(lines.items.length === 0 ? 0 : lines.offset + 1, last, lines.total)}</span>
      <Button type="button" size="sm" disabled={last >= lines.total}
        onClick={() => setOffset(lines.offset + TREASURY_OPENING_LINES_PER_PAGE)}>{T.nextPage}</Button>
    </div>
  </div>
}
