/**
 * SAT-D538 (Soru 12) — "Peşine çevir" on S-04 for an approved credit order. "Siparişi düzenleyebilen kişi çevirir": the command
 * is offered behind the existing header-edit control (`sales.orders.header.write`, SALES_HEADER_WRITE_CAPABILITY); there is no
 * name of its own. A recorded conversion is shown to every reader of the order.
 *
 *  - The recorded conversion is read first (under the draft read): a converted order shows its record ("Peşine çevrildi", who,
 *    when, why) and offers no command — there is no way back.
 *  - The reason is required; the screen refuses a blank one before sending and the server decides the rest (its 422).
 *  - "Araç yoldayken çevrilmez" is the server's reading of the Logistics owner inside the save: its 409 is shown in Turkish and
 *    the order is read again; the screen never guesses vehicles.
 *  - One idempotent attempt per snapshot (the user closure's rules): an unknown outcome keeps its key, a retry resends the same
 *    snapshot, and a recorded conversion re-reads the detail and the record.
 */
import { useEffect, useId, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchDraftCashConversion, sendDraftCashConversion } from './api'
import {
  APPROVAL_STATE,
  DRAFT_STATE,
  LIMITS,
  SALES_PROBLEM_CODE,
  type CashConversionRecord,
  type DraftCashConversionRequest,
  type DraftDetail,
  type DraftMutation,
} from './contract'
import {
  abandon,
  applyOutcome,
  beginSend,
  decideSubmit,
  generateOrderAttemptKey,
  isOutcomeStillUnknown,
  liveSnapshot,
  orderAttemptBinding,
  type OrderAttemptSnapshot,
  type OrderAttemptState,
} from './orderAttempt'
import { SALES_CAPABILITY, SALES_HEADER_WRITE_CAPABILITY } from './capabilities'
import { formatInstant } from './format'
import { CASH_CONVERSION_TEXT as T, problemCodeText } from './salesText'
import { contextKey, contextKeyString, hasCapability, type ShellState } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import styles from './SalesPages.module.css'

type ConversionAttempt = OrderAttemptState<DraftCashConversionRequest, DraftMutation>

const scopeOf = (draftId: string) => `sales.draft.cash-conversion:${draftId}`

export function SalesDraftCashConversion({
  shell,
  detail,
  companyId,
  onRecorded,
}: {
  readonly shell: ShellState
  readonly detail: DraftDetail
  readonly companyId: string
  readonly onRecorded: () => void
}) {
  // inceleme: the recorded conversion is shown to every reader of the order in EVERY state (shipped, closed included); the
  // command is offered only on a live approved order.
  if (companyId !== detail.draft.companyId || !hasCapability(shell, SALES_CAPABILITY.draftsDetail)) return null
  // SAT-D550: an order whose later change was rejected is converted on its last approved revision (Rev.N above 0 means one exists).
  const eligible = detail.draft.state === DRAFT_STATE && (detail.draft.approvalState === APPROVAL_STATE.approved
    || detail.draft.approvalState === APPROVAL_STATE.rejected && detail.draft.revision !== 'Rev.0')
  return (
    <CashConversionAction shell={shell} detail={detail} companyId={companyId} onRecorded={onRecorded}
      canConvert={eligible && hasCapability(shell, SALES_HEADER_WRITE_CAPABILITY)} />
  )
}

