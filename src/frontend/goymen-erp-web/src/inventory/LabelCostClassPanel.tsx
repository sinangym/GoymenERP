import { useId, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { poolNotice, usePoolAttempt } from '../sales/poolAttempt'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import styles from './inventory.module.css'
import { costClassCommandPath, fetchLabelCostClass, sendLabelCostClass, type CostClass, type CostClassKind, type CostClassRequest,
  type LabelCostClass } from './labelCostClassApi'
import { LABEL_COST_CLASS_TEXT as T } from './labelCostClassText'

/** URT-D128: which average the goods of this label belong to, and the one command that applies to them now. */
export function LabelCostClassPanel({ labelId, labelVersion, companyId, namespace, onChanged }: {
  readonly labelId: string
  readonly labelVersion: string
  readonly companyId: string
  readonly namespace: string
  readonly onChanged: () => void
}) {
  const boundary = useAuthBoundary()
  const id = useId()
  const query = useQuery({
    queryKey: ['inventory-label-cost-class', namespace, companyId, labelId, labelVersion],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchLabelCostClass(companyId, labelId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const view = query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-labelledby={id}>
    <h2 id={id}>{T.heading}</h2>
    {view === null
      ? <StateBlock state={query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })}
        subject={T.subject} onRetry={() => void query.refetch()} />
      : <>
        <p>{T.current}: {view.costClass === null ? T.notChosen : T.className(view.costClass)}</p>
        {view.costStatus === null ? null : <p>{T.costStatus}: {T.costStatusText[view.costStatus]}{view.costWaitingSinceUtc === null ? '' : ` (${T.waitingDays(daysSince(view.costWaitingSinceUtc))})`}</p>}
        {view.costClass === null && view.command !== null ? <p>{T.notChosenHelp}</p> : null}
      </>}
    {/* Stays mounted while the class is read again, so what became of a command is not lost. */}
    <CostClassForm labelId={labelId} view={view} onRecorded={() => { void query.refetch(); onChanged() }} />
  </section>
}

const daysSince = (instant: string) => Math.floor((Date.now() - Date.parse(instant)) / 86_400_000)

function CostClassForm({ labelId, view, onRecorded }: {
  readonly labelId: string
  readonly view: LabelCostClass | null
  readonly onRecorded: () => void
}) {
  const boundary = useAuthBoundary()
  const [to, setTo] = useState<CostClass | ''>('')
  const [kind, setKind] = useState<CostClassKind | ''>('')
  const [reason, setReason] = useState('')
  const attempt = usePoolAttempt<CostClassRequest, { readonly isReplay: boolean }>(`inventory.label-cost-class:${labelId}`, async (snapshot) => {
    const security = boundary.capture()
    const outcome = await sendLabelCostClass(labelId, snapshot.payload, { companyId: snapshot.companyId, idempotencyKey: snapshot.key })
    if (outcome.type === 'http') boundary.report(outcome.status, security)
    return outcome
  }, (next) => {
    if (next.phase !== 'completed') return
    setTo(''); setKind(''); setReason('')
    onRecorded()
  }, { values: { to, kind, reason } })
  const held = attempt.frozen && attempt.state.phase !== 'idle' ? attempt.state.snapshot.payload : null
  const notice = poolNotice(attempt.state, { noun: T.subject, onRecord: true, blockedChange: attempt.blockedChange, completed: () => T.saved })
  const refusal = attempt.state.phase === 'failed' && attempt.state.unresolvedSince === undefined ? T.refusal(attempt.state.problem?.code) : null
  const kinds = view?.choices.find((choice) => choice.costClass === to)?.kinds ?? []
  const chosenKind = kinds.length === 1 ? kinds[0] : kind
  const complete = to !== '' && reason.trim() !== '' && (view?.command !== 'Change' || chosenKind !== '')

  function submit(event: FormEvent) {
    event.preventDefault()
    if (attempt.frozen || !complete || view === null || view.command === null) return
    if (attempt.state.phase === 'completed' || attempt.state.phase === 'failed') attempt.reset()
    const payload: CostClassRequest = view.command === 'Change'
      ? { command: 'Change', kind: chosenKind as CostClassKind, from: view.costClass!, to, reason: reason.trim() }
      : { command: view.command, to, reason: reason.trim() }
    attempt.submit(costClassCommandPath(labelId, view.command), payload)
  }

  const heldKind = held?.command === 'Change' ? held.kind : null
  return <>
    {view !== null && view.command !== null && !view.allowed && held === null ? <p>{T.notAllowed}</p> : null}
    {held !== null || (view !== null && view.command !== null && view.allowed)
      ? <form className={styles.form} onSubmit={submit}>
        <Field label={T.next}>{(control) => <select {...control} value={held?.to ?? to} disabled={attempt.frozen}
          onChange={(event) => { setTo(event.target.value as CostClass | ''); setKind('') }}>
          <option value="">{T.choose}</option>
          {(held !== null ? [held.to] : view!.choices.map((choice) => choice.costClass))
            .map((value) => <option key={value} value={value}>{T.className(value)}</option>)}
        </select>}</Field>
        {kinds.length > 0 || heldKind !== null
          ? <Field label={T.kind} help={(heldKind ?? chosenKind) === 'Correction' ? T.correctionHelp : undefined}>{(control) =>
            <select {...control} value={heldKind ?? chosenKind} disabled={attempt.frozen || kinds.length === 1}
              onChange={(event) => setKind(event.target.value as CostClassKind | '')}>
              <option value="">{T.choose}</option>
              {(heldKind !== null ? [heldKind] : kinds).map((value) => <option key={value} value={value}>{T.kindName(value)}</option>)}
            </select>}</Field>
          : null}
        <Field label={T.reason}>{(control) => <input {...control} type="text" maxLength={1000} value={held?.reason ?? reason} disabled={attempt.frozen}
          onChange={(event) => setReason(event.target.value)} />}</Field>
        <Button type="submit" variant="primary" disabled={attempt.frozen || !complete}>{T.save}</Button>
      </form>
      : null}
    {refusal !== null ? <p role="alert">{refusal}</p> : notice === null ? null : <p role={notice.role}>{notice.message}</p>}
    {notice?.offerRetry ? <>
      <Button type="button" onClick={attempt.retry}>{T.retry}</Button>
      <Button type="button" onClick={attempt.leave}>{T.leave}</Button>
    </> : null}
  </>
}
