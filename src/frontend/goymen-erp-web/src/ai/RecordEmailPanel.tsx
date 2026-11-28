import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { CAPABILITY } from '../shell/capabilities'
import { hasCapability } from '../shell/shellState'
import type { DocumentRow } from '../documents/contract'
import { approveEmail, fetchEmailRecipient, prepareEmail, readEmail,
  type EmailPrepare, type EmailPreview, type EmailRecipient, type EmailOutcome, type EmailOwnerKind } from './recordEmailApi'
import { RECORD_EMAIL_TEXT as T } from './recordEmailText'
import { IncomingArchivedEmailPanel } from './IncomingArchivedEmailPanel'
import { RegisteredEmailRecipients } from './RegisteredEmailRecipients'
import styles from './AiPanel.module.css'

interface Attempt { readonly body: EmailPrepare; readonly key: string }

/** Reuses actual record documents and owner-provided party identity; sending grants no general list read. */
export function RecordEmailPanel({ companyId, ownerId, documents, ownerKind = 'counterparty.party', recipientPartyId = ownerId }: {
  readonly companyId: string
  readonly ownerId: string
  readonly documents: readonly DocumentRow[]
  readonly ownerKind?: EmailOwnerKind
  readonly recipientPartyId?: string
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const snapshotKey = JSON.stringify({ auth: boundary.capture(), ownerKind, ownerId, recipientPartyId })
  const current = (shell.phase === 'idle' || shell.phase === 'confirming-switch') && shell.activeContext?.scopeMode === 'single'
    && shell.activeContext.companyId?.toLowerCase() === companyId.toLowerCase()
    && shell.activeContext.capabilityGeneration !== null
  const live = useRef('')
  live.current = current ? snapshotKey : ''
  const id = useId()
  const [registered, setRegistered] = useState<{ readonly stamp: string; readonly value: EmailRecipient } | null>(null)
  const recipient = registered?.stamp === snapshotKey ? registered.value : null
  const [additional, setAdditional] = useState<{ stamp: string; rows: readonly EmailRecipient[] } | null>(null)
  const extraRecipients = additional?.stamp === snapshotKey ? additional.rows : []
  const [open, setOpen] = useState(false)
  const [subject, setSubject] = useState('')
  const [body, setBody] = useState('')
  const [selected, setSelected] = useState<readonly string[]>([])
  const [attempt, setAttempt] = useState<Attempt | null>(null)
  const [preview, setPreview] = useState<EmailPreview | null>(null)
  const [busy, setBusy] = useState(false)
  const [unknown, setUnknown] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)
  const [queued, setQueued] = useState(false)
  const [approvalAttempted, setApprovalAttempted] = useState(false)

  useEffect(() => {
    if (!current) return
    const control = new AbortController()
    const bound = snapshotKey
    live.current = bound
    void fetchEmailRecipient(companyId, recipientPartyId, control.signal).then(result => {
      if (!control.signal.aborted && live.current === bound && result.type === 'ok') setRegistered({ stamp: bound, value: result.value })
    })
    return () => { control.abort(); live.current = '' }
  }, [companyId, recipientPartyId, current, snapshotKey])

  const eligible = documents.filter(doc => doc.companyId.toLowerCase() === companyId.toLowerCase()
    && doc.ownerKind === ownerKind && doc.ownerId.toLowerCase() === ownerId.toLowerCase()
    && doc.downloadable && (doc.scanState === 'Clean' || doc.scanState === 'SystemGenerated')
    && doc.contentType !== 'application/vnd.goymenerp.record-email+json')

  async function run<TValue>(action: () => Promise<EmailOutcome<TValue>>, success: (value: TValue) => void, mayHaveQueued = false) {
    const ticket = live.current
    const captured = boundary.capture()
    if (!current || ticket === '') return
    setBusy(true)
    const result = await action()
    if (live.current !== ticket) return
    setBusy(false)
    if (result.type === 'ok') { setUnknown(false); setNotice(null); success(result.value); return }
    if (result.type === 'http') {
      boundary.report(result.status, captured)
      setUnknown(mayHaveQueued || unknown)
      setNotice(mayHaveQueued || unknown ? T.unknown : result.status === 409 ? T.changed : T.unavailable)
    } else { setUnknown(true); setNotice(T.unknown) }
  }
  function prepare(event?: FormEvent) {
    event?.preventDefault()
    if (recipient === null || busy || preview !== null) return
    const frozen = attempt ?? {
      key: crypto.randomUUID(),
      body: { operationId: crypto.randomUUID(), ownerKind, ownerId,
        subject, body, recipients: [recipient, ...extraRecipients].map(row =>
          ({ partyId: row.partyId, accountId: row.accountId, accountVersion: row.accountVersion })),
        attachments: eligible.filter(doc => selected.includes(doc.id)).map(doc =>
          ({ documentId: doc.id, versionNo: doc.versionNo, sha256: doc.sha256 })) },
    }
    setAttempt(frozen)
    void run(() => prepareEmail(companyId, frozen.body, frozen.key), result => { setPreview(result); setQueued(result.queued) })
  }
  function approve() {
    if (preview === null || busy || unknown || queued) return
    setApprovalAttempted(true)
    void run(() => approveEmail(companyId, preview), () => setQueued(true), true)
  }
  function reconcile() {
    if (attempt === null || busy) return
    void run(() => readEmail(companyId, attempt.body), result => { setPreview(result); setQueued(result.queued) }, approvalAttempted)
  }
  function reset() {
    if (busy || unknown || approvalAttempted && !queued) return
    setApprovalAttempted(false)
    setAdditional(null)
    setSubject(''); setBody(''); setSelected([]); setPreview(null); setAttempt(null); setQueued(false); setNotice(null)
  }
  if (!current) return null
  const incoming = <IncomingArchivedEmailPanel companyId={companyId} ownerKind={ownerKind} ownerId={ownerId} documents={documents} />
  if (recipient === null) return incoming
  if (!open) return <>{incoming}<button type="button" onClick={() => setOpen(true)}>{T.open}</button></>
  return (
    <section aria-labelledby={`${id}-heading`} className={styles.form}>
      <h3 id={`${id}-heading`}>{T.heading}</h3>
      {incoming}
      <p>{T.recipient}: {recipient.address}</p>
      {preview === null ? (
        <form onSubmit={prepare}>
          <label htmlFor={`${id}-subject`}>{T.subject}</label>
          <input id={`${id}-subject`} required value={subject} disabled={busy || attempt !== null} onChange={e => setSubject(e.target.value)} />
          <label htmlFor={`${id}-body`}>{T.body}</label>
          <textarea id={`${id}-body`} required value={body} disabled={busy || attempt !== null} onChange={e => setBody(e.target.value)} />
          {hasCapability(shell, CAPABILITY.cariPartiesList) ? <RegisteredEmailRecipients
            companyId={companyId} stamp={snapshotKey} primary={recipient} selected={extraRecipients}
            onChange={rows => setAdditional({ stamp: snapshotKey, rows })} disabled={busy || attempt !== null} /> : null}
          <fieldset disabled={busy || attempt !== null}>
            <legend>{T.attachments}</legend>
            {eligible.map(doc => (
              <label key={doc.id}>
                <input type="checkbox" checked={selected.includes(doc.id)} onChange={event => setSelected(old =>
                  event.target.checked ? [...old, doc.id] : old.filter(value => value !== doc.id))} />
                {doc.fileName} ({doc.versionNo})
              </label>
            ))}
          </fieldset>
          <button type="submit" disabled={busy}>{attempt === null ? T.preview : T.retryPreview}</button>
        </form>
      ) : (
        <div>
          <p>{T.recipient}: {preview.recipients.map(value => value.address).join(', ')}</p>
          <p>{preview.subject}</p>
          <pre>{preview.body}</pre>
          <ul>{preview.attachments.map(value => <li key={value.documentId}>
            {documents.find(doc => doc.id === value.documentId && doc.versionNo === value.versionNo)?.fileName ?? value.documentId}
            {' '}({value.versionNo})
          </li>)}</ul>
          <p>{T.expiry}: <time dateTime={preview.expiresAtUtc}>{preview.expiresAtUtc}</time></p>
          {!queued && !unknown ? <button type="button" disabled={busy} onClick={approve}>{T.approve}</button> : null}
        </div>
      )}
      {busy ? <p role="status">{T.loading}</p> : null}
      {notice !== null ? <p role="alert">{notice}</p> : null}
      {queued ? <p role="status">{T.queued}</p> : null}
      {unknown ? <button type="button" disabled={busy} onClick={reconcile}>{T.retry}</button> : null}
      {!unknown && (!approvalAttempted || queued) ? <button type="button" disabled={busy} onClick={reset}>{T.reset}</button> : null}
    </section>
  )
}
