/**
 * FNS-D298: the one-time first setup of the exchange-rate approval duties and their recovery. One person starts it, another one approves
 * it; which way is open and what the caller may do come from the server, and every command is checked there again.
 */

import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import type { PersonList } from './discountLimitContract'
import { DutiesForm } from './ExchangeRateApprovals'
import { decideDutiesSetup, fetchDutiesSetup, fetchDutiesSetupPeople, startDutiesSetup } from './exchangeRateApi'
import {
  APPROVAL_DECISIONS,
  EXCHANGE_RATE_INPUT,
  EXCHANGE_RATE_PROBLEM,
  type ApprovalDecision,
  type DecideDutiesSetupBody,
  type DutiesSetupView,
  type PendingDutiesSetup,
  type StartDutiesSetupBody,
} from './exchangeRateContract'
import { EXCHANGE_RATE_TEXT as T, exchangeRateRefusalText, formatInstant } from './exchangeRateText'
import { hasCommandFields, useScopedCommandAttempt, type AttemptStatus } from './useCommandAttempt'
import styles from './settings.module.css'

/** The answers after which the shown state is no longer the server's. */
const STALE: readonly (string | null)[] = [EXCHANGE_RATE_PROBLEM.versionConflict, EXCHANGE_RATE_PROBLEM.dutiesSetupPending,
  EXCHANGE_RATE_PROBLEM.dutiesSetupNotPending, EXCHANGE_RATE_PROBLEM.dutiesSetupNotOpen]

function startPayload(value: unknown): value is StartDutiesSetupBody {
  return hasCommandFields(value, {
    expectedVersion: 'string', financeApproverUserId: 'string', generalApproverUserId: 'string', secondManagerUserId: 'string', reason: 'string',
  })
}

function decidePayload(value: unknown): value is DecideDutiesSetupBody {
  return hasCommandFields(value, { expectedVersion: 'string', setupId: 'string', decision: 'string', reason: 'nullable-string' })
    && (APPROVAL_DECISIONS as readonly unknown[]).includes((value as { decision?: unknown }).decision)
}

export function DutiesSetupPanel({ namespace, companyId, onChanged }: {
  readonly namespace: string
  readonly companyId: string
  readonly onChanged: () => void
}) {
  const client = useQueryClient()
  const setup = useQuery({
    queryKey: [namespace, 'settings-exchange-rate-duties-setup'],
    queryFn: ({ signal }) => fetchDutiesSetup(companyId, signal),
  })
  const [query, setQuery] = useState('')
  const people = useQuery({
    queryKey: [namespace, 'settings-exchange-rate-duties-setup-people', query.trim()],
    queryFn: ({ signal }) => fetchDutiesSetupPeople(companyId, query, signal),
    enabled: setup.data?.type === 'ok-single' && setup.data.data.mayStart,
  })
  const start = useScopedCommandAttempt<StartDutiesSetupBody, true>('exchange-rate-duties-setup-start',
    (body, idempotencyKey) => startDutiesSetup({ companyId, idempotencyKey }, body), startPayload)
  const decide = useScopedCommandAttempt<DecideDutiesSetupBody, true>('exchange-rate-duties-setup-decide',
    (body, idempotencyKey) => decideDutiesSetup({ companyId, idempotencyKey }, body), decidePayload)
  const [notice, setNotice] = useState<string | null>(null)
  const state = (setup.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(setup.data ?? ({ type: 'malformed' } as ViewOutcome<DutiesSetupView>))) as RemoteViewState<DutiesSetupView>
  const peopleState = (people.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(people.data ?? ({ type: 'malformed' } as ViewOutcome<PersonList>))) as RemoteViewState<PersonList>
  const list = peopleState.kind === 'ready' ? peopleState.data : null

  function settle(outcome: Awaited<ReturnType<typeof start.run>>) {
    if (outcome.type === 'applied') {
      setNotice(outcome.replayed ? T.savedReplay : T.saved)
      void client.invalidateQueries({ queryKey: [namespace, 'settings-exchange-rate-approval-duties'] })
      onChanged()
    } else if (outcome.type === 'refused' && STALE.includes(outcome.code)) setNotice(exchangeRateRefusalText(outcome.status, outcome.code))
    else return
    void setup.refetch()
  }

  return (
    <section aria-labelledby="exchange-rate-duties-setup-heading" className={styles.section}>
      <h2 id="exchange-rate-duties-setup-heading">{T.setupHeading}</h2>
      <p className={styles.muted}>{T.setupIntro}</p>
      {notice === null ? null : <p role="status" className={styles.notice}>{notice}</p>}
      {state.kind !== 'ready' ? <StateBlock state={state} subject={T.setupSubject} onRetry={() => void setup.refetch()} /> : (
        <>
          <p>{state.data.openKind === null ? T.setupClosed : T.setupOpen[state.data.openKind]}</p>
          {peopleState.kind === 'ready' || peopleState.kind === 'initial-loading' ? null : (
            <StateBlock state={peopleState} subject={T.dutiesPeopleSubject} onRetry={() => void people.refetch()} />
          )}
          {state.data.pending === null ? null : (
            <PendingSetup key={state.data.pending.setupId} view={state.data} pending={state.data.pending} status={decide.status}
              retry={decide.hasPendingRetry ? decide.pendingPayload ?? null : null}
              onDecide={(body) => void (decide.hasPendingRetry ? decide.retry() : decide.run(body)).then(settle)} />
          )}
          {!state.data.mayStart ? null : (
            <>
              <p className={styles.muted}>{T.setupStartHelp}</p>
              <Field label={T.dutiesPeopleSearch}>
                {(control) => <input {...control} type="search" value={query} onChange={(event) => setQuery(event.target.value)} />}
              </Field>
              <DutiesForm key={state.data.version} title={T.setupHeading} submitLabel={T.setupStart} permanentOnly version={state.data.version}
                start={null} people={list} pending={start.pendingPayload ? { ...start.pendingPayload, temporaryUntil: null } : null}
                status={start.status} hasPendingRetry={start.hasPendingRetry}
                onSubmit={(body) => void (start.hasPendingRetry ? start.retry() : start.run({
                  expectedVersion: body.expectedVersion, financeApproverUserId: body.financeApproverUserId,
                  generalApproverUserId: body.generalApproverUserId, secondManagerUserId: body.secondManagerUserId, reason: body.reason,
                })).then(settle)} />
            </>
          )}
        </>
      )}
    </section>
  )
}

