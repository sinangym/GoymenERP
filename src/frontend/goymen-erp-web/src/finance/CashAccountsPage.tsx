/**
 * E-18 — Finans → Kasa hesapları (the cash account master, API-30; route `finance.cash-accounts.list`).
 *
 * A cash account is a definition only: this screen shows no balance and works out no figure.
 *
 * - The list is the server's `GET /finance/cash-accounts`: a read-only caller gets approved and passive accounts; a
 *   proposer or approver also sees proposals and rejections (least privilege is the server's, never filtered here).
 * - Proposing a new account (`finance.cash-accounts.propose`), a passivation (`…passivation.propose`) and a
 *   reactivation (`…reactivation.propose`) are controls of this list. Each is one command with its own
 *   Idempotency-Key (./cashAccountCommand.ts); a change names the account's version.
 * - The DECISIONS are not here: an opening, a passivation or a reactivation is approved or rejected by a different
 *   actor in the Work inbox. A row waiting for one says so, and offers the Onaylarım link only to a caller who holds
 *   that decision's capability and did not propose it. `isOwnProposal` / `isOwnPendingChange` are information only;
 *   the server refuses a self-decision regardless.
 * - The rules (balance must be zero, one change at a time, currency still a candidate) are the server's; its refusal
 *   codes are shown, never re-implemented.
 *
 * A company, actor or session change remounts the screen, so no answer of the previous context is drawn.
 */

import { useCallback, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { WORK_NAV_PATH } from '../work/workNav'
import type {
  CashAccountCommandResult,
  CashAccountCurrencyCandidates,
  CashAccountMasterItem,
  CashAccountMasterPage,
} from './cashAccountContract'
import {
  CASH_ACCOUNT_PROPOSAL_TARGET,
  useCashAccountAttempt,
  type CashAccountAttempt,
  type CashAccountAttemptBinding,
} from './cashAccountCommand'
import {
  fetchCashAccountCurrencyCandidates,
  fetchCashAccountMaster,
  type CashAccountOperation,
} from './cashAccountHttp'
import {
  CASH_ACCOUNT_PENDING_CHANGE,
  CASH_ACCOUNT_STATUS,
  CASH_ACCOUNT_SUCCESS,
  CASH_ACCOUNT_TEXT as T,
  cashAccountIssueText,
} from './cashAccountText'
import styles from './Finance.module.css'

const HEADING_ID = 'finance-cash-accounts-heading'

export interface CashAccountsPageProps {
  /** `finance.cash-accounts.propose` (route owner's capability answer). */
  readonly canPropose: boolean
  /** `finance.cash-accounts.passivation.propose`. */
  readonly canProposePassivation: boolean
  /** `finance.cash-accounts.reactivation.propose`. */
  readonly canProposeReactivation: boolean
  /** The Work inbox decision capabilities: only where the link to Onaylarım would open for this caller. */
  readonly canDecideOpening: boolean
  readonly canDecidePassivation: boolean
  readonly canDecideReactivation: boolean
}

function useBinding() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const actorId = shell.activeContext?.userId ?? null
  const attemptBinding: CashAccountAttemptBinding | null = companyId === null || actorId === null
    ? null
    : { sessionBinding: shell.sessionBinding, actorId, companyId }
  return {
    shell,
    namespace,
    companyId,
    attemptBinding,
    mountKey: `${namespace ?? 'no-context'}::${shell.routeEntryGeneration}::${shell.sessionBinding ?? 'no-session'}`,
  }
}

export function CashAccountsPage(props: CashAccountsPageProps) {
  const { mountKey } = useBinding()
  return <CashAccountsScreen key={mountKey} {...props} />
}

function useQueryScope(namespace: string | null, generation: number) {
  return [namespace ?? 'no-context', generation, 'finance-cash-accounts'] as const
}

type QueryScope = ReturnType<typeof useQueryScope>

/** A read that reports 401/403 to the shell boundary, like every Finance screen. */
function useReporter() {
  const boundary = useAuthBoundary()
  return useCallback(async <V,>(read: () => Promise<ViewOutcome<V>>) => {
    const snapshot = boundary.capture()
    const outcome = await read()
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
    return outcome
  }, [boundary])
}

/** After a definite success the list is read again; the command is never re-sent. */
function useSettled(scope: QueryScope) {
  const client = useQueryClient()
  return useCallback((result: CashAccountCommandResult) => {
    if (result.outcome === 'Succeeded') void client.invalidateQueries({ queryKey: [...scope, 'list'] })
  }, [client, scope])
}

