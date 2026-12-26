/**
 * KT-16 / YOL-D153 — "Finans reddiyle kapat" on the customer return detail (S-10).
 *
 *  - Read for every reader of an approved or closed return: Finance's reading (as the closure would see it), the physical
 *    arrival of the goods ("Bilinmiyor" while the Logistics read is not bound — shown, never guessed) and, once closed, the
 *    record ("Finans reddetti, kapatıldı": who, when, why, Finance's refusal code).
 *  - The command is offered only to the return approver (`sales.returns.approve`, the approval control) and only while Finance's
 *    reading is a permanent refusal; the server decides everything again (second person, this version, the reason).
 *  - The reason is required; a blank one is refused before sending. One idempotent attempt per snapshot (the return commands').
 */
import { useId, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { FINANCE_CLOSURE_QUERY, closeCustomerReturnAfterFinanceRefusal, fetchCustomerReturnFinanceClosure, type CustomerReturnMutation } from './customerReturnApi'
import { CUSTOMER_RETURN_REASON_MAX, type CustomerReturnView } from './customerReturnContract'
import { CUSTOMER_RETURN_FINANCE_CLOSURE_TEXT as T } from './customerReturnText'
import { customerReturnNotice } from './customerReturnNotice'
import { SALES_CUSTOMER_RETURN_APPROVE_CAPABILITY } from './capabilities'
import { usePoolAttempt } from './poolAttempt'
import { PoolAttemptNotice } from './SalesPoolShared'
import { formatInstant } from './format'
import { classifyOutcome } from '../shell/uiState'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import styles from './SalesPool.module.css'

interface ClosureBody {
  readonly expectedVersion: string
  readonly reason: string
}

export function SalesCustomerReturnFinanceClosure({ view, onReread }: { readonly view: CustomerReturnView; readonly onReread: () => void }) {
  if (view.state !== 'Approved' && view.state !== 'FinanceRefusedClosed') return null
  return <FinanceClosure view={view} onReread={onReread} />
}

function FinanceClosure({ view, onReread }: { readonly view: CustomerReturnView; readonly onReread: () => void }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const headingId = useId()
  const reasonId = useId()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const [reason, setReason] = useState('')
  const [localError, setLocalError] = useState<string | null>(null)

  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, FINANCE_CLOSURE_QUERY, view.id, view.version],
    enabled: namespace !== null && companyId !== null,
    gcTime: 0,
    staleTime: 0,
    retry: false,
    refetchOnWindowFocus: false,
    placeholderData: () => undefined,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCustomerReturnFinanceClosure(view.id, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return signal.aborted ? { type: 'fence-stale' as const } : outcome
    },
  })

  const attempt = usePoolAttempt<ClosureBody, CustomerReturnMutation>(
    `sales.customer-return.finance-closure:${view.id}`,
    (snapshot) => closeCustomerReturnAfterFinanceRefusal(view.id, snapshot.payload,
      { idempotencyKey: snapshot.key, companyId: snapshot.companyId }),
    (next) => {
      if (next.phase === 'completed' || (next.phase === 'failed' && next.failure === 'conflict')) {
        onReread()
        void query.refetch()
      }
    },
  )

  const notice = customerReturnNotice(attempt.state, {
    noun: T.subject,
    onRecord: true,
    blockedChange: attempt.blockedChange,
    completed: (result) => (result.isReplay ? T.replayed : T.completed),
    serviceCode: null,
  })
  const outcome = query.data
  const data = outcome?.type === 'ok-single' ? outcome.data : null
  const canClose = view.state === 'Approved' && hasCapability(shell, SALES_CUSTOMER_RETURN_APPROVE_CAPABILITY)
    && data !== null && data.financeReading === 'RefusedPermanent' && data.closure === null

  function start() {
    const trimmed = reason.trim()
    if (trimmed.length === 0) {
      setLocalError(T.reasonRequired)
      return
    }
    setLocalError(null)
    attempt.reset()
    attempt.submit(`${view.id}/finance-refusal-closure`, { expectedVersion: view.version, reason: trimmed })
  }

  return (
    <section className={styles.section} aria-labelledby={headingId} data-testid="customer-return-finance-closure">
      <h2 id={headingId}>{data?.closure != null ? T.recordHeading : T.heading}</h2>
      <PoolAttemptNotice attempt={attempt} notice={notice} testId="customer-return-finance-closure-notice" />
      {data === null ? (
        <StateBlock
          state={outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)}
          subject={T.subject}
          onRetry={() => void query.refetch()}
        />
      ) : (
        <>
          <dl className={styles.facts}>
            <div><dt>{T.finance}</dt><dd data-testid="customer-return-finance-reading">{T.reading[data.financeReading]}</dd></div>
            {data.financeRefusalCode === null ? null : (
              <div><dt>{T.refusalCode}</dt><dd data-testid="customer-return-finance-refusal-code">{data.financeRefusalCode}</dd></div>
            )}
            <div><dt>{T.physical}</dt><dd data-testid="customer-return-physical-receipt">{T.receipt[data.physicalReceipt]}</dd></div>
            {data.closure === null ? null : (
              <>
                <div><dt>{T.closedBy}</dt><dd data-testid="customer-return-finance-closed-by">{data.closure.closedBy}</dd></div>
                <div><dt>{T.closedAt}</dt><dd>{formatInstant(data.closure.closedAtUtc)}</dd></div>
                <div><dt>{T.reason}</dt><dd data-testid="customer-return-finance-closure-reason">{data.closure.reason}</dd></div>
              </>
            )}
          </dl>
          {canClose ? (
            <div className={styles.actions}>
              <p className={styles.muted}>{T.description}</p>
              {localError === null ? null : <p role="alert" className={styles.notice}>{localError}</p>}
              <label htmlFor={reasonId}>{T.reasonLabel}</label>
              <textarea id={reasonId} maxLength={CUSTOMER_RETURN_REASON_MAX} value={reason} disabled={attempt.frozen}
                onChange={(event) => setReason(event.target.value)} data-testid="customer-return-finance-closure-reason-input" />
              <Button type="button" variant="danger" disabled={attempt.frozen} onClick={start}
                data-testid="customer-return-finance-closure-submit">
                {T.submit}
              </Button>
            </div>
          ) : null}
        </>
      )}
    </section>
  )
}
