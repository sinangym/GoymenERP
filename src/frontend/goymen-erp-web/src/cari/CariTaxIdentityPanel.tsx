/**
 * AT-009 — the VKN/TCKN block of the Cari card's identity section (user decision 2026-09-30).
 *
 * What the user can do here, and nothing more:
 *  - READ the party's number (VKN or TCKN) as the server stored it; "Girilmemiş" when there is none.
 *  - ENTER the first number. The client refuses a number whose check digits fail before any request exists; the
 *    server refuses it again on its own. Before saving, the same company's other cards carrying the number are
 *    looked up and shown as a WARNING; the user may still save ("Uyarıya rağmen kaydet").
 *  - REQUEST A CHANGE of an existing number, with a reason. It is never applied here: it waits until a DIFFERENT
 *    person with the approve permission decides it. The proposer sees that it is pending and is offered no decision.
 *  - DECIDE (approve / reject) someone else's pending request.
 *  - KIM-D62/D65: READ the tax office and a foreign Cari's country + tax number; with the update permission and a stored
 *    number, SET, CHANGE or CLEAR the tax office directly (no maker-checker: it is not a CARI-DEC-004 critical field).
 *  - KIM-D73: with the update permission and NO stored foreign number, ENTER a foreign country + tax number "as the
 *    VKN": the same company's other cards carrying the pair are looked up first and shown as a WARNING that never
 *    blocks. KIM-D77: the country is required and the number optional (blank when unknown, never a placeholder); a card
 *    carrying a lone country may add its number here. A stored country or number is never changed here (its change
 *    needs a second person's approval).
 *
 * What is offered comes from the read's `viewer` block, measured by the server for this actor and company; the server
 * re-authorizes every command anyway. Every command carries one Idempotency-Key per attempt: an answer the client
 * could not read keeps the SAME key and body for an explicit retry, and a definite answer ends the attempt. After any
 * applied command the card is re-read — a 204 carries no body, so nothing is painted from what was sent.
 */

import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { beginAttempt, generateAttemptKey, retryAttempt, settleAttempt } from './commandAttempt'
import type { CommandOutcome } from './commandApi'
import type { ContractContext } from './clientContract'
import {
  KIND_LABEL,
  TAX_IDENTITY_TEXT as T,
  FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH,
  TAX_OFFICE_MAXIMUM_LENGTH,
  TAX_PROBLEM_CODE,
  checkForeignTaxIdentity,
  checkTaxIdentity,
  taxProblemCodeOf,
  type TaxChange,
  type TaxDuplicate,
  type TaxIdentityView,
} from './taxIdentity'
import {
  checkForeignTaxIdentityDuplicates,
  checkTaxIdentityDuplicates,
  decideTaxIdentityChange,
  enterForeignTaxIdentity,
  enterTaxIdentity,
  fetchTaxIdentity,
  requestTaxIdentityChange,
  updateTaxOffice,
} from './taxIdentityApi'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useShellDispatch } from '../shell/shellContext'
import {
  recallTaxIdentityAttempt,
  rememberTaxIdentityAttempt,
  taxIdentityBindingForSnapshot,
  type FrozenTaxIdentityAttempt,
  type TaxIdentityAttemptState,
  type TaxIdentitySender,
} from './pendingTaxIdentityAttempt'
import styles from './CariTaxIdentityPanel.module.css'

interface Props {
  readonly partyId: string
  readonly companyId: string
  readonly namespace: string
  readonly contractContext: ContractContext | null
  readonly onUnresolvedChange?: (unresolved: boolean) => void
  readonly onApplied?: () => void
  readonly unavailableUpdateText?: string
}

interface Notice {
  readonly tone: 'ok' | 'error'
  readonly text: string
  readonly retry?: () => void
}

type Sender = TaxIdentitySender
type DuplicateProbe = (number: string) => ReturnType<typeof checkTaxIdentityDuplicates>
type ForeignDuplicateProbe = (
  countryCode: string,
  taxNumber: string,
) => ReturnType<typeof checkForeignTaxIdentityDuplicates>

const REFETCH_CODES = new Set<string>([
  TAX_PROBLEM_CODE.versionConflict,
  TAX_PROBLEM_CODE.changeStale,
  TAX_PROBLEM_CODE.changeNotPending,
  TAX_PROBLEM_CODE.changePending,
  TAX_PROBLEM_CODE.requiresApproval,
  TAX_PROBLEM_CODE.notSet,
  TAX_PROBLEM_CODE.taxOfficeRequiresTaxIdentity,
  TAX_PROBLEM_CODE.foreignRequiresApproval,
  TAX_PROBLEM_CODE.kindConflict,
])