function useReload(scope: QueryScope) {
  const client = useQueryClient()
  return useCallback(() => void client.invalidateQueries({ queryKey: [...scope, 'list'] }), [client, scope])
}

function CashAccountsScreen(props: CashAccountsPageProps) {
  const { shell, namespace, companyId, attemptBinding } = useBinding()
  const scope = useQueryScope(namespace, shell.routeEntryGeneration)
  const reported = useReporter()
  const enabled = namespace !== null && companyId !== null && attemptBinding !== null

  const list = useQuery({
    queryKey: [...scope, 'list'],
    enabled,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchCashAccountMaster(companyId ?? '', signal)),
  })
  // Settings' candidates are the propose authority's read: only a proposer asks for them.
  const currencies = useQuery({
    queryKey: [...scope, 'currency-candidates'],
    enabled: enabled && props.canPropose,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchCashAccountCurrencyCandidates(companyId ?? '', signal)),
  })
  const currencyNames: ReadonlyMap<string, string> = new Map(
    currencies.data?.type === 'ok-single'
      ? currencies.data.data.items.map((item) => [item.currencyId.toLowerCase(), item.code])
      : [])

  return <section className={styles.list} aria-labelledby={HEADING_ID} data-testid="finance-cash-accounts">
    <h1 id={HEADING_ID}>{T.title}</h1>
    <p className={styles.notice}>{T.notice}</p>
    {companyId === null || attemptBinding === null
      ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.listSubject} />
      : <>
          <AccountList outcome={list.data} currencyNames={currencyNames} binding={attemptBinding} scope={scope}
            props={props} onRetry={() => void list.refetch()} />
          {props.canPropose
            ? <ProposeForm binding={attemptBinding} scope={scope} currencies={currencies.data}
                onRetryCurrencies={() => void currencies.refetch()} />
            : null}
        </>}
  </section>
}

function AccountList({ outcome, currencyNames, binding, scope, props, onRetry }: {
  readonly outcome: ViewOutcome<CashAccountMasterPage> | undefined
  readonly currencyNames: ReadonlyMap<string, string>
  readonly binding: CashAccountAttemptBinding
  readonly scope: QueryScope
  readonly props: CashAccountsPageProps
  readonly onRetry: () => void
}) {
  const page = outcome?.type === 'ok-single' ? outcome.data : null
  if (page === null) {
    const state = outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)
    return <StateBlock state={state as RemoteViewState<unknown>} subject={T.listSubject} onRetry={onRetry} />
  }
  if (page.items.length === 0) return <StateBlock state={{ kind: 'empty-no-data' }} subject={T.listEmpty} />
  return <table>
    <caption>{T.listCaption}</caption>
    <thead><tr>
      <th scope="col">{T.column.name}</th>
      <th scope="col">{T.column.currency}</th>
      <th scope="col">{T.column.status}</th>
      <th scope="col">{T.column.active}</th>
      <th scope="col">{T.column.pending}</th>
      <th scope="col">{T.column.action}</th>
    </tr></thead>
    <tbody>
      {page.items.map((item) => <AccountRow key={item.account.id} item={item} currencyNames={currencyNames}
        binding={binding} scope={scope} props={props} />)}
    </tbody>
  </table>
}

function AccountRow({ item, currencyNames, binding, scope, props }: {
  readonly item: CashAccountMasterItem
  readonly currencyNames: ReadonlyMap<string, string>
  readonly binding: CashAccountAttemptBinding
  readonly scope: QueryScope
  readonly props: CashAccountsPageProps
}) {
  const { account, isOwnProposal, isOwnPendingChange } = item
  const openingPending = account.status === 'Proposed'
  const change = account.pendingChange
  const own = openingPending ? isOwnProposal : change !== null && isOwnPendingChange
  const canDecide = openingPending ? props.canDecideOpening
    : change === 'Passivation' ? props.canDecidePassivation
      : change === 'Reactivation' ? props.canDecideReactivation : false
  const offerPassivation = props.canProposePassivation && account.status === 'Approved' && change === null
  const offerReactivation = props.canProposeReactivation && account.status === 'Passive' && change === null
  return <tr data-account={account.id} data-status={account.status} data-pending={change ?? (openingPending ? 'Opening' : 'none')}>
    <th scope="row">
      {account.displayName}
      {account.rejectionReason === null
        ? null
        : <span className={styles.hint}>{` · ${T.rejectionReason}: ${account.rejectionReason}`}</span>}
    </th>
    <td>{currencyNames.get(account.currencyId.toLowerCase()) ?? T.currencyUnnamed(account.currencyId)}</td>
    <td>{CASH_ACCOUNT_STATUS[account.status]}</td>
    <td>{account.isActive ? T.activeYes : T.activeNo}</td>
    <td>
      {openingPending ? T.pendingOpening : change === null ? T.none : CASH_ACCOUNT_PENDING_CHANGE[change]}
      {(openingPending || change !== null) && own
        ? <p className={styles.hint} data-own="true">{change === null ? T.ownProposal : T.ownPendingChange}</p>
        : null}
      {(openingPending || change !== null) && !own && canDecide
        ? <p><Link to={WORK_NAV_PATH.approvals}>{T.inboxLink}</Link></p>
        : null}
    </td>
    <td>
      {offerPassivation
        ? <ChangeControl binding={binding} scope={scope} item={item} operation="passivation" />
        : null}
      {offerReactivation
        ? <ChangeControl binding={binding} scope={scope} item={item} operation="reactivation" />
        : null}
      {!offerPassivation && !offerReactivation ? T.none : null}
    </td>
  </tr>
}

