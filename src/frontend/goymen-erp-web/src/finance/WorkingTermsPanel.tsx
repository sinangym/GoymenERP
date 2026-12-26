/**
 * Peşin müşteri kuralı, Adım 1 — one account's working terms
 * ("çalışma şekli") on the credit limit screen; the target of the "Çalışma şeklini seç" shortcut of the Cari card (and of the
 * Sales approval screen, whose shortcut is the Sales lane's).
 *
 * - Shows the server's answer only: "Seçilmedi" while nothing was decided (never Vadeli), the effective record's source
 *   and revision, and a pending proposal to a proposer or approver.
 * - An approver (`finance.credit-limits.approve`) decides in ONE step; a proposer proposes and an approver OTHER than the
 *   proposer approves or rejects (the server refuses a self-decision; hiding the buttons is not the guard).
 * - Every command names the revision (or the proposal's version) the person looked at. An UNKNOWN outcome keeps its key:
 *   "resend" sends the same command with the same key, so the server answers the first attempt.
 * - The Credit → Cash rule (no live limit, no pending limit proposal) is the server's; the panel shows its code.
 */

import { useState, type FormEvent, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { generateAttemptKey } from './receiptCommand'
import type { ChosenWorkingTerms, WorkingTermsAccount } from './WorkingTermsContract'
import { fetchWorkingTerms, sendWorkingTermsCommand, type WorkingTermsCommand, type WorkingTermsCommandReply } from './WorkingTermsHttp'
import {
  WORKING_TERMS_SOURCE,
  WORKING_TERMS_TEXT as T,
  WORKING_TERMS_VALUE,
  workingTermsIssueText,
} from './WorkingTermsText'
import styles from './Finance.module.css'

interface Props {
  readonly companyId: string
  readonly namespace: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly canPropose: boolean
  readonly canApprove: boolean
}

type Attempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'submitting' }
  | { readonly phase: 'unknown'; readonly key: string; readonly command: WorkingTermsCommand }
  | { readonly phase: 'done'; readonly reply: Exclude<WorkingTermsCommandReply, { kind: 'unknown' }> }