function CashConversionAction({
  shell,
  detail,
  companyId,
  onRecorded,
  canConvert,
}: {
  readonly shell: ShellState
  readonly detail: DraftDetail
  readonly companyId: string
  readonly onRecorded: () => void
  readonly canConvert: boolean
}) {
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const boundary = useAuthBoundary()
  const headingId = useId()
  const reasonId = useId()
  const [reason, setReason] = useState('')
  const [localError, setLocalError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<ConversionAttempt>({ phase: 'idle' })
  const attemptRef = useRef(attempt)

  useEffect(() => {
    attemptRef.current = attempt
  }, [attempt])

  // The recorded conversion, read afresh on every open: a converted order offers no command.
  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'sales-draft-cash-conversion', detail.draft.id, detail.draft.version],
    enabled: namespace !== null,
    gcTime: 0,
    staleTime: 0,
    retry: false,
    refetchOnWindowFocus: false,
    placeholderData: () => undefined,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchDraftCashConversion(detail.draft.id, companyId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return signal.aborted ? { type: 'fence-stale' as const } : outcome
    },
  })

  async function send(snapshot: OrderAttemptSnapshot<DraftCashConversionRequest>) {
    const previous = attemptRef.current
    const inFlight = beginSend<DraftCashConversionRequest, DraftMutation>(snapshot)
    attemptRef.current = inFlight
    setAttempt(inFlight)
    const outcome = await sendDraftCashConversion(snapshot.payload, {
      idempotencyKey: snapshot.key,
      companyId: snapshot.companyId,
      draftId: detail.draft.id,
    })
    const next = applyOutcome(inFlight, snapshot, orderAttemptBinding(shell, scopeOf(detail.draft.id)), outcome, previous)
    attemptRef.current = next
    setAttempt(next)
    if (next.phase === 'completed') {
      onRecorded()
      void query.refetch()
    } else if (next.phase === 'failed' && next.failure === 'conflict') {
      // The order moved, it is converted already or a vehicle is on its way: read again, never guessed.
      onRecorded()
      void query.refetch()
    }
  }

  function start() {
    const binding = orderAttemptBinding(shell, scopeOf(detail.draft.id))
    if (binding === null) return
    if (reason.trim().length === 0) {
      setLocalError(T.reasonRequired)
      return
    }
    setLocalError(null)
    const payload: DraftCashConversionRequest = { expectedVersion: detail.draft.version, reason }
    const decision = decideSubmit(
      attemptRef.current,
      { path: `${detail.draft.id}/cash-conversion`, binding, companyId, payload },
      generateOrderAttemptKey,
    )
    if (decision.type === 'send') void send(decision.snapshot)
  }

  function retry() {
    const snapshot = liveSnapshot(attemptRef.current)
    if (snapshot !== null && attemptRef.current.phase !== 'submitting') void send(snapshot)
  }

  function leave() {
    const next = abandon(attemptRef.current)
    attemptRef.current = next
    setAttempt(next)
  }

  const outcome = query.data
  const notice = conversionNotice(attempt)
  const record = outcome?.type === 'ok-single' ? outcome.data.cashConversion : null
  if (record !== null) return <CashConversionRecordView record={record} notice={notice} />
  // Only whoever may edit a live approved order is offered the command; a reader sees the record alone (nothing while not converted).
  if (!canConvert) return null

  const frozen = attempt.phase === 'submitting' || isOutcomeStillUnknown(attempt)
  const readable = outcome?.type === 'ok-single'
  return (
    <section className={styles.section} aria-labelledby={headingId} data-testid="sales-cash-conversion">
      <h2 id={headingId}>{T.heading}</h2>
      {notice === null ? null : (
        <p role={attempt.phase === 'failed' ? 'alert' : 'status'} className={styles.notice} data-testid="sales-cash-conversion-notice">
          {notice}
        </p>
      )}
      {isOutcomeStillUnknown(attempt) && attempt.phase !== 'submitting' ? (
        <div className={styles.actions}>
          <Button type="button" variant="secondary" onClick={retry}>{T.retry}</Button>
          <Button type="button" variant="ghost" className={styles.linkButton} onClick={leave}>{T.abandon}</Button>
        </div>
      ) : null}
      {readable ? (
        <>
          <p className={styles.muted}>{T.description}</p>
          <div className={styles.actions}>
            {localError === null ? null : <p role="alert" className={styles.notice}>{localError}</p>}
            <label htmlFor={reasonId}>{T.reasonLabel}</label>
            <textarea
              id={reasonId}
              maxLength={LIMITS.note}
              value={reason}
              disabled={frozen}
              onChange={(event) => setReason(event.target.value)}
              data-testid="sales-cash-conversion-reason"
            />
            <Button type="button" variant="danger" disabled={frozen} onClick={start} data-testid="sales-cash-conversion-submit">
              {T.submit}
            </Button>
          </div>
        </>
      ) : (
        <StateBlock
          state={outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)}
          subject={T.recordSubject}
          onRetry={() => void query.refetch()}
        />
      )}
    </section>
  )
}

function CashConversionRecordView({ record, notice }: { readonly record: CashConversionRecord; readonly notice: string | null }) {
  const headingId = useId()
  return (
    <section className={styles.section} aria-labelledby={headingId} data-testid="sales-cash-conversion-record">
      <h2 id={headingId}>{T.recordHeading}</h2>
      {notice === null ? null : <p role="status" className={styles.notice} data-testid="sales-cash-conversion-notice">{notice}</p>}
      <p className={styles.muted}>{T.recordNote}</p>
      <dl className={styles.facts}>
        <div><dt>{T.convertedBy}</dt><dd data-testid="sales-cash-conversion-by">{record.convertedBy}</dd></div>
        <div><dt>{T.convertedAt}</dt><dd>{formatInstant(record.convertedAtUtc)}</dd></div>
        <div><dt>{T.reason}</dt><dd data-testid="sales-cash-conversion-reason-text">{record.reason}</dd></div>
        <div><dt>{T.revision}</dt><dd>{record.revision}</dd></div>
      </dl>
    </section>
  )
}

function conversionNotice(attempt: ConversionAttempt): string | null {
  switch (attempt.phase) {
    case 'idle': return null
    case 'submitting': return T.submitting
    case 'unknown':
    case 'abandoned': return T.unknown
    case 'completed': return attempt.result.isReplay ? T.replayed : T.completed
    case 'failed': {
      const code = attempt.problem?.code ?? null
      const codeText = code === SALES_PROBLEM_CODE.versionConflict ? T.versionConflict : problemCodeText(code)
      const base = attempt.failure === 'unauthenticated' ? T.unauthenticated
        : attempt.failure === 'forbidden' ? T.forbidden
          : attempt.failure === 'not-found' ? T.notFound
            : attempt.failure === 'conflict' ? T.conflict
              : attempt.failure === 'validation' ? T.validation
                : T.unexpected
      return codeText === null ? base : `${base} ${codeText}`
    }
    default: return null
  }
}