function AttemptPanel({ attempt, operation, onReload }: {
  readonly attempt: CashAccountAttempt
  readonly operation: CashAccountOperation
  readonly onReload: () => void
}) {
  const state = attempt.state
  switch (state.phase) {
    case 'idle':
      return null
    case 'submitting':
      return <p className={styles.attempt} role="status">{T.submitting}</p>
    case 'unknown':
      return <div className={styles.attempt} role="alert" data-attempt="unknown">
        <p className={styles.attemptTitle}>{T.unknownTitle}</p>
        <p>{T.unknownBody}</p>
        <div className={styles.actions}>
          <Button type="button" variant="primary" onClick={() => void attempt.resend()}>{T.resend}</Button>
          <Button type="button" variant="ghost" onClick={attempt.abandon}>{T.abandon}</Button>
        </div>
      </div>
    case 'refused':
      return <div className={styles.attempt} role="alert" data-attempt="refused">
        <p className={styles.error}>{T.refusedStatus[state.status] ?? T.refusedOther}</p>
        <Button type="button" variant="ghost" onClick={attempt.reset}>{T.dismiss}</Button>
      </div>
    case 'answered': {
      const result = state.result
      const replay = result.isReplay ? <p className={styles.hint}>{T.replayNote}</p> : null
      if (result.outcome === 'Succeeded') {
        return <div className={styles.attempt} role="status" data-attempt="succeeded">
          <p>{CASH_ACCOUNT_SUCCESS[operation]}</p>
          {replay}
          <Button type="button" variant="ghost" onClick={attempt.reset}>{T.dismiss}</Button>
        </div>
      }
      return <div className={styles.attempt} role="alert" data-attempt={result.outcome}>
        <p className={styles.error}>{T.outcome[result.outcome]}</p>
        {result.issues.length > 0
          ? <ul>{result.issues.map((issue) => <li key={`${issue.field}:${issue.code}`}>{cashAccountIssueText(issue.code)}</li>)}</ul>
          : null}
        {replay}
        <div className={styles.actions}>
          {result.outcome === 'VersionConflict'
            ? <Button type="button" variant="secondary" onClick={onReload}>{T.reload}</Button>
            : null}
          <Button type="button" variant="ghost" onClick={attempt.reset}>{T.dismiss}</Button>
        </div>
      </div>
    }
  }
}

/** A passivation or reactivation proposal: confirmed first, then one command naming the version the person saw. */
function ChangeControl({ binding, scope, item, operation }: {
  readonly binding: CashAccountAttemptBinding
  readonly scope: QueryScope
  readonly item: CashAccountMasterItem
  readonly operation: 'passivation' | 'reactivation'
}) {
  const account = item.account
  const attempt = useCashAccountAttempt(binding, operation, account.id, useSettled(scope))
  const reload = useReload(scope)
  const [confirming, setConfirming] = useState(false)
  const [blocked, setBlocked] = useState(false)
  const busy = attempt.state.phase === 'submitting'
  const outstanding = attempt.pending !== null
  const open = operation === 'passivation' ? T.passivationOpen : T.reactivationOpen
  const send = async () => {
    setBlocked(false)
    const result = await attempt.submit({ operation, accountId: account.id, body: { expectedVersion: account.version } })
    if (result === 'blocked') setBlocked(true)
    else setConfirming(false)
  }
  return <div data-control={operation}>
    {confirming && !outstanding
      ? <div role="group" aria-labelledby={`cash-account-${operation}-${account.id}`}>
          <p id={`cash-account-${operation}-${account.id}`} className={styles.attemptTitle}>
            {operation === 'passivation' ? T.confirmPassivation : T.confirmReactivation}
          </p>
          <div className={styles.actions}>
            <Button type="button" variant="primary" size="sm" disabled={busy} aria-busy={busy}
              onClick={() => void send()}>{T.confirm}</Button>
            <Button type="button" variant="ghost" size="sm" onClick={() => setConfirming(false)}>{T.cancel}</Button>
          </div>
        </div>
      : <Button type="button" variant="secondary" size="sm" disabled={busy || outstanding}
          aria-label={`${open}: ${account.displayName}`} onClick={() => setConfirming(true)}>{open}</Button>}
    {blocked ? <p className={styles.error} role="alert">{T.blocked}</p> : null}
    <AttemptPanel attempt={attempt} operation={operation} onReload={reload} />
  </div>
}

