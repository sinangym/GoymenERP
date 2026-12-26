import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { isDateOnly } from '../finance/dateOnly'
import { claimOpenItemOpeningKey, releaseOpenItemOpeningKey } from '../finance/OpenItemOpeningBatchHttp'
import { useShellDispatch, useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { ACCOUNTING_CAPABILITY } from './capabilities'
import {
  fetchOpeningCutoff,
  openingCutoffProblemCode,
  sendOpeningCutoff,
  type OpeningCutoff,
  type OpeningCutoffCommand,
  type OpeningCutoffUnknownReason,
} from './openingCutoffApi'
import {
  OPENING_CUTOFF_TEXT as T,
  openingCutoffDay,
  openingCutoffInstant,
  openingCutoffProblemText,
} from './openingCutoffText'
import styles from './Accounting.module.css'

const DIRTY_SCOPE = 'accounting.opening-cutoff'
const SETUP_PENDING = 'organization.company.setup_pending'

/**
 * YOL-D259: the company's opening cut-off day. One person proposes a day, another approves it; a later change takes the same
 * two steps and the old day stays in force until the approval. Whether a day may change is the server's answer alone.
 */
export function OpeningCutoffPanel() {
  const shell = useShellState()
  const key = contextKey(shell)
  const context = shell.activeContext
  const canPropose = hasCapability(shell, ACCOUNTING_CAPABILITY.normalDraftCreate)
  const canApprove = hasCapability(shell, ACCOUNTING_CAPABILITY.normalDraftApprove)
  if (key === null || context === null || context.companyId === null || (context.scopeMode ?? 'single') !== 'single' ||
    (!canPropose && !canApprove)) return null
  const namespace = contextKeyString(key)
  // Remounted per context: one company's day or unanswered command never shows under another.
  return <Cutoff key={`${namespace}|${shell.routeEntryGeneration}`} namespace={namespace} generation={shell.routeEntryGeneration}
    companyId={context.companyId} actorId={context.userId}
    storeKey={shell.sessionBinding ? `goymen.accounting.opening-cutoff.v1:${shell.sessionBinding}:${context.userId}:${context.companyId}` : null}
    canPropose={canPropose} canApprove={canApprove} />
}

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending' }
  | { readonly kind: 'unknown'; readonly command: OpeningCutoffCommand; readonly key: string; readonly reason: OpeningCutoffUnknownReason }
  | { readonly kind: 'refused'; readonly message: string }
  | { readonly kind: 'done'; readonly message: string }

interface CutoffProps {
  readonly namespace: string
  readonly generation: number
  readonly companyId: string
  readonly actorId: string
  readonly storeKey: string | null
  readonly canPropose: boolean
  readonly canApprove: boolean
}

function Cutoff({ namespace, generation, companyId, actorId, storeKey, canPropose, canApprove }: CutoffProps) {
  const boundary = useAuthBoundary()
  const dispatch = useShellDispatch()
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const shown = useRef(true)
  const busy = attempt.kind === 'sending' || attempt.kind === 'unknown'
  useEffect(() => {
    shown.current = true
    return () => { shown.current = false }
  }, [])
  useEffect(() => { dispatch({ type: busy ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: DIRTY_SCOPE }) }, [busy, dispatch])
  useEffect(() => () => dispatch({ type: 'DIRTY_CLEAR', scope: DIRTY_SCOPE }), [dispatch])

  const read = useQuery({
    queryKey: ['opening-cutoff', namespace, generation],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningCutoff(companyId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const setupPending = read.data?.type === 'http' && read.data.status === 409 && openingCutoffProblemCode(read.data.body) === SETUP_PENDING
  const state = (read.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(read.data ?? { type: 'malformed' })) as RemoteViewState<OpeningCutoff>

  /** `knownKey` is the command's own key when its outcome was unknown: the server answers it once. */
  async function send(command: OpeningCutoffCommand, knownKey: string | null) {
    const key = knownKey ?? claimOpenItemOpeningKey(storeKey, JSON.stringify(command))
    setAttempt({ kind: 'sending' })
    const snapshot = boundary.capture()
    const outcome = await sendOpeningCutoff(companyId, command, key)
    if (outcome.type !== 'unknown') releaseOpenItemOpeningKey(storeKey, key)
    if (!shown.current) return
    if (outcome.type === 'unknown') {
      setAttempt({ kind: 'unknown', command, key, reason: outcome.reason })
      return
    }
    if (outcome.type === 'failed') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setAttempt({ kind: 'refused', message: openingCutoffProblemText(outcome.status, outcome.code, outcome.dependence) })
    } else {
      setAttempt({ kind: 'done',
        message: outcome.replayed ? T.replayed : command.kind === 'propose' ? T.proposedResult : T.approvedResult })
    }
    await read.refetch()
  }

  return <section aria-labelledby="opening-cutoff-title">
    <h2 id="opening-cutoff-title">{T.title}</h2>
    <p className={styles.help}>{T.intro}</p>
    {attempt.kind === 'sending' ? <p role="status">{T.sending}</p> : null}
    {attempt.kind === 'done' ? <p role="status" className={styles.noticeOk}>{attempt.message}</p> : null}
    {attempt.kind === 'refused' ? <p role="alert" className={styles.noticeError}>{attempt.message}</p> : null}
    {attempt.kind === 'unknown' ? <div role="alert" className={styles.noticeWarn}>
      <p>{attempt.reason === 'offline' ? T.offlineOutcome : T.unknownOutcome}</p>
      <Button type="button" onClick={() => void send(attempt.command, attempt.key)}>{T.resendAction}</Button>
    </div> : null}
    {setupPending ? <p role="note">{T.setupPending}</p>
      : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void read.refetch()} />
        : <>
          <Current cutoff={state.data} actorId={actorId} />
          {state.data.pendingCutoffDate === null ? null
            : <Approval key={state.data.version} pending={state.data.pendingCutoffDate} own={same(state.data.proposedByUserId, actorId)}
              canApprove={canApprove} busy={busy} onApprove={(cutoffDate) =>
                void send({ kind: 'approve', cutoffDate, expectedVersion: state.data.version }, null)} />}
          {canPropose ? <Proposal key={`propose-${state.data.version}`} cutoff={state.data} busy={busy} onPropose={(cutoffDate) =>
            void send({ kind: 'propose', cutoffDate, expectedVersion: state.data.version }, null)} /> : null}
        </>}
  </section>
}

const same = (left: string | null, right: string) => left !== null && left.toLowerCase() === right.toLowerCase()

function Current({ cutoff, actorId }: { readonly cutoff: OpeningCutoff; readonly actorId: string }) {
  const by = (userId: string | null, at: string | null) =>
    at === null ? '' : `${same(userId, actorId) ? T.you : T.other}, ${openingCutoffInstant(at)}`
  return <>
    {cutoff.cutoffDate === null ? <p>{T.notSet}</p> : null}
    <dl>
      {cutoff.cutoffDate === null ? null : <>
        <dt>{T.effectiveLabel}</dt><dd>{openingCutoffDay(cutoff.cutoffDate)}</dd>
        <dt>{T.approvedLabel}</dt><dd>{by(cutoff.approvedByUserId, cutoff.approvedAtUtc)}</dd>
      </>}
      {cutoff.pendingCutoffDate === null ? null : <>
        <dt>{T.pendingLabel}</dt><dd>{openingCutoffDay(cutoff.pendingCutoffDate)}</dd>
        <dt>{T.proposedLabel}</dt><dd>{by(cutoff.proposedByUserId, cutoff.proposedAtUtc)}</dd>
      </>}
    </dl>
    {cutoff.cutoffDate !== null && cutoff.pendingCutoffDate !== null ? <p>{T.changeWaits}</p> : null}
  </>
}

function Approval({ pending, own, canApprove, busy, onApprove }: {
  readonly pending: string; readonly own: boolean; readonly canApprove: boolean; readonly busy: boolean
  readonly onApprove: (cutoffDate: string) => void
}) {
  const [asking, setAsking] = useState(false)
  const day = openingCutoffDay(pending)
  if (own) return <p role="note">{T.ownProposal}</p>
  if (!canApprove) return <p role="note">{T.waitsForApprover}</p>
  if (!asking) return <Button type="button" variant="primary" disabled={busy} onClick={() => setAsking(true)}>{T.approveAction(day)}</Button>
  return <div role="group" aria-label={T.approveAction(day)}>
    <p>{T.approveConfirmText(day)}</p>
    <div className={styles.actions}>
      <Button type="button" variant="primary" disabled={busy} onClick={() => onApprove(pending)}>{T.approveConfirm}</Button>
      <Button type="button" disabled={busy} onClick={() => setAsking(false)}>{T.cancel}</Button>
    </div>
  </div>
}

function Proposal({ cutoff, busy, onPropose }: {
  readonly cutoff: OpeningCutoff; readonly busy: boolean; readonly onPropose: (cutoffDate: string) => void
}) {
  const [day, setDay] = useState('')
  const [invalid, setInvalid] = useState(false)
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (busy) return
    setInvalid(!isDateOnly(day))
    if (isDateOnly(day)) onPropose(day)
  }
  return <form onSubmit={submit} className={styles.form} noValidate>
    {cutoff.pendingCutoffDate === null ? null : <p className={styles.help}>{T.replaceHint}</p>}
    <label>{T.dayLabel}<input type="date" value={day} disabled={busy} aria-invalid={invalid}
      aria-describedby={invalid ? 'opening-cutoff-day-error' : undefined} onChange={(event) => setDay(event.target.value)} /></label>
    {invalid ? <p id="opening-cutoff-day-error" role="alert">{T.dayRequired}</p> : null}
    <Button type="submit" disabled={busy}>
      {cutoff.pendingCutoffDate !== null ? T.replaceAction : cutoff.cutoffDate !== null ? T.changeAction : T.proposeAction}
    </Button>
  </form>
}