function PendingSetup({ view, pending, status, retry, onDecide }: {
  readonly view: DutiesSetupView
  readonly pending: PendingDutiesSetup
  readonly status: AttemptStatus<true>
  readonly retry: DecideDutiesSetupBody | null
  readonly onDecide: (body: DecideDutiesSetupBody) => void
}) {
  const [reason, setReason] = useState(retry?.reason ?? '')
  const busy = status.kind === 'busy'
  const trimmed = reason.trim()
  const known = (id: string) => view.pendingPeople.find((person) => person.userId === id)?.displayName
  const nameOf = (id: string) => known(id) ?? T.dutiesUnknownPerson(id)
  // Nobody approves an appointment without seeing who is appointed.
  const unnamed = [pending.financeApproverUserId, pending.generalApproverUserId, pending.secondManagerUserId].some((id) => known(id) === undefined)

  function decide(decision: ApprovalDecision) {
    onDecide(retry ?? { expectedVersion: view.version, setupId: pending.setupId, decision, reason: trimmed === '' ? null : trimmed })
  }

  return (
    <form className={styles.form} aria-label={T.setupPendingTitle[pending.kind]} onSubmit={(event: FormEvent) => event.preventDefault()}>
      <h3>{T.setupPendingTitle[pending.kind]}</h3>
      <p>{T.dutiesPeople(nameOf(pending.financeApproverUserId), nameOf(pending.generalApproverUserId), nameOf(pending.secondManagerUserId))}</p>
      <p>{T.setupStarted(nameOf(pending.startedBy), formatInstant(pending.startedAtUtc))}. {T.historyReason(pending.reason)}</p>
      {view.mayApprove && unnamed ? <p role="alert" className={styles.error}>{T.setupUnnamed}</p> : null}
      {view.mayApprove ? null : <p role="note" className={styles.notice}>{T.setupNotApprover}</p>}
      {!view.mayReject ? null : (
        <>
          <Field label={T.setupDecisionReason} help={T.setupDecisionHelp}>
            {(control) => (
              <textarea {...control} rows={3} maxLength={EXCHANGE_RATE_INPUT.reasonMaximumLength} value={reason} disabled={busy || retry !== null}
                onChange={(event) => setReason(event.target.value)} />
            )}
          </Field>
          {status.kind === 'refused' ? <p role="alert" className={styles.error}>{exchangeRateRefusalText(status.status, status.code)}</p> : null}
          {status.kind === 'unknown' ? <p role="alert" className={styles.error}>{T.unknownOutcome}</p> : null}
          {retry !== null ? (
            <Button type="button" variant="primary" disabled={busy} aria-busy={busy} onClick={() => decide(retry.decision)}>{busy ? T.saving : T.retrySame}</Button>
          ) : (
            <>
              {!view.mayApprove ? null : (
                <Button type="button" variant="primary" disabled={busy || unnamed} aria-busy={busy} onClick={() => decide('Approved')}>{T.setupApprove}</Button>
              )}
              <Button type="button" disabled={busy || trimmed === ''} onClick={() => decide('Rejected')}>{T.setupReject}</Button>
            </>
          )}
        </>
      )}
    </form>
  )
}
