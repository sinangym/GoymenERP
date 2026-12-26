/**
 * The independent second approval of a manual exchange rate on the Kurlar screen: the waiting rates of a day, the decision form and the
 * approval duties. The server decides who may approve (`canDecide`, and again on the command); nothing is derived here.
 */

import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { formatDecimalTextTr } from '../finance/decimalText'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import type { PersonList } from './discountLimitContract'
import { fetchApprovalDuties, fetchApprovalPeople, fetchHalfDayEffect, publishApprovalDuties } from './exchangeRateApi'
import {
  APPROVAL_DECISIONS,
  EXCHANGE_RATE_INPUT,
  EXCHANGE_RATE_PROBLEM,
  type ApprovalDecision,
  type ApprovalDutiesVersion,
  type ApprovalDutiesView,
  type DecideRateBody,
  type ExchangeRateDay,
  type HalfDayEffect,
  type OpenAmountModule,
  type PendingHalfDay,
  type PendingRateApproval,
  type PublishDutiesBody,
} from './exchangeRateContract'
import {
  APPROVAL_DECISION_LABEL,
  EXCHANGE_RATE_TEXT as T,
  HALF_DAY_STATE_LABEL,
  OPEN_AMOUNT_MODULE_LABEL,
  exchangeRateRefusalText,
  formatDate,
  formatInstant,
  pendingSituationText,
} from './exchangeRateText'
import { hasCommandFields, useScopedCommandAttempt, type AttemptStatus } from './useCommandAttempt'
import styles from './settings.module.css'

/** The day's manual rates nobody uses yet; the button only for the person whose approval is needed. */
export function PendingApprovals({ day, mayApprove, disabled, onDecide }: {
  readonly day: ExchangeRateDay
  readonly mayApprove: boolean
  readonly disabled: boolean
  readonly onDecide: (pending: PendingRateApproval) => void
}) {
  if (day.pendingApprovals.length === 0) return null
  const label = formatDate(day.date)
  return (
    <ul aria-label={`${T.pendingLabel} — ${label}`} className={styles.plainList}>
      {day.pendingApprovals.map((pending) => (
        <li key={pending.recordId}>
          <span>{T.pendingRate(pending.currencyCode, pending.sellingRate, pending.rateInForce, pending.rateInForceProvenance)}</span>{' '}
          <em>{pendingSituationText(pending.situation, pending.requiredDuty)}</em>
          {mayApprove && pending.canDecide && day.bulletinState === 'Published' ? (
            <Button type="button" size="sm" disabled={disabled} aria-label={`${T.decide} — ${label} ${pending.currencyCode}`}
              onClick={() => onDecide(pending)}>
              {T.decide}
            </Button>
          ) : null}
        </li>
      ))}
    </ul>
  )
}

/** The day's waiting full/half-day mark (FNS-D283), beside the day's own state. */
export function PendingHalfDayNote({ day, mayApprove, disabled, onDecide }: {
  readonly day: ExchangeRateDay
  readonly mayApprove: boolean
  readonly disabled: boolean
  readonly onDecide: (pending: PendingHalfDay) => void
}) {
  const pending = day.pendingHalfDay
  if (pending === null) return null
  return (
    <p>
      {pending.previousState === pending.proposedState
        ? T.pendingSameHalfDay(HALF_DAY_STATE_LABEL[pending.proposedState])
        : T.pendingHalfDay(HALF_DAY_STATE_LABEL[pending.previousState], HALF_DAY_STATE_LABEL[pending.proposedState])}{' '}
      <em>{pendingSituationText(pending.situation, pending.requiredDuty)}</em>
      {mayApprove && pending.canDecide ? (
        <Button type="button" size="sm" disabled={disabled} aria-label={`${T.decide} — ${T.halfDayDecideHeading(day.date)}`} onClick={() => onDecide(pending)}>
          {T.decide}
        </Button>
      ) : null}
    </p>
  )
}

