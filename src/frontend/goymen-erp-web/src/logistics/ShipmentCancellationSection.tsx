/**
 * AG-081 — asking for and deciding the cancellation of a definite shipment on the instruction detail. Nothing is read until the
 * section is opened. The server decides every rule (invoice, delivery, dispatch note, own decision, returned goods); the screen
 * says which document the approval needs and keeps one Idempotency-Key while an answer is unknown.
 */

import { useRef, useState } from 'react'
import { listShipmentCancellations, sendShipmentCancellation } from './api'
import { SHARE_KIND, type InstructionDetail } from './contract'
import { generateAttemptKey, generateClientId, isSamePayload } from './instructionAttempt'
import type { ShipmentCancellationCommand, ShipmentCancellationView } from './shipmentCancellationContract'
import { SHIPMENT_CANCELLATION_TEXT as T } from './shipmentCancellationText'
import styles from './LogisticsPages.module.css'

type ReadState =
  | { readonly type: 'closed' | 'loading' | 'forbidden' | 'failed' }
  | { readonly type: 'loaded'; readonly items: readonly ShipmentCancellationView[] }

interface Attempt {
  readonly key: string
  readonly values: unknown
  readonly command: ShipmentCancellationCommand
}

type Run = (scope: string, values: unknown, build: () => ShipmentCancellationCommand) => Promise<void>

export function ShipmentCancellationSection({ detail, companyId, onRecorded }: {
  readonly detail: InstructionDetail
  readonly companyId: string
  readonly onRecorded: () => void
}) {
  const [read, setRead] = useState<ReadState>({ type: 'closed' })
  const [notice, setNotice] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const attempts = useRef(new Map<string, Attempt>())
  const instructionId = detail.instruction.id
  const shipments = detail.shares.filter((share) => share.kind === SHARE_KIND.shipped)
  if (shipments.length === 0 && !detail.shares.some((share) => share.kind === SHARE_KIND.shipmentCancelled)) return null

  async function load() {
    setRead({ type: 'loading' })
    setRead(await listShipmentCancellations(companyId, instructionId))
  }

  const run: Run = async (scope, values, build) => {
    const previous = attempts.current.get(scope)
    // The same form sent again after an unknown answer is the same command: same ids, same key.
    const attempt = previous !== undefined && isSamePayload(previous.values, values) ? previous
      : { key: generateAttemptKey(), values, command: build() }
    attempts.current.set(scope, attempt)
    setBusy(true)
    setNotice(null)
    const outcome = await sendShipmentCancellation(attempt.command, companyId, attempt.key)
    setBusy(false)
    if (outcome.type === 'unknown') {
      setNotice(T.unknown)
      return
    }
    attempts.current.delete(scope)
    setNotice(outcome.type === 'succeeded' ? T.done
      : outcome.status === 403 ? T.forbidden : (outcome.code === null ? undefined : T.refusals[outcome.code]) ?? T.failed)
    await load()
    if (outcome.type === 'succeeded') onRecorded()
  }

  const items = read.type === 'loaded' ? read.items : []
  const open = shipments.filter((share) => !items.some((item) => item.shipmentId === share.shareId && item.status !== 'Rejected'))
  return (
    <section className={styles.section} aria-labelledby="logistics-shipment-cancel-heading" data-testid="logistics-shipment-cancel">
      <h2 id="logistics-shipment-cancel-heading">{T.heading}</h2>
      <p className={styles.muted}>{T.note}</p>
      {notice === null ? null : <p role="status" data-testid="logistics-shipment-cancel-notice">{notice}</p>}
      {read.type === 'closed' ? (
        <button type="button" className={styles.secondaryButton} onClick={() => void load()}>{T.open}</button>
      ) : null}
      {read.type === 'loading' ? <p role="status">{T.loading}</p> : null}
      {read.type === 'forbidden' ? <p role="alert">{T.forbidden}</p> : null}
      {read.type === 'failed' ? (
        <>
          <p role="alert">{T.readFailed}</p>
          <button type="button" className={styles.secondaryButton} onClick={() => void load()}>{T.retry}</button>
        </>
      ) : null}
      {read.type === 'loaded' ? (
        <>
          {open.map((share) => (
            <RequestForm key={share.shareId} shipmentId={share.shareId} quantity={share.quantity} busy={busy} run={run}
              instructionId={instructionId} version={detail.instruction.version} />
          ))}
          {items.map((item) => <CancellationItem key={item.cancellationId} item={item} busy={busy} run={run} />)}
        </>
      ) : null}
    </section>
  )
}

