import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { receiptIdentity } from './goodsReceiptAttempt'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import { typedInvoiceQuantity, type IncomingInvoice, type IncomingInvoiceLine } from './incomingInvoiceContract'
import { commercialSubject, fetchCommercialCandidates, fetchCommercialPreview, recordCommercialReview, type CommercialPreview, type CommercialRequest } from './unorderedCommercialApi'
import { INCOMING_INVOICE_TEXT } from './incomingInvoiceText'
import { UNORDERED_COMMERCIAL_TEXT as T } from './unorderedCommercialText'

export function UnorderedCommercialReviewPanel({ company, namespace, entry, invoice, line, disabled, onPendingChange }: {
  readonly company: string; readonly namespace: string; readonly entry: number; readonly invoice: IncomingInvoice; readonly line: IncomingInvoiceLine
  readonly disabled: boolean; readonly onPendingChange: (pending: boolean) => void
}) {
  const shell = useShellState(); const boundary = useAuthBoundary(); const actor = shell.activeContext?.userId ?? ''
  const allowed = hasCapability(shell, C.unorderedCommercialReviewDecide) && shell.activeContext?.companyId === company
    && shell.activeContext.scopeMode === 'single' && invoice.status === 'Recorded'
  const [open, setOpen] = useState(false); const [page, setPage] = useState(0); const [selected, setSelected] = useState<CommercialPreview | null>(null)
  const [share, setShare] = useState(''); const [reason, setReason] = useState(''); const [invalid, setInvalid] = useState(false)
  const typedShare = share.trim() === '' ? { value: '' } : typedInvoiceQuantity(share)
  const validShare = 'value' in typedShare, canonicalShare = validShare ? typedShare.value : ''
  const binding = { company, actor, invoice, line, ...(canonicalShare === '' ? {} : { matchedQuantity: canonicalShare }) }
  const fenceKey = JSON.stringify([namespace, entry, actor, company, allowed, invoice.version])
  const candidates = useQuery({ queryKey: [fenceKey, 'unordered-commercial-candidates', invoice.id, line.id, page, canonicalShare], enabled: allowed && open && validShare,
    retry: false, queryFn: async ({ signal }) => { const captured = boundary.capture(); const result = await fetchCommercialCandidates(binding, page, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, captured)
      return result } })
  const preview = useQuery({ queryKey: [fenceKey, 'unordered-commercial-preview', invoice.id, line.id, selected?.receipt.acceptanceId, selected?.receipt.acceptanceLineId, canonicalShare],
    enabled: allowed && selected !== null, retry: false, queryFn: async ({ signal }) => {
      if (selected === null) return { type: 'malformed' } as const
      const captured = boundary.capture(); const result = await fetchCommercialPreview(binding, selected, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, captured)
      return result } })
  const attempt = useReceiptAdjustmentAttempt<{ preview: CommercialPreview; request: CommercialRequest }, CommercialRequest>(
    JSON.stringify([namespace, actor, company, 'unordered-commercial-review', invoice.id, invoice.version, line.id]), fenceKey,
    (payload, key) => recordCommercialReview(binding, payload.preview, payload.request, key), () => { setSelected(null); void candidates.refetch() })
  const pendingCallback = useRef(onPendingChange)
  useEffect(() => { pendingCallback.current = onPendingChange }, [onPendingChange])
  useEffect(() => { pendingCallback.current(attempt.locked) }, [attempt.locked])
  useEffect(() => () => pendingCallback.current(false), [])
  const facts = !preview.isFetching && preview.data?.type === 'ok-single' ? preview.data.data : null
  const own = facts !== null && [facts.invoice.preparedBy, facts.receipt.occurrencePreparedBy, facts.receipt.physicalPreparedBy].includes(actor)
  const decide = (decision: 1 | 2) => {
    if (!allowed || disabled || attempt.locked || own || facts === null) return
    const note = reason.trim(); if (note === '' || note.length > 900) { setInvalid(true); return }
    setInvalid(false); attempt.submit({ preview: facts, request: { reviewId: receiptIdentity(), expectedVersion: '0', ...commercialSubject(facts), decision, reason: note } })
  }
  if (!allowed) return null
  const data = !candidates.isFetching && candidates.data?.type === 'ok-single' ? candidates.data.data : null
  const result = attempt.outcome
  return <section aria-label={T.open}>
    <Button type="button" disabled={disabled || attempt.locked} onClick={() => setOpen(!open)}>{T.open}</Button>
    {!open ? null : <><h4>{T.title}</h4><p>{T.note}</p>
      <Field label={T.share}>{props => <input {...props} inputMode="decimal" value={share} disabled={disabled || attempt.locked}
        onChange={event => { setShare(event.target.value); setSelected(null); setPage(0); setReason('') }} />}</Field>
      {!validShare ? <p role="alert">{typedShare.error === 'ambiguous' ? INCOMING_INVOICE_TEXT.ambiguousNumber : T.invalidShare}</p> : null}
      {candidates.isFetching ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.subject} /> : data === null
        ? <StateBlock state={classifyOutcome(candidates.data ?? { type: 'malformed' })} subject={T.subject} onRetry={() => void candidates.refetch()} />
        : <>{data.items.length === 0 ? <p>{T.empty}</p> : data.items.map(item => <p key={`${item.receipt.acceptanceId}:${item.receipt.acceptanceLineId}`}>
          {T.quantity}: {item.receipt.acceptedQuantity} <Button type="button" disabled={disabled || attempt.locked} onClick={() => { setSelected(item); setReason(''); setInvalid(false) }}>{T.choose}</Button></p>)}
          {data.hasNext ? <p>{T.continuation}</p> : null}
          <Button type="button" disabled={disabled || attempt.locked || page === 0} onClick={() => { setSelected(null); setPage(page - 1) }}>{T.previous}</Button>
          <Button type="button" disabled={disabled || attempt.locked || !data.hasNext} onClick={() => { setSelected(null); setPage(page + 1) }}>{T.next}</Button>
        </>}
      {selected === null ? null : preview.isFetching ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.subject} /> : facts === null
        ? <StateBlock state={classifyOutcome(preview.data ?? { type: 'malformed' })} subject={T.subject} onRetry={() => void preview.refetch()} />
        : <><p>{facts.invoice.officialNumber}</p><dl><dt>{T.quantity}</dt><dd>{facts.receipt.acceptedQuantity}</dd>{facts.share === undefined ? null : <><dt>{T.selectedShare}</dt><dd>{facts.share.matchedQuantity}</dd></>}
          <dt>{T.net}</dt><dd>{facts.invoice.amounts.net}</dd><dt>{T.vat}</dt><dd>{facts.invoice.amounts.vat}</dd>
          <dt>{T.withholding}</dt><dd>{facts.invoice.amounts.withholding}</dd><dt>{T.payable}</dt><dd>{facts.invoice.amounts.payable}</dd></dl>
          <details><summary>{T.evidence}</summary><p>{facts.receipt.receiptId} / {facts.receipt.labelId}</p><p>{T.currency}: {facts.invoice.currencyId}</p></details>
          {own ? <p role="note">{T.maker}</p> : <><Field label={T.reason}>{props => <textarea {...props} maxLength={900} value={reason} disabled={disabled || attempt.locked} onChange={event => setReason(event.target.value)} />}</Field>
            {invalid ? <p role="alert">{T.invalid}</p> : null}
            <Button type="button" disabled={disabled || attempt.locked} onClick={() => decide(1)}>{T.accept}</Button>
            <Button type="button" disabled={disabled || attempt.locked} onClick={() => decide(2)}>{T.refuse}</Button></>}
        </>}
    </>}
    {result?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><Button type="button" disabled={attempt.sending || !allowed} onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {result?.type === 'failed' ? <p role="alert">{T.failed} ({result.status})</p> : null}
    {result?.type === 'applied' ? <p role="status">{T.done}</p> : null}
  </section>
}