export function DecideFields({ day, pending, companyId, namespace, locked, onSubmit, children }: {
  readonly day: ExchangeRateDay
  readonly pending: PendingRateApproval | PendingHalfDay
  readonly companyId: string
  readonly namespace: string
  readonly locked: boolean
  readonly onSubmit: (body: DecideRateBody) => void
  readonly children: ReactNode
}) {
  const [decision, setDecision] = useState<ApprovalDecision | null>(null)
  const [reason, setReason] = useState('')
  const halfDay = 'proposedState' in pending
  // Nobody decides a mark before what it changes is on the screen.
  const [shown, setShown] = useState(!halfDay)

  function submit(event: FormEvent) {
    event.preventDefault()
    const text = reason.trim()
    if (!shown || decision === null || (decision === 'Rejected' && text.length === 0)) return
    onSubmit({ expectedVersion: day.version, recordId: pending.recordId, decision, reason: text.length === 0 ? null : text })
  }

  return (
    <form className={styles.form} onSubmit={submit} aria-labelledby="exchange-rate-decide-heading">
      <h3 id="exchange-rate-decide-heading">{halfDay ? T.halfDayDecideHeading(day.date) : T.decideHeading(day.date, pending.currencyCode)}</h3>
      {halfDay ? <HalfDayEffectView day={day} pending={pending} companyId={companyId} namespace={namespace} onShown={setShown} />
        : <p>{T.decideRates(pending.sellingRate, pending.rateInForce)}</p>}
      {pending.reason === null ? null : <p>{T.historyReason(pending.reason)}</p>}
      <fieldset className={styles.commandFields} disabled={locked || !shown}>
        <fieldset className={styles.fieldset}>
          <legend>{T.decideLegend}</legend>
          {APPROVAL_DECISIONS.map((option) => (
            <label key={option} className={styles.choice}>
              <input type="radio" name="exchange-rate-decision" required checked={decision === option} onChange={() => setDecision(option)} />
              {APPROVAL_DECISION_LABEL[option]}
            </label>
          ))}
        </fieldset>
        <Field label={T.reasonLabel} help={T.decideReasonHelp}>
          {(control) => (
            <textarea {...control} rows={3} required={decision === 'Rejected'} maxLength={EXCHANGE_RATE_INPUT.reasonMaximumLength}
              value={reason} onChange={(event) => setReason(event.target.value)} />
          )}
        </Field>
      </fieldset>
      {children}
    </form>
  )
}

/** "432.075" on the wire is 432,075 TL: shown in Turkish form, digits unchanged; a difference may be negative. */
function shownNumber(wire: string): string {
  const negative = wire.startsWith('-')
  const text = formatDecimalTextTr(negative ? wire.slice(1) : wire)
  return text === null ? T.effectUnknown : `${negative ? '−' : ''}${text}`
}
const shownAmount = (wire: string | null) => wire === null ? T.effectUnknown : shownNumber(wire)

