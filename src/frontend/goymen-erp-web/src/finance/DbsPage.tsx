import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchCounterparties } from '../cari/api'
import type { CounterpartyListItem, CounterpartyPage } from '../cari/contract'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { currencyFallback } from './bankAccountText'
import { FINANCE_CAPABILITY } from './capabilities'
import type { DbsAssignment, DbsCurrency, DbsDirection, DbsLine, DbsLineDetail, DbsPartyDisplay, DbsProposal, DbsWorkspace } from './dbsContract'
import { fetchDbsLine, fetchDbsWorkspace, sendDbs, type DbsAttempt, type DbsCommandOutcome } from './dbsHttp'
import { DBS_TEXT as T } from './dbsText'
import { isDateOnly } from './dateOnly'
import { isPositiveDecimalText } from './decimalText'
import { financePartyLabel } from './partyLabel'
import styles from './Finance.module.css'

/**
 * DBS-2 (FNS-D201, E-41): the DBS workspace. Lines and their usage, the pending maker-checker proposals, and one line's
 * assignments. Every figure (used, remaining, the limit warning) and every candidate list is the server's; the screen sends
 * the user's choice with an idempotency key and shows the server's answer. An unknown outcome keeps its key for the retry.
 */
const unresolved = new Map<string, DbsAttempt>()

export function DbsPage() {
  const shell = useShellState(); const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  return <Workspace key={`${namespace}:${shell.routeEntryGeneration}`} namespace={namespace} />
}

type Labels = { readonly party: (id: string | null) => string; readonly currency: (id: string) => string }

function labels(currencies: readonly DbsCurrency[], parties: readonly DbsPartyDisplay[], order: readonly string[]): Labels {
  const codes = new Map(currencies.map(entry => [entry.currencyId, entry.code]))
  const names = new Map(parties.map(entry => [entry.partyId, financePartyLabel(entry)]))
  const hidden = new Map<string, string>()
  for (const id of order) if (!names.has(id) && !hidden.has(id)) hidden.set(id, T.hiddenParty(hidden.size + 1))
  return {
    party: id => id === null ? T.noCounterparty : names.get(id) ?? hidden.get(id) ?? T.hiddenParty(hidden.size + 1),
    currency: id => codes.get(id) ?? currencyFallback(id),
  }
}

function useCommand(namespace: string | null, company: string, onSettled: () => void) {
  const boundary = useAuthBoundary()
  const [attempt, setAttempt] = useState<DbsAttempt | null>(() => namespace === null ? null : unresolved.get(namespace) ?? null)
  const [outcome, setOutcome] = useState<DbsCommandOutcome | null>(() => namespace !== null && unresolved.has(namespace) ? { type: 'unknown' } : null)
  const [sending, setSending] = useState(false)
  const mounted = useRef(true); const inFlight = useRef(false)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const send = async (next: DbsAttempt, retry = false) => {
    if (namespace === null || inFlight.current || (outcome?.type === 'unknown' && !retry)) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null); unresolved.set(namespace, next)
    try {
      const stamp = boundary.capture(); const result = await sendDbs(company, next)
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
  const canPropose = hasCapability(shell, FINANCE_CAPABILITY.dbsPropose)
  const canApprove = hasCapability(shell, FINANCE_CAPABILITY.dbsApprove)
  const [creating, setCreating] = useState(false); const [selected, setSelected] = useState<string | null>(null)
  const [epoch, setEpoch] = useState(0)
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'finance-dbs', epoch], enabled: single,
    queryFn: async ({ signal }) => { const stamp = boundary.capture(); const answer = await fetchDbsWorkspace(company, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
      return answer } })
  const command = useCommand(namespace, company, () => setEpoch(value => value + 1))
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<DbsWorkspace>
  const workspace = state.kind === 'ready' ? state.data : null
  const names = workspace === null ? null : labels(workspace.currencies, workspace.partyDisplays,
    [...workspace.lines.flatMap(line => [line.bankPartyId, line.counterpartyPartyId]),
      ...workspace.pendingProposals.flatMap(proposal => [proposal.bankPartyId, proposal.counterpartyPartyId])].filter((id): id is string => id !== null))
  const line = workspace?.lines.find(entry => entry.id === selected)
  return <section className={styles.page} aria-labelledby="dbs-title"><h1 id="dbs-title">{T.title}</h1><p>{T.intro}</p>
    {!single ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      : workspace === null || names === null ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <>
        <button type="button" disabled={command.frozen} onClick={() => void query.refetch()}>{T.refresh}</button>
        {canPropose ? <button type="button" disabled={command.frozen} onClick={() => { setCreating(value => !value); command.clear() }}>
          {creating ? T.closeForm : T.newLine}</button> : null}
        {creating ? <NewLineForm company={company} namespace={namespace!} currencies={workspace.currencies} frozen={command.frozen}
          send={attempt => void command.send(attempt)} /> : null}
        <Lines lines={workspace.lines} names={names} frozen={command.frozen} onSelect={id => { setSelected(id); command.clear() }} />
        <Proposals proposals={workspace.pendingProposals} names={names} canApprove={canApprove} frozen={command.frozen}
          send={attempt => void command.send(attempt)} />
        {selected !== null && line === undefined ? <StateBlock state={{ kind: 'not-found' }} subject={T.subject} /> : null}
        {line !== undefined ? <LineDetailPanel key={`${line.id}:${epoch}`} namespace={namespace!} company={company} line={line}
          currencies={workspace.currencies} canPropose={canPropose} frozen={command.frozen}
          pending={workspace.pendingProposals.some(proposal => proposal.lineId === line.id)}
          send={attempt => void command.send(attempt)} /> : null}
      </>}
    <Outcome outcome={command.outcome} sending={command.sending} retry={command.attempt === null ? null : () => void command.send(command.attempt!, true)} />
  </section>
}

