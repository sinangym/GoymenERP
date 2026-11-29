import { useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { transferDispatchUtc } from './transferDispatchApi'
import { baseQuantity, type BaseTransfer } from './transferBaseV2Contract'
import { baseReceiptReason, isBaseReceiptAction, type BaseReceiptAction } from './transferBaseV2ReceiptContract'
import { fetchBaseReceiptDocument, fetchBaseReceiptDocuments, sendBaseReceiptAction, type BaseReceiptResult } from './transferBaseV2ReceiptApi'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
import styles from './inventory.module.css'

interface Props { readonly transfer: BaseTransfer; readonly namespace: string; readonly onChanged: () => void }
export function BaseUnitTransferReceiptPanel({ transfer, namespace, onChanged }: Props) {
  const shell = useShellState(), boundary = useAuthBoundary(), alive = useRef(false)
  useLayoutEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  const [lineId, setLineId] = useState(''), [quantity, setQuantity] = useState(''), [at, setAt] = useState(''), [reason, setReason] = useState('')
  const [buckets, setBuckets] = useState<Readonly<Record<number,string>>>({}), [selectedId, setSelectedId] = useState<string | null>(null)
  const [cursors, setCursors] = useState<readonly (string | null)[]>([null]), [error, setError] = useState(false)
  const cursor = cursors[cursors.length - 1] ?? null
  const attempt = useScopedCommandAttempt<BaseReceiptAction, BaseReceiptResult>('inventory.transfer.receipt.v2',
    (payload, key) => sendBaseReceiptAction(transfer.companyId, payload, key), isBaseReceiptAction)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const pending = attempt.pendingPayload, sameTarget = pending === null || pending.transfer.transferId === transfer.transferId && pending.transfer.companyId === transfer.companyId
  const documents = useQuery({ queryKey: [namespace,'base-transfer-receipts',transfer.transferId,transfer.version,cursor], retry: false,
    queryFn: async ({ signal }) => { const capture = boundary.capture(), result = await fetchBaseReceiptDocuments(transfer, cursor, signal)
      if (result.type === 'http') boundary.report(result.status,capture); return result } })
  const page = documents.data?.type === 'ok-single' ? documents.data.data : null
  const selected = page?.items.find(document => document.documentId === selectedId) ?? null
  const detail = useQuery({ queryKey: [namespace,'base-transfer-receipt',transfer.transferId,transfer.version,selectedId], enabled: selected !== null, retry: false,
    queryFn: async ({ signal }) => { const capture = boundary.capture(), result = await fetchBaseReceiptDocument(transfer, selectedId!, signal)
      if (result.type === 'http') boundary.report(result.status,capture); return result } })
  const document = selected !== null && detail.data?.type === 'ok-single' && JSON.stringify(detail.data.data) === JSON.stringify(selected) ? detail.data.data : null
  const source = transfer.lines.find(line => line.lineId === lineId)
  const inTransit = transfer.status === 'InTransit' || transfer.status === 'PartiallyAccepted'
  const busy = frozen || documents.isFetching || detail.isFetching
  async function execute(payload?: BaseReceiptAction) {
    if (payload === undefined && (!sameTarget || pending === null)) return
    const result = payload === undefined ? await attempt.retry() : await attempt.run(payload)
    if (!alive.current || result.type !== 'applied') return
    setError(false); setSelectedId(null); setLineId(''); setQuantity(''); setBuckets({}); setReason(''); setAt(''); setCursors([null])
    void documents.refetch(); onChanged()
  }
  function create(event: FormEvent) {
    event.preventDefault()
    const date = at === '' ? null : new Date(at), utc = date !== null && Number.isFinite(date.getTime()) ? date.toISOString() : null
    if (busy || !inTransit || !shell.activeContext || source === undefined || !source.buckets?.length || !transferDispatchUtc(utc)
      || !baseQuantity(quantity) || quantity === '0') { setError(true); return }
    const chosen = source.buckets.filter(bucket => buckets[bucket.sequence] !== undefined && buckets[bucket.sequence] !== '' && buckets[bucket.sequence] !== '0')
      .map(bucket => ({ sequence: bucket.sequence, receivedQuantity: buckets[bucket.sequence]! }))
    const request: BaseReceiptAction = { transfer, actorId: shell.activeContext.userId, kind: 'create', payload: {
      documentId: crypto.randomUUID(), transferId: transfer.transferId, expectedTransferVersion: transfer.version, receivedAtUtc: utc,
      lines: [{ documentLineId: crypto.randomUUID(), transferLineId: source.lineId, receivedQuantity: quantity, buckets: chosen }],
    } }
    if (!isBaseReceiptAction(request)) { setError(true); return }; void execute(request)
  }
  function finalize(event: FormEvent) {
    event.preventDefault()
    if (busy || document === null || !shell.activeContext || !baseReceiptReason(reason.trim())) { setError(true); return }
    const payload: BaseReceiptAction = { transfer, actorId: shell.activeContext.userId, kind: 'finalize', document,
      payload: { expectedDocumentVersion: document.version, expectedTransferVersion: transfer.version, reason: reason.trim() } }
    if (!isBaseReceiptAction(payload)) { setError(true); return }; void execute(payload)
  }
  function accept(documentLineId: string) {
    if (busy || document === null || !shell.activeContext) return
    const line = document.lines.find(value => value.documentLineId === documentLineId)
    if (line === undefined) return
    const payload: BaseReceiptAction = { transfer, actorId: shell.activeContext.userId, kind: 'accept', document, lineId: line.transferLineId, payload: {
      expectedTransferVersion: transfer.version, acceptedAtUtc: document.receivedAtUtc,
      incomingDocument: { kind: 'inventory.transfer.incoming', id: document.documentId, lineId: line.documentLineId }, expectedIncomingDocumentVersion: document.version,
      receivedQuantity: line.receivedQuantity, ...(line.buckets === undefined ? {} : { buckets: line.buckets }),
    } }
    if (!isBaseReceiptAction(payload)) { setError(true); return }; void execute(payload)
  }
  return <section aria-label={T.receiptHeading} className={styles.lineCard}>
    <h3>{T.receiptHeading}</h3><p>{T.receiptNote}</p>
    {attempt.status.kind === 'busy' ? <p role="status">{T.pending}</p> : null}
    {attempt.hasPendingRetry && sameTarget && attempt.status.kind !== 'busy' ? <><p role="alert">{T.unknown}</p><Button type="button" onClick={() => void execute()}>{T.retry}</Button></> : null}
    {!sameTarget && frozen ? <p role="alert">{T.otherReceiptPending}</p> : null}
    {attempt.status.kind === 'refused' ? <StateBlock subject={T.receiptHeading} state={classifyOutcome({ type: 'http', status: attempt.status.status })} /> : null}
    {attempt.status.kind === 'applied' ? <p role="status">{T.actionSaved}</p> : null}{error ? <p role="alert">{T.receiptInvalid}</p> : null}
    <Button type="button" disabled={busy} onClick={() => { setSelectedId(null); setCursors([null]); void documents.refetch() }}>{T.refresh}</Button>
    {documents.isFetching ? <StateBlock subject={T.receiptHeading} state={{ kind: 'initial-loading' }} /> : page === null
      ? <StateBlock subject={T.receiptHeading} state={classifyOutcome(documents.data ?? { type: 'malformed' })} /> : <>
        <Field label={T.receiptDocument}>{control => <select {...control} value={selectedId ?? ''} disabled={busy} onChange={event => { setSelectedId(event.target.value || null); setReason('') }}>
          <option value="">{T.choose}</option>{page.items.map(value => <option key={value.documentId} value={value.documentId}>
            {value.documentId} · {value.status} · {value.version} · {value.receivedAtUtc}</option>)}
        </select>}</Field>
        {page.items.length === 0 ? <p>{T.noReceiptDocuments}</p> : null}
        <Button type="button" disabled={busy || cursors.length === 1} onClick={() => { setSelectedId(null); setCursors(value => value.slice(0,-1)) }}>{T.previousPage}</Button>
        <Button type="button" disabled={busy || !page.searchWindowFull || page.nextCursor === null || cursors.includes(page.nextCursor)} onClick={() => {
          if (page.nextCursor !== null && !cursors.includes(page.nextCursor)) { setSelectedId(null); setCursors(value => [...value,page.nextCursor]) }
        }}>{T.nextPage}</Button>
      </>}
    {selectedId !== null ? detail.isFetching ? <StateBlock subject={T.receiptDocument} state={{ kind: 'initial-loading' }} /> : document === null
      ? <StateBlock subject={T.receiptDocument} state={classifyOutcome(detail.data?.type === 'ok-single' ? { type: 'malformed' } : detail.data ?? { type: 'malformed' })} /> : <>
        <p>{T.sourceVersion}: {document.sourceTransferVersion} · {T.version}: {document.version} · {document.status}</p>
        <ul>{document.lines.map(line => { const sourceLine = transfer.lines.find(value => value.lineId === line.transferLineId)
          const used = sourceLine?.acceptances?.some(receipt => receipt.receiptDocumentId === document.documentId && receipt.receiptDocumentLineId === line.documentLineId)
          return <li key={line.documentLineId}>{line.labelId} · {line.receivedQuantity} · {document.receivedAtUtc}
            {line.buckets ? <ul>{line.buckets.map(bucket => <li key={bucket.sequence}>{T.bucketSequence} {bucket.sequence}: {bucket.receivedQuantity}</li>)}</ul> : null}
            {inTransit && document.status === 'Effective' && sourceLine?.acceptances !== undefined && !used ? <Button type="button" disabled={busy} onClick={() => accept(line.documentLineId)}>{T.acceptReceipt}</Button> : null}
            {used ? <p>{T.receiptAlreadyAccepted}</p> : null}
          </li> })}</ul>
        {inTransit && document.status === 'Draft' ? <form onSubmit={finalize}><fieldset disabled={busy}><legend>{T.finalizeReceipt}</legend>
          <Field label={T.receiptReason}>{control => <textarea {...control} maxLength={500} value={reason} onChange={event => setReason(event.target.value)} />}</Field>
          <Button type="submit">{T.finalizeReceipt}</Button></fieldset></form> : null}
      </> : null}
    {inTransit ? <form onSubmit={create}><fieldset disabled={busy || page === null}><legend>{T.createReceipt}</legend>
      <Field label={T.receiptLine}>{control => <select {...control} value={lineId} onChange={event => { setLineId(event.target.value); setBuckets({}); setQuantity('') }}>
        <option value="">{T.choose}</option>{transfer.lines.filter(line => line.remainingTransitQuantity !== null && line.remainingTransitQuantity !== '0' && line.buckets?.length).map(line =>
          <option key={line.lineId} value={line.lineId}>{line.labelId} · {line.remainingTransitQuantity}</option>)}
      </select>}</Field>
      <Field label={T.receivedQuantity}>{control => <input {...control} type="text" inputMode="decimal" value={quantity} onChange={event => setQuantity(event.target.value)} />}</Field>
      <Field label={T.receivedAt}>{control => <input {...control} type="datetime-local" step="1" value={at} onChange={event => setAt(event.target.value)} />}</Field>
      {source?.buckets?.map(bucket => <Field key={bucket.sequence} label={`${T.bucketSequence} ${bucket.sequence} · ${bucket.block} · ${T.remaining}: ${bucket.remainingTransitQuantity}`}>
        {control => <input {...control} type="text" inputMode="decimal" value={buckets[bucket.sequence] ?? ''} onChange={event => setBuckets(value => ({ ...value,[bucket.sequence]:event.target.value }))} />}</Field>)}
      <p>{T.explicitBuckets}</p><Button type="submit" disabled={!source}>{T.createReceipt}</Button>
    </fieldset></form> : null}
  </section>
}
