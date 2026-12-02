import { useEffect, useRef, useState } from 'react'
import type { DocumentRow } from '../documents/contract'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyArchivedEmail, type ArchivedEmailClassification, type EmailOwnerKind } from './recordEmailApi'
import { INCOMING_EMAIL_TEXT as T } from './incomingEmailText'

/** Uses only actual immutable versions returned by the mounted owner's native document list. */
export function IncomingArchivedEmailPanel({ companyId, ownerId, documents, ownerKind = 'counterparty.party' }: {
  readonly companyId: string
  readonly ownerId: string
  readonly documents: readonly DocumentRow[]
  readonly ownerKind?: EmailOwnerKind
}) {
  const boundary = useAuthBoundary()
  const eligible = documents.filter(row => row.companyId.toLowerCase() === companyId.toLowerCase()
    && row.ownerKind === ownerKind && row.ownerId.toLowerCase() === ownerId.toLowerCase()
    && row.contentType === 'application/vnd.goymenerp.record-email+json' && row.downloadable
    && (row.scanState === 'Clean' || row.scanState === 'SystemGenerated'))
  const stamp = JSON.stringify({ auth: boundary.capture(), companyId: companyId.toLowerCase(), ownerKind, ownerId: ownerId.toLowerCase(),
    sources: eligible.map(row => ({ documentId: row.id.toLowerCase(), versionNo: row.versionNo, sha256: row.sha256 }))
      .sort((a, b) => a.documentId.localeCompare(b.documentId) || a.versionNo - b.versionNo || a.sha256.localeCompare(b.sha256)) })
  const live = useRef(stamp)
  live.current = stamp
  const inFlight = useRef<string | null>(null)
  const [view, setView] = useState<{ readonly stamp: string; readonly pending: boolean;
    readonly result: ArchivedEmailClassification | null; readonly notice: string | null } | null>(null)
  const currentView = view?.stamp === stamp ? view : null
  const pending = currentView?.pending === true && inFlight.current === stamp
  const result = currentView?.result ?? null
  const notice = currentView?.notice ?? null
  useEffect(() => {
    live.current = stamp
    return () => { live.current = '' }
  }, [stamp])
  async function classify(row: DocumentRow) {
    if (pending || inFlight.current === stamp || !eligible.includes(row)) return
    const ticket = live.current
    const snapshot = boundary.capture()
    inFlight.current = ticket
    setView({ stamp: ticket, pending: true, result: null, notice: null })
    const source = { documentId: row.id, versionNo: row.versionNo, sha256: row.sha256 }
    const outcome = await (ownerKind === 'counterparty.party'
      ? classifyArchivedEmail(companyId, ownerId, source)
      : classifyArchivedEmail(companyId, ownerId, source, ownerKind))
    if (inFlight.current === ticket) inFlight.current = null
    if (live.current !== ticket || ticket === '') return
    if (outcome.type === 'ok') setView({ stamp: ticket, pending: false, result: outcome.value, notice: null })
    else {
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      setView({ stamp: ticket, pending: false, result: null,
        notice: outcome.type === 'http' && outcome.status === 409 ? T.notIncoming : T.unavailable })
    }
  }
  if (eligible.length === 0) return null
  return (
    <section aria-label={T.heading}>
      <h4>{T.heading}</h4>
      <p>{T.note}</p>
      <ul>{eligible.map(row => <li key={`${row.id}:${row.versionNo}`}>
        {row.fileName} ({row.versionNo}){' '}
        <button type="button" disabled={pending} onClick={() => void classify(row)}>{T.classify}</button>
      </li>)}</ul>
      {pending ? <p role="status">{T.pending}</p> : null}
      {notice !== null ? <p role="alert">{notice}</p> : null}
      {result !== null ? <p role="status">{T.classifications[result.classification]}</p> : null}
    </section>
  )
}