function Lines({ lines, names, frozen, onSelect }: { readonly lines: readonly DbsLine[]; readonly names: Labels; readonly frozen: boolean
  readonly onSelect: (id: string) => void }) {
  if (lines.length === 0) return <p>{T.empty}</p>
  return <div className={styles.tableWrap}><table className={styles.table}><caption>{T.lines}</caption><thead><tr>
    <th scope="col">{T.direction}</th><th scope="col">{T.bank}</th><th scope="col">{T.counterparty}</th><th scope="col">{T.currency}</th>
    <th scope="col">{T.limit}</th><th scope="col">{T.used}</th><th scope="col">{T.remaining}</th><th scope="col">{T.openCount}</th>
    <th scope="col">{T.nextDue}</th><th scope="col">{T.status}</th><th scope="col">{T.select}</th></tr></thead>
    <tbody>{lines.map(line => <tr key={line.id}><td>{T.directions[line.direction]}</td><td>{names.party(line.bankPartyId)}</td>
      <td>{names.party(line.counterpartyPartyId)}</td><td>{names.currency(line.currencyId)}</td><td>{line.limitAmount}</td>
      <td>{line.usedAmount}</td><td>{line.remainingAmount}{line.exceedsLimit ? <strong> · {T.exceeds}</strong> : null}</td>
      <td>{line.openAssignmentCount}</td><td>{line.nextDueDate ?? '—'}</td><td>{T.lineStatuses[line.status]}</td>
      <td><button type="button" disabled={frozen} onClick={() => onSelect(line.id)}
        aria-label={`${T.select}: ${names.party(line.bankPartyId)} · ${names.party(line.counterpartyPartyId)} · ${names.currency(line.currencyId)}`}>{T.select}</button></td>
    </tr>)}</tbody></table></div>
}

