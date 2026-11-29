import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { documentsQueryKey, fetchDocuments } from '../documents/api'
import { OWNER_KIND } from '../documents/contract'
import { Field } from '../ui/Field'
import { Button } from '../ui/Button'
import { SALES_CAPABILITY, SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY } from './capabilities'
import { applyOutcome, beginSend, decideSubmit, generateOrderAttemptKey, isOutcomeStillUnknown, liveSnapshot, orderAttemptBinding, type OrderAttemptState, type OrderAttemptSnapshot } from './orderAttempt'
import { fetchSignedApprovals, sendSignedApproval, signedApprovalsPath, type SignedApprovalCommand, type SignedApprovals } from './signedApproval'
import { SIGNED_APPROVAL_TEXT as T } from './signedApprovalText'
import styles from './SalesPages.module.css'

type Props = { readonly orderId: string; readonly companyId: string; readonly namespace: string; readonly entryGeneration: number; readonly onRecorded: () => void }
export function SalesOrderSignedApprovals(props: Props) {
  const shell = useShellState()
  const [open, setOpen] = useState(false)
  if (!hasCapability(shell, SALES_CAPABILITY.draftsDetail)) return null
  return <section aria-label={T.heading} className={styles.section}><h3>{T.heading}</h3>
    {!open ? <Button type="button" onClick={() => setOpen(true)}>{T.open}</Button> :
      <SignedApprovalsBody key={JSON.stringify([shell.sessionEpoch, shell.activeContext?.userId, props.companyId, props.orderId, props.entryGeneration])} {...props} />}
  </section>
}
function SignedApprovalsBody({ orderId, companyId, namespace, entryGeneration, onRecorded }: Props) {
  const shell = useShellState(), boundary = useAuthBoundary(), client = useQueryClient()
  const canRead = hasCapability(shell, SALES_CAPABILITY.draftsDetail) && shell.activeContext?.scopeMode === 'single' && shell.activeContext.companyId === companyId
  const canWrite = canRead && hasCapability(shell, SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY)
  const binding = orderAttemptBinding(shell, `signed-approvals:${orderId}`)
  const fence = JSON.stringify(boundary.capture())
  const current = useRef({ binding, fence, canWrite, canRead })
  useLayoutEffect(() => { current.current = { binding, fence, canWrite, canRead } }, [binding, fence, canWrite, canRead])
  const alive = useRef(false), sending = useRef(false), controller = useRef<AbortController | null>(null)
  useEffect(() => { alive.current = true; return () => { alive.current = false; controller.current?.abort() } }, [])
  const [selection, setSelection] = useState(''), [reason, setReason] = useState('')
  const [attempt, setAttempt] = useState<OrderAttemptState<SignedApprovalCommand, SignedApprovals>>({ phase: 'idle' })
  const historyKey = [namespace, entryGeneration, 'signed-approvals', orderId]
  const documentsKey = documentsQueryKey(namespace, entryGeneration, OWNER_KIND.salesOrder, orderId)
  const history = useQuery({ queryKey: historyKey, enabled: canRead, retry: false, staleTime: 0, gcTime: 0,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture(), answer = await fetchSignedApprovals(orderId, companyId, signal)
      if (answer.type === 'http' && [401, 403].includes(answer.status)) boundary.report(answer.status, captured)
      return answer
    } })
  const documents = useQuery({ queryKey: documentsKey, enabled: canWrite, retry: false, staleTime: 0,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture(), answer = await fetchDocuments(OWNER_KIND.salesOrder, orderId, companyId, signal)
      if (answer.type === 'http' && [401, 403].includes(answer.status)) boundary.report(answer.status, captured)
      return answer
    } })
  const data = canRead && !history.isFetching && history.data?.type === 'ok-single' ? history.data.data : null
  const list = canWrite && !documents.isFetching && documents.data?.type === 'ok-single' ? documents.data.data : null
  const choices = list?.items.filter(x => x.downloadable && x.scanState === 'Clean' && ['application/pdf', 'image/png', 'image/jpeg'].includes(x.contentType)) ?? []
  const selected = choices.find(x => `${x.id}:${x.versionNo}:${x.sha256}` === selection)
  const unknown = isOutcomeStillUnknown(attempt), locked = attempt.phase === 'submitting' || unknown
  async function send(snapshot: OrderAttemptSnapshot<SignedApprovalCommand>) {
    if (sending.current || !current.current.canWrite || current.current.binding !== snapshot.binding) return
    sending.current = true
    const capturedFence = current.current.fence, captured = boundary.capture(), previous = attempt
    const pending = beginSend<SignedApprovalCommand, SignedApprovals>(snapshot)
    setAttempt(pending)
    const abort = new AbortController(); controller.current = abort
    const answer = await sendSignedApproval(orderId, snapshot, abort.signal)
    sending.current = false
    if (!alive.current || current.current.binding !== snapshot.binding) return
    if (answer.type === 'http' && [401, 403].includes(answer.status)) boundary.report(answer.status, captured)
    if (current.current.fence !== capturedFence || !current.current.canWrite) {
      setAttempt(applyOutcome(pending, snapshot, current.current.binding, { type: 'malformed' }, previous))
      return
    }
    const result = applyOutcome(pending, snapshot, current.current.binding, answer, previous)
    setAttempt(result)
    if (result.phase === 'completed' || result.phase === 'failed' && !isOutcomeStillUnknown(result) && result.failure === 'conflict') {
      setSelection('')
      void client.invalidateQueries({ queryKey: historyKey }); void client.invalidateQueries({ queryKey: documentsKey }); onRecorded()
    }
  }
  function submit(payload: SignedApprovalCommand, path: string) {
    if (!canWrite || binding === null || sending.current) return
    const decision = decideSubmit(attempt, { path, payload, companyId, binding }, generateOrderAttemptKey)
    if (decision.type === 'send') void send(decision.snapshot)
  }
  const refresh = () => { setSelection(''); void history.refetch(); if (canWrite) void documents.refetch() }
  if (!canRead) return null
  return <>
    <Button type="button" disabled={locked || history.isFetching || documents.isFetching} onClick={refresh}>{T.refresh}</Button>
    {data === null ? <StateBlock subject={T.heading} state={history.data === undefined || history.isFetching ? { kind: 'initial-loading' } : classifyOutcome(history.data)} /> : <>
      <p role="status">{data.signedApprovalReceived ? T.current : T.missing} {data.customerAccepted ? T.customerAccepted : T.customerPending}</p>
      {data.active !== null && data.active.orderRevision !== data.orderRevision ? <p>{T.old}</p> : null}
      {data.items.length === 0 ? <p>{T.empty}</p> : <div className={styles.tableWrap}><table className={styles.table}><caption>{T.heading}</caption><thead><tr><th scope="col">{T.revision}</th><th scope="col">{T.document}</th><th scope="col">{T.actor}</th><th scope="col">{T.date}</th><th scope="col">{T.state}</th></tr></thead><tbody>
        {data.items.map(item => <tr key={item.id}><td>{item.orderRevision}</td><td>{list?.items.find(doc => doc.id === item.documentId && doc.versionNo === item.documentVersionNo && doc.sha256 === item.documentSha256)?.fileName ?? T.document} — {T.version} {item.documentVersionNo}</td>
          <td>{item.recordedBy}</td><td>{item.recordedAtUtc}</td><td>{item.state === 'Active' ? T.active : item.deactivationKind === 'Withdrawn' ? T.withdrawn : T.superseded}
            {item.deactivationReason ? <p>{item.deactivationReason}</p> : null}{item.deactivatedBy ? <p>{item.deactivatedBy} — {item.deactivatedAtUtc}</p> : null}</td></tr>)}</tbody></table></div>}
      {!canWrite ? <p>{T.readOnly}</p> : <>
        <p>{T.sourceHint}</p>
        {documents.data !== undefined && documents.data.type !== 'ok-single' ? <StateBlock subject={T.document} state={classifyOutcome(documents.data)} /> : null}
        <Field label={T.document}>{props => <select {...props} disabled={locked || list === null} value={selection} onChange={event => setSelection(event.target.value)}>
          <option value="">{T.choose}</option>{choices.map(item => <option key={item.id} value={`${item.id}:${item.versionNo}:${item.sha256}`}>{item.fileName} — {T.version} {item.versionNo}</option>)}</select>}</Field>
        {selection && !selected ? <p role="alert">{T.changed}</p> : null}
        <Button type="button" disabled={locked || attempt.phase === 'completed' || selected === undefined || history.isFetching} onClick={() => {
          if (selected) submit({ documentId: selected.id, expectedOrderVersion: data.orderVersion, expectedDocumentVersionNo: selected.versionNo, expectedDocumentSha256: selected.sha256 }, signedApprovalsPath(orderId))
        }}>{T.record}</Button>
        {data.active !== null ? <><Field label={T.reason}>{props => <textarea {...props} maxLength={4000} value={reason} disabled={locked} onChange={event => setReason(event.target.value)} />}</Field>
          <Button type="button" disabled={locked || attempt.phase === 'completed' || !reason.trim() || history.isFetching} onClick={() => {
            if (data.active) submit({ expectedVersion: data.active.version, reason: reason.trim() }, `${signedApprovalsPath(orderId)}/${data.active.id}/deactivation`)
          }}>{T.withdraw}</Button></> : null}
      </>}
    </>}
    {attempt.phase === 'submitting' ? <p role="status">{T.sending}</p> : null}
    {unknown ? <><p role="alert">{T.unknown}</p><Button type="button" disabled={!canWrite || attempt.phase === 'submitting'} onClick={() => { const snapshot = liveSnapshot(attempt); if (snapshot) void send(snapshot) }}>{T.retry}</Button></> : null}
    {attempt.phase === 'failed' && !unknown ? <>{attempt.failure === 'validation' || attempt.failure === 'unexpected' ? <p role="alert">{T.refused}</p> : <StateBlock subject={T.heading} state={attempt.failure === 'conflict' ? { kind: 'conflict' } : { kind: attempt.failure === 'forbidden' ? 'forbidden' : attempt.failure === 'unauthenticated' ? 'unauthenticated' : attempt.failure === 'not-found' ? 'not-found' : 'service-unavailable' }} />}{attempt.failure === 'conflict' ? <p>{T.changed}</p> : null}</> : null}
    {attempt.phase === 'completed' ? <p role="status">{T.saved}</p> : null}
    {(attempt.phase === 'completed' || attempt.phase === 'failed' && !unknown) ? <Button type="button" onClick={() => { setAttempt({ phase: 'idle' }); setReason(''); refresh() }}>{T.reset}</Button> : null}
  </>
}
