import { useId, useLayoutEffect, useRef, useState } from 'react'
import { overdeliveryDecisions, overdeliveryDecisionScope, receiptIdentity, type OverdeliveryDecisionPayload, type PendingCommand } from './goodsReceiptAttempt'
import { decideGoodsReceiptOverdelivery } from './goodsReceiptBatchApi'
import { receivedQuantityOf, type GoodsReceiptBatch } from './goodsReceiptBatchContract'
import type { GoodsReceiptRequest, ReceiptLineUnitKind } from './goodsReceiptContract'
import type { ReceiptDeliverySlice, ReceiptOverdelivery } from './receiptOverdeliveryContract'
import { COST_CLASS_UNAVAILABLE, COST_CLASS_UNAVAILABLE_AT_APPROVAL_TEXT } from './receiptCostClass'
import { RECEIPT_OVERDELIVERY_OUTCOME_TEXT, RECEIPT_OVERDELIVERY_PROBLEM_TEXT, RECEIPT_OVERDELIVERY_TEXT as T } from './receiptOverdeliveryText'
import { overdeliveryBatchRequest, type OverdeliverySubmissionPhase } from './useOverdeliverySubmission'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import styles from './purchasing.module.css'

const MAXIMUM_REASON_LENGTH = 500
const VARIANCE_ACKNOWLEDGEMENT_REQUIRED = 'purchasing_goods_receipt_batch_variance_acknowledgement_required'

/** Expected / received / excess exactly as the server judged them; nothing is computed here. */
export function OverdeliveryFigures({ judged, received, testId }: {
  readonly judged: ReceiptOverdelivery
  readonly received: string
  readonly testId: string
}) {
  return <dl className={styles.facts} aria-label={T.figures} data-testid={testId} data-outcome={judged.outcome}>
    <div><dt>{T.expected}</dt><dd>{judged.expectedQuantity}</dd></div>
    <div><dt>{T.received}</dt><dd>{received}</dd></div>
    <div><dt>{T.excess}</dt><dd>{judged.excessQuantity} — {RECEIPT_OVERDELIVERY_OUTCOME_TEXT[judged.outcome]}</dd></div>
    <div><dt>{T.basis}</dt><dd>{judged.basis === 'DeliverySlice' ? T.basisSlice : T.basisLine}</dd></div>
    {judged.warningPercent !== undefined ? <div><dt>{T.thresholds}</dt><dd>%{judged.warningPercent} / %{judged.approvalPercent}</dd></div> : null}
  </dl>
}

/**
 * The delivery the single receipt refused because it needs the overdelivery approval: nothing was recorded. The user sees what is
 * expected and what arrived and sends the same delivery on as a one-label bulk receipt, which waits for the approver.
 */
export function OverdeliveryRequest({ refused, phase, unit, slice, lineRemaining, testId, onSend, onRetry }: {
  /** Null when only an unresolved submission is shown after a remount. */
  readonly refused: GoodsReceiptRequest | null
  readonly phase: OverdeliverySubmissionPhase
  readonly unit: ReceiptLineUnitKind | undefined
  readonly slice: ReceiptDeliverySlice | undefined
  readonly lineRemaining: string
  readonly testId: string
  readonly onSend: (request: ReturnType<typeof overdeliveryBatchRequest>) => void
  readonly onRetry: () => void
}) {
  if (phase.kind === 'done') {
    const { batch } = phase
    return <div className={styles.warningCard} data-testid={testId}>
      <p role="status">{batch.status === 'Posted' ? T.sentPosted : T.sentPending}</p>
      {batch.overdelivery !== undefined
        ? <OverdeliveryFigures judged={batch.overdelivery} received={receivedQuantityOf(batch)} testId={`${testId}-figures`} /> : null}
    </div>
  }
  if (phase.kind === 'sending') return <p role="status" data-testid={testId}>{T.sending}</p>
  if (phase.kind === 'unknown') return <div className={styles.warningCard} data-testid={testId}>
    <p role="alert">{T.unknown}</p>
    <Button type="button" onClick={onRetry}>{T.retry}</Button>
  </div>
  if (refused === null) return null
  const acknowledge = phase.kind === 'failed' && phase.code === VARIANCE_ACKNOWLEDGEMENT_REQUIRED
  return <div className={styles.warningCard} data-testid={testId}>
    <h4>{T.requestHeading}</h4>
    <p>{T.requestNote}</p>
    <dl className={styles.facts}>
      <div><dt>{T.expected}</dt><dd>{slice?.remainingQuantity ?? lineRemaining}</dd></div>
      <div><dt>{T.received}</dt><dd>{unit === 'Kilogram' ? refused.measuredQuantityKg : refused.acceptedQuantity}</dd></div>
    </dl>
    {unit === 'Kilogram' ? <p>{T.requestKilograms}</p> : null}
    {phase.kind === 'failed' ? <p role="alert" className={styles.error}>{acknowledge ? T.acknowledgeNeeded
      : (phase.code !== null && RECEIPT_OVERDELIVERY_PROBLEM_TEXT[phase.code]) || T.decisionFailed(phase.code ?? phase.status)}</p> : null}
    {unit === undefined ? <p>{T.requestUnitUnknown}</p> : unit === 'Measure' ? <p>{T.requestMeasure}</p>
      : <Button type="button" variant="primary" onClick={() => onSend(overdeliveryBatchRequest(refused, unit, acknowledge))}>
        {acknowledge ? T.sendAcknowledged : T.send}</Button>}
  </div>
}

