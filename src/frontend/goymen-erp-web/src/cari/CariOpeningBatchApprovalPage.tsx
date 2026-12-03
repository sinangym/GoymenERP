import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import {
  decideCariOpeningBatch,
  excludeCariOpeningBatchLines,
  fetchCariOpeningBatchForReview,
  fetchCariOpeningBatchPendingLines,
  fetchCariOpeningBatchQueue,
  type CariOpeningBatchDecision,
  type CariOpeningBatchExclusion,
} from './openingBatchApi'
import {
  isCariApplicationIncomplete,
  type CariOpeningBatchDecisionResult,
  type CariOpeningBatchIssue,
  type CariOpeningBatchPendingLines,
  type CariOpeningBatchQueue,
  type CariOpeningBatchView,
} from './openingBatchContract'
import { CariOpeningBatchFacts, CariOpeningBatchLinesPanel, CariOpeningIssueTable } from './CariOpeningBatchParts'
import {
  CARI_OPENING_ACTION_TEXT,
  CARI_OPENING_STATUS_TEXT,
  CARI_OPENING_TEXT as T,
  cariOpeningFieldText,
  cariOpeningIssueText,
  cariOpeningProblemText,
} from './openingBatchText'
import styles from './CariOpeningBatch.module.css'

/**
 * P2-c (YOL-D51): the approver's queue under `counterparty.opening-batches.approve`. The approver opens one batch on the
 * review route, reads its plan line by line and approves or rejects the whole file at the version and hash shown; the
 * server re-plans the stored lines first and refuses a decision by the submitter, a stale plan, a stale version and a
 * changed hash. One apply maps a bounded number of Cari groups, so a large approved batch stays in the queue and any
 * approver but the submitter continues it, or (YOL-D55) excludes its blocked pending lines with a reason.
 */
export function CariOpeningBatchApprovalPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <CariOpeningApprovals key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function queueStatus(batch: CariOpeningBatchView): string {
  return isCariApplicationIncomplete(batch) ? T.incompleteTitle : CARI_OPENING_STATUS_TEXT[batch.status]
}

