import { useCallback, useEffect, useId, useRef, useState } from 'react'
import type { PurchaseOrderRejection, PurchaseOrderSummary } from './contract'
import { resubmitPurchaseOrder, type OrderResubmissionOutcome } from './orderResubmissionApi'
import {
  pendingOrderResubmissionKey,
  recallPendingOrderResubmission,
  releasePendingOrderResubmission,
  reservePendingOrderResubmission,
  type PendingOrderResubmission,
} from './pendingResubmissionStore'
import { ORDER_REJECTION_TEXT as T, ORDER_RESUBMISSION_PROBLEM_TEXT } from './purchasingText'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { StatusIndicator } from '../ui/StatusIndicator'
import styles from './purchasing.module.css'

type Attempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'sending'; readonly snapshot: PendingOrderResubmission }
  | { readonly phase: 'unknown'; readonly snapshot: PendingOrderResubmission; readonly outcome: Extract<OrderResubmissionOutcome, { type: 'unknown' }> }
  | { readonly phase: 'applied'; readonly replayed: boolean }
  | { readonly phase: 'failed'; readonly status: number; readonly code: string | null }

export interface PurchaseOrderRejectionPanelProps {
  readonly sessionEpoch: number
  /** The query namespace and route entry this panel was opened in; a change drops any late answer. */
  readonly fenceKey: string
  readonly actorId: string | null
  readonly companyId: string
  readonly order: PurchaseOrderSummary
  /** The order's last rejection as the server answered it; undefined while the order carries no mark. */
  readonly rejection: PurchaseOrderRejection | undefined
  /** `purchasing.orders.create` (the resubmission's permission); the server re-measures it and the preparer rule on every call. */
  readonly canResubmit: boolean
  /** Re-reads the order after a definite answer (applied or 409). */
  readonly onSettled: () => Promise<unknown>
}

function newKey(): string {
  return globalThis.crypto.randomUUID()
}

/**
 * KLN-D130 (Sinan #1189 7698644929): the order's LAST rejection (who, when, why) as a "Reddedildi" banner, and the preparer's
 * explicit "Yeniden gönder" behind the order create capability. The command sends the displayed version with an
 * Idempotency-Key, keeps an unresolved attempt (same key and version) for an explicit resend, re-reads the order after a
 * definite answer and reports 401/403 to the auth boundary. Who may resubmit (only the preparer) is the server's decision.
 */
export function PurchaseOrderRejectionPanel({
  sessionEpoch, fenceKey, actorId, companyId, order, rejection, canResubmit, onSettled,
}: PurchaseOrderRejectionPanelProps) {
  const boundary = useAuthBoundary()
  const headingId = useId()
  const hintId = useId()
  const storeKey = pendingOrderResubmissionKey(sessionEpoch, actorId, companyId, order.id)
  const [attempt, setAttempt] = useState<Attempt>(() => {
    const recalled = canResubmit ? recallPendingOrderResubmission(storeKey) : null
    return recalled === null ? { phase: 'idle' } : { phase: 'unknown', snapshot: recalled, outcome: { type: 'unknown', reason: 'network-error' } }
  })
  const inFlight = useRef(false)
  const responseGeneration = useRef(0)
  useEffect(() => { inFlight.current = false; return () => { responseGeneration.current += 1 } }, [fenceKey])

  const send = useCallback(async (retry?: PendingOrderResubmission) => {
    if (inFlight.current || actorId === null) return
    if (retry === undefined && (rejection === undefined || order.status !== 'Draft')) return
    const snapshot: PendingOrderResubmission = retry ?? {
      actorId, companyId, orderId: order.id, expectedVersion: order.version, idempotencyKey: newKey(),
    }
    if (snapshot.actorId !== actorId || snapshot.companyId !== companyId || snapshot.orderId !== order.id) return
    inFlight.current = true
    const generation = ++responseGeneration.current
    reservePendingOrderResubmission(storeKey, snapshot)
    setAttempt({ phase: 'sending', snapshot })
    const security = boundary.capture()
    const result = await resubmitPurchaseOrder(companyId, snapshot.orderId, snapshot.expectedVersion, snapshot.idempotencyKey)
    if (responseGeneration.current !== generation) return
    inFlight.current = false
    if (result.type === 'failed' && (result.status === 401 || result.status === 403)) boundary.report(result.status, security)
    if (result.type === 'unknown') { setAttempt({ phase: 'unknown', snapshot, outcome: result }); return }
    releasePendingOrderResubmission(storeKey, snapshot.idempotencyKey)
    setAttempt(result.type === 'applied'
      ? { phase: 'applied', replayed: result.replayed }
      : { phase: 'failed', status: result.status, code: result.code })
    if (result.type === 'applied' || result.status === 409) await onSettled()
  }, [actorId, boundary, companyId, onSettled, order.id, order.status, order.version, rejection, storeKey])

  const notice = attempt.phase === 'applied'
    ? <p role="status" className={styles.success}>{attempt.replayed ? T.replayed : T.resubmitted}</p>
    : attempt.phase === 'failed'
      ? <p role="alert" className={styles.error}>{T.failed} ({attempt.code ?? attempt.status}). {attempt.code !== null
        && Object.hasOwn(ORDER_RESUBMISSION_PROBLEM_TEXT, attempt.code) ? `${ORDER_RESUBMISSION_PROBLEM_TEXT[attempt.code]} ` : ''}{attempt.status === 409 ? T.reread : ''}</p>
      : null
  const pending = attempt.phase === 'unknown' || attempt.phase === 'sending' ? attempt.snapshot : null
  if (rejection === undefined && pending === null) return notice

  const busy = attempt.phase === 'sending'
  return <>
    {notice}
    <section className={styles.warningCard} aria-labelledby={headingId} aria-busy={busy} data-testid="purchase-order-rejection">
      <h2 id={headingId}>{T.heading}</h2>
      <p><StatusIndicator tone="danger">{T.status}</StatusIndicator></p>
      {rejection === undefined ? null : <>
        <p>{T.note}</p>
        <dl className={styles.facts} data-testid="purchase-order-rejection-facts">
          <div><dt>{T.reason}</dt><dd>{rejection.reason}</dd></div>
          <div><dt>{T.rejectedBy}</dt><dd>{rejection.rejectedBy}</dd></div>
          <div><dt>{T.rejectedAt}</dt><dd><time dateTime={rejection.rejectedAtUtc}>{rejection.rejectedAtUtc}</time></dd></div>
        </dl>
      </>}
      {attempt.phase === 'unknown' ? <p role="alert" className={styles.warning}>{T.unknown}</p> : null}
      {pending !== null
        ? <Button type="button" variant="primary" disabled={busy} onClick={() => void send(pending)}>{busy ? T.resubmitting : T.retry}</Button>
        : canResubmit && actorId !== null && order.status === 'Draft'
          ? <>
            <p id={hintId} className={styles.hint}>{T.resubmitHint}</p>
            <Button type="button" variant="primary" aria-describedby={hintId} onClick={() => void send()}>{T.resubmit}</Button>
          </>
          : null}
    </section>
  </>
}