function RequestForm({ instructionId, shipmentId, quantity, version, busy, run }: {
  readonly instructionId: string
  readonly shipmentId: string
  readonly quantity: string
  readonly version: string
  readonly busy: boolean
  readonly run: Run
}) {
  const [reason, setReason] = useState('')
  const [missing, setMissing] = useState(false)
  const id = `shipment-cancel-reason-${shipmentId}`
  return (
    <form noValidate data-testid="logistics-shipment-cancel-request" onSubmit={(event) => {
      event.preventDefault()
      const trimmed = reason.trim()
      setMissing(trimmed === '')
      if (trimmed === '') return
      void run(`request:${shipmentId}`, { trimmed, version }, () => ({
        action: 'request', instructionId,
        body: { cancellationId: generateClientId(), shipmentId, expectedInstructionVersion: version, reason: trimmed },
      }))
    }}>
      <fieldset disabled={busy} className={styles.fieldset}>
        <legend>{T.shipment(quantity)}</legend>
        <label htmlFor={id}>{T.reason}</label>
        <br />
        <textarea id={id} value={reason} maxLength={500} rows={2} cols={48} onChange={(event) => setReason(event.target.value)} />
        {missing ? <p role="alert" className={styles.fieldError}>{T.required}</p> : null}
        <div className={styles.actions}>
          <button type="submit" className={styles.primaryButton}>{T.request}</button>
        </div>
      </fieldset>
    </form>
  )
}

function CancellationItem({ item, busy, run }: { readonly item: ShipmentCancellationView; readonly busy: boolean; readonly run: Run }) {
  const [verifiedOn, setVerifiedOn] = useState('')
  const [reference, setReference] = useState('')
  const [number, setNumber] = useState('')
  const [issuedOn, setIssuedOn] = useState('')
  const [missing, setMissing] = useState(false)
  const field = (name: string) => `shipment-cancel-${name}-${item.cancellationId}`
  const input = (name: string, label: string, type: 'text' | 'date', value: string, set: (next: string) => void) => (
    <p>
      <label htmlFor={field(name)}>{label}</label>
      <br />
      <input id={field(name)} type={type} value={value} maxLength={64} onChange={(event) => set(event.target.value)} />
    </p>
  )

  function approve(event: React.FormEvent) {
    event.preventDefault()
    const values = { verifiedOn, reference: reference.trim(), number: number.trim(), issuedOn }
    const incomplete = values.verifiedOn === '' || values.reference === ''
      || item.officialDocumentRequired && (values.number === '' || values.issuedOn === '')
    setMissing(incomplete)
    if (incomplete) return
    void run(`approve:${item.cancellationId}`, values, () => ({
      action: 'approve', cancellationId: item.cancellationId,
      body: {
        expectedVersion: item.version, inventoryMovementId: generateClientId(),
        goodsReturn: { verifiedOn: values.verifiedOn, reference: values.reference },
        ...(item.officialDocumentRequired ? { officialDocument: { number: values.number, issuedOn: values.issuedOn } } : {}),
      },
    }))
  }

  return (
    <div data-testid="logistics-shipment-cancel-item">
      <p>{`${T.status[item.status]} · ${item.reason} · ${item.requestedBy}`}</p>
      {item.status !== 'Pending' ? null : (
        <form noValidate onSubmit={approve}>
          <fieldset disabled={busy} className={styles.fieldset}>
            <legend>{T.approve}</legend>
            <p className={styles.muted}>{T.returnNote}</p>
            <p className={styles.muted} data-testid="logistics-shipment-cancel-document">
              {item.officialDocumentRequired ? T.documentNeeded(item.eDispatchNumbers.join(', ')) : T.documentNotNeeded}
            </p>
            {input('verified-on', T.verifiedOn, 'date', verifiedOn, setVerifiedOn)}
            {input('reference', T.reference, 'text', reference, setReference)}
            {item.officialDocumentRequired ? input('number', T.documentNumber, 'text', number, setNumber) : null}
            {item.officialDocumentRequired ? input('issued-on', T.documentDate, 'date', issuedOn, setIssuedOn) : null}
            {missing ? <p role="alert" className={styles.fieldError}>{T.required}</p> : null}
            <div className={styles.actions}>
              <button type="submit" className={styles.primaryButton}>{T.approve}</button>
              <button type="button" className={styles.secondaryButton} onClick={() => void run(`reject:${item.cancellationId}`, item.version,
                () => ({ action: 'reject', cancellationId: item.cancellationId, body: { expectedVersion: item.version } }))}>
                {T.reject}
              </button>
            </div>
          </fieldset>
        </form>
      )}
    </div>
  )
}