function refusalText(status: number, body: unknown): string {
  const code = taxProblemCodeOf(body)
  if (code !== null && code in T.refusal) return T.refusal[code]
  if (status === 403) return T.forbidden
  return T.genericRefusal
}

function canRetryWithFreshView(attempt: FrozenTaxIdentityAttempt, view: TaxIdentityView): boolean {
  // This is a SAME-key replay of an outcome that is still unknown, not a new
  // command. A fresh read can already show the first send's committed effect,
  // so its new-command state preconditions must not hide the only safe replay.
  // The current operation authority still fences the resend; the server
  // revalidates the two-person and version rules and returns the stored answer.
  return attempt.operation === 'enter' || attempt.operation === 'request' || attempt.operation === 'tax-office' ||
    attempt.operation === 'foreign-enter'
    ? view.viewer.canUpdate
    : view.viewer.canApprove
}

export function CariTaxIdentityPanel({ partyId, companyId, namespace, contractContext, onUnresolvedChange, onApplied, unavailableUpdateText }: Props) {
  const queryClient = useQueryClient()
  const boundary = useAuthBoundary()
  const shellDispatch = useShellDispatch()
  const attemptBinding = useMemo(
    () => taxIdentityBindingForSnapshot(boundary.capture(), partyId, companyId, contractContext?.origin ?? null),
    [boundary, companyId, contractContext?.origin, partyId],
  )
  const binding = attemptBinding?.key ?? JSON.stringify([namespace, partyId, companyId, contractContext?.origin ?? null])
  const bindingRef = useRef(binding)
  useEffect(() => {
    bindingRef.current = binding
    return () => { bindingRef.current = '' }
  }, [binding])
  const queryKey = [namespace, 'counterparty-tax-identity', partyId, companyId]
  const query = useQuery({
    queryKey,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchTaxIdentity(partyId, companyId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const [attempt, setAttempt] = useState<TaxIdentityAttemptState>(
    () => recallTaxIdentityAttempt(attemptBinding) ?? { phase: 'idle' },
  )
  const attemptRef = useRef(attempt)
  useEffect(() => {
    attemptRef.current = attempt
  }, [attempt])
  const unresolved = attempt.phase === 'submitting' || attempt.phase === 'unknown' || attempt.phase === 'abandoned'
  useEffect(() => { onUnresolvedChange?.(unresolved) }, [onUnresolvedChange, unresolved])
  const dirtyScope = `cari.tax-identity:${partyId}`
  useEffect(() => {
    shellDispatch({ type: unresolved ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: dirtyScope })
  }, [dirtyScope, shellDispatch, unresolved])
  useEffect(
    () => () => shellDispatch({ type: 'DIRTY_CLEAR', scope: dirtyScope }),
    [dirtyScope, shellDispatch],
  )
  useEffect(() => {
    if (attempt.phase !== 'completed') return
    rememberTaxIdentityAttempt(attemptBinding, attempt)
    const idle: TaxIdentityAttemptState = { phase: 'idle' }
    attemptRef.current = idle
    setAttempt(idle)
  }, [attempt, attemptBinding])
  const [notice, setNotice] = useState<Notice | null>(null)
  const [formKey, setFormKey] = useState(0)

  const refresh = () => void queryClient.invalidateQueries({ queryKey })

  const probeDuplicates: DuplicateProbe = async (number) => {
    const requestBinding = binding
    const security = boundary.capture()
    const outcome = await checkTaxIdentityDuplicates(partyId, companyId, number)
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
      boundary.report(outcome.status, security)
    }
    return bindingRef.current === requestBinding ? outcome : { type: 'aborted' }
  }

  const probeForeignDuplicates: ForeignDuplicateProbe = async (countryCode, taxNumber) => {
    const requestBinding = binding
    const security = boundary.capture()
    const outcome = await checkForeignTaxIdentityDuplicates(companyId, countryCode, taxNumber)
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
      boundary.report(outcome.status, security)
    }
    return bindingRef.current === requestBinding ? outcome : { type: 'aborted' }
  }

  const dispatchAttempt = async (inFlight: TaxIdentityAttemptState): Promise<boolean> => {
    if (inFlight.phase !== 'submitting') return false
    const frozen = inFlight.snapshot.payload
    attemptRef.current = inFlight
    rememberTaxIdentityAttempt(attemptBinding, inFlight)
    setAttempt(inFlight)
    onUnresolvedChange?.(true)
    setNotice(null)
    const security = boundary.capture()
    const currentContract = contractContext?.origin === frozen.contract.origin ? contractContext : null
    const outcome: CommandOutcome<null> = currentContract === null
      ? { type: 'contract-not-ready' }
      : await frozen.send({ companyId: frozen.companyId, idempotencyKey: frozen.key, contract: currentContract })
    const next = settleAttempt(inFlight, outcome)
    rememberTaxIdentityAttempt(attemptBinding, next, false)
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
      boundary.report(outcome.status, security)
    }
    if (bindingRef.current !== frozen.binding) return false
    onUnresolvedChange?.(next.phase === 'submitting' || next.phase === 'unknown' || next.phase === 'abandoned')
    attemptRef.current = next
    setAttempt(next)
    if (next.phase === 'completed') {
      setNotice({ tone: 'ok', text: frozen.okText })
      setFormKey((value) => value + 1)
      refresh()
      onApplied?.()
      return true
    }
    if (next.phase === 'unknown') {
      setNotice(null)
      return false
    }
    if (next.phase === 'failed') {
      const idle: TaxIdentityAttemptState = { phase: 'idle' }
      attemptRef.current = idle
      setAttempt(idle)
      if (outcome.type === 'http') {
        setNotice({ tone: 'error', text: refusalText(outcome.status, outcome.body) })
        const code = taxProblemCodeOf(outcome.body)
        if (code !== null && REFETCH_CODES.has(code)) refresh()
        return false
      }
      setNotice({ tone: 'error', text: outcome.type === 'contract-not-ready' ? T.contractNotReady : T.genericRefusal })
    }
    return false
  }

  const retryCurrentAttempt = async (allowed: boolean): Promise<boolean> => {
    if (!allowed) return false
    const retry = retryAttempt(attemptRef.current)
    return retry.phase === 'submitting' ? dispatchAttempt(retry) : false
  }

  /** One command attempt: an unresolved key/body/context cannot be replaced by a changed form. */
  const run = async (
    operation: FrozenTaxIdentityAttempt['operation'],
    fingerprint: string,
    send: Sender,
    okText: string,
  ): Promise<boolean> => {
    if (contractContext === null) {
      setNotice({ tone: 'error', text: T.contractNotReady })
      return false
    }
    const current = attemptRef.current
    const currentFrozen = current.phase === 'idle' ? null : current.snapshot.payload
    if (currentFrozen !== null && currentFrozen.fingerprint !== fingerprint) {
      setNotice({ tone: 'error', text: T.unknownOutcome })
      return false
    }
    if (current.phase === 'unknown' || current.phase === 'abandoned') return false
    const frozen: FrozenTaxIdentityAttempt = {
      operation,
      fingerprint,
      key: generateAttemptKey(),
      binding,
      companyId,
      contract: contractContext,
      send,
      okText,
    }
    return dispatchAttempt(
      beginAttempt({
        key: frozen.key,
        operation: `counterparty.tax-identity:${operation}`,
        binding: frozen.binding,
        payload: frozen,
      }),
    )
  }

  const outcome = query.data
  if (query.isPending) {
    return (
      <div className={styles.panel} data-testid="cari-tax-identity" data-state="loading">
        <h3 className={styles.title}>{T.heading}</h3>
        <p className={styles.muted}>{T.loading}</p>
      </div>
    )
  }
  if (outcome === undefined || outcome.type !== 'ok') {
    return (
      <div className={styles.panel} data-testid="cari-tax-identity" data-state="error">
        <h3 className={styles.title}>{T.heading}</h3>
        <p className={styles.error} role="alert">
          {outcome?.type === 'http' && outcome.status === 403 ? T.forbidden : T.loadFailed}
        </p>
        <div className={styles.actions}>
          <button type="button" className={styles.button} onClick={() => void query.refetch()}>
            {T.retry}
          </button>
        </div>
      </div>
    )
  }

  const view = outcome.data
  const pending = view.pendingChange
  const retainedAttempt = attempt.phase === 'idle' ? null : attempt.snapshot.payload
  const retryAllowed = retainedAttempt !== null && canRetryWithFreshView(retainedAttempt, view)
  const visibleNotice = unresolved && retainedAttempt !== null
    ? {
        tone: 'error' as const,
        text: T.unknownOutcome,
        retry: retryAllowed ? () => void retryCurrentAttempt(true) : undefined,
      }
    : notice
  return (
    <div className={styles.panel} data-testid="cari-tax-identity" data-state="ready">
      <h3 className={styles.title}>{T.heading}</h3>
      <p>
        <span className={styles.muted}>{T.factLabel}: </span>
        {view.taxIdentityNumber === null || view.kind === null ? (
          <span data-tax-identity="none">{T.none}</span>
        ) : (
          <>
            <span className={styles.value} data-tax-identity={view.taxIdentityNumber}>
              {view.taxIdentityNumber}
            </span>{' '}
            <span className={styles.muted}>({KIND_LABEL[view.kind]})</span>
          </>
        )}
      </p>

      {/* A tax office is written only beside a number (KIM-D62), so a party without one has no tax office line. */}
      {view.taxIdentityNumber !== null || view.taxOffice !== null ? (
        <p>
          <span className={styles.muted}>{T.taxOfficeLabel}: </span>
          {view.taxOffice === null ? (
            <span data-tax-office="none">{T.none}</span>
          ) : (
            <span className={styles.value} data-tax-office={view.taxOffice}>{view.taxOffice}</span>
          )}
        </p>
      ) : null}
      {view.foreignTaxCountryCode !== null ? (
        <p>
          <span className={styles.muted}>{T.foreignIdentityLabel}: </span>
          <span className={styles.value} data-foreign-tax-identity={view.foreignTaxCountryCode}>
            {view.foreignTaxCountryCode}{' '}
            {view.foreignTaxNumber ?? <span data-foreign-tax-number="none">({T.foreignNumberUnknown})</span>}
          </span>
        </p>
      ) : null}

      {view.duplicates.length > 0 ? (
        <DuplicateWarning title={T.duplicateTitle} duplicates={view.duplicates} state="tax-identity-duplicate" />
      ) : null}
      {view.foreignDuplicates.length > 0 ? (
        <DuplicateWarning
          title={T.foreignDuplicateTitle}
          duplicates={view.foreignDuplicates}
          state="foreign-tax-identity-duplicate"
        />
      ) : null}

      {view.lastDecidedChange !== null && pending === null ? <LastDecision change={view.lastDecidedChange} /> : null}

      {pending !== null ? (
        <PendingChange
          key={`${pending.id}:${formKey}`}
          view={view}
          change={pending}
          busy={attempt.phase === 'submitting'}
          locked={unresolved}
          onDecide={(decision, note) =>
            run(
                `decide:${pending.id}`,
              `decide:${pending.id}:${decision}:${note ?? ''}:${view.version}`,
              (context) => decideTaxIdentityChange(context, partyId, view.version, pending.id, decision, note),
              decision === 'approve' ? T.approved : T.rejected,
            )
          }
        />
      ) : null}

      {!view.viewer.canUpdate && unavailableUpdateText !== undefined ? <p>{unavailableUpdateText}</p> : null}

      {/* KIM-D79: one kind of tax identity per Cari; a foreign Cari takes no VKN/TCKN as a first entry. */}
      {view.viewer.canUpdate && pending === null && view.taxIdentityNumber === null && view.foreignTaxCountryCode !== null ? (
        <p className={styles.muted} data-state="tax-identity-kind-foreign">{T.kindNoteForeign}</p>
      ) : view.viewer.canUpdate && pending === null ? (
        view.taxIdentityNumber === null ? (
          <NumberForm
            key={`enter:${formKey}`}
            mode="enter"
            busy={attempt.phase === 'submitting'}
            locked={unresolved}
            partyId={partyId}
            probeDuplicates={probeDuplicates}
            onSend={(number) =>
              run(
                'enter',
                `enter:${number}:${view.version}`,
                (context) => enterTaxIdentity(context, partyId, view.version, number),
                T.saved,
              )
            }
          />
        ) : (
          <ChangeRequest
            key={`request:${formKey}`}
            busy={attempt.phase === 'submitting'}
            locked={unresolved}
            partyId={partyId}
            probeDuplicates={probeDuplicates}
            onSend={(number, reason) =>
              run(
                'request',
                `request:${number}:${reason}:${view.version}`,
                (context) => requestTaxIdentityChange(context, partyId, view.version, number, reason),
                T.requested,
              )
            }
          />
        )
      ) : null}

      {view.viewer.canUpdate && view.taxIdentityNumber !== null ? (
        <TaxOfficeForm
          key={`tax-office:${formKey}:${view.version}`}
          stored={view.taxOffice}
          busy={attempt.phase === 'submitting'}
          locked={unresolved}
          partyId={partyId}
          onSend={(taxOffice) =>
            run(
              'tax-office',
              `tax-office:${taxOffice ?? ''}:${view.version}`,
              (context) => updateTaxOffice(context, partyId, view.version, taxOffice),
              T.taxOfficeSaved,
            )
          }
        />
      ) : view.viewer.canUpdate && view.foreignTaxCountryCode === null ? (
        <p className={styles.muted} data-state="tax-office-needs-number">{T.taxOfficeNeedsNumber}</p>
      ) : null}

      {view.viewer.canUpdate && view.taxIdentityNumber !== null && view.foreignTaxCountryCode === null ? (
        <p className={styles.muted} data-state="tax-identity-kind-domestic">{T.kindNoteDomestic}</p>
      ) : view.viewer.canUpdate && view.foreignTaxNumber === null ? (
        <ForeignIdentityForm
          key={`foreign:${formKey}`}
          busy={attempt.phase === 'submitting'}
          locked={unresolved}
          partyId={partyId}
          storedCountry={view.foreignTaxCountryCode}
          probeDuplicates={probeForeignDuplicates}
          onSend={(countryCode, taxNumber) =>
            run(
              'foreign-enter',
              `foreign-enter:${countryCode}:${taxNumber ?? ''}:${view.version}`,
              (context) => enterForeignTaxIdentity(context, partyId, view.version, countryCode, taxNumber),
              T.foreignSaved,
            )
          }
        />
      ) : view.viewer.canUpdate ? (
        <p className={styles.muted} data-state="foreign-tax-identity-change-note">{T.foreignChangeNote}</p>
      ) : null}

      {visibleNotice !== null ? (
        <div role={visibleNotice.tone === 'error' ? 'alert' : 'status'} data-state={`tax-identity-notice-${visibleNotice.tone}`}>
          <p className={visibleNotice.tone === 'error' ? styles.error : styles.ok}>{visibleNotice.text}</p>
          {visibleNotice.retry !== undefined ? (
            <div className={styles.actions}>
              <button
                type="button"
                className={styles.button}
                disabled={attempt.phase === 'submitting'}
                onClick={visibleNotice.retry}
              >
                {T.retrySame}
              </button>
            </div>
          ) : null}
        </div>
      ) : null}
    </div>
  )
}