function CariOpeningApprovals({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const [selected, setSelected] = useState<string | null>(null)
  const queue = useQuery({
    queryKey: ['cari-opening-batch-queue', namespace, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null,
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCariOpeningBatchQueue(companyId!, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  if (companyId === null || namespace === null) {
    return <div className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subjectQueue} /></div>
  }
  const state = (queue.isPending ? { kind: 'initial-loading' } : classifyOutcome(queue.data ?? { type: 'malformed' })) as RemoteViewState<CariOpeningBatchQueue>
  return <div className={styles.page}>
    <header className={styles.header}><div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.queueTitle}</h1></div></header>
    <p>{T.queueIntro}</p>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject={T.subjectQueue} onRetry={() => void queue.refetch()} />
      : state.data.items.length === 0
        ? <p role="status">{T.queueEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.queueTitle}><thead><tr>
          <th scope="col">{T.fileNameLabel}</th><th scope="col">{T.statusLabel}</th><th scope="col">{T.linesLabel}</th>
          <th scope="col">{T.groupsLabel}</th><th scope="col">{T.warningCountLabel}</th><th scope="col">{T.submittedAtLabel}</th>
          <th scope="col">{T.actionColumn}</th>
        </tr></thead><tbody>
          {state.data.items.map((item) => <tr key={item.batchId}>
            <td>{item.fileName}</td><td>{queueStatus(item)}</td><td>{item.lineCount}</td><td>{item.groupCount}</td>
            <td>{item.warningCount}</td><td>{item.submittedAtUtc}</td>
            <td><button type="button" aria-pressed={selected === item.batchId} onClick={() => setSelected(item.batchId)}>{T.reviewAction}</button></td>
          </tr>)}
        </tbody></table></div>}
    {selected === null ? null
      : <CariOpeningReview key={selected} companyId={companyId} namespace={namespace} batchId={selected}
        onDecided={() => void queue.refetch()} />}
  </div>
}

type Command =
  | { readonly kind: 'decide'; readonly decision: CariOpeningBatchDecision }
  | { readonly kind: 'exclude'; readonly exclusion: CariOpeningBatchExclusion }

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly command: Command; readonly key: string }
  | { readonly kind: 'unknown'; readonly command: Command; readonly key: string }
  | { readonly kind: 'refused'; readonly message: string; readonly issues: readonly CariOpeningBatchIssue[] }
  | { readonly kind: 'decided'; readonly result: CariOpeningBatchDecisionResult; readonly replayed: boolean }

function decidedText(result: CariOpeningBatchDecisionResult): string {
  if (result.batch.status !== 'Approved') return T.rejectedResult
  return result.batch.excludedLines > 0 && result.appliedLines === result.totalLines
    ? T.excludedResult(result.appliedLines, result.batch.excludedLines)
    : T.approvedResult(result.appliedLines, result.totalLines)
}

function CariOpeningReview({ companyId, namespace, batchId, onDecided }: {
  readonly companyId: string; readonly namespace: string; readonly batchId: string; readonly onDecided: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [reason, setReason] = useState('')
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const review = useQuery({
    queryKey: ['cari-opening-batch-review', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCariOpeningBatchForReview(companyId, batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (review.isPending ? { kind: 'initial-loading' } : classifyOutcome(review.data ?? { type: 'malformed' })) as RemoteViewState<CariOpeningBatchView>
  if (state.kind !== 'ready') return <section><StateBlock state={state} subject={T.subjectBatch} onRetry={() => void review.refetch()} /></section>
  const batch = state.data
  const shownBatch = attempt.kind === 'decided' ? attempt.result.batch : batch
  const incomplete = isCariApplicationIncomplete(batch)

  async function send(command: Command, key: string) {
    setAttempt({ kind: 'sending', command, key })
    const snapshot = boundary.capture()
    const outcome = command.kind === 'decide'
      ? await decideCariOpeningBatch(companyId, batchId, command.decision, key)
      : await excludeCariOpeningBatchLines(companyId, batchId, command.exclusion, key)
    if (outcome.type === 'applied') {
      setAttempt({ kind: 'decided', result: outcome.response, replayed: outcome.replayed })
      onDecided()
      return
    }
    if (outcome.type === 'unknown') { setAttempt({ kind: 'unknown', command, key }); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setAttempt({ kind: 'refused', message: cariOpeningProblemText(outcome.status, outcome.code), issues: outcome.issues })
    // The batch may have changed (an approval that stopped while applying): read it again and refresh the queue.
    void review.refetch()
    onDecided()
  }

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    void send({ kind: 'decide', decision: { approve, expectedVersion: batch.version, contentSha256: batch.contentSha256,
      reason: approve || trimmed === '' ? null : trimmed } }, globalThis.crypto.randomUUID())
  }

  function exclude(lineNumbers: readonly number[], excludeReason: string, version: number) {
    void send({ kind: 'exclude', exclusion: { expectedVersion: version, contentSha256: batch.contentSha256, lineNumbers,
      reason: excludeReason } }, globalThis.crypto.randomUUID())
  }

  const busy = attempt.kind === 'sending' || attempt.kind === 'unknown' || attempt.kind === 'decided'
  return <section aria-label={T.statusTitle}>
    <h2>{T.statusTitle}</h2>
    <CariOpeningBatchFacts batch={shownBatch} />
    {attempt.kind === 'decided'
      ? <p className={styles.successCard} role="status">
        {decidedText(attempt.result)}{attempt.replayed ? ` ${T.decisionReplay}` : ''}
      </p>
      : incomplete
        ? <div className={styles.warningCard}>
          <h3>{T.incompleteTitle}</h3>
          <p>{T.incompleteDetail(batch.appliedLines, batch.lineCount - batch.excludedLines)}</p>
          <div className={styles.actions}>
            <button type="button" disabled={busy} onClick={() => decide(true)}>{attempt.kind === 'sending' ? T.deciding : T.continueAction}</button>
          </div>
          <PendingLines companyId={companyId} namespace={namespace} batch={batch} busy={busy} onExclude={exclude} />
        </div>
        : batch.status === 'Submitted' ? <>
          <label>{T.rejectReasonLabel}
            <textarea value={reason} maxLength={500} disabled={busy} onChange={(event) => setReason(event.target.value)} />
          </label>
          <div className={styles.actions}>
            <button type="button" disabled={busy} onClick={() => decide(true)}>{sendingDecision(attempt, true) ? T.deciding : T.approveAction}</button>
            <button type="button" className={styles.secondary} disabled={busy} onClick={() => decide(false)}>
              {sendingDecision(attempt, false) ? T.deciding : T.rejectAction}
            </button>
          </div>
        </> : null}
    {attempt.kind === 'unknown'
      ? <div className={styles.warningCard} role="alert"><p>{T.unknownOutcome}</p>
        <button type="button" onClick={() => void send(attempt.command, attempt.key)}>{T.resendAction}</button></div>
      : null}
    {attempt.kind === 'refused' ? <>
      <p className={styles.error} role="alert">{attempt.message}</p>
      {attempt.issues.length === 0 ? null : <CariOpeningIssueTable issues={attempt.issues} label={T.refusedLinesTitle} />}
    </> : null}
    <CariOpeningBatchLinesPanel companyId={companyId} namespace={namespace} batch={shownBatch} forDecision />
  </section>
}

function sendingDecision(attempt: Attempt, approve: boolean): boolean {
  return attempt.kind === 'sending' && attempt.command.kind === 'decide' && attempt.command.decision.approve === approve
}

/**
 * YOL-D55: the pending lines of an incomplete approval with what blocks each now. The approver selects blocked lines (a
 * line nothing blocks waits for the next continuation and cannot be selected), writes a reason and excludes them; the rest
 * is applied at once. A block that meets another visible card links to it.
 */
function PendingLines({ companyId, namespace, batch, busy, onExclude }: {
  readonly companyId: string; readonly namespace: string; readonly batch: CariOpeningBatchView; readonly busy: boolean
  readonly onExclude: (lineNumbers: readonly number[], reason: string, version: number) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [selected, setSelected] = useState<readonly number[]>([])
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const pending = useQuery({
    queryKey: ['cari-opening-batch-pending-lines', namespace, batch.batchId, batch.version, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCariOpeningBatchPendingLines(companyId, batch.batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (pending.isPending ? { kind: 'initial-loading' } : classifyOutcome(pending.data ?? { type: 'malformed' })) as RemoteViewState<CariOpeningBatchPendingLines>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.pendingSubject} onRetry={() => void pending.refetch()} />
  const lines = state.data

  function toggle(line: number) {
    setSelected((current) => current.includes(line) ? current.filter((item) => item !== line) : [...current, line].sort((a, b) => a - b))
  }

  function submit() {
    const trimmed = reason.trim()
    // A selection made before a refresh keeps only the lines still blocked now.
    const chosen = selected.filter((number) => lines.items.some((line) => line.lineNumber === number && line.blocks.length > 0))
    if (chosen.length === 0 || trimmed === '') { setHint(true); return }
    setHint(false)
    onExclude(chosen, trimmed, lines.version)
  }

  return <section aria-label={T.pendingTitle}>
    <h4>{T.pendingTitle}</h4>
    <p>{T.pendingIntro}</p>
    <div className={styles.tableWrap}><table aria-label={T.pendingTitle}><thead><tr>
      <th scope="col">{T.selectColumn}</th><th scope="col">{T.lineColumn}</th><th scope="col">{T.legalNameColumn}</th>
      <th scope="col">{T.taxIdColumn}</th><th scope="col">{T.sourceColumn}</th><th scope="col">{T.actionNameColumn}</th>
      <th scope="col">{T.blockColumn}</th>
    </tr></thead><tbody>
      {lines.items.map((line) => <tr key={line.lineNumber}>
        <td><input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={selected.includes(line.lineNumber)}
          disabled={busy || line.blocks.length === 0} onChange={() => toggle(line.lineNumber)} /></td>
        <td>{line.lineNumber}</td><td>{line.legalName}</td><td className={styles.mono}>{line.taxIdentityNumber ?? T.noTaxIdentity}</td>
        <td>{`${line.sourceSystem} · ${line.sourceId}`}</td><td>{CARI_OPENING_ACTION_TEXT[line.action]}</td>
        <td>{line.blocks.length === 0 ? T.noBlock : <ul>{line.blocks.map((block) => <li key={`${block.field}:${block.code}`}>
          {`${cariOpeningFieldText(block.field)}: ${cariOpeningIssueText(block.code)}`}
          {block.conflictPartyId === null || block.conflictPartyCode === null ? null : <> <Link
            to={`/cari/${encodeURIComponent(block.conflictPartyId)}`}>{T.openConflictParty(block.conflictPartyCode)}</Link></>}
        </li>)}</ul>}</td>
      </tr>)}
    </tbody></table></div>
    <label>{T.excludeReasonLabel}
      <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
    </label>
    {hint ? <p className={styles.error} role="alert">{T.excludeNeedsSelection}</p> : null}
    <div className={styles.actions}>
      <button type="button" className={styles.secondary} disabled={busy} onClick={submit}>{T.excludeAction}</button>
    </div>
  </section>
}
