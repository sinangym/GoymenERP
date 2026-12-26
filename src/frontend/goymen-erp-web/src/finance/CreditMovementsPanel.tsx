import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import type { BankAccountMasterPage } from './bankAccountContract'
import type { CreditAccount } from './creditAccountApi'
import { fetchCreditBanks, fetchCreditMovements, sendCreditMovement, type CreditMovement, type CreditMovementInput, type CreditMovementKind, type CreditComponentKind, type CreditNonCashActual, type MovementAttempt, type MovementOutcome } from './creditMovementApi'
import { CREDIT_MOVEMENT_CODE_TEXT, CREDIT_MOVEMENT_TEXT as T } from './creditMovementText'
import styles from './Finance.module.css'
import { CreditAccountingProposalsPanel } from './CreditAccountingProposalsPanel'
import { CreditLimitsPanel } from './CreditLimitsPanel'

const pending = new Map<string, MovementAttempt>()
export function CreditMovementsPanel({ account, namespace }: { readonly account: CreditAccount; readonly namespace: string }) {
  const shell = useShellState(); const boundary = useAuthBoundary(); const company = account.companyId
  const slot = `${namespace}:credit-actual:${account.id}`
  const [editing, setEditing] = useState(false); const [original, setOriginal] = useState<CreditMovement | null>(null)
  const [attempt, setAttempt] = useState<MovementAttempt | null>(() => pending.get(slot) ?? null)
  const [outcome, setOutcome] = useState<MovementOutcome | null>(() => pending.has(slot) ? { type: 'unknown' } : null)
  const [sending, setSending] = useState(false); const [rejectReason, setRejectReason] = useState('')
  const mounted = useRef(true); const busy = useRef(false)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'credit-actual', account.id], queryFn: async ({ signal }) => {
    const stamp = boundary.capture(); const result = await fetchCreditMovements(company, account.id, signal)
    if (result.type === 'http' && [401, 403].includes(result.status)) boundary.report(result.status as 401 | 403, stamp)
    return result
  } })
  const frozen = sending || outcome?.type === 'unknown'
  const send = async (next: MovementAttempt, retry = false) => {
    if (busy.current || frozen && !retry) return
    busy.current = true; setSending(true); setAttempt(next); setOutcome(null); pending.set(slot, next)
    try { const stamp = boundary.capture(); const result = await sendCreditMovement(company, account.id, next)
      if (result.type === 'refused' && [401, 403].includes(result.status)) boundary.report(result.status as 401 | 403, stamp)
      // A transport/auth refusal before the owner reads its receipt cannot settle an earlier unknown write.
      const unresolvedRetry = retry && result.type === 'refused' && [400, 401, 403, 404, 415].includes(result.status)
      if (result.type !== 'unknown' && !unresolvedRetry) pending.delete(slot)
      if (mounted.current) { setOutcome(unresolvedRetry ? { type: 'unknown' } : result); if (result.type === 'applied') { setEditing(false); setOriginal(null) }; void query.refetch() }
    } finally { busy.current = false; if (mounted.current) setSending(false) }
  }
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<readonly CreditMovement[]>
  return <section aria-labelledby={`credit-actual-${account.id}`}><h3 id={`credit-actual-${account.id}`}>{T.title}</h3><p>{T.intro}</p>
    <CreditLimitsPanel account={account} namespace={namespace} refreshVersion={query.dataUpdatedAt} />
    {hasCapability(shell, 'finance.credits.propose') ? <button type="button" disabled={frozen} onClick={() => { setEditing(value => !value); setOriginal(null) }}>{editing ? T.cancel : T.add}</button> : null}
    {editing ? <MovementForm key={original?.id ?? 'new'} account={account} namespace={namespace} original={original} frozen={frozen}
      compensations={state.kind === 'ready' ? state.data.filter(x => x.companyId === company && x.currencyId === account.currencyId && x.source.creditAccountId === account.id && x.status === 'Approved' && x.source.kind === 'NonCashCompensation') : []}
      submit={request => void send({ key: crypto.randomUUID(), operation: 'propose', request })} /> : null}
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.title} onRetry={() => void query.refetch()} /> : state.data.length === 0 ? <p>{T.empty}</p> : state.data.map(row => <article key={row.id}>
      <h4>{T.kinds[row.source.kind]} · {row.source.sourceDocument.reference} · {T.statuses[row.status]}</h4>
      <p>{row.source.transactionDate} · {row.source.accountingDate} · {row.source.reason}</p>
      <ul>{row.source.components.map(part => <li key={part.kind}>{T.components[part.kind]}: {part.amount} · {part.functionalAmount ?? T.unknownTl}</li>)}</ul>
      {row.source.bankEffect ? <p>{T.bankAmount}: {row.source.bankEffect.amount} · {row.source.bankEffect.sourceReference}</p> : null}
      {row.source.nonCashActual ? <><p>{T.nonCashNotice}</p><dl className={styles.facts}>
        <dt>{T.nonCashFields.occurrenceReference}</dt><dd>{row.source.nonCashActual.occurrenceReference}</dd>
        <dt>{T.nonCashFields.funding}</dt><dd>{row.source.nonCashActual.funding === null ? T.absent : T.funding[row.source.nonCashActual.funding]}</dd>
        <dt>{T.nonCashFields.principalSettledAtCompensation}</dt><dd>{row.source.nonCashActual.principalSettledAtCompensation ?? T.absent}</dd>
        <dt>{T.nonCashFields.compensationMovementId}</dt><dd>{row.source.nonCashActual.originalDebt?.compensationMovementId ?? T.absent}</dd>
        <dt>{T.nonCashFields.expectedCompensationVersion}</dt><dd>{row.source.nonCashActual.originalDebt?.expectedCompensationVersion ?? T.absent}</dd>
      </dl></> : null}
      {row.reversedByMovementId ? <p>{T.reversal}</p> : null}
      {row.status === 'Approved' && row.source.kind === 'OpeningBalance' && row.reversedByMovementId === null && hasCapability(shell, 'finance.credits.propose')
        ? <button type="button" disabled={frozen} onClick={() => { setOriginal(row); setEditing(true) }}>{T.correction}</button> : null}
      {row.status === 'Proposed' && hasCapability(shell, 'finance.credits.approve') ? row.isOwnProposal ? <p>{T.own}</p> : <fieldset disabled={frozen}>
        <button type="button" onClick={() => void send({ key: crypto.randomUUID(), operation: 'decide', id: row.id, request: { expectedVersion: row.version, approve: true, reason: null } })}>{T.approve}</button>
        <label>{T.reason}<input value={rejectReason} maxLength={1000} onChange={event => setRejectReason(event.target.value)} /></label>
        <button type="button" disabled={rejectReason.trim() === ''} onClick={() => void send({ key: crypto.randomUUID(), operation: 'decide', id: row.id, request: { expectedVersion: row.version, approve: false, reason: rejectReason.trim() } })}>{T.reject}</button>
      </fieldset> : null}
    </article>)}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null} onClick={() => attempt && void send(attempt, true)}>{T.retry}</button></div> : null}
    {outcome?.type === 'refused' ? <p role="alert">{T.refused} ({outcome.status}) {outcome.codes.map((code) => CREDIT_MOVEMENT_CODE_TEXT[code] ?? code).join(' · ')}</p> : null}
    {outcome?.type === 'applied' ? <p role="status">{T.done}</p> : null}
    <CreditAccountingProposalsPanel company={company} accountId={account.id} namespace={namespace} />
  </section>
}
function MovementForm({ account, namespace, original, frozen, compensations, submit }: { readonly account: CreditAccount; readonly namespace: string; readonly original: CreditMovement | null; readonly frozen: boolean; readonly compensations: readonly CreditMovement[]; readonly submit: (request: CreditMovementInput) => void }) {
  const [kind, setKind] = useState<CreditMovementKind | ''>(original === null ? '' : 'OpeningBalance')
  const [reference, setReference] = useState(''); const [revision, setRevision] = useState(''); const [documentDate, setDocumentDate] = useState('')
  const [date, setDate] = useState(''); const [accountingDate, setAccountingDate] = useState(''); const [reason, setReason] = useState('')
  const [parts, setParts] = useState<{ kind: CreditComponentKind | ''; amount: string; functionalAmount: string }[]>([{ kind: '', amount: '', functionalAmount: '' }])
  const [hasBank, setHasBank] = useState(false); const [bankId, setBankId] = useState(''); const [bankAmount, setBankAmount] = useState(''); const [bankReference, setBankReference] = useState('')
  const [occurrence, setOccurrence] = useState(''); const [funding, setFunding] = useState<Exclude<CreditNonCashActual['funding'], null> | ''>('')
  const [debtSelection, setDebtSelection] = useState<{ readonly id: string; readonly version: string } | null>(null); const [settled, setSettled] = useState('')
  const nonCash = kind === 'NonCashCompensation' || kind === 'NonCashRepayment'
  const bankRequired = kind === 'NonCashRepayment' || kind === 'NonCashCompensation' && funding === 'CompanyDirectDebit'
  const bankAllowed = bankRequired || account.group !== 'NonCash' && (kind === 'Drawdown' || kind === 'Repayment')
  const bankSelected = bankAllowed && (bankRequired || hasBank)
  const debt = compensations.find(x => debtSelection !== null && x.id === debtSelection.id && x.version === debtSelection.version)
  const banks = useQuery({ queryKey: [namespace, 'credit-actual-banks'], enabled: bankSelected, queryFn: ({ signal }) => fetchCreditBanks(account.companyId, signal) })
  const bankState = (banks.isPending ? { kind: 'initial-loading' } : classifyOutcome(banks.data ?? { type: 'malformed' })) as RemoteViewState<BankAccountMasterPage>
  const eligible = bankState.kind === 'ready' ? bankState.data.items.filter(x => x.account.currencyId === account.currencyId && x.account.isActive && x.account.isUsableForReceipt && x.card.moneyEligibility === 'Eligible') : []
  return <form className={styles.form} onSubmit={event => { event.preventDefault(); if (frozen || kind === '' || parts.some(x => x.kind === '')) return
    if (bankSelected && !eligible.some(x => x.account.id === bankId)) return
    if (kind === 'NonCashCompensation' && funding === '' || kind === 'NonCashRepayment' && debt === undefined) return
    submit({ creditAccountId: account.id, expectedCreditVersion: account.version, kind, sourceDocument: { reference, revision, documentDate }, transactionDate: date,
      accountingDate: original === null ? date : accountingDate, components: parts.map(x => ({ kind: x.kind as CreditComponentKind, amount: x.amount, functionalAmount: x.functionalAmount === '' ? null : x.functionalAmount })),
      bankEffect: bankSelected ? { bankAccountId: bankId, amount: bankAmount, sourceReference: bankReference } : null,
      replacesOpeningMovementId: original?.id ?? null, expectedOpeningMovementVersion: original?.version ?? null, reason,
      ...(nonCash ? { nonCashActual: { occurrenceReference: occurrence, funding: kind === 'NonCashCompensation' && funding !== '' ? funding : null,
        originalDebt: kind === 'NonCashRepayment' && debt ? { compensationMovementId: debt.id, expectedCompensationVersion: debt.version } : null,
        principalSettledAtCompensation: kind === 'NonCashCompensation' && funding === 'CompanyDirectDebit' ? settled : null } } : {}) })
  }}><fieldset disabled={frozen}><label>{T.kind}<select required value={kind} disabled={original !== null} onChange={event => setKind(event.target.value as CreditMovementKind)}><option value="">{T.select}</option>
    {Object.entries(T.kinds).filter(([value]) => account.group === 'NonCash'
      ? value !== 'Drawdown' && value !== 'Repayment' : !value.startsWith('NonCash')).map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
    {nonCash ? <><p>{T.nonCashNotice}</p><label>{T.nonCashFields.occurrenceReference}<input required maxLength={200} value={occurrence} onChange={event => setOccurrence(event.target.value)} /></label>
      {kind === 'NonCashCompensation' ? <><label>{T.nonCashFields.funding}<select required value={funding} onChange={event => setFunding(event.target.value as typeof funding)}><option value="">{T.select}</option>
        {Object.entries(T.funding).map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
        {funding === 'CompanyDirectDebit' ? <label>{T.nonCashFields.principalSettledAtCompensation}<input required inputMode="decimal" value={settled} onChange={event => setSettled(event.target.value)} /></label> : null}</>
        : compensations.length === 0 ? <p role="status">{T.noCompensations}</p> : <label>{T.nonCashFields.originalDebt}<select required value={debt?.id ?? ''} onChange={event => { const selected = compensations.find(x => x.id === event.target.value); setDebtSelection(selected ? { id: selected.id, version: selected.version } : null) }}><option value="">{T.select}</option>
          {compensations.map(x => <option key={x.id} value={x.id}>{x.source.sourceDocument.reference} · {x.id} · {x.version}</option>)}</select></label>}
      {kind === 'NonCashRepayment' && debt ? <p>{T.nonCashFields.compensationMovementId}: {debt.id} · {T.nonCashFields.expectedCompensationVersion}: {debt.version}</p> : null}
      {kind === 'NonCashRepayment' && debtSelection !== null && debt === undefined ? <p role="status">{T.compensationChanged}</p> : null}
    </> : null}
    <label>{T.reference}<input required maxLength={200} value={reference} onChange={event => setReference(event.target.value)} /></label>
    <label>{T.revision}<input required maxLength={100} value={revision} onChange={event => setRevision(event.target.value)} /></label>
    <label>{T.documentDate}<input required type="date" value={documentDate} onChange={event => setDocumentDate(event.target.value)} /></label>
    <label>{T.date}<input required type="date" value={date} onChange={event => setDate(event.target.value)} /></label>
    {original !== null ? <><p>{T.correctionNotice}</p><label>{T.accountingDate}<input required type="date" value={accountingDate} onChange={event => setAccountingDate(event.target.value)} /></label></> : null}
    {parts.map((part, index) => <div key={index}><label>{T.component}<select required value={part.kind} onChange={event => setParts(value => value.map((x, i) => i === index ? { ...x, kind: event.target.value as CreditComponentKind } : x))}><option value="">{T.select}</option>
      {Object.entries(T.components).filter(([value]) => value !== 'vat' || account.group === 'Leasing').map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
      <label>{T.amount}<input required inputMode="decimal" value={part.amount} onChange={event => setParts(value => value.map((x, i) => i === index ? { ...x, amount: event.target.value } : x))} /></label>
      <label>{T.tl}<input inputMode="decimal" value={part.functionalAmount} onChange={event => setParts(value => value.map((x, i) => i === index ? { ...x, functionalAmount: event.target.value } : x))} /></label>
      <button type="button" disabled={parts.length === 1} onClick={() => setParts(value => value.filter((_, i) => i !== index))}>{T.remove}</button></div>)}
    <button type="button" disabled={parts.length >= 7} onClick={() => setParts(value => [...value, { kind: '', amount: '', functionalAmount: '' }])}>{T.addComponent}</button>
    {bankAllowed ? <>{bankRequired ? <p>{T.bank}</p> : <label><input type="checkbox" checked={hasBank} onChange={event => setHasBank(event.target.checked)} />{T.bank}</label>}
      {bankSelected ? bankState.kind !== 'ready' ? <StateBlock state={bankState} subject={T.bankAccount} onRetry={() => void banks.refetch()} /> : eligible.length === 0 ? <p>{T.noBanks}</p> : <>
        <label>{T.bankAccount}<select required value={bankId} onChange={event => setBankId(event.target.value)}><option value="">{T.select}</option>{eligible.map(item => <option key={item.account.id} value={item.account.id}>{item.account.displayName}</option>)}</select></label>
        <label>{T.bankAmount}<input required inputMode="decimal" value={bankAmount} onChange={event => setBankAmount(event.target.value)} /></label>
        <label>{T.bankReference}<input required maxLength={200} value={bankReference} onChange={event => setBankReference(event.target.value)} /></label>
      </> : null}</> : null}
    <label>{T.reason}<textarea required maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
    <button type="submit" disabled={bankSelected && eligible.length === 0 || kind === 'NonCashRepayment' && debt === undefined}>{T.propose}</button>
  </fieldset></form>
}
