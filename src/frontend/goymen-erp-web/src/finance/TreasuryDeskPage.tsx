/**
 * H-2 (FNS-D204) — Finans → Hazine masası (route `finance.treasury-desk.view`, under `finance.treasury-balance.read`).
 *
 * Each bank account and each cash account with its internal ledger balance in the account's OWN currency, as of the
 * end of a chosen business date (today by default). The balance is the server's exact text, only regrouped for display:
 * this screen adds, converts, rounds and totals nothing (FNS-D6) — there is no "total" line across accounts.
 *
 * - The account lists are the existing reads under their own names (`GET /finance/bank-accounts`,
 *   `GET /finance/cash-accounts`), read only when the caller holds that list's capability; otherwise the section says
 *   so. Cash proposals and rejections are not treasury accounts yet, so only approved and passive cash accounts are
 *   listed; the server's list decides who sees what.
 * - Each balance is its own read with its own state: one failed or forbidden balance never blanks the page or another
 *   row. A balance the server cannot tell (503) is shown as an error with a retry, never as zero.
 * - A currency code is shown only from Settings' candidates, which only a proposer may read; anyone else sees the
 *   currency's identity, never a guessed code.
 *
 * A company, actor or session change remounts the screen, so no answer of the previous context is drawn.
 */

import { useCallback, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { todayInIstanbul } from '../settings/exchangeRateContract'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import type { CashAccountStatus } from './cashAccountContract'
import { fetchCashAccountCurrencyCandidates, fetchCashAccountMaster } from './cashAccountHttp'
import { isDateOnly } from './dateOnly'
import { formatSignedDecimalTr, type TreasuryAccountKind, type TreasuryBalance } from './treasuryBalanceContract'
import { fetchTreasuryBalance, fetchTreasuryBankAccounts } from './treasuryBalanceHttp'
import { TREASURY_DESK_TEXT as T } from './treasuryDeskText'
import styles from './Finance.module.css'

const HEADING_ID = 'finance-treasury-desk-heading'

export interface TreasuryDeskPageProps {
  /** `finance.bank-accounts.list`: the caller may read the bank account list. */
  readonly canReadBankAccounts: boolean
  /** `finance.cash-accounts.list`: the caller may read the cash account list. */
  readonly canReadCashAccounts: boolean
  /** `finance.cash-accounts.propose`: the caller may read Settings' currency candidates (to name a currency). */
  readonly canReadCurrencyCandidates: boolean
  /** Test seam for "today"; the default is today's business day in Türkiye. */
  readonly today?: string
}

/** One treasury account row as the desk shows it; nothing here is an amount. */
interface DeskAccount {
  readonly kind: TreasuryAccountKind
  readonly id: string
  readonly displayName: string
  readonly currencyId: string
  readonly state: string
}

const CASH_STATE: Readonly<Partial<Record<CashAccountStatus, string>>> = { Approved: T.active, Passive: T.passive }

function useBinding() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  return {
    shell,
    namespace,
    companyId,
    mountKey: `${namespace ?? 'no-context'}::${shell.routeEntryGeneration}::${shell.sessionBinding ?? 'no-session'}`,
  }
}

export function TreasuryDeskPage(props: TreasuryDeskPageProps) {
  const { mountKey } = useBinding()
  return <TreasuryDeskScreen key={mountKey} {...props} />
}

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

/** A decoded list mapped to the desk's rows; every other outcome passes through unchanged. */
function mapOutcome<A, B>(outcome: ViewOutcome<A> | undefined, map: (value: A) => B): ViewOutcome<B> | undefined {
  if (outcome === undefined) return undefined
  if (outcome.type === 'ok-single') return { type: 'ok-single', data: map(outcome.data) }
  if (outcome.type === 'ok') return { type: 'malformed' }
  return outcome
}

type Scope = readonly [string, number, 'finance-treasury-desk']

