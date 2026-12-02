import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useLocation } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { fetchDocuments, documentsQueryKey } from '../documents/api'
import { OWNER_KIND } from '../documents/contract'
import { AI_DOCUMENT_DRAFT_STATE_KEY, decodeDocumentDraftHandoff } from '../ai/documentDraftContract'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { PURCHASING_CAPABILITY } from './capabilities'
import { confirmationCommand, fetchSupplierConfirmations, previewSupplierConfirmation, sendSupplierConfirmation,
  type ConfirmationCommand, type ConfirmationDocument, type ConfirmationDraft, type ConfirmationResult } from './supplierConfirmationApi'
import { SUPPLIER_CONFIRMATION_TEXT as T } from './supplierConfirmationText'

type Props = { readonly companyId: string; readonly orderId: string; readonly orderVersion: string; readonly namespace: string }
export function SupplierConfirmationPanel(props: Props) {
  const shell = useShellState(), [open, setOpen] = useState(false)
  if (!hasCapability(shell, PURCHASING_CAPABILITY.supplierConfirmationRecord)) return null
  return <section aria-label={T.heading}><h2>{T.heading}</h2><p>{T.note}</p>
    <Button type="button" aria-expanded={open} onClick={() => setOpen(!open)}>{T.open}</Button>
    {open ? <ConfirmationBody key={JSON.stringify([props.companyId, props.orderId, shell.activeContext?.userId, shell.sessionBinding, shell.sessionEpoch, shell.routeEntryGeneration])} {...props} /> : null}
  </section>
}
function ConfirmationBody({ companyId, orderId, orderVersion, namespace }: Props) {
  const shell = useShellState(), location = useLocation(), boundary = useAuthBoundary()
  const capable = hasCapability(shell, PURCHASING_CAPABILITY.supplierConfirmationRecord) && shell.activeContext?.scopeMode === 'single' && shell.activeContext.companyId === companyId
  const context = capable && shell.activeContext && shell.sessionBinding ? { companyId, actorId: shell.activeContext.userId, sessionEpoch: shell.sessionEpoch, sessionBinding: shell.sessionBinding } : null
  const incoming = decodeDocumentDraftHandoff(location.state?.[AI_DOCUMENT_DRAFT_STATE_KEY], context, 'purchasing.orders.list')
  const incomingSource = incoming?.draftKind === 'supplier-confirmation' && incoming.answerId && ['application/pdf', 'image/png', 'image/jpeg'].includes(incoming.source.mediaType) ? incoming : null
  const source: ConfirmationDraft | undefined = incomingSource?.answerId ? { answerId: incomingSource.answerId, draftJson: JSON.stringify(incomingSource) } : undefined
  const alive = useRef(false), generation = useRef(0), abort = useRef<AbortController | null>(null)
  const fence = JSON.stringify(boundary.capture()), live = useRef({ fence, capable, orderVersion })
  useLayoutEffect(() => { live.current = { fence, capable, orderVersion } }, [fence, capable, orderVersion])
  useEffect(() => { alive.current = true; return () => { alive.current = false; generation.current++; abort.current?.abort() } }, [])
  const [page, setPage] = useState(0), [selection, setSelection] = useState(''), [preview, setPreview] = useState<string | null>(null), [message, setMessage] = useState('')
  const history = useQuery({ queryKey: [namespace, 'supplier-confirmations', orderId, page, shell.routeEntryGeneration], enabled: capable, retry: false, staleTime: 0,
    queryFn: async ({ signal }) => { const captured = boundary.capture(), result = await fetchSupplierConfirmations(companyId, orderId, page, signal)
      if (result.type === 'http' && [401,403].includes(result.status)) boundary.report(result.status, captured)
      return result } })
  const documents = useQuery({ queryKey: documentsQueryKey(namespace, shell.routeEntryGeneration, OWNER_KIND.purchasingPurchaseOrder, orderId), enabled: capable, retry: false, staleTime: 0,
    queryFn: async ({ signal }) => { const captured = boundary.capture(), result = await fetchDocuments(OWNER_KIND.purchasingPurchaseOrder, orderId, companyId, signal)
      if (result.type === 'http' && [401,403].includes(result.status)) boundary.report(result.status, captured)
      return result } })
  const list = capable && !documents.isFetching && documents.data?.type === 'ok-single' ? documents.data.data : null
  const rows = capable && !history.isFetching && history.data?.type === 'ok-single' ? history.data.data : null
  const choices = list?.items.filter(x => x.scanState === 'Clean' && x.downloadable && ['application/pdf','image/png','image/jpeg'].includes(x.contentType)) ?? []
  const selected = choices.find(x => `${x.id}:${x.versionNo}:${x.sha256}` === selection)
  const selectedProof: ConfirmationDocument | null = selected ? { documentId: selected.id, versionNo: selected.versionNo, sha256: selected.sha256 } : null
  const boundSource = source && selected?.sha256 === incomingSource?.source.sha256 ? source : undefined
  const subject = selectedProof === null ? null : JSON.stringify({ orderVersion, document: selectedProof, draft: boundSource })
  const retrying = useRef({ source: false, record: false })
  const execute = async (command: ConfirmationCommand, key: string) => {
    const before = live.current, captured = boundary.capture(), wasUnknown = retrying.current[command.kind]
    if (!before.capable) return { type: 'unknown', reason: 'unexpected' } as const
    const result = await sendSupplierConfirmation(companyId, orderId, command, key)
    if (result.type === 'unknown' && 'authorityStatus' in result) boundary.report(result.authorityStatus, captured)
    // These owner refusals are not retained terminal receipts. On an UNKNOWN retry
    // they cannot establish that the earlier upload/confirmation did not commit.
    if (wasUnknown && result.type === 'refused' && !result.replayed && [409,422].includes(result.status)) return { type: 'unknown', reason: 'unexpected' } as const
    return !alive.current || !live.current.capable || live.current.fence !== before.fence ? { type: 'unknown', reason: 'unexpected' } as const : result
  }
  const attachment = useScopedCommandAttempt<ConfirmationCommand, ConfirmationResult>(`supplier-confirmation-source:${orderId}`, execute, confirmationCommand)
  const record = useScopedCommandAttempt<ConfirmationCommand, ConfirmationResult>(`supplier-confirmation-record:${orderId}`, execute, confirmationCommand)
  useLayoutEffect(() => { retrying.current = { source: attachment.status.kind === 'unknown', record: record.status.kind === 'unknown' } }, [attachment.status.kind, record.status.kind])
  const locked = attachment.hasPendingRetry || record.hasPendingRetry || attachment.status.kind === 'busy' || record.status.kind === 'busy'
  async function settle(action: () => ReturnType<typeof attachment.run>) {
    const before = live.current; const result = await action()
    if (!alive.current || !live.current.capable || live.current.fence !== before.fence) return
    if (result.type === 'applied') {
      if (result.data.kind === 'source') { const d = result.data.document; setSelection(`${d.id}:${d.versionNo}:${d.sha256}`); setMessage(T.attached); setPreview(null); void documents.refetch() }
      else { setMessage(T.saved); setPreview(null); void history.refetch() }
    }
  }
  async function check() {
    if (!capable || locked || !selectedProof || !subject) return
    const before = live.current, sequence = ++generation.current, captured = boundary.capture(); abort.current?.abort(); abort.current = new AbortController()
    setPreview(null); setMessage('')
    const result = await previewSupplierConfirmation(companyId, orderId, orderVersion, selectedProof, boundSource, abort.current.signal)
    if (!alive.current || sequence !== generation.current || !live.current.capable || live.current.fence !== before.fence || live.current.orderVersion !== before.orderVersion) return
    if (result.type === 'http' && [401,403].includes(result.status)) boundary.report(result.status, captured)
    if (result.type === 'ok-single') { setPreview(subject); setMessage(T.verified) } else setMessage(T.refused)
  }
  if (!capable) return null
  return <>
    {incoming ? <><p>{T.sourceNote}</p>{source && incomingSource ? <Button type="button" disabled={locked || list?.canUpload !== true || attachment.status.kind === 'applied'} onClick={() => void settle(() => attachment.run({ kind: 'source', draft: source, sizeBytes: incomingSource.source.byteLength, sha256: incomingSource.source.sha256 }))}>{T.source}</Button> : <p>{T.unsupported}</p>}</> : null}
    <Button type="button" disabled={locked} onClick={() => { setPreview(null); setSelection(''); void documents.refetch(); void history.refetch() }}>{T.refresh}</Button>
    {list === null ? <StateBlock subject={T.document} state={documents.isPending || documents.isFetching ? { kind: 'initial-loading' } : classifyOutcome(documents.data ?? { type: 'malformed' })} /> : <Field label={T.document}>{props => <select {...props} value={selection} disabled={locked} onChange={e => { generation.current++; setSelection(e.target.value); setPreview(null); setMessage('') }}><option value="">{T.choose}</option>{choices.map(d => <option key={d.id} value={`${d.id}:${d.versionNo}:${d.sha256}`}>{d.fileName} â€” {d.versionNo}</option>)}</select>}</Field>}
    <Button type="button" disabled={locked || selectedProof === null} onClick={() => void check()}>{T.preview}</Button>
    <Button type="button" disabled={locked || record.status.kind === 'applied' || subject === null || preview !== subject} onClick={() => {
      if (selectedProof && preview === subject) void settle(() => record.run({ kind: 'record', confirmationId: crypto.randomUUID(), expectedOrderVersion: orderVersion, document: selectedProof, ...(boundSource ? { draft: boundSource } : {}) }))
    }}>{T.record}</Button>
    {[attachment, record].map((attempt, index) => <div key={index}>{attempt.status.kind === 'busy' ? <p role="status">{T.saving}</p> : null}
      {attempt.status.kind === 'unknown' ? <><p role="alert">{T.pending}</p><Button type="button" onClick={() => void settle(attempt.retry)}>{T.retry}</Button></> : null}
      {attempt.status.kind === 'refused' ? <p role="alert">{T.refused}</p> : null}</div>)}
    {message ? <p role="status">{message}</p> : null}
    {rows === null ? <StateBlock subject={T.heading} state={history.isPending || history.isFetching ? { kind: 'initial-loading' } : classifyOutcome(history.data ?? { type: 'malformed' })} /> : <>
      {rows.items.length === 0 ? <p>{T.empty}</p> : <ul>{rows.items.map(item => { const currentDoc = list?.items.find(x => x.id === item.documentId)
        return <li key={item.id}>{T.version} {item.orderVersion} â€” {item.recordedBy} â€” {item.recordedAtUtc}<p>{list === null ? T.sourceUnknown : item.orderVersion === orderVersion && currentDoc?.versionNo === item.documentVersion && currentDoc.sha256 === item.documentSha256 ? T.current : T.old}</p></li> })}</ul>}
      <Button type="button" disabled={locked || page === 0} onClick={() => setPage(page - 1)}>{T.previous}</Button><Button type="button" disabled={locked || !rows.hasMore} onClick={() => setPage(page + 1)}>{T.next}</Button>
    </>}
  </>
}