function DuplicateWarning({
  title,
  duplicates,
  state,
}: {
  readonly title: string
  readonly duplicates: readonly TaxDuplicate[]
  readonly state: string
}) {
  return (
    <div className={styles.warning} role="status" data-state={state}>
      <p>
        <strong>{title}</strong>
      </p>
      <p>{T.duplicateDetail}</p>
      <ul>
        {duplicates.map((duplicate) => (
          <li key={duplicate.partyId}>
            <Link to={`/cari/${encodeURIComponent(duplicate.partyId)}`}>
              {duplicate.code} — {duplicate.legalName}
            </Link>{' '}
            {duplicate.accountIsActive ? null : <span>{T.inactiveAccount}</span>}
          </li>
        ))}
      </ul>
    </div>
  )
}

function LastDecision({ change }: { readonly change: TaxChange }) {
  return (
    <p className={styles.muted} data-state={`tax-identity-last-${change.status}`}>
      {change.status === 'approved' ? T.lastDecisionApproved : T.lastDecisionRejected}:{' '}
      {change.currentTaxIdentityNumber} → {change.proposedTaxIdentityNumber}
      {change.decisionNote !== null ? ` (${change.decisionNote})` : ''}
    </p>
  )
}

function PendingChange({
  view,
  change,
  busy,
  locked,
  onDecide,
}: {
  readonly view: TaxIdentityView
  readonly change: TaxChange
  readonly busy: boolean
  readonly locked: boolean
  readonly onDecide: (decision: 'approve' | 'reject', note: string | null) => Promise<boolean>
}) {
  const [note, setNote] = useState('')
  const noteId = `tax-identity-note-${change.id}`
  const mayDecide = view.viewer.canApprove && !view.viewer.isRequesterOfPending
  const trimmed = note.trim()
  return (
    <div className={styles.pending} data-state="tax-identity-pending">
      <strong>{T.pendingTitle}</strong>
      <dl>
        <dt>{T.pendingCurrent}</dt>
        <dd>{change.currentTaxIdentityNumber}</dd>
        <dt>{T.pendingProposed}</dt>
        <dd data-proposed-tax-identity={change.proposedTaxIdentityNumber}>
          {change.proposedTaxIdentityNumber} ({KIND_LABEL[change.proposedKind]})
        </dd>
        <dt>{T.pendingReason}</dt>
        <dd>{change.reason}</dd>
        <dt>{T.pendingRequestedAt}</dt>
        <dd>{change.requestedAtUtc}</dd>
      </dl>
      {change.proposedDuplicates.length > 0 ? (
        <DuplicateWarning
          title={T.proposedDuplicateTitle}
          duplicates={change.proposedDuplicates}
          state="tax-identity-proposed-duplicate"
        />
      ) : null}
      {view.viewer.isRequesterOfPending ? (
        <p className={styles.muted} data-state="tax-identity-own-request">
          {T.pendingBySelf}
        </p>
      ) : mayDecide ? (
        <>
          <p className={styles.muted}>{T.pendingByOther}</p>
          <div className={styles.form}>
            <label htmlFor={noteId}>{T.noteLabel}</label>
            <textarea id={noteId} value={note} maxLength={1000} rows={2} onChange={(e) => setNote(e.target.value)} />
          </div>
          <div className={styles.actions}>
            <button
              type="button"
              className={styles.button}
              disabled={busy || locked}
              onClick={() => void onDecide('approve', trimmed.length > 0 ? trimmed : null)}
            >
              {T.approve}
            </button>
            <button
              type="button"
              className={styles.button}
              disabled={busy || locked}
              onClick={() => void onDecide('reject', trimmed.length > 0 ? trimmed : null)}
            >
              {T.reject}
            </button>
          </div>
        </>
      ) : (
        <p className={styles.muted}>{T.pendingNoApprover}</p>
      )}
    </div>
  )
}

