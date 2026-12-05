/**
 * KIM-D72 — set, change or clear the Mikro code of the selected company's Cari account, directly on the card.
 *
 * Drawn by C-03 only where the server snapshot publishes `cari.accounts.integration-code.update` for this actor and
 * company (the separate registered permission; the basic edit permission does not open it). The server re-authorizes
 * every request anyway.
 *
 * The card's own read is the truth: the form starts from the stored code and the ACCOUNT version that read returned,
 * and after an applied 204 the card is read again (`onChanged`) — nothing is painted from what was sent. One
 * Idempotency-Key per submitted value: an answer the client could not read keeps the SAME key and body for an explicit
 * retry and blocks any other value until it is settled (./commandAttempt.ts).
 *
 * KIM-D92: `field` picks which of the account's two Mikro codes the editor writes — the sales (customer) code (default)
 * or the purchase (supplier) code; both share the control capability and the command shape.
 */

import { useCallback, useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { beginAttempt, generateAttemptKey, retryAttempt, settleAttempt, type AttemptState } from './commandAttempt'
import type { CommandOutcome } from './commandApi'
import type { ContractContext } from './clientContract'
import { PROBLEM_CODE } from './contract'
import {
  INTEGRATION_CODE_TEXT,
  PURCHASE_INTEGRATION_CODE_TEXT,
  checkIntegrationCode,
  integrationCodeProblemOf,
  updateIntegrationCode,
  updatePurchaseIntegrationCode,
  type IntegrationCodeField,
  type IntegrationCodeText,
} from './integrationCode'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useShellDispatch } from '../shell/shellContext'
import styles from './CariCustomerGroup.module.css'

interface Props {
  readonly partyId: string
  readonly companyId: string
  /** The ACCOUNT version of the card's read: the fence of the command. */
  readonly accountVersion: string
  /** The stored code of the card's read (`null` = none). */
  readonly stored: string | null
  readonly contractContext: ContractContext | null
  /** Re-read the card: after an applied change, and after an answer that says the read is stale. */
  readonly onChanged: () => void
  /** KIM-D92: which Mikro code this editor writes; the sales code when omitted. */
  readonly field?: IntegrationCodeField
}

interface Frozen {
  readonly companyId: string
  readonly contract: ContractContext
  readonly partyId: string
  readonly expectedVersion: string
  readonly integrationCode: string | null
}

interface Notice {
  readonly tone: 'ok' | 'error'
  readonly text: string
}

function refusalText(T: IntegrationCodeText, outcome: CommandOutcome<null>): string {
  if (outcome.type === 'contract-not-ready') return T.contractNotReady
  if (outcome.type !== 'http') return T.genericRefusal
  const code = integrationCodeProblemOf(outcome.body)
  if (code === PROBLEM_CODE.integrationCodeTaken) return T.taken
  if (code === PROBLEM_CODE.versionConflict) return T.versionConflict
  if (outcome.status === 404) return T.notFound
  if (code === PROBLEM_CODE.validationFailed) return T.validation
  if (outcome.status === 403) return T.forbidden
  return T.genericRefusal
}

/** A refusal after which the card's read is stale and is read again. */
function needsFreshRead(outcome: CommandOutcome<null>): boolean {
  if (outcome.type !== 'http') return false
  return outcome.status === 404 || integrationCodeProblemOf(outcome.body) === PROBLEM_CODE.versionConflict
}

