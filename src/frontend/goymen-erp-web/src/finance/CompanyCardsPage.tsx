import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { currencyFallback } from './bankAccountText'
import { FINANCE_CAPABILITY } from './capabilities'
import type { CardCurrency, CardDetail, CardPartyDisplay, CardPaymentAccount, CardProposal, CardSpend, CardStatement, CardWorkspace,
  CompanyCard } from './companyCardContract'
import { fetchCard, fetchCardWorkspace, sendCard, type CardAttempt, type CardCommandOutcome } from './companyCardHttp'
import { CARD_TEXT as T } from './companyCardText'
import { isDateOnly } from './dateOnly'
import { isPositiveDecimalText } from './decimalText'
import { FinancePartyPicker } from './FinancePartyPicker'
import { financePartyLabel } from './partyLabel'
import styles from './Finance.module.css'

/**
 * KK-2 (FNS-D201, E-42): the company card workspace. Cards and their usage, the pending maker-checker proposals, and one
 * card's slips, statements and statement payments. Every figure and candidate list is the server's; the screen sends the
 * user's choice with an idempotency key and shows the server's answer. An unknown outcome keeps its key for the retry.
 */
const unresolved = new Map<string, CardAttempt>()

export function CompanyCardsPage() {
  const shell = useShellState(); const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  return <Workspace key={`${namespace}:${shell.routeEntryGeneration}`} namespace={namespace} />
}

interface Labels {
  readonly party: (id: string) => string
  readonly currency: (id: string) => string
  readonly account: (id: string) => string
}

function labels(currencies: readonly CardCurrency[], parties: readonly CardPartyDisplay[], accounts: readonly CardPaymentAccount[],
  order: readonly string[]): Labels {
  const codes = new Map(currencies.map(entry => [entry.currencyId, entry.code]))
  const names = new Map(parties.map(entry => [entry.partyId, financePartyLabel(entry)]))
  const accountNames = new Map(accounts.map(entry => [entry.bankAccountId, entry.displayName]))
  const hidden = new Map<string, string>()
  for (const id of order) if (!names.has(id) && !hidden.has(id)) hidden.set(id, T.hiddenParty(hidden.size + 1))
  return {
    party: id => names.get(id) ?? hidden.get(id) ?? T.hiddenParty(hidden.size + 1),
    currency: id => codes.get(id) ?? currencyFallback(id),
    account: id => accountNames.get(id) ?? T.hiddenAccount,
  }
}