/**
 * The number field with the client check and the duplicate warning in front of the send. A warning never blocks: it
 * asks for one more, explicit click. A failed look-up is said out loud and asks for the same click.
 */
function useCheckedNumber(probeDuplicates: DuplicateProbe) {
  const [text, setText] = useState('')
  const [fieldError, setFieldError] = useState<string | null>(null)
  const [warning, setWarning] = useState<{
    readonly number: string
    readonly duplicates: readonly TaxDuplicate[] | null
  } | null>(null)
  const [checking, setChecking] = useState(false)

  /** Returns the number when it may be sent now, or null when the user must act first. */
  const prepare = async (): Promise<string | null> => {
    const check = checkTaxIdentity(text)
    if (!check.ok) {
      setFieldError(check.message)
      setWarning(null)
      return null
    }
    setFieldError(null)
    if (warning !== null && warning.number === check.value) return check.value
    setChecking(true)
    const outcome = await probeDuplicates(check.value).finally(() => setChecking(false))
    if (outcome.type === 'ok') {
      if (outcome.data.duplicates.length === 0) return check.value
      setWarning({ number: check.value, duplicates: outcome.data.duplicates })
      return null
    }
    if (outcome.type === 'http' && outcome.code === TAX_PROBLEM_CODE.invalid) {
      setFieldError(T.refusal[TAX_PROBLEM_CODE.invalid])
      return null
    }
    setWarning({ number: check.value, duplicates: null })
    return null
  }

  const onChange = (value: string) => {
    setText(value)
    setFieldError(null)
    setWarning(null)
  }

  return { text, onChange, fieldError, warning, checking, prepare }
}

