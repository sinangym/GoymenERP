import { useCallback, useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchCreditBanks } from './creditMovementApi'
import { formatDecimalTextTr } from './decimalText'
import { BANK_SOURCES, type BankConfirmation, type BankDirection, type BankSource, type ConfirmationResult, type ShownStatementLine } from './BankConfirmationContract'
import { decideConfirmation, fetchConfirmations, fetchReconciliation, openReuse, recordConfirmation, revokeConfirmation } from './BankConfirmationHttp'
import type { Reply } from './BankStatementHttp'
import { BANK_CONFIRMATION_TEXT as T } from './BankConfirmationText'

function ReadStatus<TValue>({ outcome, loading, onRetry }: { readonly outcome?: ViewOutcome<TValue>; readonly loading: boolean; readonly onRetry?: () => void }) {
  if (loading) return <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} />
  if (outcome === undefined || outcome.type === 'ok' || outcome.type === 'ok-single') return null
  return <StateBlock subject={T.heading} state={classifyOutcome(outcome)} onRetry={onRetry} />
}

/** One command at a time; an unknown outcome keeps the SAME key and body for the retry (never a new key). */
interface Pending { readonly key: string; readonly send: (key: string) => Promise<Reply<ConfirmationResult>>; readonly done: string }

// S02 P3-c review: the statement line shown beside a record (its date, amount and direction), never hidden.
const shownLineText = (line: ShownStatementLine | null) => line === null ? T.statementSideNone
  : `${line.transactionOn} · ${formatDecimalTextTr(line.amount) ?? line.amount} ${T.directions[line.direction]}`
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i
const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }

/**
 * S02: the bank numbers of bank movements — entry by the recorder, "seen on the bank account" confirmation or rejection by another
 * person, the bank's reuse opened by a second person, and the intraday reconciliation lists of one account. Every rule (who may
 * confirm, whether the number is free, the source's own facts) is the server's; the panel shows its answer.
 */