function useCommand(namespace: string | null, company: string, onSettled: () => void) {
  const boundary = useAuthBoundary()
  const [attempt, setAttempt] = useState<CardAttempt | null>(() => namespace === null ? null : unresolved.get(namespace) ?? null)
  const [outcome, setOutcome] = useState<CardCommandOutcome | null>(() => namespace !== null && unresolved.has(namespace) ? { type: 'unknown' } : null)
  const [sending, setSending] = useState(false)
  const mounted = useRef(true); const inFlight = useRef(false)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const send = async (next: CardAttempt, retry = false) => {
    if (namespace === null || inFlight.current || (outcome?.type === 'unknown' && !retry)) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null); unresolved.set(namespace, next)
    try {
      const stamp = boundary.capture(); const result = await sendCard(company, next)
      if (result.type === 'refused' && (result.status === 401 || result.status === 403)) boundary.report(result.status, stamp)
      if (result.type !== 'unknown') unresolved.delete(namespace)
      if (mounted.current) { setOutcome(result); if (result.type !== 'unknown') onSettled() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  return { attempt, outcome, sending, frozen: sending || outcome?.type === 'unknown', send, clear: () => setOutcome(null) }
}

function Workspace({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState(); const boundary = useAuthBoundary()
  const company = shell.activeContext?.companyId ?? ''
  const single = namespace !== null && company !== '' && shell.activeContext?.scopeMode === 'single'
  const can = { propose: hasCapability(shell, FINANCE_CAPABILITY.companyCardsPropose),
    approve: hasCapability(shell, FINANCE_CAPABILITY.companyCardsApprove), record: hasCapability(shell, FINANCE_CAPABILITY.companyCardsRecord) }
  const [creating, setCreating] = useState(false); const [selected, setSelected] = useState<string | null>(null)
  const [epoch, setEpoch] = useState(0)
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'finance-company-cards', epoch], enabled: single,
    queryFn: async ({ signal }) => { const stamp = boundary.capture(); const answer = await fetchCardWorkspace(company, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
      return answer } })
  const command = useCommand(namespace, company, () => setEpoch(value => value + 1))
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<CardWorkspace>
  const workspace = state.kind === 'ready' ? state.data : null
  const names = workspace === null ? null : labels(workspace.currencies, workspace.partyDisplays, workspace.paymentAccounts,
    [...workspace.cards.map(card => card.bankPartyId), ...workspace.pendingProposals.map(proposal => proposal.bankPartyId)])
  const card = workspace?.cards.find(entry => entry.id === selected)
  return <section className={styles.page} aria-labelledby="cards-title"><h1 id="cards-title">{T.title}</h1><p>{T.intro}</p>
    {!single ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      : workspace === null || names === null ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <>
        <button type="button" disabled={command.frozen} onClick={() => void query.refetch()}>{T.refresh}</button>
        {can.propose ? <button type="button" disabled={command.frozen} onClick={() => { setCreating(value => !value); command.clear() }}>
          {creating ? T.closeForm : T.newCard}</button> : null}
        {creating ? <NewCardForm company={company} namespace={namespace!} workspace={workspace} frozen={command.frozen}
          send={attempt => void command.send(attempt)} /> : null}
        <Cards cards={workspace.cards} names={names} frozen={command.frozen} onSelect={id => { setSelected(id); command.clear() }} />
        <Proposals proposals={workspace.pendingProposals} names={names} canApprove={can.approve} frozen={command.frozen}
          send={attempt => void command.send(attempt)} />
        {selected !== null && card === undefined ? <StateBlock state={{ kind: 'not-found' }} subject={T.subject} /> : null}
        {card !== undefined ? <CardPanel key={`${card.id}:${epoch}`} namespace={namespace!} company={company} card={card} workspace={workspace}
          canPropose={can.propose} canRecord={can.record} canClosePayable={can.record && can.approve} frozen={command.frozen}
          pending={workspace.pendingProposals.some(proposal => proposal.cardId === card.id)}
          send={attempt => void command.send(attempt)} /> : null}
      </>}
    <Outcome outcome={command.outcome} sending={command.sending} retry={command.attempt === null ? null : () => void command.send(command.attempt!, true)} />
  </section>
}

function Cards({ cards, names, frozen, onSelect }: { readonly cards: readonly CompanyCard[]; readonly names: Labels; readonly frozen: boolean
  readonly onSelect: (id: string) => void }) {
  if (cards.length === 0) return <p>{T.empty}</p>
  return <div className={styles.tableWrap}><table className={styles.table}><caption>{T.cards}</caption><thead><tr>
    <th scope="col">{T.card}</th><th scope="col">{T.bank}</th><th scope="col">{T.paymentAccount}</th><th scope="col">{T.currency}</th>
    <th scope="col">{T.limit}</th><th scope="col">{T.used}</th><th scope="col">{T.remaining}</th><th scope="col">{T.status}</th>
    <th scope="col">{T.select}</th></tr></thead>
    <tbody>{cards.map(card => <tr key={card.id}><td>{T.masked(card.label, card.lastFour)}</td><td>{names.party(card.bankPartyId)}</td>
      <td>{names.account(card.paymentBankAccountId)}</td><td>{names.currency(card.currencyId)}</td><td>{card.limitAmount}</td>
      <td>{card.usedAmount}</td><td>{card.remainingAmount}{card.exceedsLimit ? <strong> · {T.exceeds}</strong> : null}</td>
      <td>{T.cardStatuses[card.status]}</td>
      <td><button type="button" disabled={frozen} onClick={() => onSelect(card.id)}
        aria-label={`${T.select}: ${T.masked(card.label, card.lastFour)}`}>{T.select}</button></td></tr>)}</tbody></table></div>
}

function Proposals({ proposals, names, canApprove, frozen, send }: { readonly proposals: readonly CardProposal[]; readonly names: Labels
  readonly canApprove: boolean; readonly frozen: boolean; readonly send: (attempt: CardAttempt) => void }) {
  const [reasons, setReasons] = useState<Readonly<Record<string, string>>>({})
  return <><h2>{T.pending}</h2>{proposals.length === 0 ? <p>{T.noPending}</p>
    : <div className={styles.tableWrap}><table className={styles.table}><caption>{T.pending}</caption><thead><tr>
      <th scope="col">{T.kind}</th><th scope="col">{T.card}</th><th scope="col">{T.bank}</th><th scope="col">{T.paymentAccount}</th>
      <th scope="col">{T.currency}</th><th scope="col">{T.limit}</th><th scope="col">{T.reason}</th><th scope="col">{T.proposedAt}</th>
      <th scope="col">{T.status}</th></tr></thead>
      <tbody>{proposals.map(proposal => <tr key={proposal.id}><td>{T.kinds[proposal.kind]}</td>
        <td>{T.masked(proposal.label, proposal.lastFour)}</td><td>{names.party(proposal.bankPartyId)}</td>
        <td>{names.account(proposal.paymentBankAccountId)}</td><td>{names.currency(proposal.currencyId)}</td>
        <td>{proposal.limitAmount ?? '—'}</td><td>{proposal.reason}</td><td>{proposal.proposedAtUtc}</td>
        <td>{!canApprove ? T.proposalStatuses[proposal.status] : proposal.isOwnProposal ? T.own : <fieldset disabled={frozen}>
          <button type="button" onClick={() => send({ operation: 'approve', key: crypto.randomUUID(), proposalId: proposal.id,
            request: { expectedVersion: proposal.version, reason: null } })}>{T.approve}</button>
          <label>{T.rejectReason}<textarea maxLength={1000} value={reasons[proposal.id] ?? ''}
            onChange={event => setReasons(previous => ({ ...previous, [proposal.id]: event.target.value }))} /></label>
          <button type="button" disabled={(reasons[proposal.id] ?? '').trim() === ''} onClick={() => send({ operation: 'reject',
            key: crypto.randomUUID(), proposalId: proposal.id, request: { expectedVersion: proposal.version, reason: reasons[proposal.id]!.trim() } })}>{T.reject}</button>
        </fieldset>}</td></tr>)}</tbody></table></div>}</>
}

function NewCardForm({ company, namespace, workspace, frozen, send }: { readonly company: string; readonly namespace: string
  readonly workspace: CardWorkspace; readonly frozen: boolean; readonly send: (attempt: CardAttempt) => void }) {
  const [bank, setBank] = useState<{ partyId: string; accountId: string } | null>(null)
  const [currency, setCurrency] = useState(''); const [account, setAccount] = useState('')
  const [label, setLabel] = useState(''); const [lastFour, setLastFour] = useState('')
  const [limit, setLimit] = useState(''); const [reason, setReason] = useState('')
  const accounts = workspace.paymentAccounts.filter(entry => entry.currencyId === currency)
  const valid = bank !== null && workspace.currencies.some(entry => entry.currencyId === currency)
    && accounts.some(entry => entry.bankAccountId === account) && label.trim() !== '' && /^\d{4}$/.test(lastFour)
    && isPositiveDecimalText(limit.trim()) && reason.trim() !== ''
  const submit = (event: FormEvent) => {
    event.preventDefault(); if (!valid || frozen) return
    send({ operation: 'propose', key: crypto.randomUUID(), request: { proposalId: crypto.randomUUID(), kind: 'Open',
      cardId: crypto.randomUUID(), cardExpectedVersion: null, bankPartyId: bank.partyId, bankCompanyAccountId: bank.accountId,
      paymentBankAccountId: account, label: label.trim(), lastFour, currencyId: currency, limitAmount: limit.trim(), reason: reason.trim() } })
  }
  return <form onSubmit={submit} aria-label={T.newCard}><fieldset disabled={frozen}>
    <FinancePartyPicker company={company} namespace={namespace} label={T.bank} texts={T} onChoose={setBank} />
    {workspace.currencies.length === 0 ? <p>{T.noCurrencies}</p> : <label>{T.currency}<select value={currency}
      onChange={event => { setCurrency(event.target.value); setAccount('') }}><option value="">{T.choose}</option>
      {workspace.currencies.map(entry => <option key={entry.currencyId} value={entry.currencyId}>{entry.code} · {entry.displayLabel}</option>)}</select></label>}
    {currency === '' ? null : accounts.length === 0 ? <p>{T.noPaymentAccounts}</p> : <label>{T.paymentAccount}<select value={account}
      onChange={event => setAccount(event.target.value)}><option value="">{T.choose}</option>
      {accounts.map(entry => <option key={entry.bankAccountId} value={entry.bankAccountId}>{entry.displayName}</option>)}</select></label>}
    <label>{T.label}<input maxLength={100} value={label} onChange={event => setLabel(event.target.value)} /></label>
    <label>{T.lastFour}<input inputMode="numeric" maxLength={4} value={lastFour} aria-describedby="card-last-four-hint"
      onChange={event => setLastFour(event.target.value)} /></label><p id="card-last-four-hint">{T.lastFourHint}</p>
    <label>{T.limit}<input inputMode="decimal" value={limit} onChange={event => setLimit(event.target.value)} /></label>
    <label>{T.reason}<textarea maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
    <button type="submit" disabled={!valid}>{T.propose}</button>
  </fieldset></form>
}

function CardPanel({ namespace, company, card, workspace, canPropose, canRecord, canClosePayable, pending, frozen, send }: {
  readonly namespace: string; readonly company: string; readonly card: CompanyCard; readonly workspace: CardWorkspace
  readonly canPropose: boolean; readonly canRecord: boolean; readonly canClosePayable: boolean; readonly pending: boolean; readonly frozen: boolean; readonly send: (attempt: CardAttempt) => void }) {
  const boundary = useAuthBoundary()
  const query = useQuery({ queryKey: [namespace, 'finance-company-card', card.id, card.version], queryFn: async ({ signal }) => {
    const stamp = boundary.capture(); const answer = await fetchCard(company, card.id, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<CardDetail>
  if (state.kind !== 'ready') return <><h2>{T.detail}</h2><StateBlock state={state} subject={T.detail} onRetry={() => void query.refetch()} /></>
  const detail = state.data
  const names = labels(workspace.currencies, [...detail.partyDisplays, ...workspace.partyDisplays], workspace.paymentAccounts,
    [detail.card.bankPartyId, ...detail.payableItems.map(item => item.partyId)])
  const active = detail.card.status === 'Active'
  return <><h2>{T.detail}: {T.masked(detail.card.label, detail.card.lastFour)} · {names.currency(detail.card.currencyId)}</h2>
    <dl><dt>{T.bank}</dt><dd>{names.party(detail.card.bankPartyId)}</dd><dt>{T.paymentAccount}</dt><dd>{names.account(detail.card.paymentBankAccountId)}</dd>
      <dt>{T.limit}</dt><dd>{detail.card.limitAmount}</dd><dt>{T.used}</dt><dd>{detail.card.usedAmount}</dd>
      <dt>{T.remaining}</dt><dd>{detail.card.remainingAmount}</dd><dt>{T.status}</dt><dd>{T.cardStatuses[detail.card.status]}</dd></dl>
    {detail.card.exceedsLimit ? <p role="status"><strong>{T.exceeds}</strong></p> : null}
    {canPropose && active ? pending ? <p>{T.cardPending}</p> : <CardProposals card={detail.card} frozen={frozen} send={send} /> : null}
    <Spends detail={detail} canRecord={canRecord} frozen={frozen} send={send} />
    {canRecord && active ? <SpendForm detail={detail} names={names} canClosePayable={canClosePayable} frozen={frozen} send={send} /> : null}
    <Statements detail={detail} canRecord={canRecord} frozen={frozen} send={send} />
    {canRecord && active ? <StatementForm card={detail.card} frozen={frozen} send={send} /> : null}
    {detail.candidatesTruncated ? <p>{T.truncated}</p> : null}
    {detail.proposals.length > 0 ? <><h3>{T.history}</h3><ul>{detail.proposals.map(proposal => <li key={proposal.id}>
      {T.kinds[proposal.kind]} · {proposal.limitAmount ?? '—'} · {T.proposalStatuses[proposal.status]} · {proposal.reason}
      {proposal.decisionReason ? ` · ${proposal.decisionReason}` : ''}</li>)}</ul></> : null}
  </>
}

function CardProposals({ card, frozen, send }: { readonly card: CompanyCard; readonly frozen: boolean; readonly send: (attempt: CardAttempt) => void }) {
  const [limit, setLimit] = useState(''); const [reason, setReason] = useState('')
  const propose = (kind: 'ChangeLimit' | 'Close') => send({ operation: 'propose', key: crypto.randomUUID(), request: {
    proposalId: crypto.randomUUID(), kind, cardId: card.id, cardExpectedVersion: card.version, bankPartyId: null,
    bankCompanyAccountId: null, paymentBankAccountId: null, label: null, lastFour: null, currencyId: null,
    limitAmount: kind === 'Close' ? null : limit.trim(), reason: reason.trim() } })
  return <fieldset disabled={frozen}><legend>{T.proposeLimit}</legend>
    <label>{T.newLimit}<input inputMode="decimal" value={limit} onChange={event => setLimit(event.target.value)} /></label>
    <label>{T.reason}<textarea maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
    <button type="button" disabled={!isPositiveDecimalText(limit.trim()) || reason.trim() === ''} onClick={() => propose('ChangeLimit')}>{T.proposeLimit}</button>
    <button type="button" disabled={reason.trim() === ''} onClick={() => propose('Close')}>{T.proposeClose}</button>
  </fieldset>
}

function Spends({ detail, canRecord, frozen, send }: { readonly detail: CardDetail; readonly canRecord: boolean; readonly frozen: boolean
  readonly send: (attempt: CardAttempt) => void }) {
  const [reasons, setReasons] = useState<Readonly<Record<string, string>>>({})
  const itemName = (spend: CardSpend) => {
    if (spend.payableOpenItemId !== null) return T.payable
    const item = detail.expenseItems.find(entry => entry.expenseItemId === spend.expenseItemId)
    return item === undefined ? T.expenseItem : item.displayName ?? item.code
  }
  return <><h3>{T.spends}</h3>{detail.spends.length === 0 ? <p>{T.noSpends}</p>
    : <div className={styles.tableWrap}><table className={styles.table}><caption>{T.spends}</caption><thead><tr>
      <th scope="col">{T.spentOn}</th><th scope="col">{T.amount}</th><th scope="col">{T.document}</th><th scope="col">{T.spender}</th>
      <th scope="col">{T.target}</th><th scope="col">{T.status}</th>{canRecord ? <th scope="col">{T.cancel}</th> : null}</tr></thead>
      <tbody>{detail.spends.map(spend => <tr key={spend.id}><td>{spend.spentOn}</td><td>{spend.amount}</td><td>{spend.documentReference}</td>
        <td>{spend.spenderUserId}</td><td>{itemName(spend)}{spend.description ? ` · ${spend.description}` : ''}</td>
        <td>{T.spendStatuses[spend.status]}{spend.statementId !== null ? ` · ${T.onStatement}` : ''}{spend.cancelReason ? ` · ${spend.cancelReason}` : ''}</td>
        {canRecord ? <td>{spend.status !== 'Recorded' || spend.statementId !== null ? '—' : <fieldset disabled={frozen}>
          <label>{T.cancelReason}<textarea maxLength={1000} value={reasons[spend.id] ?? ''}
            onChange={event => setReasons(previous => ({ ...previous, [spend.id]: event.target.value }))} /></label>
          <button type="button" disabled={(reasons[spend.id] ?? '').trim() === ''} onClick={() => send({ operation: 'cancel-spend',
            key: crypto.randomUUID(), spendId: spend.id, request: { expectedVersion: spend.version, reason: reasons[spend.id]!.trim() } })}>{T.cancel}</button>
        </fieldset>}</td> : null}</tr>)}</tbody></table></div>}</>
}

/** KK-1c: closing a supplier invoice by card also needs the card approval capability; without it only expense slips are offered. */
function SpendForm({ detail, names, canClosePayable, frozen, send }: { readonly detail: CardDetail; readonly names: Labels
  readonly canClosePayable: boolean; readonly frozen: boolean; readonly send: (attempt: CardAttempt) => void }) {
  const [kind, setKind] = useState<'expense' | 'payable'>('expense')
  const [target, setTarget] = useState(''); const [spentOn, setSpentOn] = useState(''); const [amount, setAmount] = useState('')
  const [document, setDocument] = useState(''); const [spender, setSpender] = useState(''); const [description, setDescription] = useState('')
  const items = detail.expenseItems.filter(entry => !entry.isCardStatementPayment)
  const payable = detail.payableItems.find(entry => entry.openItemId === target)
  const valid = isDateOnly(spentOn) && isPositiveDecimalText(amount.trim()) && document.trim() !== '' && spender.trim() !== ''
    && (kind === 'expense' ? items.some(entry => entry.expenseItemId === target) : payable !== undefined)
  const submit = () => {
    if (!valid) return
    const common = { spendId: crypto.randomUUID(), cardId: detail.card.id, spentOn, amount: amount.trim(), documentReference: document.trim(),
      spenderUserId: spender.trim(), description: description.trim() === '' ? null : description.trim() }
    send(kind === 'expense' ? { operation: 'spend', key: crypto.randomUUID(), request: { ...common, expenseItemId: target } }
      : { operation: 'payable-spend', key: crypto.randomUUID(), request: { ...common, payableOpenItemId: payable!.openItemId,
        payableExpectedVersion: payable!.version } })
  }
  return <fieldset disabled={frozen}><legend>{T.newSpend}</legend>
    <label>{T.spendKind}<select value={kind} onChange={event => { setKind(event.target.value as 'expense' | 'payable'); setTarget(''); setAmount('') }}>
      <option value="expense">{T.spendKinds.expense}</option>{canClosePayable ? <option value="payable">{T.spendKinds.payable}</option> : null}</select></label>
    {kind === 'expense' ? items.length === 0 ? <p>{T.noExpenseItems}</p> : <label>{T.expenseItem}<select value={target}
      onChange={event => setTarget(event.target.value)}><option value="">{T.choose}</option>
      {items.map(entry => <option key={entry.expenseItemId} value={entry.expenseItemId}>{entry.displayName ?? entry.code}</option>)}</select></label>
      : detail.payableItems.length === 0 ? <p>{T.noPayables}</p> : <label>{T.payable}<select value={target} onChange={event => {
        setTarget(event.target.value); setAmount(detail.payableItems.find(entry => entry.openItemId === event.target.value)?.outstandingAmount ?? '') }}>
        <option value="">{T.choose}</option>{detail.payableItems.map(entry => <option key={entry.openItemId} value={entry.openItemId}>
          {names.party(entry.partyId)} · {T.outstanding}: {entry.outstandingAmount} · {T.itemDay}: {entry.economicDate}</option>)}</select></label>}
    <label>{T.spentOn}<input type="date" value={spentOn} onChange={event => setSpentOn(event.target.value)} /></label>
    <label>{T.amount}<input inputMode="decimal" value={amount} onChange={event => setAmount(event.target.value)} /></label>
    <label>{T.document}<input maxLength={128} value={document} onChange={event => setDocument(event.target.value)} /></label>
    <label>{T.spender}<input maxLength={128} value={spender} onChange={event => setSpender(event.target.value)} /></label>
    <label>{T.description}<input maxLength={500} value={description} onChange={event => setDescription(event.target.value)} /></label>
    <button type="button" disabled={!valid} onClick={submit}>{T.record}</button>
  </fieldset>
}

function Statements({ detail, canRecord, frozen, send }: { readonly detail: CardDetail; readonly canRecord: boolean; readonly frozen: boolean
  readonly send: (attempt: CardAttempt) => void }) {
  const [chosen, setChosen] = useState<Readonly<Record<string, string>>>({})
  const payable = (statement: CardStatement) => canRecord && detail.card.status === 'Active' && !statement.isPaid
  return <><h3>{T.statements}</h3>{detail.statements.length === 0 ? <p>{T.noStatements}</p>
    : <div className={styles.tableWrap}><table className={styles.table}><caption>{T.statements}</caption><thead><tr>
      <th scope="col">{T.statementDate}</th><th scope="col">{T.dueDate}</th><th scope="col">{T.reference}</th><th scope="col">{T.total}</th>
      <th scope="col">{T.paid}</th><th scope="col">{T.open}</th><th scope="col">{T.payments}</th><th scope="col">{T.pay}</th></tr></thead>
      <tbody>{detail.statements.map(statement => <tr key={statement.id}><td>{statement.statementDate}</td><td>{statement.dueDate}</td>
        <td>{statement.reference ?? '—'}</td><td>{statement.totalAmount}</td><td>{statement.paidAmount}</td>
        <td>{statement.openAmount} · {statement.isPaid ? T.isPaid : T.notPaid}</td>
        <td>{statement.payments.length === 0 ? '—' : <ul>{statement.payments.map(payment => <li key={payment.expensePaymentId}>
          {payment.amount} · {payment.linkedAtUtc}{payment.effective ? '' : ` · ${T.notEffective}`}</li>)}</ul>}</td>
        <td>{!payable(statement) ? '—' : detail.statementPayments.length === 0 ? T.noPayments : <fieldset disabled={frozen}>
          <label>{T.payment}<select value={chosen[statement.id] ?? ''} onChange={event => setChosen(previous => ({ ...previous, [statement.id]: event.target.value }))}>
            <option value="">{T.choose}</option>{detail.statementPayments.map(entry => <option key={entry.expensePaymentId} value={entry.expensePaymentId}>
              {entry.amount} · {entry.occurredOn}{entry.reference ? ` · ${entry.reference}` : ''}</option>)}</select></label>
          <button type="button" disabled={!detail.statementPayments.some(entry => entry.expensePaymentId === chosen[statement.id])}
            onClick={() => send({ operation: 'pay', key: crypto.randomUUID(), statementId: statement.id, request: { statementId: statement.id,
              statementExpectedVersion: statement.version, expensePaymentId: chosen[statement.id]! } })}>{T.link}</button>
        </fieldset>}</td></tr>)}</tbody></table></div>}</>
}

function StatementForm({ card, frozen, send }: { readonly card: CompanyCard; readonly frozen: boolean; readonly send: (attempt: CardAttempt) => void }) {
  const [statementDate, setStatementDate] = useState(''); const [dueDate, setDueDate] = useState(''); const [reference, setReference] = useState('')
  const valid = isDateOnly(statementDate) && isDateOnly(dueDate)
  return <fieldset disabled={frozen}><legend>{T.newStatement}</legend>
    <label>{T.statementDate}<input type="date" value={statementDate} onChange={event => setStatementDate(event.target.value)} /></label>
    <label>{T.dueDate}<input type="date" value={dueDate} onChange={event => setDueDate(event.target.value)} /></label>
    <label>{T.reference}<input maxLength={128} value={reference} onChange={event => setReference(event.target.value)} /></label>
    <button type="button" disabled={!valid} onClick={() => send({ operation: 'statement', key: crypto.randomUUID(), request: {
      statementId: crypto.randomUUID(), cardId: card.id, cardExpectedVersion: card.version, statementDate, dueDate,
      reference: reference.trim() === '' ? null : reference.trim() } })}>{T.create}</button>
  </fieldset>
}

function Outcome({ outcome, sending, retry }: { readonly outcome: CardCommandOutcome | null; readonly sending: boolean; readonly retry: (() => void) | null }) {
  if (outcome === null) return null
  if (outcome.type === 'unknown') return <div role="alert"><p>{T.unknown}</p>
    <button type="button" disabled={sending || retry === null} onClick={() => retry?.()}>{T.resend}</button></div>
  if (outcome.type === 'applied') return <p role="status">{outcome.replay ? T.replayed : T.done}</p>
  const message = outcome.code !== null ? T.codes[outcome.code] ?? T.refused
    : outcome.status === 409 ? T.idempotencyConflict : outcome.status === 403 ? T.status403 : outcome.status === 404 ? T.status404 : T.status400
  return <div role="alert"><p>{T.refused} {message}</p></div>
}
