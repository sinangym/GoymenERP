/**
 * LOJ-D31 / YOL-D271 — the vehicle, driver and carrier of a dispatch note. Entered while the note is a draft. The phone and TC
 * identity number are shown masked only; a stored value is kept without retyping it. Nothing typed here is stored in the browser.
 */

import { useEffect, useState, type FormEvent } from 'react'
import { fetchDispatchTransport, recordDispatchTransport, type DispatchTransport, type DispatchTransportAttempt } from './dispatchTransportApi'
import { formatInstant } from './format'
import { DISPATCH_TRANSPORT_TEXT as T } from './logisticsText'
import styles from './LogisticsPages.module.css'

type State = { readonly phase: 'idle' | 'loading' | 'failed' | 'forbidden' } | { readonly phase: 'ready'; readonly data: DispatchTransport }

const PLAIN = ['vehiclePlate', 'trailerPlate', 'carrierName', 'driverName'] as const
const HIDDEN = [
  { field: 'driverPhone', masked: 'driverPhoneMasked', keep: 'keepDriverPhone' },
  { field: 'driverNationalId', masked: 'driverNationalIdMasked', keep: 'keepDriverNationalId' },
] as const
const MAXIMUM = { vehiclePlate: 20, trailerPlate: 20, carrierName: 200, driverName: 200, driverPhone: 30, driverNationalId: 11 } as const

/** Without these a draft warns before anyone approves it; approval itself does not require them. */
const EXPECTED = ['vehiclePlate', 'driverName', 'carrierName'] as const

export function DispatchTransportPanel({ companyId, dispatchNoteId, draft }: { readonly companyId: string; readonly dispatchNoteId: string
  readonly draft: boolean }) {
  const [state, setState] = useState<State>({ phase: 'idle' })
  const [opened, setOpened] = useState(false)
  const [sending, setSending] = useState(false)
  const [unknown, setUnknown] = useState<DispatchTransportAttempt | null>(null)
  const [message, setMessage] = useState<{ readonly alert: boolean; readonly text: string } | null>(null)

  // A draft is read at once, so that the warning needs no click.
  useEffect(() => {
    if (!draft) return
    let current = true
    void fetchDispatchTransport(companyId, dispatchNoteId).then((outcome) => {
      if (current) setState((before) => (before.phase !== 'idle' ? before
        : outcome.type === 'ok' ? { phase: 'ready', data: outcome.data } : { phase: outcome.type }))
    })
    return () => { current = false }
  }, [companyId, dispatchNoteId, draft])

  async function load() {
    setState({ phase: 'loading' })
    const outcome = await fetchDispatchTransport(companyId, dispatchNoteId)
    setState(outcome.type === 'ok' ? { phase: 'ready', data: outcome.data } : { phase: outcome.type })
  }

  async function run(attempt: DispatchTransportAttempt) {
    setSending(true)
    setMessage(null)
    const outcome = await recordDispatchTransport(companyId, dispatchNoteId, attempt)
    setSending(false)
    if (outcome.type === 'unknown') {
      setUnknown(attempt)
      return
    }
    setUnknown(null)
    if (outcome.type === 'refused') {
      setMessage({ alert: true, text: (outcome.code === null ? undefined : T.refusals[outcome.code]) ?? (outcome.status === 403 ? T.forbidden : T.refused) })
      return
    }
    setMessage({ alert: false, text: T.saved })
    await load()
  }

  const missing = draft && state.phase === 'ready' ? EXPECTED.filter((field) => state.data[field] === null) : []

  return (
    <div data-testid={`dispatch-transport-${dispatchNoteId}`}>
      {missing.length === 0 ? null : (
        <p role="status" className={styles.notice} data-tone="unknown">{T.missing(missing.map((field) => T.fields[field]))}</p>
      )}
      <button type="button" className={styles.secondaryButton} disabled={state.phase === 'loading' || sending || unknown !== null}
        onClick={() => { setMessage(null); setOpened(true); void load() }}>
        {T.open}
      </button>
      {state.phase === 'loading' ? <p role="status">{T.loading}</p> : null}
      {state.phase === 'failed' ? <p role={opened ? 'alert' : 'status'}>{T.failed}</p> : null}
      {opened && state.phase === 'forbidden' ? <p role="alert">{T.forbidden}</p> : null}
      {message === null ? null : <p role={message.alert ? 'alert' : 'status'}>{message.text}</p>}
      {unknown === null ? null : (
        <div role="alert">
          <p>{T.unknown}</p>
          <button type="button" disabled={sending} onClick={() => void run(unknown)}>{T.retry}</button>
        </div>
      )}
      {!opened || state.phase !== 'ready' ? null : (
        <>
          <TransportFacts data={state.data} />
          {state.data.canChange
            ? <TransportForm key={state.data.version} data={state.data} locked={sending || unknown !== null} onSubmit={(attempt) => void run(attempt)} />
            : <p className={styles.muted}>{T.closed}</p>}
        </>
      )}
    </div>
  )
}