/** The rates and the amount before and after, as the server calculated them; nothing is computed here. */
function HalfDayEffectView({ day, pending, companyId, namespace, onShown }: {
  readonly day: ExchangeRateDay
  readonly pending: PendingHalfDay
  readonly companyId: string
  readonly namespace: string
  readonly onShown: (shown: boolean) => void
}) {
  const effect = useQuery({
    queryKey: [namespace, 'settings-exchange-rate-half-day-effect', day.date, day.version],
    queryFn: ({ signal }) => fetchHalfDayEffect(companyId, day.date, signal),
  })
  const state = (effect.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(effect.data ?? ({ type: 'malformed' } as ViewOutcome<HalfDayEffect>))) as RemoteViewState<HalfDayEffect>
  const view = state.kind === 'ready' ? state.data : null
  const shown = view !== null && view.recordId === pending.recordId && view.version === day.version
  useEffect(() => onShown(shown), [onShown, shown])

  if (view === null) return <StateBlock state={state} subject={T.halfDayEffectSubject} onRetry={() => void effect.refetch()} />
  if (!shown) return <p role="alert" className={styles.error}>{T.effectStale}</p>
  const rate = (value: string | null, bulletin: string | null) => value === null || bulletin === null ? T.effectNoRate : T.effectRate(shownNumber(value), bulletin)
  const names = (modules: readonly OpenAmountModule[]) => modules.map((module) => OPEN_AMOUNT_MODULE_LABEL[module]).join(', ')
  return (
    <>
      {view.lines.length === 0 ? <p>{T.effectNoLines}</p> : (
        <table className={styles.table}>
          <caption>{T.halfDayEffectCaption}</caption>
          <thead>
            <tr>
              <th scope="col">{T.effectCurrency}</th>
              <th scope="col">{T.effectPrevious(HALF_DAY_STATE_LABEL[view.previousState])}</th>
              <th scope="col">{T.effectProposed(HALF_DAY_STATE_LABEL[view.proposedState])}</th>
              <th scope="col">{T.effectUnit}</th>
              <th scope="col">{T.effectAmount}</th>
              <th scope="col">{T.effectDifference}</th>
            </tr>
          </thead>
          <tbody>
            {view.lines.map((line) => (
              <tr key={line.currencyCode}>
                <th scope="row">{line.currencyCode}</th>
                <td>{rate(line.previousRate, line.previousBulletinDate)}</td>
                <td>{rate(line.proposedRate, line.proposedBulletinDate)}</td>
                <td>{shownAmount(line.unitDifferenceTry)}</td>
                <td>{shownAmount(line.openAmount)}
                  {line.amounts.map((part) => <div key={part.module} className={styles.muted}>{OPEN_AMOUNT_MODULE_LABEL[part.module]}: {shownNumber(part.openAmount)}</div>)}</td>
                <td>{shownAmount(line.differenceTry)}
                  {line.amounts.map((part) => <div key={part.module} className={styles.muted}>{OPEN_AMOUNT_MODULE_LABEL[part.module]}: {shownAmount(part.differenceTry)}</div>)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {view.countedModules.length === 0 ? null : <p>{T.effectCounted(names(view.countedModules))}</p>}
      {view.uncountedModules.length === 0 ? null : <p role="note" className={styles.notice}>{T.effectUncounted(names(view.uncountedModules))}</p>}
      {view.countedModules.includes('Purchasing') ? <p className={styles.muted}>{T.effectPurchasing}</p> : null}
      {view.countedModules.length < 2 && !view.countedModules.includes('Finance') ? null : <p className={styles.muted}>{T.effectGross}</p>}
      <p className={styles.muted}>{T.effectStoredRates}</p>
    </>
  )
}

function dutiesPayload(value: unknown): value is PublishDutiesBody {
  return hasCommandFields(value, {
    expectedVersion: 'string', financeApproverUserId: 'string', generalApproverUserId: 'string', secondManagerUserId: 'string', reason: 'string',
    temporaryUntil: 'nullable-string',
  })
}

/** Who approves and who is told: read and published by the holders of the duties name only. */
export function ApprovalDutiesPanel({ namespace, companyId, onPublished }: {
  readonly namespace: string
  readonly companyId: string
  readonly onPublished: () => void
}) {
  const duties = useQuery({
    queryKey: [namespace, 'settings-exchange-rate-approval-duties'],
    queryFn: ({ signal }) => fetchApprovalDuties(companyId, signal),
  })
  const [query, setQuery] = useState('')
  const people = useQuery({
    queryKey: [namespace, 'settings-exchange-rate-approval-people', query.trim()],
    queryFn: ({ signal }) => fetchApprovalPeople(companyId, query, signal),
  })
  const attempt = useScopedCommandAttempt<PublishDutiesBody, true>('exchange-rate-approval-duties',
    (body, idempotencyKey) => publishApprovalDuties({ companyId, idempotencyKey }, body), dutiesPayload)
  const [notice, setNotice] = useState<string | null>(null)
  const state = (duties.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(duties.data ?? ({ type: 'malformed' } as ViewOutcome<ApprovalDutiesView>))) as RemoteViewState<ApprovalDutiesView>
  const peopleState = (people.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(people.data ?? ({ type: 'malformed' } as ViewOutcome<PersonList>))) as RemoteViewState<PersonList>

  function settle(outcome: Awaited<ReturnType<typeof attempt.run>>) {
    if (outcome.type === 'applied') {
      setNotice(outcome.replayed ? T.savedReplay : T.saved)
      onPublished()
    } else if (outcome.type === 'refused' && outcome.code === EXCHANGE_RATE_PROBLEM.versionConflict) setNotice(T.dutiesConflict)
    else return
    void duties.refetch()
  }

  const nameOf = (id: string) => (peopleState.kind === 'ready'
    ? peopleState.data.items.find((person) => person.userId === id)?.displayName : undefined) ?? T.dutiesUnknownPerson(id)
  const describe = (version: ApprovalDutiesVersion) => `${T.dutiesPeople(nameOf(version.financeApproverUserId),
    nameOf(version.generalApproverUserId), nameOf(version.secondManagerUserId))}, ${
    version.temporaryUntil === null ? T.dutiesPermanent : T.dutiesTemporary(version.temporaryUntil)}`

  return (
    <section aria-labelledby="exchange-rate-duties-heading" className={styles.section}>
      <h2 id="exchange-rate-duties-heading">{T.dutiesHeading}</h2>
      <p className={styles.muted}>{T.dutiesIntro}</p>
      {notice === null ? null : <p role="status" className={styles.notice}>{notice}</p>}
      {state.kind !== 'ready' ? (
        <StateBlock state={state} subject={T.dutiesSubject} onRetry={() => void duties.refetch()} />
      ) : (
        <>
          <p>{state.data.current === null ? T.dutiesNone : T.dutiesVersion(state.data.current.version, formatInstant(state.data.current.publishedAtUtc))}
            {state.data.current?.temporaryUntil ? ` (${T.dutiesTemporary(state.data.current.temporaryUntil)})` : null}</p>
          {state.data.approversWithoutPermission === null ? <p role="note" className={styles.notice}>{T.dutiesPermissionUnknown}</p>
            : state.data.approversWithoutPermission.length === 0 ? null : (
              <p role="alert" className={styles.notice}>
                {T.dutiesWithoutPermission(state.data.approversWithoutPermission.map(nameOf).join(', '))}
              </p>
            )}
          <Field label={T.dutiesPeopleSearch}>
            {(control) => <input {...control} type="search" value={query} onChange={(event) => setQuery(event.target.value)} />}
          </Field>
          {peopleState.kind === 'ready' || peopleState.kind === 'initial-loading' ? null : (
            <StateBlock state={peopleState} subject={T.dutiesPeopleSubject} onRetry={() => void people.refetch()} />
          )}
          {!state.data.mayPublish ? <p role="note" className={styles.notice}>{T.dutiesOnlyGeneral}</p> : (
            <DutiesForm key={state.data.version} title={T.dutiesHeading} submitLabel={T.dutiesPublish} version={state.data.version}
              start={state.data.versions.find((version) => version.temporaryUntil === null) ?? null} people={peopleState.kind === 'ready' ? peopleState.data : null}
              pending={attempt.pendingPayload ?? null} status={attempt.status} hasPendingRetry={attempt.hasPendingRetry}
              onSubmit={(body) => void (attempt.hasPendingRetry ? attempt.retry() : attempt.run(body)).then(settle)} />
          )}
          {state.data.versions.length === 0 ? null : (
            <details>
              <summary>{T.dutiesHistory(state.data.versions.length)}</summary>
              <ul className={styles.plainList}>
                {state.data.versions.map((version, index) => (
                  <li key={version.version}>
                    {T.dutiesVersion(version.version, formatInstant(version.publishedAtUtc))} — {index + 1 === state.data.versions.length ? T.dutiesInitial(describe(version), nameOf(version.publishedBy))
                      : T.dutiesChanged(describe(state.data.versions[index + 1]), describe(version))} {
                      version.proposedBy === null ? null : `${T.dutiesSetUpBy(nameOf(version.proposedBy), nameOf(version.publishedBy))} `}{T.historyReason(version.reason)}
                  </li>
                ))}
              </ul>
            </details>
          )}
        </>
      )}
    </section>
  )
}

export function DutiesForm({ title, submitLabel, permanentOnly = false, version, start: initial, people, pending, status, hasPendingRetry, onSubmit }: {
  readonly title: string
  readonly submitLabel: string
  /** The first setup and the recovery are always permanent, so they offer no last day. */
  readonly permanentOnly?: boolean
  readonly version: string
  /** The assignment the form starts from: the permanent one, so a temporary one is never made permanent by an unnoticed prefill. */
  readonly start: ApprovalDutiesVersion | null
  readonly people: PersonList | null
  readonly pending: PublishDutiesBody | null
  readonly status: AttemptStatus<true>
  readonly hasPendingRetry: boolean
  readonly onSubmit: (body: PublishDutiesBody) => void
}) {
  const start = pending ?? initial
  const [finance, setFinance] = useState(start?.financeApproverUserId ?? '')
  const [general, setGeneral] = useState(start?.generalApproverUserId ?? '')
  const [second, setSecond] = useState(start?.secondManagerUserId ?? '')
  const [until, setUntil] = useState(pending?.temporaryUntil ?? '')
  const [reason, setReason] = useState(pending?.reason ?? '')
  const [names, setNames] = useState<ReadonlyMap<string, string>>(new Map())
  const known = new Map([...names, ...(people?.items ?? []).map((person) => [person.userId, person.displayName] as const)])
  const slots = [
    [T.dutyFinance, finance, setFinance],
    [T.dutyGeneral, general, setGeneral],
    [T.dutySecond, second, setSecond],
  ] as const

  function submit(event: FormEvent) {
    event.preventDefault()
    if (hasPendingRetry && pending !== null) { onSubmit(pending); return }
    if (finance === '' || general === '' || second === '' || reason.trim() === '') return
    onSubmit({ expectedVersion: version, financeApproverUserId: finance, generalApproverUserId: general, secondManagerUserId: second,
      reason: reason.trim(), temporaryUntil: until === '' ? null : until })
  }

  return (
    <form className={styles.form} onSubmit={submit} aria-label={title}>
      <fieldset className={styles.commandFields} disabled={status.kind === 'busy' || hasPendingRetry}>
        {slots.map(([label, value, change]) => (
          <Field key={label} label={label}>
            {(control) => (
              <select {...control} required value={value} onChange={(event) => { setNames(known); change(event.target.value) }}>
                <option value="">{T.dutyPerson}</option>
                {/* The chosen person stays selectable when the search no longer lists them. */}
                {value !== '' && !(people?.items ?? []).some((person) => person.userId === value)
                  ? <option value={value}>{known.get(value) ?? T.dutiesUnknownPerson(value)}</option> : null}
                {(people?.items ?? []).map((person) => <option key={person.userId} value={person.userId}>{person.displayName}</option>)}
              </select>
            )}
          </Field>
        ))}
        {permanentOnly ? null : (
          <Field label={T.dutiesTemporaryUntil} help={T.dutiesTemporaryHelp}>
            {(control) => <input {...control} type="date" value={until} onChange={(event) => setUntil(event.target.value)} />}
          </Field>
        )}
        <Field label={T.reasonLabel} help={T.reasonHelp}>
          {(control) => (
            <textarea {...control} required rows={3} maxLength={EXCHANGE_RATE_INPUT.reasonMaximumLength} value={reason}
              onChange={(event) => setReason(event.target.value)} />
          )}
        </Field>
      </fieldset>
      {status.kind === 'refused' ? <p role="alert" className={styles.error}>{exchangeRateRefusalText(status.status, status.code)}</p> : null}
      {status.kind === 'unknown' ? <p role="alert" className={styles.error}>{T.unknownOutcome}</p> : null}
      <Button type="submit" variant="primary" disabled={status.kind === 'busy'} aria-busy={status.kind === 'busy'}>
        {status.kind === 'busy' ? T.saving : hasPendingRetry ? T.retrySame : submitLabel}
      </Button>
    </form>
  )
}
