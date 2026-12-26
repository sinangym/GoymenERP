/**
 * SAT-D539 — closing the unshipped remainder of a partly shipped instruction, with a required reason. The same attempt and
 * idempotency shape as the instruction cancel; whether the close is allowed (and the permission) is the server's.
 */

import { useLayoutEffect, useRef, useState } from 'react'
import { closeRemainder } from './api'
import {
  CANCEL_REASON_MAX,
  INSTRUCTION_STATUS,
  SHARE_KIND,
  type CancelInstructionRequest,
  type InstructionDetail,
  type InstructionMutation,
} from './contract'
import {
  abandon,
  applyOutcome,
  attemptBinding,
  beginSend,
  decideSubmit,
  generateAttemptKey,
  isOutcomeStillUnknown,
  liveSnapshot,
  type AttemptSnapshot,
  type AttemptState,
} from './instructionAttempt'
import { commandNotice, refusalMovesRecord } from './instructionAttemptNotice'
import { recallInstructionAttempt, rememberInstructionAttempt } from './pendingInstructionAttempts'
import { INSTRUCTION_CLOSE_TEXT as T, INSTRUCTION_DETAIL_TEXT } from './logisticsText'
import type { ShellState } from '../shell/shellState'
import styles from './LogisticsPages.module.css'

interface CloseValues {
  readonly reason: string
}

const closeScope = (instructionId: string) => `logistics.instruction.close:${instructionId}`