export function WorkingTermsPanel({ companyId, namespace, partyId, companyAccountId, canPropose, canApprove }: Props) {
  const boundary = useAuthBoundary()
  const queryClient = useQueryClient()
  const queryKey = [namespace, 'finance-working-terms', companyId, partyId, companyAccountId] as const
  const view = useQuery({
    queryKey,
    gcTime: 0,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchWorkingTerms(companyId, partyId, companyAccountId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
      return outcome
    },
  })
  const [reason, setReason] = useState('')
  const [rejection, setRejection] = useState('')
  const [attempt, setAttempt] = useState<Attempt>({ phase: 'idle' })

  const send = async (command: WorkingTermsCommand, key: string) => {
    setAttempt({ phase: 'submitting' })
    const security = boundary.capture()
    const reply = await sendWorkingTermsCommand(companyId, command, key)
    if (reply.kind === 'refused' && (reply.status === 401 || reply.status === 403)) boundary.report(reply.status, security)
    if (reply.kind === 'unknown') {
      setAttempt({ phase: 'unknown', key, command })
      return
    }
    setAttempt({ phase: 'done', reply })
    if (reply.kind === 'answered' && reply.result.outcome === 'Succeeded') {
      setReason('')
      setRejection('')
    }
    await queryClient.invalidateQueries({ queryKey })
  }

  const state = classifyOutcome(view.data ?? { type: 'loading' }) as RemoteViewState<WorkingTermsAccount>
  const frame = (body: ReactNode) => (
    <section aria-label={T.title} className={styles.detail} data-testid="working-terms-panel" data-state={state.kind}>
      <h2>{T.title}</h2>
      <p className={styles.notice}>{T.notice}</p>
      {body}
    </section>
  )
  if (state.kind !== 'ready') return frame(<StateBlock state={state} subject={T.subject} onRetry={() => void view.refetch()} />)
  const account = state.data
  const busy = attempt.phase === 'submitting' || attempt.phase === 'unknown'
  const trimmed = reason.trim()

  const change = (terms: ChosenWorkingTerms, operation: 'set' | 'propose') => (event?: FormEvent) => {
    event?.preventDefault()
    if (trimmed.length === 0 || busy) return
    void send({
      operation,
      body: { partyId, companyAccountId, terms, reason: trimmed, expectedRevision: account.revision },
    }, generateAttemptKey())
  }

  const choices: readonly ChosenWorkingTerms[] = (['Credit', 'Cash'] as const).filter((terms) => terms !== account.terms)
  const pending = account.pending
  return frame(<>
    <dl data-testid="working-terms-current">
      <div className={styles.field}>
        <dt>{T.current}</dt>
        <dd data-working-terms={account.terms}><strong>{WORKING_TERMS_VALUE[account.terms]}</strong></dd>
      </div>
      <div className={styles.field}><dt>{T.revision}</dt><dd>{account.revision}</dd></div>
      {account.effective === null ? null
        : <div className={styles.field}><dt>{T.source}</dt><dd>{WORKING_TERMS_SOURCE[account.effective.source]}</dd></div>}
      {pending === null ? null
        : <div className={styles.field} data-testid="working-terms-pending">
            <dt>{T.pending}</dt>
            <dd>
              {WORKING_TERMS_VALUE[pending.terms]} — {pending.reason}
              {account.isOwnPending ? <span className={styles.hint}>{` ${T.ownPending}`}</span> : null}
            </dd>
          </div>}
    </dl>

    {canApprove || canPropose
      ? <form onSubmit={(event) => event.preventDefault()} data-testid="working-terms-change">
          <label>
            {T.reason}
            <textarea value={reason} maxLength={500} onChange={(event) => setReason(event.target.value)} disabled={busy} />
          </label>
          <div className={styles.actions}>
            {choices.map((terms) => canApprove
              ? <Button key={terms} type="button" disabled={busy || trimmed.length === 0} onClick={change(terms, 'set')}>
                  {terms === 'Credit' ? T.setCredit : T.setCash}
                </Button>
              : pending === null
                ? <Button key={terms} type="button" variant="secondary" disabled={busy || trimmed.length === 0}
                    onClick={change(terms, 'propose')}>
                    {terms === 'Credit' ? T.proposeCredit : T.proposeCash}
                  </Button>
                : null)}
          </div>
        </form>
      : null}

    {canApprove && pending !== null && !account.isOwnPending
      ? <div className={styles.actions} data-testid="working-terms-decision">
          <Button type="button" disabled={busy} onClick={() => void send({
            operation: 'approve', proposalId: pending.id, body: { expectedVersion: pending.version },
          }, generateAttemptKey())}>{T.approve}</Button>
          <label>
            {T.rejectionReason}
            <input value={rejection} maxLength={500} onChange={(event) => setRejection(event.target.value)} disabled={busy} />
          </label>
          <Button type="button" variant="secondary" disabled={busy || rejection.trim().length === 0} onClick={() => void send({
            operation: 'reject', proposalId: pending.id, body: { expectedVersion: pending.version, reason: rejection.trim() },
          }, generateAttemptKey())}>{T.reject}</Button>
        </div>
      : null}

    <AttemptOutcome attempt={attempt} onResend={(key, command) => void send(command, key)}
      onAbandon={() => setAttempt({ phase: 'idle' })} />
  </>)
}

function AttemptOutcome({ attempt, onResend, onAbandon }: {
  readonly attempt: Attempt
  readonly onResend: (key: string, command: WorkingTermsCommand) => void
  readonly onAbandon: () => void
}) {
  switch (attempt.phase) {
    case 'idle':
      return null
    case 'submitting':
      return <p role="status">{T.submitting}</p>
    case 'unknown':
      return (
        <div role="alert" data-testid="working-terms-unknown">
          <p>{T.unknown}</p>
          <Button type="button" onClick={() => onResend(attempt.key, attempt.command)}>{T.resend}</Button>
          <Button type="button" variant="secondary" onClick={onAbandon}>{T.abandon}</Button>
        </div>
      )
    case 'done': {
      const reply = attempt.reply
      if (reply.kind === 'refused') return <p role="alert">{`${T.refused} (${reply.status})`}</p>
      if (reply.result.outcome === 'Succeeded') {
        return <p role="status" data-testid="working-terms-saved">{reply.result.isReplay ? T.replayed : T.saved}</p>
      }
      return (
        <ul role="alert" data-testid="working-terms-issues">
          {reply.result.issues.map((issue) => <li key={`${issue.field}:${issue.code}`}>{workingTermsIssueText(issue.code)}</li>)}
        </ul>
      )
    }
  }
}