export function CariIntegrationCodeEditor({
  partyId,
  companyId,
  accountVersion,
  stored,
  contractContext,
  onChanged,
  field = 'sales',
}: Props) {
  const T: IntegrationCodeText = field === 'purchase' ? PURCHASE_INTEGRATION_CODE_TEXT : INTEGRATION_CODE_TEXT
  const update = field === 'purchase' ? updatePurchaseIntegrationCode : updateIntegrationCode
  const fieldScope = field === 'purchase' ? 'purchase-integration-code' : 'integration-code'
  const boundary = useAuthBoundary()
  const shellDispatch = useShellDispatch()
  const inputId = useId()
  const [draft, setDraft] = useState<string | null>(null)
  const [fieldError, setFieldError] = useState<string | null>(null)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [attempt, setAttempt] = useState<AttemptState<Frozen, null>>({ phase: 'idle' })
  const attemptRef = useRef(attempt)
  const busy = attempt.phase === 'submitting'
  const unresolved = busy || attempt.phase === 'unknown'
  const dirtyScope = `cari.${fieldScope}:${partyId}`

  useEffect(() => {
    shellDispatch({ type: unresolved ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: dirtyScope })
  }, [dirtyScope, shellDispatch, unresolved])
  useEffect(() => () => shellDispatch({ type: 'DIRTY_CLEAR', scope: dirtyScope }), [dirtyScope, shellDispatch])

  const settle = useCallback((next: AttemptState<Frozen, null>) => {
    attemptRef.current = next
    setAttempt(next)
  }, [])

  const dispatch = useCallback(
    async (inFlight: AttemptState<Frozen, null>) => {
      if (inFlight.phase !== 'submitting') return
      const frozen = inFlight.snapshot.payload
      settle(inFlight)
      setNotice(null)
      const security = boundary.capture()
      const outcome = await update(
        { companyId: frozen.companyId, idempotencyKey: inFlight.snapshot.key, contract: frozen.contract },
        frozen.partyId,
        frozen.expectedVersion,
        frozen.integrationCode,
      )
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      let next = settleAttempt(inFlight, outcome)
      // The server hands back the STORED taken refusal of the lost first send: that is its verdict, not a new unknown.
      if (
        next.phase === 'unknown' &&
        outcome.type === 'http' &&
        outcome.replayed &&
        integrationCodeProblemOf(outcome.body) === PROBLEM_CODE.integrationCodeTaken
      ) {
        next = { phase: 'failed', snapshot: inFlight.snapshot, failure: 'unexpected' }
      }
      if (next.phase === 'completed') {
        settle({ phase: 'idle' })
        setDraft(null)
        setNotice({ tone: 'ok', text: frozen.integrationCode === null ? T.cleared : T.saved })
        onChanged()
        return
      }
      if (next.phase === 'unknown') {
        settle(next)
        return
      }
      settle({ phase: 'idle' })
      setNotice({ tone: 'error', text: refusalText(T, outcome) })
      if (needsFreshRead(outcome)) onChanged()
    },
    [T, boundary, onChanged, settle, update],
  )

  const text = draft ?? stored ?? ''
  const changed = text.trim() !== (stored ?? '')

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (!changed || attemptRef.current.phase !== 'idle') return
    const check = checkIntegrationCode(text)
    if (!check.ok) {
      setFieldError(check.reason === 'too-long' ? T.tooLong : T.controlCharacter)
      return
    }
    setFieldError(null)
    if (contractContext === null) {
      setNotice({ tone: 'error', text: T.contractNotReady })
      return
    }
    await dispatch(
      beginAttempt<Frozen, null>({
        key: generateAttemptKey(),
        operation: `counterparty.${fieldScope}:${partyId}`,
        binding: `${contractContext.origin} ${contractContext.namespace} ${companyId}`,
        payload: { companyId, contract: contractContext, partyId, expectedVersion: accountVersion, integrationCode: check.value },
      }),
    )
  }

  const retry = async () => {
    const next = retryAttempt(attemptRef.current)
    if (next.phase === 'submitting') await dispatch(next)
  }

  return (
    <div className={styles.panel} data-testid={`cari-${fieldScope}-editor`}>
      <form className={styles.form} onSubmit={(event) => void submit(event)} aria-busy={busy} noValidate>
        <label htmlFor={inputId}>{T.inputLabel}</label>
        <input
          id={inputId}
          autoComplete="off"
          value={text}
          disabled={unresolved}
          aria-invalid={fieldError !== null}
          aria-describedby={`${inputId}-hint${fieldError !== null ? ` ${inputId}-error` : ''}`}
          onChange={(event) => {
            setDraft(event.target.value)
            setFieldError(null)
          }}
        />
        <p id={`${inputId}-hint`} className={styles.muted}>
          {T.hint}
        </p>
        {fieldError !== null ? (
          <p id={`${inputId}-error`} className={styles.error} role="alert">
            {fieldError}
          </p>
        ) : null}
        <div className={styles.actions}>
          <button type="submit" className={styles.button} disabled={!changed || unresolved}>
            {busy ? T.saving : T.save}
          </button>
        </div>
      </form>
      <div aria-live="polite">
        {attempt.phase === 'unknown' ? (
          <p className={styles.error} role="alert" data-notice="unknown">
            {T.unknownOutcome}
          </p>
        ) : notice === null ? null : (
          <p
            className={notice.tone === 'ok' ? styles.ok : styles.error}
            role={notice.tone === 'ok' ? 'status' : 'alert'}
            data-notice={notice.tone}
          >
            {notice.text}
          </p>
        )}
      </div>
      {attempt.phase === 'unknown' ? (
        <div className={styles.actions}>
          <button type="button" className={styles.button} onClick={() => void retry()}>
            {T.retrySame}
          </button>
        </div>
      ) : null}
    </div>
  )
}