export function BankConfirmationPanel({ namespace, companyId, entry }: { readonly namespace: string; readonly companyId: string; readonly entry: number }) {
  const boundary = useAuthBoundary()
  const client = useQueryClient()
  const mounted = useRef(true)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const [sourceKind, setSourceKind] = useState<BankSource>('Receipt')
  const [sourceId, setSourceId] = useState('')
  const [bankAccountId, setBankAccountId] = useState('')
  const [reference, setReference] = useState('')
  const [lineNo, setLineNo] = useState('')
  const [day, setDay] = useState(today())
  const [reuse, setReuse] = useState(false)
  const [similarReason, setSimilarReason] = useState('')
  const [amount, setAmount] = useState('')
  const [direction, setDirection] = useState<BankDirection>('Outgoing')
  const [acting, setActing] = useState<{ readonly id: string; readonly kind: 'reject' | 'reuse' | 'revoke' } | null>(null)
  const [reason, setReason] = useState('')
  const [pending, setPending] = useState<Pending | null>(null)
  const [unknown, setUnknown] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [account, setAccount] = useState('')
  const [range, setRange] = useState<{ readonly account: string; readonly from: string; readonly to: string } | null>(null)
  const [from, setFrom] = useState(today())
  const [to, setTo] = useState(today())

  const guarded = useCallback(async <TValue,>(action: () => Promise<ViewOutcome<TValue>>) => {
    const fence = boundary.capture()
    const answer = await action()
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
    return answer
  }, [boundary])
  const list = useQuery({ queryKey: [namespace, 'finance', 'bank-confirmations', entry],
    queryFn: ({ signal }) => guarded(() => fetchConfirmations(companyId, signal)) })
  const banks = useQuery({ queryKey: [namespace, 'finance', 'bank-confirmation-banks', entry],
    queryFn: ({ signal }) => guarded(() => fetchCreditBanks(companyId, signal)) })
  const lists = useQuery({ queryKey: [namespace, 'finance', 'bank-reconciliation', entry, range], enabled: range !== null,
    queryFn: ({ signal }) => guarded(() => fetchReconciliation(companyId, range!.account, range!.from, range!.to, signal)) })
  const accounts = banks.data?.type === 'ok-single' ? banks.data.data.items.filter((item) => item.account.isActive).map((item) => item.account) : []
  const name = (id: string) => accounts.find((item) => item.id === id)?.displayName ?? id

  const run = async (value: Pending) => {
    const fence = boundary.capture()
    const reply = await value.send(value.key)
    if (!mounted.current) return
    if (reply.kind === 'refused' && (reply.status === 401 || reply.status === 403)) boundary.report(reply.status, fence)
    if (reply.kind === 'unknown') { setUnknown(true); setMessage(T.unknown); return }
    setPending(null); setUnknown(false)
    if (reply.kind === 'answered' && reply.result.outcome === 'Succeeded') { setMessage(value.done); setActing(null); setReason('') }
    else if (reply.kind === 'answered' && reply.result.outcome === 'VersionConflict' && reply.result.code === null) setMessage(T.conflict)
    else if (reply.kind === 'answered' && reply.result.code !== null) setMessage(T.codes[reply.result.code] ?? T.refused)
    else setMessage(reply.kind === 'refused' && reply.status === 403 ? T.forbidden : T.refused)
    void client.invalidateQueries({ queryKey: [namespace, 'finance'] })
  }
  const start = (send: Pending['send'], done: string) => {
    if (pending !== null) return
    const value: Pending = { key: crypto.randomUUID(), send, done }
    setPending(value); setMessage(null)
    void run(value)
  }
  // A virman leg and an employee advance movement (FNS-D258) are numbered before their record: amount and direction are typed.
  const transfer = sourceKind === 'TreasuryTransfer' || sourceKind === 'EmployeeAdvanceMovement'
  const line = lineNo.trim() === '' ? null : Number(lineNo)
  const ready = UUID.test(sourceId.trim()) && bankAccountId !== '' && reference.trim() !== '' && day !== ''
    && (line === null || (Number.isSafeInteger(line) && line >= 1)) && (!transfer || /^(0|[1-9]\d*)(\.\d+)?$/.test(amount.trim()))
  const record = () => {
    if (!ready) return
    const request = { confirmationId: crypto.randomUUID(), sourceKind, sourceId: sourceId.trim().toLowerCase(), bankAccountId,
      referenceNo: reference.trim(), lineNo: line, transactionOn: day, requestReuse: reuse,
      amount: transfer ? amount.trim() : null, direction: transfer ? direction : null,
      similarReason: similarReason.trim() === '' ? null : similarReason.trim() }
    start((key) => recordConfirmation(companyId, key, request), T.recorded)
  }
  const decide = (row: BankConfirmation, confirm: boolean) => {
    if (!confirm && reason.trim() === '') { setMessage(T.reasonRequired); return }
    const request = { confirmationId: row.id, expectedVersion: row.version, confirm, reason: confirm ? null : reason.trim() }
    start((key) => decideConfirmation(companyId, key, request), confirm ? T.confirmed : T.rejected)
  }
  const open = (row: BankConfirmation) => {
    if (reason.trim() === '') { setMessage(T.reasonRequired); return }
    const request = { confirmationId: row.id, expectedVersion: row.version, reason: reason.trim() }
    start((key) => openReuse(companyId, key, request), T.reuseOpened)
  }
  const revoke = (row: BankConfirmation) => {
    if (reason.trim() === '') { setMessage(T.reasonRequired); return }
    const request = { confirmationId: row.id, expectedVersion: row.version, reason: reason.trim() }
    start((key) => revokeConfirmation(companyId, key, request), T.revoked)
  }
  const act = (row: BankConfirmation, kind: 'reject' | 'reuse' | 'revoke') =>
    kind === 'reject' ? decide(row, false) : kind === 'reuse' ? open(row) : revoke(row)
  const actLabel = (kind: 'reject' | 'reuse' | 'revoke') => kind === 'reject' ? T.reject : kind === 'reuse' ? T.openReuse : T.revoke

  const rows = list.data?.type === 'ok-single' ? list.data.data : null
  const result = lists.data?.type === 'ok-single' ? lists.data.data : null
  return <section aria-labelledby="bank-confirmation-heading">
    <h3 id="bank-confirmation-heading">{T.heading}</h3>
    <p>{T.explanation}</p>
    <ReadStatus outcome={list.data} loading={list.isFetching && list.data === undefined} onRetry={() => void list.refetch()} />
    {rows === null ? null : rows.length === 0 ? <p>{T.none}</p> : <table>
      <caption>{T.heading}</caption>
      <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.sourceKind}</th><th scope="col">{T.bankAccount}</th><th scope="col">{T.date}</th>
        <th scope="col">{T.amount}</th><th scope="col">{T.status}</th><th scope="col">{T.recordedBy}</th><th scope="col">{T.earlier}</th>
        <th scope="col"><span className="visually-hidden">{T.confirm}</span></th></tr></thead>
      <tbody>{rows.map((row) => <tr key={row.id} data-status={row.status}>
        <td>{row.referenceNo}{row.lineNo === null ? '' : ` / ${row.lineNo}`}</td>
        <td>{T.sources[row.sourceKind]}</td><td>{name(row.bankAccountId)}</td><td>{row.transactionOn}</td>
        <td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td>
        <td>{T.statuses[row.status]}{row.useSequence > 0 ? ` — ${T.reuseUse(row.useSequence)}` : ''}{row.stale ? ` — ${T.stale}` : ''}{row.sourcePending ? ` — ${T.sourcePending}` : ''}
          {row.rejectionReason === null ? '' : ` — ${row.rejectionReason}`}{row.revokedBy === null ? '' : ` — ${T.revokedBy}: ${row.revokedBy}`}
          {row.similarReason === null ? '' : ` — ${T.similarReason}: ${row.similarReason}`}</td>
        <td>{row.recordedBy}</td>
        <td>{row.earlierUses.length === 0 ? '—' : <ul>{row.earlierUses.map((use) => <li key={use.confirmationId}>
          {T.sources[use.sourceKind]} {use.transactionOn} {formatDecimalTextTr(use.amount) ?? use.amount} — {T.statuses[use.status]}</li>)}</ul>}
          {row.similarUses.length === 0 ? null : <div role="note"><strong>{T.similar}</strong><ul>{row.similarUses.map((use) => <li key={use.confirmationId}>
            {use.referenceNo} — {T.sources[use.sourceKind]} {use.transactionOn} {formatDecimalTextTr(use.amount) ?? use.amount} — {T.statuses[use.status]}</li>)}</ul></div>}</td>
        <td>{row.status === 'Rejected' ? null : acting?.id === row.id ? <span>
          <label>{T.reason}<textarea value={reason} maxLength={1000} disabled={pending !== null} onChange={(event) => setReason(event.target.value)} /></label>
          <button type="button" disabled={pending !== null} onClick={() => act(row, acting.kind)}>{actLabel(acting.kind)}</button>
          <button type="button" disabled={pending !== null} onClick={() => setActing(null)}>{T.cancel}</button>
        </span> : row.status === 'Confirmed'
          // inceleme: the server refuses it when the source already took its bank effect; the button only asks.
          ? <button type="button" disabled={pending !== null} onClick={() => { setActing({ id: row.id, kind: 'revoke' }); setReason('') }}>{T.revoke}</button>
          : <>
          <button type="button" disabled={pending !== null} onClick={() => decide(row, true)}>{T.confirm}</button>
          <button type="button" disabled={pending !== null} onClick={() => { setActing({ id: row.id, kind: 'reject' }); setReason('') }}>{T.reject}</button>
          {row.reuseOpened ? null : <button type="button" disabled={pending !== null}
            onClick={() => { setActing({ id: row.id, kind: 'reuse' }); setReason('') }}>{T.openReuse}</button>}
        </>}</td>
      </tr>)}</tbody>
    </table>}

    <fieldset disabled={pending !== null}>
      <legend>{T.newNumber}</legend>
      <ReadStatus outcome={banks.data} loading={banks.isFetching && banks.data === undefined} />
      <label>{T.sourceKind}<select value={sourceKind} onChange={(event) => setSourceKind(event.target.value as BankSource)}>
        {BANK_SOURCES.map((value) => <option key={value} value={value}>{T.sources[value]}</option>)}</select></label>
      <label>{T.sourceId}<input value={sourceId} maxLength={36} onChange={(event) => setSourceId(event.target.value)} /></label>
      {transfer ? <p>{T.transferHint}</p> : null}
      <label>{T.bankAccount}<select value={bankAccountId} onChange={(event) => setBankAccountId(event.target.value)}>
        <option value="">{T.choose}</option>{accounts.map((item) => <option key={item.id} value={item.id}>{item.displayName}</option>)}</select></label>
      <label>{T.reference}<input value={reference} maxLength={64} onChange={(event) => setReference(event.target.value)} /></label>
      <label>{T.lineNo}<input value={lineNo} inputMode="numeric" maxLength={9} onChange={(event) => setLineNo(event.target.value)} /></label>
      <label>{T.date}<input type="date" value={day} onChange={(event) => setDay(event.target.value)} /></label>
      {transfer ? <>
        <label>{T.amount}<input value={amount} inputMode="decimal" maxLength={32} onChange={(event) => setAmount(event.target.value)} /></label>
        <label>{T.direction}<select value={direction} onChange={(event) => setDirection(event.target.value as BankDirection)}>
          {(['Outgoing', 'Incoming'] as const).map((value) => <option key={value} value={value}>{T.directions[value]}</option>)}</select></label>
      </> : null}
      <label><input type="checkbox" checked={reuse} onChange={(event) => setReuse(event.target.checked)} />{T.reuse}</label>
      <label>{T.similarReasonInput}<input value={similarReason} maxLength={1000} onChange={(event) => setSimilarReason(event.target.value)} /></label>
      <button type="button" disabled={!ready} onClick={record}>{T.record}</button>
    </fieldset>

    <fieldset>
      <legend>{T.reconciliation}</legend>
      <label>{T.bankAccount}<select value={account} onChange={(event) => setAccount(event.target.value)}>
        <option value="">{T.choose}</option>{accounts.map((item) => <option key={item.id} value={item.id}>{item.displayName}</option>)}</select></label>
      <label>{T.from}<input type="date" value={from} onChange={(event) => setFrom(event.target.value)} /></label>
      <label>{T.to}<input type="date" value={to} onChange={(event) => setTo(event.target.value)} /></label>
      <button type="button" disabled={account === '' || from === '' || to === ''} onClick={() => setRange({ account, from, to })}>{T.show}</button>
    </fieldset>
    {range === null ? null : <ReadStatus outcome={lists.data} loading={lists.isFetching} onRetry={() => void lists.refetch()} />}
    {result === null ? null : <>
      {/* inceleme: the statement lines that could not be compared, listed and counted. */}
      <table><caption>{T.uncheckedList(result.uncheckedCount)}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.date}</th><th scope="col">{T.amount}</th><th scope="col">{T.status}</th></tr></thead>
        <tbody>{result.unchecked.length === 0 ? <tr><td colSpan={4}>{T.empty}</td></tr> : result.unchecked.map((row) => <tr key={row.statementLineId}>
          <td>{row.reference ?? '—'}</td><td>{row.transactionOn}</td><td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td>
          <td>{T.uncheckedReasons[row.reason]}</td></tr>)}</tbody></table>
      {/* S02 condition 4 report: the numbers still waiting for the second person, under their own heading. */}
      <table><caption>{T.pendingList}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.sourceKind}</th><th scope="col">{T.date}</th><th scope="col">{T.amount}</th><th scope="col">{T.recordedBy}</th><th scope="col">{T.statementSide}</th></tr></thead>
        <tbody>{result.pending.length === 0 ? <tr><td colSpan={6}>{T.empty}</td></tr> : result.pending.map((row) => <tr key={row.confirmationId}>
          <td>{row.referenceNo}</td><td>{T.sources[row.sourceKind]}</td><td>{row.transactionOn}</td>
          <td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td><td>{row.recordedBy}</td>
          <td>{shownLineText(row.statementLine)}{row.factsDiffer ? ` — ${T.statementSideDiffers}` : ''}</td></tr>)}</tbody></table>
      <table><caption>{T.withoutRecordList}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.sourceKind}</th><th scope="col">{T.date}</th><th scope="col">{T.amount}</th><th scope="col">{T.confirmedBy}</th></tr></thead>
        <tbody>{result.withoutRecord.length === 0 ? <tr><td colSpan={5}>{T.empty}</td></tr> : result.withoutRecord.map((row) => <tr key={row.confirmationId}>
          <td>{row.referenceNo}</td><td>{T.sources[row.sourceKind]}{row.sourcePending ? ` — ${T.sourcePending}` : ''}</td><td>{row.transactionOn}</td>
          <td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td><td>{row.confirmedBy}</td></tr>)}</tbody></table>
      <table><caption>{T.unmatched}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.sourceKind}</th><th scope="col">{T.date}</th><th scope="col">{T.amount}</th><th scope="col">{T.status}</th><th scope="col">{T.statementSide}</th></tr></thead>
        <tbody>{result.unmatched.length === 0 ? <tr><td colSpan={6}>{T.empty}</td></tr> : result.unmatched.map((row) => <tr key={row.confirmationId}>
          <td>{row.referenceNo}</td><td>{T.sources[row.sourceKind]}</td><td>{row.transactionOn}</td>
          <td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td><td>{T.reasons[row.reason]}</td>
          <td>{shownLineText(row.statementLine)}</td></tr>)}</tbody></table>
      {/* inceleme S02 P3-3: a line whose number was confirmed for another day, listed with both dates (neither missing nor matched). */}
      <table><caption>{T.otherDayList}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.statementDate}</th><th scope="col">{T.amount}</th><th scope="col">{T.confirmedOn}</th><th scope="col">{T.confirmedAmount}</th></tr></thead>
        <tbody>{result.otherDay.length === 0 ? <tr><td colSpan={5}>{T.empty}</td></tr> : result.otherDay.map((row) => <tr key={row.statementLineId}>
          <td>{row.reference}</td><td>{row.transactionOn}</td><td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td>
          <td>{row.confirmedOn}</td><td>{formatDecimalTextTr(row.confirmedAmount) ?? row.confirmedAmount} {T.directions[row.confirmedDirection]}</td></tr>)}</tbody></table>
      <table><caption>{T.missing}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.date}</th><th scope="col">{T.amount}</th></tr></thead>
        <tbody>{result.missing.length === 0 ? <tr><td colSpan={3}>{T.empty}</td></tr> : result.missing.map((row) => <tr key={row.statementLineId}>
          <td>{row.reference}</td><td>{row.transactionOn}</td><td>{formatDecimalTextTr(row.amount) ?? row.amount} {T.directions[row.direction]}</td></tr>)}</tbody></table>
      <table><caption>{T.duplicates}</caption>
        <thead><tr><th scope="col">{T.number}</th><th scope="col">{T.statementLines}</th><th scope="col">{T.records}</th></tr></thead>
        <tbody>{result.duplicates.length === 0 ? <tr><td colSpan={3}>{T.empty}</td></tr> : result.duplicates.map((row) => <tr key={row.referenceNo}>
          <td>{row.referenceNo}</td><td>{row.statementLineCount}</td><td>{row.confirmationCount}</td></tr>)}</tbody></table>
    </>}
    {unknown && pending !== null ? <button type="button" onClick={() => void run(pending)}>{T.retry}</button> : null}
    {message === null ? null : <p role="status">{message}</p>}
  </section>
}
