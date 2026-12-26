/**
 * SAT-D546 — refused return goods leave again. A physical document only: it says nothing about the customer's account.
 */

import { useState, type FormEvent } from 'react'
import { parseQuantityInput } from '../ui/decimalInput'
import { fetchSendBacks, sendBackCommand, type SendBackAttempt, type SendBackList, type SendBackOutcome } from './customerReturnSendBackApi'
import { formatInstant } from './format'
import { CUSTOMER_RETURN_SEND_BACK_TEXT as T } from './logisticsText'
import styles from './LogisticsPages.module.css'

type State = { readonly phase: 'idle' | 'loading' | 'failed' | 'forbidden' } | { readonly phase: 'ready'; readonly data: SendBackList }

export function CustomerReturnSendBacks({ companyId, customerReturnId }: { readonly companyId: string; readonly customerReturnId: string }) {
  const [state, setState] = useState<State>({ phase: 'idle' })
  const [quantity, setQuantity] = useState('')
  const [pieces, setPieces] = useState('')
  const [measuredKg, setMeasuredKg] = useState('')
  const [reason, setReason] = useState('')
  const [occurredAt, setOccurredAt] = useState('')
  const [cancelReasons, setCancelReasons] = useState<Record<string, string>>({})
  const [sending, setSending] = useState(false)
  const [unknown, setUnknown] = useState<SendBackAttempt | null>(null)
  const [message, setMessage] = useState<{ readonly alert: boolean; readonly text: string } | null>(null)
  const locked = sending || unknown !== null

  async function load() {
    setState({ phase: 'loading' })
    const outcome = await fetchSendBacks(companyId, customerReturnId)
    setState(outcome.type === 'ok' ? { phase: 'ready', data: outcome.data } : { phase: outcome.type })
  }

  async function run(attempt: SendBackAttempt, again = false) {
    setSending(true)
    setMessage(null)
    const outcome: SendBackOutcome = await sendBackCommand(companyId, attempt, again)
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
    setQuantity(''); setPieces(''); setMeasuredKg(''); setReason(''); setOccurredAt('')
    await load()
  }

  function record(event: FormEvent<HTMLFormElement>, data: SendBackList) {
    event.preventDefault()
    if (locked) return
    const weighed = data.returnStatus === 'Approved' && data.unit === 'Piece'
    const sent = parseQuantityInput(quantity)
    const kilograms = weighed ? parseQuantityInput(measuredKg) : null
    // "12.500" is twelve and a half to the server and twelve thousand five hundred to the person: never sent as typed.
    if (!sent.ok || (kilograms !== null && !kilograms.ok)) {
      const error = !sent.ok ? sent.error : kilograms !== null && !kilograms.ok ? kilograms.error : null
      setMessage({ alert: true, text: `${sent.ok ? T.measuredKg : T.quantity(unitName(data.unit))}: ${error === 'ambiguous-separator' ? T.numberAmbiguous : T.numberInvalid}` })
      return
    }
    void run({
      path: `/logistics/customer-returns/${encodeURIComponent(customerReturnId)}/send-backs`,
      key: crypto.randomUUID(),
      body: JSON.stringify({
        sendBackId: crypto.randomUUID(),
        quantity: sent.value,
        reason: reason.trim(),
        occurredAtUtc: new Date(occurredAt).toISOString(),
        ...(data.returnPieceCount === null ? {} : { pieceCount: Number(pieces) }),
        ...(kilograms === null ? {} : { measuredKg: kilograms.value }),
      }),
    })
  }

  const unitName = (value: 'Kilogram' | 'Piece') => (value === 'Kilogram' ? T.kilogram : T.piece)

  return (
    <div data-testid={`send-backs-${customerReturnId}`}>
      <button type="button" className={styles.secondaryButton} disabled={state.phase === 'loading'} onClick={() => void load()}>
        {T.open}
      </button>
      {state.phase === 'loading' ? <p role="status">{T.loading}</p> : null}
      {state.phase === 'failed' ? <p role="alert">{T.failed}</p> : null}
      {state.phase === 'forbidden' ? <p role="alert">{T.forbidden}</p> : null}
      {message === null ? null : <p role={message.alert ? 'alert' : 'status'}>{message.text}</p>}
      {unknown === null ? null : (
        <div role="alert">
          <p>{T.unknown}</p>
          <button type="button" disabled={sending} onClick={() => void run(unknown, true)}>{T.retry}</button>
        </div>
      )}
      {state.phase !== 'ready' ? null : (
        <>
          <p>{T.totals(state.data.returnQuantity, state.data.sentBackQuantity, unitName(state.data.unit))}</p>
          <p className={styles.muted}>{T.financeNote}</p>
          {state.data.documents.length === 0 ? <p>{T.empty}</p> : (
            <ul>
              {state.data.documents.map((item) => (
                <li key={item.sendBackId}>
                  <p>{item.quantity} {unitName(item.unit)} - {formatInstant(item.occurredAtUtc)} - {item.status === 'Recorded' ? T.recorded : T.cancelled}</p>
                  <p>{item.reason}</p>
                  {item.cancellationReason === null ? null : <p>{T.cancelledBecause(item.cancellationReason)}</p>}
                  {item.status !== 'Recorded' ? null : (
                    <>
                      <label>
                        {T.cancelReason}
                        <input maxLength={1000} value={cancelReasons[item.sendBackId] ?? ''}
                          onChange={(event) => setCancelReasons((current) => ({ ...current, [item.sendBackId]: event.target.value }))} />
                      </label>
                      <button type="button" disabled={locked || !cancelReasons[item.sendBackId]?.trim()}
                        onClick={() => void run({
                          path: `/logistics/customer-return-send-backs/${encodeURIComponent(item.sendBackId)}/cancel`,
                          key: crypto.randomUUID(),
                          body: JSON.stringify({ expectedVersion: item.version, reason: cancelReasons[item.sendBackId]?.trim() }),
                        })}>
                        {T.cancel}
                      </button>
                    </>
                  )}
                </li>
              ))}
            </ul>
          )}
          {state.data.returnStatus === 'Pending' || Number(state.data.sentBackQuantity) >= Number(state.data.returnQuantity) ? null : (
            <form onSubmit={(event) => record(event, state.data)}>
              <label>
                {T.quantity(unitName(state.data.unit))}
                <input value={quantity} inputMode="decimal" required onChange={(event) => setQuantity(event.target.value)} />
              </label>
              {state.data.returnPieceCount === null ? null : (
                <label>
                  {T.pieces}
                  <input value={pieces} inputMode="numeric" pattern="[1-9][0-9]*" required onChange={(event) => setPieces(event.target.value)} />
                </label>
              )}
              {state.data.returnStatus === 'Approved' && state.data.unit === 'Piece' ? (
                <label>
                  {T.measuredKg}
                  <input value={measuredKg} inputMode="decimal" required onChange={(event) => setMeasuredKg(event.target.value)} />
                </label>
              ) : null}
              <label>
                {T.reason}
                <textarea value={reason} maxLength={1000} required onChange={(event) => setReason(event.target.value)} />
              </label>
              <label>
                {T.occurredAt}
                <input type="datetime-local" value={occurredAt} required onChange={(event) => setOccurredAt(event.target.value)} />
              </label>
              <button type="submit" disabled={locked}>{T.submit}</button>
            </form>
          )}
        </>
      )}
    </div>
  )
}
