import { useEffect, useRef, useState } from 'react'
import type { DocumentRow } from '../documents/contract'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyArchivedEmail, type ArchivedEmailClassification } from './recordEmailApi'
import { INCOMING_EMAIL_TEXT as T } from './incomingEmailText'

/** Uses only actual immutable versions returned by the mounted owner's native document list. */
export function IncomingArchivedEmailPanel({ companyId, ownerId, documents }: {
  readonly companyId: string
  readonly ownerId: string
  readonly documents: readonly DocumentRow[]
}) {
  const boundary = useAuthBoundary()
  const stamp = JSON.stringify(boundary.capture())
  const live = useRef(stamp)
  live.current = stamp
  const [pending, setPending] = useState(false)
  const [result, setResult] = useState<ArchivedEmailClassification | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  useEffect(() => {
    live.current = stamp
    return () => { live.current = '' }
  }, [stamp])
  const eligible = documents.filter(row => row.companyId.toLowerCase() === companyId.toLowerCase()
    && row.ownerKind === 'counterparty.party' && row.ownerId.toLowerCase() === ownerId.toLowerCase()
    && row.contentType === 'application/vnd.goymenerp.record-email+json' && row.downloadable
    && (row.scanState === 'Clean' || row.scanState === 'SystemGenerated'))
  async function classify(row: DocumentRow) {
    if (pending || !eligible.includes(row)) return
    const ticket = live.current
    const snapshot = boundary.capture()
    setPending(true); setResult(null); setNotice(null)
    const outcome = await classifyArchivedEmail(companyId, ownerId,
      { documentId: row.id, versionNo: row.versionNo, sha256: row.sha256 })
    if (live.current !== ticket || ticket === '') return
    setPending(false)
    if (outcome.type === 'ok') setResult(outcome.value)
    else {
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      setNotice(outcome.type === 'http' && outcome.status === 409 ? T.notIncoming : T.unavailable)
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