function TransportFacts({ data }: { readonly data: DispatchTransport }) {
  if (data.recordedBy === null || data.recordedAtUtc === null) return <p>{T.empty}</p>
  const facts = [...PLAIN.map((field) => [T.fields[field], data[field]] as const),
    ...HIDDEN.map(({ field, masked }) => [T.fields[field], data[masked]] as const),
    [T.recordedBy, data.recordedBy] as const, [T.recordedAt, formatInstant(data.recordedAtUtc)] as const]
  return (
    <dl className={styles.facts}>
      {facts.map(([label, value]) => (value === null ? null : <div key={label}><dt>{label}</dt><dd>{value}</dd></div>))}
    </dl>
  )
}

function TransportForm({ data, locked, onSubmit }: { readonly data: DispatchTransport; readonly locked: boolean
  readonly onSubmit: (attempt: DispatchTransportAttempt) => void }) {
  const [values, setValues] = useState({ vehiclePlate: data.vehiclePlate ?? '', trailerPlate: data.trailerPlate ?? '',
    carrierName: data.carrierName ?? '', driverName: data.driverName ?? '', driverPhone: '', driverNationalId: '' })
  const [keep, setKeep] = useState({ keepDriverPhone: data.driverPhoneMasked !== null, keepDriverNationalId: data.driverNationalIdMasked !== null })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (locked) return
    const text = (value: string) => (value.trim() === '' ? null : value.trim())
    onSubmit({
      key: crypto.randomUUID(),
      body: JSON.stringify({
        expectedVersion: data.version,
        ...Object.fromEntries(PLAIN.map((field) => [field, text(values[field])])),
        ...Object.fromEntries(HIDDEN.flatMap((item) => [[item.field, keep[item.keep] ? null : text(values[item.field])], [item.keep, keep[item.keep]]])),
      }),
    })
  }

  const input = (field: keyof typeof values) => (
    <label key={field}>
      {T.fields[field]}
      <input value={values[field]} maxLength={MAXIMUM[field]} autoComplete="off" disabled={locked}
        inputMode={field === 'driverNationalId' ? 'numeric' : field === 'driverPhone' ? 'tel' : undefined}
        onChange={(event) => { const next = event.target.value; setValues((current) => ({ ...current, [field]: next })) }} />
    </label>
  )

  return (
    <form onSubmit={submit}>
      <p className={styles.muted}>{T.note}</p>
      {PLAIN.map(input)}
      {HIDDEN.map((item) => (
        <div key={item.field}>
          {data[item.masked] === null ? null : (
            <label>
              <input type="checkbox" checked={keep[item.keep]} disabled={locked}
                onChange={(event) => { const next = event.target.checked; setKeep((current) => ({ ...current, [item.keep]: next })) }} />
              {T.keep(T.fields[item.field], data[item.masked] ?? '')}
            </label>
          )}
          {keep[item.keep] ? null : input(item.field)}
        </div>
      ))}
      <button type="submit" disabled={locked}>{T.submit}</button>
    </form>
  )
}