export interface OverdeliveryDecisionGate {
  /** The published `purchasing.goods-receipts.approve-overdelivery` control; the server measures the permission again. */
  readonly canDecide: boolean
  readonly actorId: string
  readonly sessionEpoch: number
}
export interface OverdeliveryNotice { readonly tone: 'success' | 'error'; readonly text: string }

type DecisionPhase = 'idle' | 'sending' | 'unknown'

/**
 * AG-177 (ALS-D116): the separate overdelivery decision of a waiting bulk receipt. It never answers the kg variance. One decision
 * is in flight at a time; an unknown answer is resent with the same key and body. The server refuses the preparer, an old version
 * and a missing permission on every call.
 */
export function OverdeliveryDecision({ batch, gate, testId, onSettled }: {
  readonly batch: GoodsReceiptBatch
  readonly gate: OverdeliveryDecisionGate
  readonly testId: string
  readonly onSettled: (notice: OverdeliveryNotice) => void
}) {
  const boundary = useAuthBoundary()
  const reasonId = useId()
  const scope = overdeliveryDecisionScope(gate.sessionEpoch, gate.actorId, batch.companyId, batch.batchId)
  const [pending, setPending] = useState<PendingCommand<OverdeliveryDecisionPayload> | null>(() => overdeliveryDecisions.recall(scope))
  const [phase, setPhase] = useState<DecisionPhase>(pending === null ? 'idle' : 'unknown')
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string | null>(null)
  const inFlight = useRef(false)
  const generation = useRef(0)
  useLayoutEffect(() => {
    generation.current += 1
    return () => { generation.current += 1 }
  }, [scope])

  const waiting = batch.pendingDecisions?.includes('Overdelivery') === true
  if (!waiting && pending === null) return null

  async function send(attempt: PendingCommand<OverdeliveryDecisionPayload>) {
    if (inFlight.current || attempt.binding !== scope) return
    inFlight.current = true
    const live = generation.current
    const wasUnknown = pending !== null
    const security = boundary.capture()
    overdeliveryDecisions.reserve(attempt)
    setPending(attempt)
    setPhase('sending')
    const outcome = await decideGoodsReceiptOverdelivery(batch.companyId, batch.purchaseOrderId, batch.batchId, attempt.payload, attempt.key)
    if (generation.current !== live) return
    inFlight.current = false
    if (outcome.type === 'failed') boundary.report(outcome.status, security)
    if (outcome.type === 'unknown') { setPhase('unknown'); return }
    // A refused resend: the version check tells whether the first request was applied, so the batch is read again either way.
    overdeliveryDecisions.settle(attempt)
    setPending(null)
    setPhase('idle')
    if (outcome.type === 'applied') {
      onSettled({ tone: 'success', text: outcome.batch.status === 'Rejected' ? T.rejected
        : outcome.batch.status === 'Posted' ? T.approvedPosted : T.approvedPending })
      return
    }
    const known = outcome.code === COST_CLASS_UNAVAILABLE ? COST_CLASS_UNAVAILABLE_AT_APPROVAL_TEXT
      : outcome.code !== null && Object.hasOwn(RECEIPT_OVERDELIVERY_PROBLEM_TEXT, outcome.code)
      ? RECEIPT_OVERDELIVERY_PROBLEM_TEXT[outcome.code] : outcome.status === 403 ? T.permissionNeeded : T.decisionFailed(outcome.code ?? outcome.status)
    onSettled({ tone: 'error', text: wasUnknown && outcome.status === 409 ? RECEIPT_OVERDELIVERY_PROBLEM_TEXT.version_conflict : known })
  }

  function decide(approve: boolean) {
    if (pending !== null) return
    const text = reason.trim()
    if (!approve && text.length === 0) { setReasonError(T.reasonRequired); return }
    if (!approve && text.length > MAXIMUM_REASON_LENGTH) { setReasonError(T.reasonTooLong); return }
    setReasonError(null)
    void send({ binding: scope, key: receiptIdentity(), payload: { approve, expectedVersion: batch.version, reason: approve ? null : text } })
  }

  const own = batch.preparedBy === gate.actorId
  return <section className={styles.decisionCard} aria-label={T.decisionHeading} aria-busy={phase === 'sending'} data-testid={testId}>
    <h4>{T.decisionHeading}</h4>
    <p>{T.separate}</p>
    {pending !== null ? <>
      {phase === 'sending' ? <p role="status">{T.deciding}</p> : <>
        <p role="alert" className={styles.warning}>{T.decisionUnknown}</p>
        <Button type="button" onClick={() => void send(pending)}>{T.decisionRetry}</Button>
      </>}
    </> : !gate.canDecide ? <p>{T.permissionNeeded}</p>
      : own ? <p>{T.ownReceipt}</p>
        : <div className={styles.decisionReason}>
          <Button type="button" variant="primary" onClick={() => decide(true)}>{T.approve}</Button>
          <label htmlFor={reasonId}>{T.reason}</label>
          <textarea id={reasonId} rows={3} value={reason} aria-invalid={reasonError !== null}
            onChange={(event) => { setReason(event.target.value); setReasonError(null) }} />
          {reasonError !== null ? <p role="alert" className={styles.error}>{reasonError}</p> : null}
          <Button type="button" variant="danger" onClick={() => decide(false)}>{T.reject}</Button>
        </div>}
  </section>
}