function Proposals({ proposals, names, canApprove, frozen, send }: { readonly proposals: readonly DbsProposal[]; readonly names: Labels
  readonly canApprove: boolean; readonly frozen: boolean; readonly send: (attempt: DbsAttempt) => void }) {
  const [reasons, setReasons] = useState<Readonly<Record<string, string>>>({})
  return <><h2>{T.pending}</h2>{proposals.length === 0 ? <p>{T.noPending}</p>
    : <div className={styles.tableWrap}><table className={styles.table}><caption>{T.pending}</caption><thead><tr>
      <th scope="col">{T.kind}</th><th scope="col">{T.direction}</th><th scope="col">{T.bank}</th><th scope="col">{T.counterparty}</th>
      <th scope="col">{T.currency}</th><th scope="col">{T.limit}</th><th scope="col">{T.reason}</th><th scope="col">{T.proposedAt}</th>
      <th scope="col">{T.status}</th></tr></thead>
      <tbody>{proposals.map(proposal => <tr key={proposal.id}><td>{T.kinds[proposal.kind]}</td><td>{T.directions[proposal.direction]}</td>
        <td>{names.party(proposal.bankPartyId)}</td><td>{names.party(proposal.counterpartyPartyId)}</td>
        <td>{names.currency(proposal.currencyId)}</td><td>{proposal.limitAmount ?? '—'}</td><td>{proposal.reason}</td>
        <td>{proposal.proposedAtUtc}</td><td>{!canApprove ? T.proposalStatuses[proposal.status] : proposal.isOwnProposal ? T.own
          : <fieldset disabled={frozen}>
            <button type="button" onClick={() => send({ operation: 'approve', key: crypto.randomUUID(), proposalId: proposal.id,
              request: { expectedVersion: proposal.version, reason: null } })}>{T.approve}</button>
            <label>{T.rejectReason}<textarea maxLength={1000} value={reasons[proposal.id] ?? ''}
              onChange={event => setReasons(previous => ({ ...previous, [proposal.id]: event.target.value }))} /></label>
            <button type="button" disabled={(reasons[proposal.id] ?? '').trim() === ''} onClick={() => send({ operation: 'reject',
              key: crypto.randomUUID(), proposalId: proposal.id, request: { expectedVersion: proposal.version, reason: reasons[proposal.id]!.trim() } })}>{T.reject}</button>
          </fieldset>}</td></tr>)}</tbody></table></div>}</>
}

