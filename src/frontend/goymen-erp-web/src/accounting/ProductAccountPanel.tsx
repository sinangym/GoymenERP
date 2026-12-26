import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchProductCard } from '../product/api'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import styles from './Accounting.module.css'
import { shortRef } from './accountingText'
import { POSTING_MAPPING_TEXT as M } from './postingMappingText'
import { fetchAccountPostingMarks, fetchPendingProductAccounts, sendRuleCommand, type AccountPostingMark, type ProductAccountRule, type RuleAttempt,
  type RuleOutcome, type RuleSubject } from './productAccountApi'
import { PRODUCT_ACCOUNT_TEXT as T } from './productAccountText'

type Accounts = readonly { readonly accountId: string; readonly code: string; readonly name: string }[]
interface Lists { readonly rules: readonly ProductAccountRule[]; readonly marks: readonly AccountPostingMark[] }
interface Props { readonly company: string; readonly actor: string; readonly namespace: string; readonly accounts: Accounts; readonly canPrepare: boolean; readonly canActivate: boolean }

/** KIM-D152: what Accounting decides about product accounts. Proposals come from the product card; the one who proposed never decides. */
export function ProductAccountPanel({ company, actor, namespace, accounts, canPrepare, canActivate }: Props) {
  const [open, setOpen] = useState(false); const boundary = useAuthBoundary()
  const [attempt, setAttempt] = useState<RuleAttempt | null>(null); const [outcome, setOutcome] = useState<RuleOutcome | null>(null); const [sending, setSending] = useState(false)
  const inFlight = useRef(false); const mounted = useRef(true)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const query = useQuery({ queryKey: [namespace, 'accounting-product-accounts'], enabled: open, queryFn: async ({ signal }): Promise<ViewOutcome<Lists>> => {
    const security = boundary.capture()
    const [rules, marks] = await Promise.all([fetchPendingProductAccounts(company, signal), fetchAccountPostingMarks(company, signal)])
    if (rules.type === 'ok-single' && marks.type === 'ok-single') return { type: 'ok-single', data: { rules: rules.data, marks: marks.data } }
    const failed = (rules.type === 'ok-single' ? marks : rules) as ViewOutcome<never>
    if (failed.type === 'http' && (failed.status === 401 || failed.status === 403)) boundary.report(failed.status, security)
    return failed
  } })
  const send = async (next: RuleAttempt, retry = false) => {
    if (inFlight.current || outcome?.type === 'unknown' && !retry) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null)
    try {
      const security = boundary.capture(); const answer = await sendRuleCommand(company, next)
      if (answer.type === 'refused' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
      if (mounted.current) { setOutcome(answer); if (answer.type !== 'unknown') void query.refetch() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  const frozen = sending || outcome?.type === 'unknown'
  const decide = (subject: RuleSubject, rows: readonly { readonly id: string; readonly version: number }[], approve: boolean) => void send({ key: crypto.randomUUID(),
    path: `/${subject}/decision`, status: 200, ids: rows.map(row => row.id), body: { lines: rows.map(row => ({ id: row.id, expectedVersion: row.version, approve })) } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<Lists>
  return <section aria-labelledby="product-account-title"><h2 id="product-account-title">{T.title}</h2>
    <button type="button" disabled={frozen} onClick={() => open ? void query.refetch() : setOpen(true)}>{open ? T.refresh : T.show}</button>
    {!open ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <><p>{T.note}</p>
      <h3>{T.rules}</h3>{state.data.rules.length === 0 ? <p>{T.noRules}</p>
        : <Pending label={T.rules} rows={state.data.rules} heads={[T.product, T.role, T.place, T.from, T.decision]} actor={actor} disabled={frozen} canDecide={canActivate} name={row => `${shortRef(row.productId)} ${row.role} ${row.validFrom}`}
          onDecide={(rows, approve) => decide('product-accounts', rows, approve)} cells={row => <><td><ProductName company={company} namespace={namespace} productId={row.productId} /></td><td>{M.keys[row.role]}</td>
            <td>{row.locationId !== null ? T.warehouse(shortRef(row.locationId)) : row.branchId !== null ? T.branch(shortRef(row.branchId)) : T.everywhere}</td><td>{row.validFrom}</td>
            <td>{row.effect === 'Account' ? `${row.accountCode}${row.accountVerified ? '' : ` (${T.unverified})`}` : T.effects[row.effect]}</td></>} />}
      <h3>{T.marks}</h3>{state.data.marks.length === 0 ? <p>{T.noMarks}</p>
        : <Pending label={T.marks} rows={state.data.marks} heads={[T.account, T.state]} actor={actor} disabled={frozen} canDecide={canActivate} name={row => row.accountCode}
          onDecide={(rows, approve) => decide('account-posting-marks', rows, approve)} cells={row => <><td>{row.accountCode}</td>
            <td>{row.isClosed ? T.closed : T.open} · {row.status === 'Proposed' ? T.pending : T.inForce}</td></>} />}
      {canPrepare ? <ProposeMark accounts={accounts} disabled={frozen} onSend={body => void send({ key: crypto.randomUUID(), path: '/account-posting-marks', status: 201, ids: null, body })} /> : null}</>}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null}
      onClick={() => attempt !== null && void send(attempt, true)}>{T.retry}</button></div> : null}
    {outcome?.type === 'refused' ? <p role="alert">{Object.hasOwn(T.codes, outcome.code) ? T.codes[outcome.code] : T.refused} ({outcome.status})</p> : null}
    {outcome?.type === 'applied' ? <p role="status">{T.done}</p> : null}
  </section>
}

type Row = ProductAccountRule | AccountPostingMark
/** Every row is chosen on its own, so a group proposal can be approved in part. */
function Pending<TRow extends Row>({ label, rows, heads, cells, name, actor, disabled, canDecide, onDecide }: { readonly label: string; readonly rows: readonly TRow[]; readonly heads: readonly string[]
  readonly cells: (row: TRow) => React.ReactNode; readonly name: (row: TRow) => string; readonly actor: string; readonly disabled: boolean; readonly canDecide: boolean
  readonly onDecide: (rows: readonly TRow[], approve: boolean) => void }) {
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set())
  const mine = (row: TRow) => row.proposedByUserId.toLowerCase() === actor.toLowerCase()
  const open = rows.filter(row => row.status === 'Proposed' && !mine(row)); const picked = open.filter(row => chosen.has(row.id))
  const toggle = (id: string) => { const next = new Set(chosen); if (!next.delete(id)) next.add(id); setChosen(next) }
  return <><div className={styles.tableWrap}><table aria-label={label} className={styles.table}><thead><tr>{canDecide ? <th scope="col">{T.choose}</th> : null}
    {[...heads, T.reason].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
    <tbody>{rows.map(row => <tr key={row.id}>{canDecide ? <td>{row.status !== 'Proposed' ? null : mine(row) ? T.own
      : <input type="checkbox" aria-label={T.select(name(row))} disabled={disabled} checked={chosen.has(row.id)} onChange={() => toggle(row.id)} />}</td> : null}
      {cells(row)}<td>{row.reason}</td></tr>)}</tbody></table></div>
    {canDecide && open.length > 0 ? <p><button type="button" disabled={disabled || picked.length === 0} onClick={() => onDecide(picked, true)}>{T.approve}</button>
      <button type="button" disabled={disabled || picked.length === 0} onClick={() => onDecide(picked, false)}>{T.reject}</button></p> : null}</>
}

function ProductName({ company, namespace, productId }: { readonly company: string; readonly namespace: string; readonly productId: string }) {
  const card = useQuery({ queryKey: [namespace, 'accounting-product-account-name', productId], retry: false, queryFn: ({ signal }) => fetchProductCard(productId, { companyId: company }, signal) })
  return <>{card.data?.type === 'ok-single' ? `${card.data.data.product.code} · ${card.data.data.product.name}` : card.isPending ? shortRef(productId) : T.productUnread(shortRef(productId))}</>
}

function ProposeMark({ accounts, disabled, onSend }: { readonly accounts: Accounts; readonly disabled: boolean; readonly onSend: (body: unknown) => void }) {
  const [accountId, setAccountId] = useState(''); const [closed, setClosed] = useState(false); const [reason, setReason] = useState('')
  return <fieldset disabled={disabled}><legend>{T.propose}</legend><div className={styles.form}>
    <label className={styles.control}>{T.account}<select value={accountId} onChange={event => setAccountId(event.target.value)}><option value="">{T.chooseAccount}</option>
      {accounts.map(account => <option key={account.accountId} value={account.accountId}>{account.code} · {account.name}</option>)}</select></label>
    <label className={styles.control}>{T.markState}<select value={closed ? 'closed' : 'open'} onChange={event => setClosed(event.target.value === 'closed')}>
      <option value="open">{T.open}</option><option value="closed">{T.closed}</option></select></label>
    <label className={styles.control}>{T.reasonInput}<input value={reason} maxLength={500} onChange={event => setReason(event.target.value)} /></label></div>
    <button type="button" disabled={accountId === '' || reason.trim() === ''} onClick={() => { onSend({ lines: [{ accountId, isClosed: closed }], reason: reason.trim() }); setAccountId(''); setReason('') }}>{T.send}</button>
  </fieldset>
}
