import { useEffect, useId, useState } from 'react'
import { declarationPath, fetchCancellationDeclaration, sendCancellationDeclaration,
  type CancellationDeclaration, type DeclarationCommand } from './officialCancellationDeclarationApi'
import { CANCELLATION_DECLARATION_PROBLEM_TEXT as PROBLEMS, CANCELLATION_DECLARATION_TEXT as T } from './officialCancellationDeclarationText'
import type { OfficialInvoiceKind } from './officialInvoiceCancellationApi'
import { usePoolAttempt, poolNotice } from './poolAttempt'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type ViewOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { isDateOnly } from './wirePrimitives'
import styles from './SalesPages.module.css'

/** FNS-D254: entered by one person, confirmed by another; only then can the ERP cancellation be recorded. */
export function OfficialCancellationDeclarationPanel({ kind, invoiceId, companyId }: {
  readonly kind: OfficialInvoiceKind; readonly invoiceId: string; readonly companyId: string
}) {
  const boundary = useAuthBoundary()
  const prefix = useId()
  const [read, setRead] = useState<ViewOutcome<CancellationDeclaration>>({ type: 'loading' })
  const [refresh, setRefresh] = useState(0)
  const [cancelledOn, setCancelledOn] = useState('')
  const [documentReference, setDocumentReference] = useState('')
  const [reason, setReason] = useState('')
  const [specific, setSpecific] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    const security = boundary.capture()
    void fetchCancellationDeclaration(kind, invoiceId, companyId, controller.signal).then(result => {
      if (controller.signal.aborted) return
      if (result.type === 'http') boundary.report(result.status, security)
      setRead(result)
    })
    return () => controller.abort()
  }, [kind, invoiceId, companyId, refresh, boundary])

  const attempt = usePoolAttempt<DeclarationCommand, CancellationDeclaration>(`sales.official-cancellation-declaration:${kind}:${invoiceId}`,
    async snapshot => {
      const security = boundary.capture()
      const answer = await sendCancellationDeclaration(snapshot.payload, { companyId: snapshot.companyId, idempotencyKey: snapshot.key })
      if (answer.type === 'http') {
        boundary.report(answer.status, security)
        setSpecific(PROBLEMS[answer.problem?.code ?? ''] ?? '')
      }
      return answer
    }, next => { if (next.phase === 'completed') setRead({ type: 'ok-single', data: next.result }) },
    { values: { cancelledOn, documentReference, reason } })
  const notice = poolNotice(attempt.state, { noun: T.subject, onRecord: true, blockedChange: attempt.blockedChange, completed: () => '' })

  function send(command: DeclarationCommand, path: string) {
    if (attempt.frozen) return
    if (attempt.state.phase === 'completed' || attempt.state.phase === 'failed') attempt.reset()
    setSpecific('')
    attempt.submit(path, command)
  }

  const declaration = read.type === 'ok-single' && read.data.status !== 'Withdrawn' ? read.data : null
  const none = (read.type === 'http' && read.status === 404) || (read.type === 'ok-single' && read.data.status === 'Withdrawn')
  const validDate = isDateOnly(cancelledOn) && cancelledOn !== '0001-01-01'

  return <section className={styles.section} data-testid="sales-cancellation-declaration">
    <h4>{T.heading}</h4><p>{T.description}</p><p>{T.temporary}</p>
    {declaration !== null ? <>
      <p role="status">{declaration.status === 'Confirmed' ? T.confirmed : T.entered}</p>
      <p>{T.cancelledOn}: {declaration.cancelledOn}</p>
      <p>{T.documentReference}: {declaration.documentReference}</p>
      <fieldset disabled={attempt.frozen}>
        {declaration.status !== 'Entered' ? null : declaration.viewerEntered ? <p>{T.ownEntry}</p>
          : <Button type="button" onClick={() => send({ action: 'confirm', declarationId: declaration.declarationId, expectedVersion: declaration.version }, `confirm:${declaration.declarationId}`)}>{T.confirm}</Button>}
        <label htmlFor={`${prefix}-withdraw`}>{T.reason}</label>
        <textarea id={`${prefix}-withdraw`} value={reason} maxLength={1000} onChange={event => setReason(event.target.value)} />
        <Button type="button" disabled={!reason.trim()} onClick={() => send({ action: 'withdraw', declarationId: declaration.declarationId, expectedVersion: declaration.version, reason: reason.trim() }, `withdraw:${declaration.declarationId}`)}>{T.withdraw}</Button>
      </fieldset>
    </> : none ? <fieldset disabled={attempt.frozen}>
      <label htmlFor={`${prefix}-date`}>{T.cancelledOn}</label>
      <input id={`${prefix}-date`} type="date" value={cancelledOn} onChange={event => setCancelledOn(event.target.value)} />
      <label htmlFor={`${prefix}-document`}>{T.documentReference}</label>
      <input id={`${prefix}-document`} value={documentReference} maxLength={256} onChange={event => setDocumentReference(event.target.value)} />
      <Button type="button" disabled={!validDate || !documentReference.trim()} onClick={() => send({ action: 'enter', kind, invoiceId, cancelledOn, documentReference: documentReference.trim() }, declarationPath(kind, invoiceId))}>{T.enter}</Button>
    </fieldset> : <StateBlock state={classifyOutcome(read)} subject={T.subject} onRetry={() => { setRead({ type: 'loading' }); setRefresh(x => x + 1) }} />}
    {specific === '' ? null : <p role="alert">{specific}</p>}
    {notice === null || notice.message === '' ? null : <p role={notice.role}>{notice.message}</p>}
    {notice?.offerRetry ? <><Button type="button" onClick={attempt.retry}>{T.retrySame}</Button><Button type="button" onClick={attempt.leave}>{T.leave}</Button></> : null}
  </section>
}