function NumberForm({
  mode,
  busy,
  locked,
  partyId,
  probeDuplicates,
  onSend,
}: {
  readonly mode: 'enter'
  readonly busy: boolean
  readonly locked: boolean
  readonly partyId: string
  readonly probeDuplicates: DuplicateProbe
  readonly onSend: (number: string) => Promise<boolean>
}) {
  const field = useCheckedNumber(probeDuplicates)
  const inputId = `tax-identity-${mode}-${partyId}`
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const number = await field.prepare()
    if (number !== null) await onSend(number)
  }
  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate>
      <label htmlFor={inputId}>{T.inputLabel}</label>
      <input
        id={inputId}
        inputMode="numeric"
        autoComplete="off"
        maxLength={32}
        value={field.text}
        aria-invalid={field.fieldError !== null}
        aria-describedby={field.fieldError !== null ? `${inputId}-error` : undefined}
        onChange={(e) => field.onChange(e.target.value)}
      />
      {field.fieldError !== null ? (
        <p id={`${inputId}-error`} className={styles.error} role="alert">
          {field.fieldError}
        </p>
      ) : null}
      <CheckWarning warning={field.warning} />
      <div className={styles.actions}>
        <button type="submit" className={styles.button} disabled={busy || locked || field.checking}>
          {field.checking ? T.checking : busy ? T.sending : field.warning !== null ? T.saveAnyway : T.save}
        </button>
      </div>
    </form>
  )
}

