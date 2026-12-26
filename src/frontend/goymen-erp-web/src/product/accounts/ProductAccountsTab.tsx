import { useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ACCOUNTING_CAPABILITY } from '../../accounting/capabilities'
import { fetchAccountPlan } from '../../accounting/accountPlanApi'
import { useShellState } from '../../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../../shell/shellState'
import { StateBlock } from '../../shell/StateBlock'
import { classifyOutcome } from '../../shell/uiState'
import { useAuthBoundary } from '../../shell/useAuthBoundary'
import { isBoundUuid } from '../wireGuards'
import styles from '../ProductDetailPage.module.css'
import { fetchPostingMarks, fetchProductAccounts, proposeProductAccounts, type ProductAccountProposalLine, type ProductAccountProposalOutcome } from './api'
import { ACCOUNT_ROLES, type AccountRole } from './contract'
import { accountCandidates } from './picker'
import type { ProductAccountRule } from './contract'
import { ACCOUNTS_TEXT as T, ROLE_LABEL, refusalText, waitingText } from './text'

/** The existing Accounting mapping read capability; this tab opens no permission of its own. */
export const ACCOUNTS_READ_CAPABILITY = 'accounting.posting-mappings.read'

const effectText = (effect: ProductAccountRule['effect']) =>
  effect === 'Account' ? T.effectAccount : effect === 'NotApplicable' ? T.effectNotApplicable : T.effectEnded
const statusText = (status: ProductAccountRule['status']) =>
  status === 'Proposed' ? T.statusProposed : status === 'Approved' ? T.statusApproved
    : status === 'Superseded' ? T.statusSuperseded : T.statusRejected
const scopeText = (rule: ProductAccountRule) => rule.locationId !== null ? T.location : rule.branchId !== null ? T.branch : T.allProduct

