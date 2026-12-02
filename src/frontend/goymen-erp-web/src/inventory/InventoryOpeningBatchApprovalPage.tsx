import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { decideOpeningBatch, fetchOpeningBatchForReview, fetchOpeningBatchQueue, type OpeningBatchDecision } from './openingBatchApi'
import type { OpeningBatchDecisionResult, OpeningBatchQueue, OpeningBatchView } from './openingBatchContract'
import { OpeningBatchFacts } from './OpeningBatchFacts'
import { OPENING_BATCH_TEXT as T, openingBatchProblemText } from './openingBatchText'
import styles from './inventory.module.css'

/**
 * P2-b (YOL-D51): the approver's queue under `inventory.opening-stock.approve`. The approver opens one waiting batch on
 * the review route and approves or rejects the whole file at the version and hash shown; the server refuses a decision
 * by the submitter, a stale version and a changed hash.
 */
export function InventoryOpeningBatchApprovalPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <OpeningBatchApprovals key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function OpeningBatchApprovals({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const [selected, setSelected] = useState<string | null>(null)
  const queue = useQuery({
    queryKey: ['inventory-opening-batch-queue', namespace, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null,
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningBatchQueue(companyId!, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  if (companyId === null || namespace === null) {
    return <div className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject="açılış partisi onayları" /></div>
  }
  const state = (queue.isPending ? { kind: 'initial-loading' } : classifyOutcome(queue.data ?? { type: 'malformed' })) as RemoteViewState<OpeningBatchQueue>
  return <div className={styles.page}>
    <header className={styles.header}><div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.queueTitle}</h1></div></header>
    <p>{T.queueIntro}</p>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject="açılış partisi onayları" onRetry={() => void queue.refetch()} />
      : state.data.items.length === 0
        ? <p role="status">{T.queueEmpty}</p>
        : <div className={styles.tableWrap}><table aria-label={T.queueTitle}><thead><tr><th scope="col">{T.fileNameLabel}</th><th scope="col">{T.countedOnLabel}</th><th scope="col">{T.linesLabel}</th><th scope="col">{T.totalKgLabel}</th><th scope="col">{T.submittedAtLabel}</th><th scope="col">{T.actionColumn}</th></tr></thead><tbody>
          {state.data.items.map((item) => <tr key={item.batchId}>
            <td>{item.fileName}</td><td>{item.countedOn}</td><td>{item.lineCount}</td><td>{item.totalKg}</td><td>{item.submittedAtUtc}</td>
            <td><button type="button" aria-pressed={selected === item.batchId} onClick={() => setSelected(item.batchId)}>{T.reviewAction}</button></td>
          </tr>)}
        </tbody></table></div>}
    {selected === null ? null
      : <OpeningBatchReview key={selected} companyId={companyId} namespace={namespace} batchId={selected}
        onDecided={() => void queue.refetch()} />}
  </div>
}

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly decision: OpeningBatchDecision; readonly key: string }
  | { readonly kind: 'unknown'; readonly decision: OpeningBatchDecision; readonly key: string }
  | { readonly kind: 'refused'; readonly message: string }
  | { readonly kind: 'decided'; readonly result: OpeningBatchDecisionResult; readonly replayed: boolean }

function OpeningBatchReview({ companyId, namespace, batchId, onDecided }: {
  readonly companyId: string; readonly namespace: string; readonly batchId: string; readonly onDecided: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [reason, setReason] = useState('')
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const review = useQuery({
    queryKey: ['inventory-opening-batch-review', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningBatchForReview(companyId, batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (review.isPending ? { kind: 'initial-loading' } : classifyOutcome(review.data ?? { type: 'malformed' })) as RemoteViewState<OpeningBatchView>
  if (state.kind !== 'ready') return <section><StateBlock state={state} subject="açılış partisi" onRetry={() => void review.refetch()} /></section>
  const batch = state.data

  async function send(decision: OpeningBatchDecision, key: string) {
    setAttempt({ kind: 'sending', decision, key })
    const snapshot = boundary.capture()
    const outcome = await decideOpeningBatch(companyId, batchId, decision, key)
    if (outcome.type === 'applied') {
      setAttempt({ kind: 'decided', result: outcome.response, replayed: outcome.replayed })
      onDecided()
      return
    }
    if (outcome.type === 'unknown') { setAttempt({ kind: 'unknown', decision, key }); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setAttempt({ kind: 'refused', message: openingBatchProblemText(outcome.status, outcome.code) })
  }

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    void send({ approve, expectedVersion: batch.version, contentSha256: batch.contentSha256, reason: trimmed === '' ? null : trimmed },
      globalThis.crypto.randomUUID())
  }

  const locked = attempt.kind === 'sending' || attempt.kind === 'unknown' || attempt.kind === 'decided' || batch.status !== 'Submitted'
  return <section aria-label={T.statusTitle}>
    <h2>{T.statusTitle}</h2>
    <OpeningBatchFacts batch={attempt.kind === 'decided' ? attempt.result.batch : batch} />
    {attempt.kind === 'decided'
      ? <p className={styles.successCard} role="status">
        {attempt.result.batch.status === 'Approved' ? T.approvedResult(attempt.result.recordedPieces) : T.rejectedResult}
        {attempt.replayed ? ` ${T.decisionReplay}` : ''}
      </p>
      : <>
        <label>{T.rejectReasonLabel}
          <textarea value={reason} maxLength={500} disabled={locked} onChange={(event) => setReason(event.target.value)} />
        </label>
        <div className={styles.actions}>
          <button type="button" disabled={locked} onClick={() => decide(true)}>{attempt.kind === 'sending' && attempt.decision.approve ? T.deciding : T.approveAction}</button>
          <button type="button" className={styles.secondary} disabled={locked} onClick={() => decide(false)}>
            {attempt.kind === 'sending' && !attempt.decision.approve ? T.deciding : T.rejectAction}
          </button>
        </div>
      </>}
    {attempt.kind === 'unknown'
      ? <div className={styles.warningCard} role="alert"><p>{T.unknownOutcome}</p>
        <button type="button" onClick={() => void send(attempt.decision, attempt.key)}>{T.resendAction}</button></div>
      : null}
    {attempt.kind === 'refused' ? <p className={styles.error} role="alert">{attempt.message}</p> : null}
  </section>
}