/** KIM-D62: one text field; blank clears. The value is trimmed as the server stores it; too long never leaves the form. */
function TaxOfficeForm({
  stored,
  busy,
  locked,
  partyId,
  onSend,
}: {
  readonly stored: string | null
  readonly busy: boolean
  readonly locked: boolean
  readonly partyId: string
  readonly onSend: (taxOffice: string | null) => Promise<boolean>
}) {
  const [text, setText] = useState(stored ?? '')
  const [fieldError, setFieldError] = useState<string | null>(null)
  const inputId = `tax-office-${partyId}`
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const value = text.trim()
    if (value.length > TAX_OFFICE_MAXIMUM_LENGTH) {
      setFieldError(T.taxOfficeTooLong)
      return
    }
    setFieldError(null)
    await onSend(value === '' ? null : value)
  }
  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate>
      <label htmlFor={inputId}>{T.taxOfficeInputLabel}</label>
      <input
        id={inputId}
        autoComplete="off"
        value={text}
        aria-invalid={fieldError !== null}
        aria-describedby={fieldError !== null ? `${inputId}-error` : undefined}
        onChange={(e) => setText(e.target.value)}
      />
      {fieldError !== null ? (
        <p id={`${inputId}-error`} className={styles.error} role="alert">
          {fieldError}
        </p>
      ) : null}
      <div className={styles.actions}>
        <button type="submit" className={styles.button} disabled={busy || locked || text.trim() === (stored ?? '')}>
          {busy ? T.sending : T.taxOfficeSave}
        </button>
      </div>
    </form>
  )
}

