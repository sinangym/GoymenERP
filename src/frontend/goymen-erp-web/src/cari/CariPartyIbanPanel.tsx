import { useCallback, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { addPartyIban, deactivatePartyIban, decidePartyIbanChange, fetchPartyIbans, fetchPartyUnrecordedPayments,
  type PartyIbanReply } from './partyIbanApi'
import { groupIban, isIbanShape, normalizeIban, type PartyIbanChangeRequest, type PartyIbanView } from './partyIban'
import { PARTY_IBAN_TEXT as T } from './partyIbanText'

interface Props {
  readonly partyId: string
  readonly companyId: string
  readonly namespace: string
  /** `cari.party-ibans.manage` from the shell snapshot: without it the add form and deactivate buttons are not drawn. */
  readonly canManage: boolean
  /** AG-034 (KIM-D64) `cari.party-ibans.approve`: approve/reject buttons on another person's pending request. */
  readonly canApprove?: boolean
  /** Finance's payment list capability: with it a pending change lists the party's unrecorded payments. */
  readonly canSeePayments?: boolean
}

/** One pending command per panel: an unknown outcome keeps the same key and body for the retry (never a new key). */
type Pending = { readonly key: string; readonly send: (key: string) => Promise<PartyIbanReply>; readonly success: string }

/**
 * FNS-D121: the cari card's IBAN list in the selected company — read, add, deactivate (no edit, no delete). The page
 * draws the panel only with `cari.party-ibans.read` and the manage controls only with `cari.party-ibans.manage`; the
 * server still decides each request, and a late 403 (stale snapshot) is shown as the panel's own forbidden state.
 */
export function CariPartyIbanPanel({ partyId, companyId, namespace, canManage, canApprove = false, canSeePayments = false }: Props) {
  const boundary = useAuthBoundary()
  const client = useQueryClient()
  const queryKey = useMemo(() => [namespace, 'cari.party-ibans', partyId, companyId], [namespace, partyId, companyId])
  const read = useQuery({
    queryKey,
    queryFn: async ({ signal }) => {
      const fence = boundary.capture()
      const answer = await fetchPartyIbans(partyId, companyId, signal)
      if (answer.type === 'http' && answer.status === 401) boundary.report(401, fence)
      return answer
    },
  })
  const [iban, setIban] = useState('')
  const [bank, setBank] = useState('')
  const [description, setDescription] = useState('')
  const [closing, setClosing] = useState<PartyIbanView | null>(null)
  const [reason, setReason] = useState('')
  const [deciding, setDeciding] = useState<PartyIbanChangeRequest | null>(null)
  const [note, setNote] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  const [pending, setPending] = useState<Pending | null>(null)
  const [unknown, setUnknown] = useState(false)
  const busy = useRef(false)

  const run = useCallback(async (value: Pending) => {
    if (busy.current) return
    busy.current = true
    const fence = boundary.capture()
    const reply = await value.send(value.key)
    busy.current = false
    if (reply.kind === 'refused' && (reply.status === 401 || reply.status === 403)) boundary.report(reply.status, fence)
    if (reply.kind === 'unknown') { setUnknown(true); setMessage(T.unknown); return }
    setPending(null); setUnknown(false)
    if (reply.kind === 'answered' && reply.result.outcome === 'Succeeded') {
      setMessage(value.success); setIban(''); setBank(''); setDescription(''); setClosing(null); setReason('')
      setDeciding(null); setNote('')
    } else if (reply.kind === 'answered' && reply.result.outcome === 'VersionConflict') {
      setMessage(reply.result.code === null ? T.conflict : T.codes[reply.result.code] ?? T.conflict)
    } else if (reply.kind === 'answered' && reply.result.code !== null) {
      setMessage(T.codes[reply.result.code] ?? T.refused)
    } else {
      setMessage(T.refused)
    }
    void client.invalidateQueries({ queryKey })
  }, [boundary, client, queryKey])

  const start = (send: (key: string) => Promise<PartyIbanReply>, success: string) => {
    if (pending !== null) return
    const value = { key: crypto.randomUUID(), send, success }
    setPending(value)
    void run(value)
  }

  const normalized = normalizeIban(iban)
  const submitAdd = () => {
    if (!isIbanShape(normalized)) { setMessage(T.invalidIban); return }
    if (bank.trim() === '') { setMessage(T.bankRequired); return }
    const request = { ibanId: crypto.randomUUID(), iban: normalized, bankName: bank.trim(),
      description: description.trim() === '' ? null : description.trim() }
    start((key) => addPartyIban(partyId, companyId, key, request), T.added)
  }
  const submitDeactivate = () => {
    if (closing === null) return
    if (reason.trim() === '') { setMessage(T.reasonRequired); return }
    const request = { expectedVersion: closing.version, reason: reason.trim() }
    const target = closing.id
    start((key) => deactivatePartyIban(partyId, companyId, target, key, request), T.deactivated)
  }

  const decide = (request: PartyIbanChangeRequest, approve: boolean) => {
    const trimmed = note.trim()
    if (!approve && trimmed === '') { setMessage(T.noteRequired); return }
    const body = { expectedVersion: request.version, approve, note: approve || trimmed === '' ? null : trimmed }
    start((key) => decidePartyIbanChange(partyId, companyId, request.id, key, body), approve ? T.approved : T.rejected)
  }

  const data = read.data
  const hasPending = data?.type === 'ok' && data.data.requests.some((row) => row.status === 'Pending')
  const payments = useQuery({
    queryKey: [...queryKey, 'unrecorded-payments'],
    enabled: canSeePayments && hasPending,
    queryFn: async ({ signal }) => {
      const fence = boundary.capture()
      const answer = await fetchPartyUnrecordedPayments(partyId, companyId, signal)
      if (answer.type === 'http' && answer.status === 401) boundary.report(401, fence)
      return answer
    },
  })
  let body: React.ReactNode
  if (read.isFetching && data === undefined) body = <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} />
  else if (data === undefined) body = null
  else if (data.type === 'http' && data.status === 403) body = <p role="status">{T.forbidden}</p>
  else if (data.type === 'http' && data.status === 404) body = <StateBlock subject={T.heading} state={{ kind: 'not-found' }} />
  else if (data.type === 'http' && data.status === 401) body = <StateBlock subject={T.heading} state={{ kind: 'unauthenticated' }} />
  else if (data.type === 'http') body = <StateBlock subject={T.heading} state={{ kind: 'service-unavailable' }}
    onRetry={() => void read.refetch()} />
  else if (data.type === 'malformed') body = <StateBlock subject={T.heading} state={{ kind: 'malformed-response' }}
    onRetry={() => void read.refetch()} />
  else if (data.type === 'offline') body = <StateBlock subject={T.heading} state={{ kind: 'offline' }} onRetry={() => void read.refetch()} />
  else if (data.type === 'network-error') body = <StateBlock subject={T.heading} state={{ kind: 'network-error' }}
    onRetry={() => void read.refetch()} />
  else if (data.type === 'aborted') body = null
  else body = <>
    {data.data.ibans.length === 0 ? <p>{T.empty}</p> : <table>
      <caption>{T.heading}</caption>
      <thead><tr><th scope="col">{T.iban}</th><th scope="col">{T.bank}</th><th scope="col">{T.description}</th>
        <th scope="col">{T.state}</th><th scope="col">{T.addedBy}</th>{canManage ? <th scope="col"><span className="visually-hidden">{T.deactivate}</span></th> : null}</tr></thead>
      <tbody>{data.data.ibans.map((row) => <tr key={row.id} data-iban-state={row.isActive ? 'active' : 'passive'}>
        <td>{groupIban(row.iban)}</td><td>{row.bankName}</td><td>{row.description ?? '—'}</td>
        <td>{row.isActive ? T.active : `${T.passive} — ${row.deactivationReason ?? ''}`}</td><td>{row.addedBy}</td>
        {canManage ? <td>{row.isActive ? <button type="button" disabled={pending !== null} onClick={() => { setClosing(row); setReason(''); setMessage(null) }}>
          {T.deactivate}</button> : null}</td> : null}
      </tr>)}</tbody>
    </table>}
    <table>
      <caption>{T.requests}</caption>
      <thead><tr><th scope="col">{T.action}</th><th scope="col">{T.iban}</th><th scope="col">{T.bank}</th>
        <th scope="col">{T.requestState}</th><th scope="col">{T.requestedBy}</th><th scope="col">{T.decidedBy}</th>
        <th scope="col">{T.requestReason}</th>{canApprove ? <th scope="col"><span className="visually-hidden">{T.approve}</span></th> : null}</tr></thead>
      <tbody>{data.data.requests.length === 0
        ? <tr><td colSpan={canApprove ? 8 : 7}>{T.noRequests}</td></tr>
        : data.data.requests.map((row) => <tr key={row.id} data-request-state={row.status}>
          <td>{T.actions[row.action]}</td><td>{groupIban(row.iban)}</td><td>{row.bankName}</td><td>{T.statuses[row.status]}</td>
          <td>{row.requestedBy}</td><td>{row.decidedBy ?? '—'}</td><td>{row.decisionNote ?? row.reason ?? '—'}</td>
          {canApprove ? <td>{row.status === 'Pending' ? <button type="button" disabled={pending !== null}
            onClick={() => { setDeciding(row); setNote(''); setMessage(null) }}>{T.approve} / {T.reject}</button> : null}</td> : null}
        </tr>)}</tbody>
    </table>
    {!canApprove || deciding === null ? null : <div>
      <p>{T.ownRequestHint}</p>
      <button type="button" disabled={pending !== null} onClick={() => decide(deciding, true)}>{T.approve}</button>
      <label>{T.note}<textarea value={note} maxLength={1000} disabled={pending !== null}
        onChange={(event) => setNote(event.target.value)} /></label>
      <button type="button" disabled={pending !== null} onClick={() => decide(deciding, false)}>{T.reject}</button>
      <button type="button" disabled={pending !== null} onClick={() => setDeciding(null)}>{T.cancel}</button>
    </div>}
    {!canSeePayments || !hasPending || payments.data === undefined ? null
      : payments.data.type !== 'ok' ? (payments.data.type === 'aborted' ? null : <p role="status">{T.paymentsUnavailable}</p>)
      : <div data-section="party-iban-payments">
        <p role="note">{T.paymentsWarning}</p>
        {payments.data.data.items.length === 0 ? <p>{T.paymentsEmpty}</p> : <table>
          <caption>{T.payments}</caption>
          <thead><tr><th scope="col">{T.paymentDate}</th><th scope="col">{T.paymentAmount}</th><th scope="col">{T.paymentState}</th></tr></thead>
          <tbody>{payments.data.data.items.map((item) => <tr key={item.id}>
            <td>{item.preparation.occurredOn}</td><td>{item.preparation.money.amount}</td><td>{T.paymentStatuses[item.status] ?? item.status}</td>
          </tr>)}</tbody>
        </table>}
      </div>}
    {!canManage || closing === null ? null : <div>
      <label>{T.reason}<textarea value={reason} maxLength={1000} disabled={pending !== null}
        onChange={(event) => setReason(event.target.value)} /></label>
      <button type="button" disabled={pending !== null} onClick={submitDeactivate}>{T.confirmDeactivate}</button>
      <button type="button" disabled={pending !== null} onClick={() => setClosing(null)}>{T.cancel}</button>
    </div>}
    {canManage ? <fieldset disabled={pending !== null}>
      <legend>{T.add}</legend>
      <label>{T.iban}<input value={iban} maxLength={40} onChange={(event) => setIban(event.target.value)} /></label>
      <label>{T.bank}<input value={bank} maxLength={200} onChange={(event) => setBank(event.target.value)} /></label>
      <label>{T.description}<input value={description} maxLength={500} onChange={(event) => setDescription(event.target.value)} /></label>
      <button type="button" onClick={submitAdd}>{T.add}</button>
    </fieldset> : null}
  </>

  return <section aria-labelledby={`cari-iban-${partyId}`} data-section="party-ibans">
    <h3 id={`cari-iban-${partyId}`}>{T.heading}</h3>
    <p>{T.explanation}</p>
    {body}
    {unknown && pending !== null ? <button type="button" onClick={() => void run(pending)}>{T.retry}</button> : null}
    {message === null ? null : <p role="status">{message}</p>}
  </section>
}