interface FormErrors {
  readonly displayName: string | null
  readonly currency: string | null
}

const NO_ERRORS: FormErrors = { displayName: null, currency: null }

function ProposeForm({ binding, scope, currencies, onRetryCurrencies }: {
  readonly binding: CashAccountAttemptBinding
  readonly scope: QueryScope
  readonly currencies: ViewOutcome<CashAccountCurrencyCandidates> | undefined
  readonly onRetryCurrencies: () => void
}) {
  const attempt = useCashAccountAttempt(binding, 'propose', CASH_ACCOUNT_PROPOSAL_TARGET, useSettled(scope))
  const reload = useReload(scope)
  const [displayName, setDisplayName] = useState('')
  const [currencyId, setCurrencyId] = useState('')
  const [errors, setErrors] = useState<FormErrors>(NO_ERRORS)
  const [blocked, setBlocked] = useState(false)
  const base = 'cash-account-propose'
  const busy = attempt.state.phase === 'submitting'
  const currencyItems = currencies?.type === 'ok-single' ? currencies.data.items : []

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBlocked(false)
    const name = displayName.trim()
    const next: FormErrors = {
      displayName: name.length === 0 ? T.displayNameRequired : null,
      currency: currencyId.length === 0 ? T.currencyRequired : null,
    }
    setErrors(next)
    if (next.displayName !== null || next.currency !== null) return
    const result = await attempt.submit({ operation: 'propose', body: { displayName: name, currencyId } })
    if (result === 'blocked') setBlocked(true)
  }

  const described = (field: string, error: string | null) => error === null ? undefined : `${base}-${field}-error`
  const fieldError = (field: string, error: string | null) =>
    error === null ? null : <p id={`${base}-${field}-error`} className={styles.error}>{error}</p>

  return <form className={styles.form} onSubmit={(event) => void submit(event)} noValidate
    aria-labelledby={`${base}-heading`} data-form="propose">
    <h2 id={`${base}-heading`}>{T.proposeHeading}</h2>
    <p className={styles.hint}>{T.proposeNotice}</p>
    <div className={styles.field}>
      <label htmlFor={`${base}-name`}>{T.displayName}</label>
      <input id={`${base}-name`} type="text" autoComplete="off" value={displayName}
        onChange={(event) => setDisplayName(event.target.value)} aria-invalid={errors.displayName !== null}
        aria-describedby={described('name', errors.displayName)} />
      {fieldError('name', errors.displayName)}
    </div>
    {currencies?.type !== 'ok-single'
      ? <StateBlock state={(currencies === undefined ? { kind: 'initial-loading' } : classifyOutcome(currencies)) as
          RemoteViewState<unknown>} subject={T.currencySubject} onRetry={onRetryCurrencies} />
      : currencyItems.length === 0
        ? <p className={styles.error} role="alert">{T.noCurrencies}</p>
        : <div className={styles.field}>
            <label htmlFor={`${base}-currency`}>{T.currency}</label>
            <select id={`${base}-currency`} value={currencyId} onChange={(event) => setCurrencyId(event.target.value)}
              aria-invalid={errors.currency !== null} aria-describedby={described('currency', errors.currency)}>
              <option value="">{T.currencyPlaceholder}</option>
              {currencyItems.map((item) => <option key={item.currencyId} value={item.currencyId}>
                {`${item.code} — ${item.displayLabel}`}
              </option>)}
            </select>
            {fieldError('currency', errors.currency)}
          </div>}
    <div className={styles.actions}>
      <Button type="submit" variant="primary" disabled={busy || currencyItems.length === 0} aria-busy={busy}>
        {T.proposeSubmit}
      </Button>
    </div>
    {blocked ? <p className={styles.error} role="alert">{T.blocked}</p> : null}
    <AttemptPanel attempt={attempt} operation="propose" onReload={reload} />
  </form>
}