/**
 * KIM-D73 with KIM-D77: the country (required) and, when known, the number, checked as the server stores them; with a
 * number the same company's other cards carrying the pair are looked up first (a country alone warns about nothing). A
 * warning never blocks: it asks for one more, explicit click; a failed look-up is said out loud and asks for the same
 * click. A card that already carries a lone country only adds the number here (its country is shown, not edited: a
 * different country needs a second person's approval). Collapsed until opened, so a domestic card is not crowded by it.
 */
function ForeignIdentityForm({
  busy,
  locked,
  partyId,
  storedCountry,
  probeDuplicates,
  onSend,
}: {
  readonly busy: boolean
  readonly locked: boolean
  readonly partyId: string
  readonly storedCountry: string | null
  readonly probeDuplicates: ForeignDuplicateProbe
  readonly onSend: (countryCode: string, taxNumber: string | null) => Promise<boolean>
}) {
  const [open, setOpen] = useState(false)
  const [country, setCountry] = useState('')
  const [number, setNumber] = useState('')
  const [fieldError, setFieldError] = useState<{ readonly field: 'country' | 'number'; readonly message: string } | null>(
    null,
  )
  const [warning, setWarning] = useState<{
    readonly pair: string
    readonly duplicates: readonly TaxDuplicate[] | null
  } | null>(null)
  const [checking, setChecking] = useState(false)
  const countryId = `foreign-tax-country-${partyId}`
  const numberId = `foreign-tax-number-${partyId}`
  if (!open) {
    return (
      <div className={styles.actions}>
        <button type="button" className={styles.button} disabled={locked} onClick={() => setOpen(true)}>
          {storedCountry === null ? T.foreignOpen : T.foreignAddNumberOpen}
        </button>
      </div>
    )
  }
  const edit = (apply: () => void) => {
    apply()
    setFieldError(null)
    setWarning(null)
  }
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const check = checkForeignTaxIdentity(storedCountry ?? country, number)
    if (!check.ok) {
      setFieldError({ field: check.field, message: check.message })
      setWarning(null)
      return
    }
    if (storedCountry !== null && check.taxNumber === null) {
      setFieldError({ field: 'number', message: T.foreignNumberRequired })
      setWarning(null)
      return
    }
    setFieldError(null)
    if (check.taxNumber === null) {
      await onSend(check.countryCode, null)
      return
    }
    const pair = `${check.countryCode} ${check.taxNumber}`
    if (warning === null || warning.pair !== pair) {
      setChecking(true)
      const outcome = await probeDuplicates(check.countryCode, check.taxNumber).finally(() => setChecking(false))
      if (outcome.type === 'aborted') return
      if (outcome.type === 'http' && outcome.code === TAX_PROBLEM_CODE.validationFailed) {
        setFieldError({ field: 'country', message: T.foreignInvalid })
        return
      }
      if (outcome.type !== 'ok') {
        setWarning({ pair, duplicates: null })
        return
      }
      if (outcome.data.duplicates.length > 0) {
        setWarning({ pair, duplicates: outcome.data.duplicates })
        return
      }
    }
    await onSend(check.countryCode, check.taxNumber)
  }
  const countryError = fieldError?.field === 'country' ? fieldError.message : null
  const numberError = fieldError?.field === 'number' ? fieldError.message : null
  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate data-state="foreign-tax-identity-form">
      {storedCountry === null ? (
        <>
          <label htmlFor={countryId}>{T.foreignCountryLabel}</label>
          <input
            id={countryId}
            autoComplete="off"
            maxLength={8}
            value={country}
            aria-invalid={countryError !== null}
            aria-describedby={countryError !== null ? `${countryId}-error` : undefined}
            onChange={(e) => edit(() => setCountry(e.target.value))}
          />
        </>
      ) : (
        <p data-state="foreign-tax-identity-stored-country">
          <span className={styles.muted}>{T.foreignStoredCountryLabel}: </span>
          <span className={styles.value}>{storedCountry}</span>
        </p>
      )}
      {countryError !== null ? (
        <p id={`${countryId}-error`} className={styles.error} role="alert">
          {countryError}
        </p>
      ) : null}
      <label htmlFor={numberId}>{storedCountry === null ? T.foreignNumberLabel : T.foreignNumberToAddLabel}</label>
      <input
        id={numberId}
        autoComplete="off"
        maxLength={FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH + 16}
        value={number}
        aria-invalid={numberError !== null}
        aria-describedby={numberError !== null ? `${numberId}-error` : undefined}
        onChange={(e) => edit(() => setNumber(e.target.value))}
      />
      {numberError !== null ? (
        <p id={`${numberId}-error`} className={styles.error} role="alert">
          {numberError}
        </p>
      ) : null}
      {warning === null ? null : warning.duplicates === null ? (
        <div className={styles.warning} role="status" data-state="foreign-tax-identity-check-failed">
          <p>{FOREIGN_CHECK_FAILED}</p>
        </div>
      ) : (
        <DuplicateWarning
          title={T.foreignDuplicateTitle}
          duplicates={warning.duplicates}
          state="foreign-tax-identity-duplicate-before-save"
        />
      )}
      <div className={styles.actions}>
        <button type="submit" className={styles.button} disabled={busy || locked || checking}>
          {checking
            ? T.checking
            : busy
              ? T.sending
              : warning !== null
                ? T.saveAnyway
                : storedCountry === null
                  ? T.foreignSave
                  : T.foreignAddNumberSave}
        </button>
        <button type="button" className={styles.button} disabled={busy || locked} onClick={() => setOpen(false)}>
          {T.cancel}
        </button>
      </div>
    </form>
  )
}

