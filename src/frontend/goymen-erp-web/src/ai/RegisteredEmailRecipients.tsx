import { useEffect, useId, useRef, useState } from 'react'
import { fetchCounterparties } from '../cari/api'
import type { CounterpartyListItem } from '../cari/contract'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchEmailRecipient, type EmailRecipient } from './recordEmailApi'
import { RECORD_EMAIL_TEXT as T } from './recordEmailText'

/** The caller must already hold the native Cari-list capability. Sending grants no list access. */
export function RegisteredEmailRecipients({ companyId, stamp, primary, selected, onChange, disabled }: {
  readonly companyId: string
  readonly stamp: string
  readonly primary: EmailRecipient
  readonly selected: readonly EmailRecipient[]
  readonly onChange: (rows: readonly EmailRecipient[]) => void
  readonly disabled: boolean
}) {
  const id = useId()
  const boundary = useAuthBoundary()
  const live = useRef(stamp)
  live.current = stamp
  const frozen = useRef(disabled)
  frozen.current = disabled
  const [query, setQuery] = useState('')
  const [view, setView] = useState<{ stamp: string; rows: readonly CounterpartyListItem[]; more: boolean } | null>(null)
  const [busy, setBusy] = useState<string | null>(null)
  const [notice, setNotice] = useState<{ stamp: string; text: string } | null>(null)
  useEffect(() => { live.current = stamp; return () => { live.current = '' } }, [stamp])
  async function search() {
    if (disabled || busy === stamp) return
    const ticket = stamp, captured = boundary.capture()
    setBusy(ticket); setNotice(null)
    const result = await fetchCounterparties({ mode: 'single', companyId },
      { q: query, partyState: 'active', accountState: 'active', pageSize: 25 })
    if (live.current !== ticket) return
    setBusy(null)
    if (frozen.current) return
    if (result.type === 'ok-single') setView({ stamp: ticket, rows: result.data.items, more: result.data.hasMore })
    else {
      if (result.type === 'http') boundary.report(result.status, captured)
      setView(null); setNotice({ stamp: ticket, text: T.recipientUnavailable })
    }
  }
  async function add(row: CounterpartyListItem) {
    if (disabled || busy === stamp || selected.some(x => x.partyId === row.id) || row.id === primary.partyId) return
    const ticket = stamp, captured = boundary.capture()
    setBusy(ticket); setNotice(null)
    const result = await fetchEmailRecipient(companyId, row.id)
    if (live.current !== ticket) return
    setBusy(null)
    if (frozen.current) return
    if (result.type === 'ok') {
      const recipient = result.value
      if ([primary, ...selected].some(x => x.address === recipient.address || x.accountId === recipient.accountId))
        setNotice({ stamp: ticket, text: T.recipientDuplicate })
      else onChange([...selected, recipient])
    } else {
      if (result.type === 'http') boundary.report(result.status, captured)
      setNotice({ stamp: ticket, text: T.recipientUnavailable })
    }
  }
  return <fieldset disabled={disabled || busy === stamp}>
    <legend>{T.additionalRecipients}</legend>
    <label htmlFor={id}>{T.recipientSearch}</label>
    <input id={id} type="search" value={query} onChange={e => setQuery(e.target.value)} />
    <button type="button" onClick={() => void search()}>{T.searchRecipients}</button>
    {selected.map(row => <p key={row.accountId}>{row.address}{' '}
      <button type="button" onClick={() => onChange(selected.filter(x => x.accountId !== row.accountId))}>{T.removeRecipient}</button>
    </p>)}
    {view?.stamp === stamp ? <>
      <ul>{view.rows.map(row => <li key={row.id}>{row.legalName}{' '}
        <button type="button" disabled={row.id === primary.partyId || selected.some(x => x.partyId === row.id)}
          onClick={() => void add(row)}>{T.addRecipient}</button>
      </li>)}</ul>
      {view.more ? <p>{T.narrowRecipientSearch}</p> : null}
    </> : null}
    {notice?.stamp === stamp ? <p role="alert">{notice.text}</p> : null}
  </fieldset>
}