export function InstructionCloseCommand({
  shell,
  detail,
  companyId,
  onRecorded,
}: {
  readonly shell: ShellState
  readonly detail: InstructionDetail
  readonly companyId: string
  readonly onRecorded: () => void
}) {
  const { instruction } = detail
  const scope = closeScope(instruction.id)
  const slot = attemptBinding(shell, scope)
  const [initial] = useState(() => recallInstructionAttempt<CancelInstructionRequest, CloseValues>(slot))
  const [reason, setReason] = useState(() => initial?.values.reason ?? '')
  // A remembered attempt that is still open reopens the form with the reason it was sent with.
  const [open, setOpen] = useState(() => initial !== null && initial.attempt.phase !== 'completed' && initial.attempt.phase !== 'idle')
  const [error, setError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState<AttemptState<CancelInstructionRequest, InstructionMutation>>(() => initial?.attempt ?? { phase: 'idle' })
  const attemptRef = useRef(attempt)
  useLayoutEffect(() => {
    attemptRef.current = attempt
  }, [attempt])

  async function send(snapshot: AttemptSnapshot<CancelInstructionRequest>) {
    const previous = attemptRef.current
    const inFlight = beginSend<CancelInstructionRequest, InstructionMutation>(snapshot)
    attemptRef.current = inFlight
    setAttempt(inFlight)
    const values: CloseValues = { reason: snapshot.payload.reason }
    rememberInstructionAttempt(snapshot.binding, inFlight, values)
    const outcome = await closeRemainder(snapshot.payload, {
      idempotencyKey: snapshot.key,
      companyId: snapshot.companyId,
      instructionId: instruction.id,
    })
    const next = applyOutcome(inFlight, snapshot, attemptBinding(shell, scope), outcome, previous)
    attemptRef.current = next
    setAttempt(next)
    rememberInstructionAttempt(snapshot.binding, next, values)
    if (next.phase === 'completed') {
      setOpen(false)
      setReason('')
    }
    if (next.phase === 'completed' || refusalMovesRecord(next)) onRecorded()
  }

  function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    const trimmed = reason.trim()
    if (trimmed.length === 0 || trimmed.length > CANCEL_REASON_MAX) {
      setError(T.reasonRequired)
      return
    }
    setError(null)
    const binding = attemptBinding(shell, scope)
    if (binding === null) return
    // A completed attempt never blocks a later one: it starts afresh (new key).
    const current: AttemptState<CancelInstructionRequest, InstructionMutation> =
      attemptRef.current.phase === 'completed' ? { phase: 'idle' } : attemptRef.current
    const decision = decideSubmit(
      current,
      { path: `${instruction.id}/close-remainder`, binding, companyId, payload: { expectedVersion: instruction.version, reason: trimmed } },
      generateAttemptKey,
    )
    if (decision.type !== 'send') return
    void send(decision.snapshot)
  }

  function retry() {
    const live = liveSnapshot(attemptRef.current)
    if (live === null || attemptRef.current.phase === 'submitting') return
    void send(live)
  }

  function leave() {
    const next = abandon(attemptRef.current)
    attemptRef.current = next
    setAttempt(next)
    if (next.phase !== 'idle' && slot !== null) rememberInstructionAttempt(slot, next, { reason })
  }

  const notice = commandNotice(attempt)
  const frozen = attempt.phase === 'submitting' || isOutcomeStillUnknown(attempt)
  // Only a partly shipped Issued instruction has a remainder to close; the server decides the rest (contract processing).
  const offer = instruction.status === INSTRUCTION_STATUS.issued && instruction.closedAtUtc === null
    && detail.shares.some((share) => share.kind === SHARE_KIND.shipped)
    && detail.lines.some((line) => line.shipped !== line.instructed)
  if (!offer && notice === null) return null
  const reasonId = 'logistics-instruction-close-form-reason'
  return (
    <section className={styles.section} aria-labelledby="logistics-instruction-close-heading" data-testid="logistics-instruction-close">
      <h2 id="logistics-instruction-close-heading">{T.heading}</h2>
      {notice === null ? null : (
        <div className={styles.notice} data-tone={notice.tone} role={notice.live === 'assertive' ? 'alert' : 'status'} aria-live={notice.live}>
          <p data-testid="logistics-instruction-close-notice">{notice.message}</p>
          {notice.actions.length > 0 ? (
            <div className={styles.actions}>
              <button type="button" className={styles.secondaryButton} onClick={retry}>
                {INSTRUCTION_DETAIL_TEXT.command.retry}
              </button>
              <button type="button" className={styles.linkButton} onClick={leave}>
                {INSTRUCTION_DETAIL_TEXT.command.abandon}
              </button>
            </div>
          ) : null}
        </div>
      )}
      {offer ? (
        <>
          <p className={styles.muted}>{T.note}</p>
          {open ? null : (
            <div className={styles.actions}>
              <button type="button" className={styles.secondaryButton} disabled={frozen} onClick={() => setOpen(true)}
                data-testid="logistics-instruction-close-open">
                {T.cancel}
              </button>
            </div>
          )}
        </>
      ) : null}
      {offer && open ? (
        <form onSubmit={onSubmit} noValidate data-testid="logistics-instruction-close-form">
          <fieldset disabled={frozen} className={styles.fieldset}>
            <legend>{T.cancel}</legend>
            <label htmlFor={reasonId}>{T.reasonLabel}</label>
            <br />
            <textarea id={reasonId} value={reason} maxLength={CANCEL_REASON_MAX} rows={2} cols={48}
              aria-invalid={error !== null} aria-describedby={error === null ? undefined : `${reasonId}-error`}
              onChange={(event) => setReason(event.target.value)} data-testid="logistics-instruction-close-reason-input" />
            {error === null ? null : (
              <p id={`${reasonId}-error`} role="alert" className={styles.fieldError}>
                {error}
              </p>
            )}
            <div className={styles.actions}>
              <button type="submit" className={styles.primaryButton} data-testid="logistics-instruction-close-confirm">
                {T.confirm}
              </button>
              <button type="button" className={styles.linkButton} onClick={() => { setOpen(false); setError(null) }}
                data-testid="logistics-instruction-close-dismiss">
                {T.dismiss}
              </button>
            </div>
          </fieldset>
        </form>
      ) : null}
    </section>
  )
}