const FOREIGN_CHECK_FAILED =
  'Mükerrer kontrolü yapılamadı. Kimliği yine de kaydedebilirsiniz; kayıttan sonra kart uyarıyı gösterir.'

function ChangeRequest({
  busy,
  locked,
  partyId,
  probeDuplicates,
  onSend,
}: {
  readonly busy: boolean
  readonly locked: boolean
  readonly partyId: string
  readonly probeDuplicates: DuplicateProbe
  readonly onSend: (number: string, reason: string) => Promise<boolean>
}) {
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string | null>(null)
  const field = useCheckedNumber(probeDuplicates)
  const inputId = `tax-identity-request-${partyId}`
  const reasonId = `${inputId}-reason`
  if (!open) {
    return (
      <div className={styles.actions}>
        <p className={styles.muted}>{T.changeNote}</p>
        <button type="button" className={styles.button} onClick={() => setOpen(true)}>
          {T.requestChange}
        </button>
      </div>
    )
  }
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const trimmed = reason.trim()
    if (trimmed.length === 0 || trimmed.length > 1000) {
      setReasonError(T.reasonRequired)
      return
    }
    setReasonError(null)
    const number = await field.prepare()
    if (number !== null) await onSend(number, trimmed)
  }
  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate>
      <p className={styles.muted}>{T.changeNote}</p>
      <label htmlFor={inputId}>{T.proposedLabel}</label>
      <input
        id={inputId}
        inputMode="numeric"
        autoComplete="off"
        maxLength={32}
        value={field.text}
        aria-invalid={field.fieldError !== null}
        onChange={(e) => field.onChange(e.target.value)}
      />
      {field.fieldError !== null ? (
        <p className={styles.error} role="alert">
          {field.fieldError}
        </p>
      ) : null}
      <label htmlFor={reasonId}>{T.reasonLabel}</label>
      <textarea
        id={reasonId}
        value={reason}
        rows={2}
        maxLength={1000}
        aria-invalid={reasonError !== null}
        onChange={(e) => {
          setReason(e.target.value)
          setReasonError(null)
        }}
      />
      {reasonError !== null ? (
        <p className={styles.error} role="alert">
          {reasonError}
        </p>
      ) : null}
      <CheckWarning warning={field.warning} />
      <div className={styles.actions}>
        <button type="submit" className={styles.button} disabled={busy || locked || field.checking}>
          {field.checking ? T.checking : busy ? T.sending : field.warning !== null ? T.sendAnyway : T.sendRequest}
        </button>
        <button type="button" className={styles.button} disabled={busy || locked} onClick={() => setOpen(false)}>
          {T.cancel}
        </button>
      </div>
    </form>
  )
}

function CheckWarning({
  warning,
}: {
  readonly warning: { readonly number: string; readonly duplicates: readonly TaxDuplicate[] | null } | null
}) {
  if (warning === null) return null
  if (warning.duplicates === null) {
    return (
      <div className={styles.warning} role="status" data-state="tax-identity-check-failed">
        <p>{CHECK_FAILED}</p>
      </div>
    )
  }
  return (
    <DuplicateWarning title={T.duplicateTitle} duplicates={warning.duplicates} state="tax-identity-duplicate-before-save" />
  )
}

const CHECK_FAILED =
  'Mükerrer kontrolü yapılamadı. Numarayı yine de kaydedebilirsiniz; kayıttan sonra kart uyarıyı gösterir.'