export function ProductAccountsTab({ companyId, productId, familyId, queryNamespace }: {
  readonly companyId: string; readonly productId: string; readonly familyId: string | null; readonly queryNamespace: string
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  // inceleme: the unclear proposal's key and body live here, outside the form, so a failed re-read of the card (which
  // replaces the form with a state block) never loses them; the same body is sent again with the same key.
  const attemptRef = useRef<ProposalAttempt | null>(null)
  const [attempt] = useState<AttemptStore>(() => ({ read: () => attemptRef.current, write: (value) => { attemptRef.current = value } }))
  const context = contextKey(shell)
  const actual = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const allowed = hasCapability(shell, ACCOUNTS_READ_CAPABILITY)
  const bound = context !== null && actual !== null && isBoundUuid(companyId) && isBoundUuid(productId)
    && companyId.toLowerCase() === actual.toLowerCase() && queryNamespace === contextKeyString(context)
  const query = useQuery({
    queryKey: [queryNamespace, shell.routeEntryGeneration, shell.requestFenceGeneration, 'product-accounts', productId, familyId],
    enabled: allowed && bound, retry: false, staleTime: 0, refetchOnMount: 'always',
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const result = await fetchProductAccounts(companyId, productId, familyId, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    },
  })
  // Without the mapping read the tab stays out of the card entirely (no request, no empty table).
  if (!allowed) return null
  if (!bound) return <StateBlock subject={T.subject} state={{ kind: 'stale-rejected' }} />
  // inceleme: a refresh keeps the shown answer (and the form with its pending key and message) on screen.
  const data = query.data?.type === 'ok-single' ? query.data.data : null
  return <section className={styles.section} aria-labelledby={`accounts-heading-${productId}`}>
    <h2 id={`accounts-heading-${productId}`}>{T.heading}</h2>
    <p className={styles.note}>{T.intro}</p>
    {data === null ? <StateBlock subject={T.subject} onRetry={() => void query.refetch()}
      state={query.isFetching ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'loading' })} /> : <>
      <p>{T.day}: {data.day}</p>
      {data.unverifiedAccountCount > 0 ? <p role="alert">{T.unverified(data.unverifiedAccountCount)}</p> : null}
      <table aria-label={T.heading}><thead><tr>
        <th scope="col">{T.role}</th><th scope="col">{T.account}</th><th scope="col">{T.basis}</th><th scope="col">{T.verified}</th>
      </tr></thead><tbody>{data.roles.map((answer) => <tr key={answer.role}>
        <th scope="row">{ROLE_LABEL[answer.role]}</th>
        <td>{answer.accountCode ?? `${T.undefinedAccount} — ${waitingText(answer.waitingReason!)}`}</td>
        <td>{answer.basis === null ? T.none : answer.basis === 'product-rule' ? T.productRule : T.groupTemplate}</td>
        <td>{answer.accountId === null ? T.none : answer.accountVerified ? T.yes : T.no}</td>
      </tr>)}</tbody></table>
      <h3>{T.rulesHeading}</h3>
      {data.rules.length === 0 ? <p>{T.noRules}</p> : <table aria-label={T.rulesHeading}><thead><tr>
        <th scope="col">{T.role}</th><th scope="col">{T.scope}</th><th scope="col">{T.ruleEffect}</th><th scope="col">{T.account}</th>
        <th scope="col">{T.validFrom}</th><th scope="col">{T.status}</th><th scope="col">{T.reason}</th><th scope="col">{T.decisionNote}</th>
      </tr></thead><tbody>{data.rules.map((rule) => <tr key={rule.id}>
        <td>{ROLE_LABEL[rule.role]}</td><td>{scopeText(rule)}</td><td>{effectText(rule.effect)}</td><td>{rule.accountCode ?? T.none}</td>
        <td>{rule.validFrom}</td><td>{statusText(rule.status)}</td><td>{rule.reason}</td><td>{rule.decisionNote ?? T.none}</td>
      </tr>)}</tbody></table>}
      <p className={styles.note}>{T.writesPending}</p>
      {hasCapability(shell, ACCOUNTING_CAPABILITY.postingMappingsPrepare) ? <ProposeAccountForm companyId={companyId} productId={productId}
        day={data.day} planAllowed={hasCapability(shell, ACCOUNTING_CAPABILITY.accountPlan)} namespace={queryNamespace} attempt={attempt}
        onDone={() => void query.refetch()} /> : null}
    </>}
  </section>
}

interface ProposalAttempt { readonly body: string; readonly key: string }
/** The tab's own store of the one unclear proposal (outside the form; never a prop the form mutates). */
interface AttemptStore { readonly read: () => ProposalAttempt | null; readonly write: (value: ProposalAttempt | null) => void }

const outcomeText = (outcome: ProductAccountProposalOutcome) => outcome.type === 'applied' ? (outcome.replayed ? T.replayed : T.sent)
  : outcome.type === 'unknown' ? T.unknownSend : outcome.status === 403 ? T.forbidden : refusalText(outcome.code)