function PartyPicker({ company, namespace, label, onChoose }: { readonly company: string; readonly namespace: string; readonly label: string
  readonly onChoose: (party: { partyId: string; accountId: string } | null) => void }) {
  const boundary = useAuthBoundary()
  const [search, setSearch] = useState(''); const [submitted, setSubmitted] = useState<string | null>(null)
  const [chosen, setChosen] = useState('')
  const parties = useQuery({ queryKey: [namespace, 'dbs-parties', label, submitted], enabled: submitted !== null, queryFn: async ({ signal }) => {
    const stamp = boundary.capture()
    const answer = await fetchCounterparties({ mode: 'single', companyId: company },
      { q: submitted ?? '', partyState: 'active', accountState: 'active', pageSize: 30 }, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
    return answer
  } })
  const state = (parties.isPending ? { kind: 'initial-loading' } : classifyOutcome(parties.data ?? { type: 'malformed' })) as RemoteViewState<CounterpartyPage>
  const account = (party: CounterpartyListItem) => party.companyAccounts.find(entry => entry.companyId.toLowerCase() === company.toLowerCase() && entry.isActive)
  const choose = (id: string) => {
    setChosen(id)
    const party = state.kind === 'ready' ? state.data.items.find(entry => entry.id === id) : undefined
    const found = party === undefined ? undefined : account(party)
    onChoose(party !== undefined && found !== undefined ? { partyId: party.id, accountId: found.id } : null)
  }
  const selected = state.kind === 'ready' ? state.data.items.find(entry => entry.id === chosen) : undefined
  return <fieldset><legend>{label}</legend>
    <label>{T.search}<input value={search} onChange={event => setSearch(event.target.value)} /></label>
    <button type="button" onClick={() => { setSubmitted(search); setChosen(''); onChoose(null) }}>{T.search}</button>
    {submitted === null ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={label} onRetry={() => void parties.refetch()} />
      : <label>{label}<select value={chosen} onChange={event => choose(event.target.value)}><option value="">{T.choose}</option>
        {state.data.items.map(party => <option key={party.id} value={party.id}>{financePartyLabel(party)}</option>)}</select></label>}
    {selected !== undefined && account(selected) === undefined ? <p role="alert">{T.noAccount}</p> : null}
  </fieldset>
}

function NewLineForm({ company, namespace, currencies, frozen, send }: { readonly company: string; readonly namespace: string
  readonly currencies: readonly DbsCurrency[]; readonly frozen: boolean; readonly send: (attempt: DbsAttempt) => void }) {
  const [direction, setDirection] = useState<DbsDirection>('Collection')
  const [bank, setBank] = useState<{ partyId: string; accountId: string } | null>(null)
  const [counterparty, setCounterparty] = useState<{ partyId: string; accountId: string } | null>(null)
  const [currency, setCurrency] = useState(''); const [limit, setLimit] = useState(''); const [reason, setReason] = useState('')
  const valid = bank !== null && (direction === 'Payment' || counterparty !== null) && currencies.some(entry => entry.currencyId === currency)
    && isPositiveDecimalText(limit.trim()) && reason.trim() !== ''
  const submit = (event: FormEvent) => {
    event.preventDefault(); if (!valid || frozen) return
    send({ operation: 'propose', key: crypto.randomUUID(), request: { proposalId: crypto.randomUUID(), kind: 'Open',
      lineId: crypto.randomUUID(), lineExpectedVersion: null, direction, bankPartyId: bank.partyId, bankCompanyAccountId: bank.accountId,
      counterpartyPartyId: counterparty?.partyId ?? null, counterpartyCompanyAccountId: counterparty?.accountId ?? null,
      currencyId: currency, limitAmount: limit.trim(), reason: reason.trim() } })
  }
  return <form onSubmit={submit} aria-label={T.newLine}><fieldset disabled={frozen}>
    <label>{T.direction}<select value={direction} onChange={event => setDirection(event.target.value as DbsDirection)}>
      <option value="Collection">{T.directions.Collection}</option><option value="Payment">{T.directions.Payment}</option></select></label>
    <PartyPicker company={company} namespace={namespace} label={T.bank} onChoose={setBank} />
    <PartyPicker company={company} namespace={namespace} label={T.counterparty} onChoose={setCounterparty} />
    {currencies.length === 0 ? <p>{T.noCurrencies}</p> : <label>{T.currency}<select value={currency} onChange={event => setCurrency(event.target.value)}>
      <option value="">{T.choose}</option>{currencies.map(entry => <option key={entry.currencyId} value={entry.currencyId}>{entry.code} · {entry.displayLabel}</option>)}</select></label>}
    <label>{T.limit}<input inputMode="decimal" value={limit} onChange={event => setLimit(event.target.value)} /></label>
    <label>{T.reason}<textarea maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
    <button type="submit" disabled={!valid}>{T.propose}</button>
  </fieldset></form>
}

function LineDetailPanel({ namespace, company, line, currencies, canPropose, pending, frozen, send }: { readonly namespace: string
  readonly company: string; readonly line: DbsLine; readonly currencies: readonly DbsCurrency[]; readonly canPropose: boolean
  readonly pending: boolean; readonly frozen: boolean; readonly send: (attempt: DbsAttempt) => void }) {
  const boundary = useAuthBoundary()
  const query = useQuery({ queryKey: [namespace, 'finance-dbs-line', line.id, line.version], queryFn: async ({ signal }) => {
    const stamp = boundary.capture(); const answer = await fetchDbsLine(company, line.id, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<DbsLineDetail>
  if (state.kind !== 'ready') return <><h2>{T.detail}</h2><StateBlock state={state} subject={T.detail} onRetry={() => void query.refetch()} /></>
  const detail = state.data
  const names = labels(currencies, detail.partyDisplays, [detail.line.bankPartyId, detail.line.counterpartyPartyId,
    ...detail.assignableItems.map(item => item.partyId)].filter((id): id is string => id !== null))
  return <><h2>{T.detail}: {names.party(detail.line.bankPartyId)} · {names.party(detail.line.counterpartyPartyId)} · {names.currency(detail.line.currencyId)}</h2>
    <dl><dt>{T.direction}</dt><dd>{T.directions[detail.line.direction]}</dd><dt>{T.limit}</dt><dd>{detail.line.limitAmount}</dd>
      <dt>{T.used}</dt><dd>{detail.line.usedAmount}</dd><dt>{T.remaining}</dt><dd>{detail.line.remainingAmount}</dd>
      <dt>{T.status}</dt><dd>{T.lineStatuses[detail.line.status]}</dd></dl>
    {detail.line.exceedsLimit ? <p role="status"><strong>{T.exceeds}</strong></p> : null}
    {canPropose && detail.line.status === 'Active' ? pending ? <p>{T.linePending}</p>
      : <LineProposals line={detail.line} frozen={frozen} send={send} /> : null}
    <Assignments detail={detail} canPropose={canPropose} frozen={frozen} send={send} />
    {canPropose && detail.line.status === 'Active' ? <AssignForm detail={detail} names={names} frozen={frozen} send={send} /> : null}
    {detail.candidatesTruncated ? <p>{T.truncated}</p> : null}
    {detail.proposals.length > 0 ? <><h3>{T.history}</h3><ul>{detail.proposals.map(proposal => <li key={proposal.id}>
      {T.kinds[proposal.kind]} · {proposal.limitAmount ?? '—'} · {T.proposalStatuses[proposal.status]} · {proposal.reason}
      {proposal.decisionReason ? ` · ${proposal.decisionReason}` : ''}</li>)}</ul></> : null}
  </>
}

function LineProposals({ line, frozen, send }: { readonly line: DbsLine; readonly frozen: boolean; readonly send: (attempt: DbsAttempt) => void }) {
  const [limit, setLimit] = useState(''); const [reason, setReason] = useState('')
  const propose = (kind: 'ChangeLimit' | 'Close') => send({ operation: 'propose', key: crypto.randomUUID(), request: { proposalId: crypto.randomUUID(),
    kind, lineId: line.id, lineExpectedVersion: line.version, direction: null, bankPartyId: null, bankCompanyAccountId: null,
    counterpartyPartyId: null, counterpartyCompanyAccountId: null, currencyId: null,
    limitAmount: kind === 'Close' ? null : limit.trim(), reason: reason.trim() } })
  return <fieldset disabled={frozen}><legend>{T.proposeLimit}</legend>
    <label>{T.newLimit}<input inputMode="decimal" value={limit} onChange={event => setLimit(event.target.value)} /></label>
    <label>{T.reason}<textarea maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} /></label>
    <button type="button" disabled={!isPositiveDecimalText(limit.trim()) || reason.trim() === ''} onClick={() => propose('ChangeLimit')}>{T.proposeLimit}</button>
    <button type="button" disabled={reason.trim() === ''} onClick={() => propose('Close')}>{T.proposeClose}</button>
  </fieldset>
}

function Assignments({ detail, canPropose, frozen, send }: { readonly detail: DbsLineDetail; readonly canPropose: boolean
  readonly frozen: boolean; readonly send: (attempt: DbsAttempt) => void }) {
  const [reasons, setReasons] = useState<Readonly<Record<string, string>>>({})
  const [chosen, setChosen] = useState<Readonly<Record<string, string>>>({})
  // #1494 review B P2-1: the server names the assignments that still use the limit, including a settled one whose settling
  // allocation was released; each can be settled again or cancelled.
  const live = (assignment: DbsAssignment) => detail.usingAssignmentIds.includes(assignment.id)
  return <><h3>{T.assignments}</h3>{detail.assignments.length === 0 ? <p>{T.noAssignments}</p>
    : <div className={styles.tableWrap}><table className={styles.table}><caption>{T.assignments}</caption><thead><tr>
      <th scope="col">{T.amount}</th><th scope="col">{T.dueDate}</th><th scope="col">{T.reference}</th><th scope="col">{T.status}</th>
      {canPropose ? <th scope="col">{T.settle}</th> : null}</tr></thead>
      <tbody>{detail.assignments.map(assignment => {
        const candidates = detail.settlementCandidates.filter(entry => entry.assignmentId === assignment.id)
        return <tr key={assignment.id}><td>{assignment.amount}</td><td>{assignment.dueDate}</td><td>{assignment.reference ?? '—'}</td>
          <td>{assignment.status === 'Settled' && live(assignment) ? T.releasedSettlement : T.assignmentStatuses[assignment.status]}
            {assignment.cancelReason ? ` · ${assignment.cancelReason}` : ''}</td>
          {canPropose ? <td>{!live(assignment) ? '—' : <fieldset disabled={frozen}>
            {candidates.length === 0 ? <p>{T.noSettlement}</p> : <>
              <label>{T.settlement}<select value={chosen[assignment.id] ?? ''} onChange={event => setChosen(previous => ({ ...previous, [assignment.id]: event.target.value }))}>
                <option value="">{T.choose}</option>{candidates.map(entry => <option key={entry.allocationId} value={entry.allocationId}>
                  {entry.amount} · {T.allocatedAt}: {entry.allocatedAtUtc}</option>)}</select></label>
              <button type="button" disabled={!candidates.some(entry => entry.allocationId === chosen[assignment.id])} onClick={() => send({
                operation: 'settle', key: crypto.randomUUID(), assignmentId: assignment.id,
                request: { expectedVersion: assignment.version, allocationId: chosen[assignment.id]! } })}>{T.settle}</button></>}
            <label>{T.cancelReason}<textarea maxLength={1000} value={reasons[assignment.id] ?? ''}
              onChange={event => setReasons(previous => ({ ...previous, [assignment.id]: event.target.value }))} /></label>
            <button type="button" disabled={(reasons[assignment.id] ?? '').trim() === ''} onClick={() => send({ operation: 'cancel',
              key: crypto.randomUUID(), assignmentId: assignment.id,
              request: { expectedVersion: assignment.version, reason: reasons[assignment.id]!.trim() } })}>{T.cancel}</button>
          </fieldset>}</td> : null}</tr>
      })}</tbody></table></div>}</>
}

function AssignForm({ detail, names, frozen, send }: { readonly detail: DbsLineDetail; readonly names: Labels; readonly frozen: boolean
  readonly send: (attempt: DbsAttempt) => void }) {
  const [itemId, setItemId] = useState(''); const [amount, setAmount] = useState(''); const [due, setDue] = useState('')
  const [reference, setReference] = useState('')
  const item = detail.assignableItems.find(entry => entry.openItemId === itemId)
  const valid = item !== undefined && isPositiveDecimalText(amount.trim()) && isDateOnly(due)
  return <><h3>{T.assignable}</h3>{detail.assignableItems.length === 0 ? <p>{T.noAssignable}</p> : <fieldset disabled={frozen}>
    <legend>{T.assign}</legend>
    <label>{T.item}<select value={itemId} onChange={event => { setItemId(event.target.value)
      setAmount(detail.assignableItems.find(entry => entry.openItemId === event.target.value)?.outstandingAmount ?? '') }}>
      <option value="">{T.choose}</option>{detail.assignableItems.map(entry => <option key={entry.openItemId} value={entry.openItemId}>
        {names.party(entry.partyId)} · {T.outstanding}: {entry.outstandingAmount} · {T.itemDue}: {entry.dueOn ?? '—'}</option>)}</select></label>
    <label>{T.amount}<input inputMode="decimal" value={amount} onChange={event => setAmount(event.target.value)} /></label>
    <label>{T.dueDate}<input type="date" value={due} onChange={event => setDue(event.target.value)} /></label>
    <label>{T.reference}<input maxLength={128} value={reference} onChange={event => setReference(event.target.value)} /></label>
    <button type="button" disabled={!valid} onClick={() => item && send({ operation: 'assign', key: crypto.randomUUID(), request: {
      assignmentId: crypto.randomUUID(), lineId: detail.line.id, openItemId: item.openItemId, openItemExpectedVersion: item.version,
      amount: amount.trim(), dueDate: due, reference: reference.trim() === '' ? null : reference.trim() } })}>{T.assignSend}</button>
  </fieldset>}</>
}

function Outcome({ outcome, sending, retry }: { readonly outcome: DbsCommandOutcome | null; readonly sending: boolean; readonly retry: (() => void) | null }) {
  if (outcome === null) return null
  if (outcome.type === 'unknown') return <div role="alert"><p>{T.unknown}</p>
    <button type="button" disabled={sending || retry === null} onClick={() => retry?.()}>{T.resend}</button></div>
  if (outcome.type === 'applied') return <p role="status">{outcome.replay ? T.replayed : T.done}</p>
  const message = outcome.code !== null ? T.codes[outcome.code] ?? T.refused
    : outcome.status === 409 ? T.idempotencyConflict : outcome.status === 403 ? T.status403 : outcome.status === 404 ? T.status404 : T.status400
  return <div role="alert"><p>{T.refused} {message}</p></div>
}
