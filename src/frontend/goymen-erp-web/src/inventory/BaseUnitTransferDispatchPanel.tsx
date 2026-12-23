import { useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { INVENTORY_TRANSFER_CANCEL_CAPABILITY } from './capabilities'
import type { BaseTransfer } from './transferBaseV2Contract'
import { baseOutgoingOwner, isBaseTransferAction, sendBaseTransferAction, type BaseTransferAction, type BaseTransferActionResult } from './transferBaseV2ActionApi'
import { fetchTransferOutgoingForOwner, needsSubcontractOrder, subcontractOrderPayload, transferDispatchUtc, TRANSFER_DISPATCH_CAPABILITIES as CAP } from './transferDispatchApi'
import { TRANSFER_DISPATCH_TEXT as D } from './transferDispatchText'
import { SubcontractOrderField } from './SubcontractOrderField'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
import styles from './inventory.module.css'

interface Props { readonly transfer: BaseTransfer; readonly namespace: string; readonly onChanged: () => void }
export function BaseUnitTransferDispatchPanel({ transfer, namespace, onChanged }: Props) {
  const shell = useShellState(), boundary = useAuthBoundary(), alive = useRef(false)
  useLayoutEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  const [at, setAt] = useState(''), [order, setOrder] = useState(''), [reason, setReason] = useState(''), [error, setError] = useState(false)
  const attempt = useScopedCommandAttempt<BaseTransferAction, BaseTransferActionResult>('inventory.transfer.action.v2',
    (request, key) => sendBaseTransferAction(transfer.companyId, request, key), isBaseTransferAction)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const pending = attempt.pendingPayload
  const sameTarget = pending === null || pending.transfer.transferId === transfer.transferId && pending.transfer.companyId === transfer.companyId
  const can = (kind: BaseTransferAction['kind']) => hasCapability(shell, kind === 'outgoing-create' ? CAP.create
    : kind === 'outgoing-finalize' ? CAP.finalize : kind === 'cancel-dispatch' ? INVENTORY_TRANSFER_CANCEL_CAPABILITY : CAP.dispatch)
  const canRead = hasCapability(shell, CAP.read)
  const query = useQuery({ queryKey: [namespace, 'base-transfer-outgoing', transfer.transferId, transfer.version], enabled: canRead, retry: false,
    queryFn: async ({ signal }) => {
      const capture = boundary.capture(), result = await fetchTransferOutgoingForOwner(baseOutgoingOwner(transfer), signal)
      if (result.type === 'http') boundary.report(result.status, capture)
      return result
    } })
  const view = canRead && query.data?.type === 'ok-single' ? query.data.data : null
  const absent = canRead && query.data?.type === 'http' && query.data.status === 404
  const document = view?.document ?? null
  const ready = !frozen && !query.isFetching, planned = transfer.status === 'Planned'
  async function execute(request?: BaseTransferAction) {
    if (request === undefined && (!sameTarget || pending === null || !can(pending.kind)) || request !== undefined && !can(request.kind)) return
    const result = request === undefined ? await attempt.retry() : await attempt.run(request)
    if (!alive.current || result.type !== 'applied') return
    setError(false); setReason(''); setAt(''); setOrder(''); void query.refetch(); onChanged()
  }
  function start(action: BaseTransferAction) { if (ready && isBaseTransferAction(action)) void execute(action); else setError(true) }
  function submit(event: FormEvent, kind: 'dispatch' | 'cancel-dispatch') {
    event.preventDefault()
    const date = at === '' ? null : new Date(at), utc = date !== null && Number.isFinite(date.getTime()) ? date.toISOString() : null
    if (!ready || !transferDispatchUtc(utc) || kind === 'dispatch' && needsSubcontractOrder(transfer) && order === '' || !shell.activeContext) { setError(true); return }
    const proof = { transfer, actorId: shell.activeContext.userId }
    if (kind === 'dispatch' && document !== null && view?.association === 1) start({ ...proof, kind, document, payload: {
      expectedTransferVersion: transfer.version, dispatchedAtUtc: utc, outgoingDocumentId: document.documentId, expectedOutgoingDocumentVersion: String(document.version),
      ...subcontractOrderPayload(transfer, order),
    } })
    else if (kind === 'cancel-dispatch') start({ ...proof, kind, payload: { expectedTransferVersion: transfer.version, cancelledAtUtc: utc, reason: reason.trim() } })
    else setError(true)
  }
  return <section aria-label={D.heading} className={styles.lineCard}>
    <h3>{D.heading}</h3><p>{D.intro}</p>
    {attempt.status.kind === 'busy' ? <p role="status">{T.pending}</p> : null}
    {attempt.hasPendingRetry && sameTarget && attempt.status.kind !== 'busy' ? <div><p role="alert">{T.unknown}</p>
      <Button type="button" disabled={pending === null || !can(pending.kind)} onClick={() => void execute()}>{T.retry}</Button></div> : null}
    {!sameTarget && frozen ? <p role="alert">{D.otherPending}</p> : null}
    {attempt.status.kind === 'refused' ? attempt.status.code !== null && Object.hasOwn(D.refusedByCode, attempt.status.code)
      ? <p role="alert">{D.refusedByCode[attempt.status.code]}</p> : <StateBlock subject={D.heading} state={classifyOutcome({ type: 'http', status: attempt.status.status })} /> : null}
    {attempt.status.kind === 'applied' ? <p role="status">{T.actionSaved}</p> : null}
    {error ? <p role="alert">{T.actionInvalid}</p> : null}
    {!canRead ? <p>{D.noRead}</p> : <>
      <Button type="button" disabled={frozen || query.isFetching} onClick={() => void query.refetch()}>{D.refresh}</Button>
      {query.isFetching ? <StateBlock subject={D.heading} state={{ kind: 'initial-loading' }} /> : absent ? <>
        <p>{D.noDocument}</p>{planned && can('outgoing-create') ? <><p>{D.createNote}</p>
          <Button type="button" disabled={!ready} onClick={() => shell.activeContext && start({ transfer, actorId: shell.activeContext.userId, kind: 'outgoing-create', payload: {
            documentId: crypto.randomUUID(), transferId: transfer.transferId, orderedTransferLineIds: transfer.lines.map(line => line.lineId), eDispatchNumber: null, eDispatchAssociation: 1,
          } })}>{D.create}</Button></> : null}
      </> : view === null || document === null ? <StateBlock subject={D.heading} state={classifyOutcome(query.data ?? { type: 'malformed' })} /> : <>
        <p>{D.document}: {document.documentId} · {D.version}: {document.version} · {D.status[document.status]}</p>
        {view.association !== 1 ? <p role="alert">{view.association === 0 ? D.legacy : D.linked}</p> : null}
        {planned && view.association === 1 && document.status === 'Draft' && can('outgoing-finalize') ? <><p>{D.finalizeNote}</p>
          <Button type="button" disabled={!ready} onClick={() => shell.activeContext && start({ transfer, actorId: shell.activeContext.userId, kind: 'outgoing-finalize', document,
            payload: { expectedVersion: document.version } })}>{D.finalize}</Button></> : null}
        {planned && view.association === 1 && document.status === 'Effective' && can('dispatch') ? <form onSubmit={event => submit(event, 'dispatch')}>
          <fieldset disabled={!ready}><legend>{D.dispatch}</legend><Field label={D.dispatchedAt}>{control => <input {...control} type="datetime-local" step="1" value={at} onChange={event => setAt(event.target.value)} />}</Field>
            {needsSubcontractOrder(transfer) ? <SubcontractOrderField shell={shell} companyId={transfer.companyId} partyId={transfer.destinationCustodianId}
              labels={transfer.lines.map(line => ({ labelId: line.labelId, kilograms: null }))} value={order} onChange={setOrder} /> : null}
            <Button type="submit">{D.dispatch}</Button></fieldset></form> : null}
      </>}
    </>}
    {transfer.status === 'InTransit' && can('cancel-dispatch') ? <form onSubmit={event => submit(event, 'cancel-dispatch')}>
      <fieldset disabled={frozen}><legend>{T.cancelDispatch}</legend><p>{T.cancelDispatchNote}</p>
        <Field label={T.cancelAt}>{control => <input {...control} type="datetime-local" step="1" value={at} onChange={event => setAt(event.target.value)} />}</Field>
        <Field label={D.cancelReason}>{control => <textarea {...control} maxLength={500} value={reason} onChange={event => setReason(event.target.value)} />}</Field>
        <Button type="submit" variant="danger">{T.cancelDispatch}</Button></fieldset></form> : null}
  </section>
}