/** One line per proposal; the decision is Accounting's (another person). The same body re-uses its key. */
function ProposeAccountForm({ companyId, productId, day, planAllowed, namespace, attempt, onDone }: {
  readonly companyId: string; readonly productId: string; readonly day: string; readonly planAllowed: boolean; readonly namespace: string
  readonly attempt: AttemptStore; readonly onDone: () => void
}) {
  // A form mounted again after a failed read restores the unclear proposal it was sending (fields frozen, same key).
  const [restored] = useState(() => {
    const pending = attempt.read()
    return pending === null ? null : JSON.parse(pending.body) as { readonly reason: string; readonly lines: readonly ProductAccountProposalLine[] }
  })
  const [role, setRole] = useState<AccountRole>(restored?.lines[0].role ?? '150')
  const [effect, setEffect] = useState<ProductAccountProposalLine['effect']>(restored?.lines[0].effect ?? 'Account')
  const [accountId, setAccountId] = useState(restored?.lines[0].accountId ?? '')
  const [validFrom, setValidFrom] = useState(restored?.lines[0].validFrom ?? day)
  const [reason, setReason] = useState(restored?.reason ?? '')
  const [message, setMessage] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const boundary = useAuthBoundary()
  const [retrying, setRetrying] = useState(restored !== null)
  const plan = useQuery({
    queryKey: [namespace, 'product-accounts-picker'], enabled: planAllowed, retry: false, staleTime: 0,
    queryFn: async ({ signal }) => ({ plan: await fetchAccountPlan(companyId, signal), marks: await fetchPostingMarks(companyId, signal) }),
  })
  const view = plan.data?.plan.type === 'ok-single' ? plan.data.plan.data : null
  const candidates = view !== null && plan.data?.marks !== null && plan.data?.marks !== undefined ? accountCandidates(view.accounts, plan.data.marks, role) : null
  async function submit() {
    const text = reason.trim()
    if (text === '' || text.length > 500 || (effect === 'Account' && accountId === '')) { setMessage(T.required); return }
    const line: ProductAccountProposalLine = effect === 'Account' ? { productId, role, effect, validFrom, accountId } : { productId, role, effect, validFrom }
    const body = JSON.stringify({ reason: text, lines: [line] })
    const current = attempt.read()?.body === body ? attempt.read()! : { body, key: crypto.randomUUID() }
    attempt.write(current)
    setBusy(true)
    const security = boundary.capture()
    const outcome = await proposeProductAccounts(companyId, productId, text, [line], current.key)
    setBusy(false)
    if (outcome.type === 'refused' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    setMessage(outcomeText(outcome))
    setRetrying(outcome.type === 'unknown')
    if (outcome.type !== 'unknown') attempt.write(null)
    if (outcome.type === 'applied') onDone()
  }
  return <form aria-label={T.proposeHeading} onSubmit={(event) => { event.preventDefault(); void submit() }}>
    <h3>{T.proposeHeading}</h3>
    <label>{T.role} <select value={role} disabled={retrying} onChange={(event) => { setRole(event.currentTarget.value as AccountRole); setAccountId('') }}>
      {ACCOUNT_ROLES.map((item) => <option key={item} value={item}>{ROLE_LABEL[item]}</option>)}</select></label>
    <label>{T.effect} <select value={effect} disabled={retrying} onChange={(event) => setEffect(event.currentTarget.value as ProductAccountProposalLine['effect'])}>
      <option value="Account">{T.effectAccount}</option><option value="NotApplicable">{T.effectNotApplicable}</option><option value="Ended">{T.effectEnded}</option>
    </select></label>
    {effect !== 'Account' ? null : !planAllowed ? <p className={styles.note}>{T.planRequired}</p>
      : plan.isFetching ? null : view === null || candidates === null ? <p role="alert">{T.planUnavailable}</p>
      : view.source === null ? <p role="alert">{T.noPlan}</p> : candidates.length === 0 ? <p>{T.noCandidates}</p>
      : <label>{T.accountPick} <select value={accountId} disabled={retrying} onChange={(event) => setAccountId(event.currentTarget.value)}>
        <option value="">—</option>
        {candidates.map((item) => <option key={item.accountId} value={item.accountId}>{`${item.code} · ${item.name}${item.verified ? '' : ` (${T.notVerified})`}`}</option>)}
      </select></label>}
    <label>{T.validFrom} <input type="date" value={validFrom} disabled={retrying} onChange={(event) => setValidFrom(event.currentTarget.value)} /></label>
    <label>{T.reason} <input value={reason} maxLength={500} disabled={retrying} aria-describedby="product-accounts-reason-help" onChange={(event) => setReason(event.currentTarget.value)} /></label>
    <span id="product-accounts-reason-help">{T.reasonHelp}</span>
    {retrying ? <p className={styles.note}>{T.frozen}</p> : null}
    <button type="submit" disabled={busy}>{retrying ? T.retry : T.send}</button>
    {message === null ? null : <p role="status">{message}</p>}
  </form>
}