function TreasuryDeskScreen(props: TreasuryDeskPageProps) {
  const { shell, namespace, companyId } = useBinding()
  const scope: Scope = [namespace ?? 'no-context', shell.routeEntryGeneration, 'finance-treasury-desk']
  const reported = useReporter()
  const enabled = namespace !== null && companyId !== null
  const [throughDate, setThroughDate] = useState(() => props.today ?? todayInIstanbul())
  const dateValid = isDateOnly(throughDate)

  const banks = useQuery({
    queryKey: [...scope, 'bank-accounts'],
    enabled: enabled && props.canReadBankAccounts,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchTreasuryBankAccounts(companyId ?? '', signal)),
  })
  const cash = useQuery({
    queryKey: [...scope, 'cash-accounts'],
    enabled: enabled && props.canReadCashAccounts,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchCashAccountMaster(companyId ?? '', signal)),
  })
  const currencies = useQuery({
    queryKey: [...scope, 'currency-candidates'],
    enabled: enabled && props.canReadCurrencyCandidates,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchCashAccountCurrencyCandidates(companyId ?? '', signal)),
  })
  const currencyNames: ReadonlyMap<string, string> = new Map(
    currencies.data?.type === 'ok-single'
      ? currencies.data.data.items.map((item) => [item.currencyId.toLowerCase(), item.code])
      : [])

  const bankOutcome = mapOutcome(banks.data, (page): readonly DeskAccount[] => page.items.map((item) => ({
    kind: 'bank', id: item.id, displayName: item.displayName, currencyId: item.currencyId,
    state: item.isActive ? T.active : T.inactive,
  })))
  const cashOutcome = mapOutcome(cash.data, (page): readonly DeskAccount[] => page.items.flatMap(({ account }) => {
    const state = CASH_STATE[account.status]
    return state === undefined
      ? []
      : [{ kind: 'cash' as const, id: account.id, displayName: account.displayName, currencyId: account.currencyId, state }]
  }))

  return <section className={styles.list} aria-labelledby={HEADING_ID} data-testid="finance-treasury-desk">
    <h1 id={HEADING_ID}>{T.title}</h1>
    <p className={styles.notice}>{T.notice}</p>
    {companyId === null || namespace === null
      ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.bankSubject} />
      : <>
          <Field label={T.date} help={T.dateHelp} error={dateValid ? undefined : T.dateInvalid}>
            {(control) => <input {...control} type="date" value={throughDate} data-testid="treasury-desk-date"
              onChange={(event) => setThroughDate(event.target.value)} />}
          </Field>
          <AccountSection kind="bank" allowed={props.canReadBankAccounts} outcome={bankOutcome}
            onRetry={() => void banks.refetch()} scope={scope} companyId={companyId}
            throughDate={dateValid ? throughDate : null} currencyNames={currencyNames} />
          <AccountSection kind="cash" allowed={props.canReadCashAccounts} outcome={cashOutcome}
            onRetry={() => void cash.refetch()} scope={scope} companyId={companyId}
            throughDate={dateValid ? throughDate : null} currencyNames={currencyNames} />
        </>}
  </section>
}

function AccountSection({ kind, allowed, outcome, onRetry, scope, companyId, throughDate, currencyNames }: {
  readonly kind: TreasuryAccountKind
  readonly allowed: boolean
  readonly outcome: ViewOutcome<readonly DeskAccount[]> | undefined
  readonly onRetry: () => void
  readonly scope: Scope
  readonly companyId: string
  /** null while the chosen date is not a real day: no balance is asked. */
  readonly throughDate: string | null
  readonly currencyNames: ReadonlyMap<string, string>
}) {
  const bank = kind === 'bank'
  const headingId = `finance-treasury-desk-${kind}`
  return <section aria-labelledby={headingId} data-testid={`treasury-desk-${kind}`}>
    <h2 id={headingId}>{bank ? T.bankHeading : T.cashHeading}</h2>
    <SectionBody kind={kind} allowed={allowed} outcome={outcome} onRetry={onRetry} scope={scope} companyId={companyId}
      throughDate={throughDate} currencyNames={currencyNames} />
  </section>
}

function SectionBody({ kind, allowed, outcome, onRetry, scope, companyId, throughDate, currencyNames }: {
  readonly kind: TreasuryAccountKind
  readonly allowed: boolean
  readonly outcome: ViewOutcome<readonly DeskAccount[]> | undefined
  readonly onRetry: () => void
  readonly scope: Scope
  readonly companyId: string
  readonly throughDate: string | null
  readonly currencyNames: ReadonlyMap<string, string>
}) {
  const bank = kind === 'bank'
  if (!allowed) return <p className={styles.hint} data-section-state="not-allowed">{bank ? T.bankNotAllowed : T.cashNotAllowed}</p>
  const accounts = outcome?.type === 'ok-single' ? outcome.data : null
  if (accounts === null) {
    const state = outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)
    return <StateBlock state={state as RemoteViewState<unknown>} subject={bank ? T.bankSubject : T.cashSubject}
      onRetry={onRetry} />
  }
  if (accounts.length === 0) {
    return <StateBlock state={{ kind: 'empty-no-data' }} subject={bank ? T.bankEmpty : T.cashEmpty} />
  }
  return <table>
    <caption>{bank ? T.bankCaption : T.cashCaption}</caption>
    <thead><tr>
      <th scope="col">{T.column.name}</th>
      <th scope="col">{T.column.currency}</th>
      <th scope="col">{T.column.state}</th>
      <th scope="col">{throughDate === null ? T.column.balance : `${T.column.balance} (${T.balanceAsOf(throughDate)})`}</th>
    </tr></thead>
    <tbody>
      {accounts.map((account) => <AccountRow key={`${account.kind}:${account.id}`} account={account} scope={scope}
        companyId={companyId} throughDate={throughDate} currencyNames={currencyNames} />)}
    </tbody>
  </table>
}

