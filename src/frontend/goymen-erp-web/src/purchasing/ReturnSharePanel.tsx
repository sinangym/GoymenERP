/** ALS-D170: both parts of a supplier return whose records do not say which goods went back. The server sets the limits and decides who may approve. */
import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { parseDecimalInput } from '../sales/wirePrimitives'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { fetchReturnShares, submitReturnShare } from './returnShareApi'
import type { ReturnShareClaim, ReturnShareCommand, ReturnShareResponse, ReturnShareReturn } from './returnShareContract'
import { RETURN_SHARE_CLAIM_STATE, RETURN_SHARE_PROBLEM, RETURN_SHARE_STATE, RETURN_SHARE_TEXT as T } from './returnShareText'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'

const REASON_LENGTH = 1000, DISPATCH_LENGTH = 64
type Submit = (command: ReturnShareCommand) => void

export function ReturnSharePanel({ company, fenceKey, orderId, orderVersion, onSettled }: { readonly company: string; readonly fenceKey: string
  readonly orderId: string; readonly orderVersion: string; readonly onSettled: () => void }) {
  const boundary = useAuthBoundary(), client = useQueryClient(), root = [fenceKey, 'return-share', orderId]
  const read = useQuery({ queryKey: [...root, orderVersion], retry: false, queryFn: async ({ signal }) => {
    const fence = boundary.capture(), answer = await fetchReturnShares(company, orderId, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
    return answer
  } })
  const attempt = useReceiptAdjustmentAttempt<ReturnShareCommand, ReturnShareResponse>(JSON.stringify([fenceKey, 'return-share', orderId]), fenceKey,
    (command, key) => submitReturnShare(company, orderId, command, key),
    // The parts leave the order's version as it is, so this read is refreshed by itself too.
    () => { void client.invalidateQueries({ queryKey: root }); onSettled() })
  const data = read.data, answer = attempt.outcome
  if (!read.isFetching && data?.type === 'ok-single' && !attempt.locked && answer === null && data.data.returns.length === 0) return null
  const settled = answer?.type === 'applied' ? answer.response.order.returns.flatMap((item) => item.claims).find((item) => item.claimId === answer.response.claimId)?.state : undefined
  return <section aria-labelledby="return-share-heading" data-testid="return-share">
    <h2 id="return-share-heading">{T.heading}</h2>
    {settled === undefined ? null : <p role="status">{settled === 'Requested' ? T.requested : settled === 'Approved' ? T.approved : T.refused}</p>}
    {answer?.type === 'failed' ? <p role="alert">{answer.code !== null && Object.hasOwn(RETURN_SHARE_PROBLEM, answer.code) ? RETURN_SHARE_PROBLEM[answer.code]
      : answer.status === 409 ? T.conflict : T.rejected}</p> : null}
    {attempt.locked ? <div role="status"><p>{attempt.sending ? T.sending : T.unknown}</p>
      <Button type="button" disabled={attempt.sending} onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {read.isFetching || data === undefined ? <StateBlock subject={T.subject} state={{ kind: 'initial-loading' }} />
      : data.type !== 'ok-single' ? <StateBlock subject={T.subject} state={classifyOutcome(data)} onRetry={() => void read.refetch()} />
        : <><p>{T.intro}</p>{data.data.returns.map((item) => <Returned key={`${item.supplierReturnId}:${data.data.orderVersion}:${item.claims.length}`} item={item}
          version={data.data.orderVersion} canRequest={data.data.canRequest} locked={attempt.locked} submit={attempt.submit} />)}</>}
  </section>
}

function Returned({ item, version, canRequest, locked, submit }: { readonly item: ReturnShareReturn; readonly version: string; readonly canRequest: boolean
  readonly locked: boolean; readonly submit: Submit }) {
  const open = item.state === 'Unknown' || item.state === 'Waiting'
  return <article aria-label={T.title(item)}><h3>{T.title(item)} (<time dateTime={item.returnedAtUtc}>{T.time(item.returnedAtUtc)}</time>) — {RETURN_SHARE_STATE[item.state]}</h3>
    {open ? <p role="note">{T.waits}</p> : null}
    {item.claims.map((claim) => claim.state === 'Requested' ? <Pending key={claim.claimId} claim={claim} item={item} locked={locked} submit={submit} />
      : <section key={claim.claimId}><p>{RETURN_SHARE_CLAIM_STATE[claim.state]}{claim.decidedAtUtc === null ? null
        : <> (<time dateTime={claim.decidedAtUtc}>{T.time(claim.decidedAtUtc)}</time>)</>}</p><Parts claim={claim} item={item} />
        {claim.decisionReason === null ? null : <p>{claim.decisionReason}</p>}</section>)}
    {item.state === 'Unknown' && canRequest ? <RequestForm item={item} version={version} locked={locked} submit={submit} /> : null}
  </article>
}

function RequestForm({ item, version, locked, submit }: { readonly item: ReturnShareReturn; readonly version: string; readonly locked: boolean; readonly submit: Submit }) {
  const [invoiced, setInvoiced] = useState(''), [uninvoiced, setUninvoiced] = useState(''), [dispatchNo, setDispatchNo] = useState('')
  const [picked, setPicked] = useState<readonly string[]>([]), [reason, setReason] = useState(''), [error, setError] = useState<string | null>(null)
  function send() {
    const billed = parseDecimalInput(invoiced), rest = parseDecimalInput(uninvoiced)
    if (!billed.ok || !rest.ok) { setError(T.invalidQuantity); return }
    if (dispatchNo.trim() === '') { setError(T.invalidDispatch); return }
    if (/[1-9]/u.test(billed.value) !== picked.length > 0) { setError(T.invalidInvoice); return }
    if (reason.trim() === '') { setError(T.invalidReason); return }
    setError(null)
    submit({ action: 'request', request: { expectedVersion: version, supplierReturnId: item.supplierReturnId, goodsAcceptanceId: item.goodsAcceptanceId,
      invoicedQuantity: billed.value, uninvoicedQuantity: rest.value, dispatchNo: dispatchNo.trim(), invoiceIds: picked, reason: reason.trim() } })
  }
  return <fieldset disabled={locked}><legend>{T.heading}</legend><p>{T.limits(item)}</p>
    <Field label={T.invoiced}>{(props) => <input {...props} inputMode="decimal" value={invoiced} onChange={(event) => setInvoiced(event.target.value)} />}</Field>
    <Field label={T.uninvoiced}>{(props) => <input {...props} inputMode="decimal" value={uninvoiced} onChange={(event) => setUninvoiced(event.target.value)} />}</Field>
    <div role="group" aria-label={T.invoices}><p>{T.invoices}</p>{item.invoices.length === 0 ? <p>{T.noInvoice}</p> : item.invoices.map((invoice) => <label key={invoice.invoiceId}>
      <input type="checkbox" checked={picked.includes(invoice.invoiceId)} onChange={(event) => setPicked(event.target.checked ? [...picked, invoice.invoiceId]
        : picked.filter((id) => id !== invoice.invoiceId))} />{T.invoice(invoice)}</label>)}</div>
    <Field label={T.dispatchNo}>{(props) => <input {...props} maxLength={DISPATCH_LENGTH} value={dispatchNo} onChange={(event) => setDispatchNo(event.target.value)} />}</Field>
    <Field label={T.reason}>{(props) => <textarea {...props} maxLength={REASON_LENGTH} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
    {error === null ? null : <p role="alert">{error}</p>}
    <Button type="button" onClick={send}>{T.request}</Button>
  </fieldset>
}

function Pending({ claim, item, locked, submit }: { readonly claim: ReturnShareClaim; readonly item: ReturnShareReturn; readonly locked: boolean; readonly submit: Submit }) {
  const [note, setNote] = useState(''), [error, setError] = useState<string | null>(null)
  function decide(approved: boolean) {
    if (!approved && note.trim() === '') { setError(T.invalidReason); return }
    setError(null); submit({ action: 'decision', claimId: claim.claimId, request: { approved, reason: note.trim() || null } })
  }
  return <section aria-label={RETURN_SHARE_CLAIM_STATE.Requested}><Parts claim={claim} item={item} />
    {claim.changed ? <p role="note">{T.changed}</p> : claim.canApprove ? null : <p role="note">{T.otherPerson}</p>}
    {error === null ? null : <p role="alert">{error}</p>}
    {!claim.canApprove && !claim.canRefuse ? null : <fieldset disabled={locked}><legend>{RETURN_SHARE_CLAIM_STATE.Requested}</legend>
      <Field label={T.note}>{(props) => <textarea {...props} maxLength={REASON_LENGTH} value={note} onChange={(event) => setNote(event.target.value)} />}</Field>
      {claim.canApprove ? <Button type="button" onClick={() => decide(true)}>{T.approve}</Button> : null}
      {claim.canRefuse ? <Button type="button" onClick={() => decide(false)}>{T.refuse}</Button> : null}</fieldset>}
  </section>
}

/** What the approver compares with the documents: both parts, the dispatch note, the invoices and why. */
function Parts({ claim, item }: { readonly claim: ReturnShareClaim; readonly item: ReturnShareReturn }) {
  const named = item.invoices.filter((invoice) => claim.invoiceIds.includes(invoice.invoiceId))
  return <><p>{T.parts(claim)}</p>{named.length === 0 ? null : <ul aria-label={T.invoices}>{named.map((invoice) => <li key={invoice.invoiceId}>{T.invoice(invoice)}</li>)}</ul>}
    <p>{T.reason}: {claim.reason} (<time dateTime={claim.requestedAtUtc}>{T.time(claim.requestedAtUtc)}</time>)</p></>
}