function AccountRow({ account, scope, companyId, throughDate, currencyNames }: {
  readonly account: DeskAccount
  readonly scope: Scope
  readonly companyId: string
  readonly throughDate: string | null
  readonly currencyNames: ReadonlyMap<string, string>
}) {
  const reported = useReporter()
  const balance = useQuery({
    queryKey: [...scope, 'balance', account.kind, account.id, throughDate],
    enabled: throughDate !== null,
    gcTime: 0,
    queryFn: ({ signal }) => reported(() => fetchTreasuryBalance(companyId,
      { kind: account.kind, accountId: account.id, throughDate }, signal)),
  })
  const currency = currencyNames.get(account.currencyId.toLowerCase()) ?? T.currencyUnnamed(account.currencyId)
  return <tr data-account={account.id} data-kind={account.kind}>
    <th scope="row">{account.displayName}</th>
    <td>{currency}</td>
    <td>{account.state}</td>
    <td>
      {throughDate === null
        ? T.dateInvalid
        : <BalanceCell outcome={balance.data} account={account} currencyNames={currencyNames}
            onRetry={() => void balance.refetch()} />}
    </td>
  </tr>
}

type CellState = 'loading' | 'ready' | 'forbidden' | 'not-found' | 'unavailable' | 'malformed' | 'offline' | 'network' |
  'unauthenticated'

function cellState(outcome: ViewOutcome<TreasuryBalance> | undefined): CellState {
  if (outcome === undefined) return 'loading'
  switch (outcome.type) {
    case 'ok-single':
      return 'ready'
    case 'offline':
      return 'offline'
    case 'network-error':
      return 'network'
    case 'http':
      if (outcome.status === 401) return 'unauthenticated'
      if (outcome.status === 403) return 'forbidden'
      if (outcome.status === 404) return 'not-found'
      return outcome.status >= 500 ? 'unavailable' : 'malformed'
    case 'fence-stale':
      return 'loading'
    default:
      return 'malformed'
  }
}

const CELL_TEXT: Readonly<Record<Exclude<CellState, 'ready'>, string>> = {
  loading: T.balance.loading,
  forbidden: T.balance.forbidden,
  'not-found': T.balance.notFound,
  unavailable: T.balance.unavailable,
  malformed: T.balance.malformed,
  offline: T.balance.offline,
  network: T.balance.network,
  unauthenticated: T.balance.unauthenticated,
}

const RETRYABLE: ReadonlySet<CellState> = new Set(['unavailable', 'malformed', 'offline', 'network'])

function BalanceCell({ outcome, account, currencyNames, onRetry }: {
  readonly outcome: ViewOutcome<TreasuryBalance> | undefined
  readonly account: DeskAccount
  readonly currencyNames: ReadonlyMap<string, string>
  readonly onRetry: () => void
}) {
  let state = cellState(outcome)
  let shown: string | null = null
  if (state === 'ready' && outcome?.type === 'ok-single') {
    // The balance is in the account's own currency; an answer naming another currency is not this account's balance.
    shown = outcome.data.currencyId.toLowerCase() === account.currencyId.toLowerCase()
      ? formatSignedDecimalTr(outcome.data.balance)
      : null
    if (shown === null) state = 'malformed'
  }
  if (state === 'ready' && shown !== null) {
    const code = currencyNames.get(account.currencyId.toLowerCase())
    return <span data-balance-state="ready" data-balance={outcome?.type === 'ok-single' ? outcome.data.balance : ''}>
      {code === undefined ? shown : `${shown} ${code}`}
    </span>
  }
  return <span data-balance-state={state} role={state === 'loading' ? 'status' : undefined}>
    {CELL_TEXT[state as Exclude<CellState, 'ready'>]}
    {RETRYABLE.has(state)
      ? <> <Button type="button" variant="ghost" size="sm" onClick={onRetry}>{T.balance.retry}</Button></>
      : null}
  </span>
}
