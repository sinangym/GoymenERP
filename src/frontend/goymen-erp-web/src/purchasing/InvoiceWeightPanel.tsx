/** ALS-D162: asks for the weight of a partly invoiced weighed receipt and shows its approval. The server decides and computes. */
import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { hasCapability } from '../shell/shellState'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import type { IncomingInvoice } from './incomingInvoiceContract'
import { fetchInvoiceWeights, submitInvoiceWeightCommand } from './incomingInvoiceApi'
import { INVOICE_WEIGHT_SOURCES, invoiceWeightShareKey, weightText, type InvoiceWeightCommand, type InvoiceReturnWeight, type InvoiceWeightCommandResponse, type InvoiceWeightShare, type InvoiceWeightSource } from './invoiceWeightContract'
import { INVOICE_WEIGHT_BASIS, INVOICE_WEIGHT_PROBLEM, INVOICE_WEIGHT_SOURCE, INVOICE_WEIGHT_STATE, INVOICE_WEIGHT_TEXT as T, invoiceWeightBlockedText, invoiceWeightStepText } from './invoiceWeightText'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'
import styles from './IncomingInvoicePages.module.css'

export function InvoiceWeightPanel({ company, namespace, entry, invoice }: { readonly company: string; readonly namespace: string
  readonly entry: number; readonly invoice: IncomingInvoice }) {
  const boundary = useAuthBoundary(), client = useQueryClient(), shell = useShellState()
  const read = useQuery({ queryKey: [namespace, 'incoming-invoices', entry, 'weights', invoice.id, invoice.version], retry: false,
    queryFn: async ({ signal }) => {
      const fence = boundary.capture(), answer = await fetchInvoiceWeights(company, invoice.id, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
      return answer
    } })
  const attempt = useReceiptAdjustmentAttempt<InvoiceWeightCommand, InvoiceWeightCommandResponse>(JSON.stringify([namespace, 'invoice-weight', invoice.id]), namespace,
    (command, key) => submitInvoiceWeightCommand(company, invoice.id, command, key),
    () => { void client.invalidateQueries({ queryKey: [namespace, 'incoming-invoices'] }) })
  const data = read.data, answer = attempt.outcome
  // An invoice of whole receipts has no question; a failed read is never shown as "no question".
  if (!read.isFetching && data?.type === 'ok-single' && data.data.shares.every((share) => share.basis === 'WholeReceipt') && !attempt.locked) return null
  return <section aria-labelledby="invoice-weight-heading" data-testid="invoice-weights">
    <h2 id="invoice-weight-heading">{T.heading}</h2>
    {answer?.type === 'applied' ? <p role="status">{T.saved}</p> : null}
    {answer?.type === 'failed' ? <p role="alert">{answer.code !== null && Object.hasOwn(INVOICE_WEIGHT_PROBLEM, answer.code) ? INVOICE_WEIGHT_PROBLEM[answer.code]
      : answer.status === 409 ? T.conflict : T.rejected}</p> : null}
    {attempt.locked ? <div role="status"><p>{attempt.sending ? T.sending : T.unknown}</p>
      <Button type="button" disabled={attempt.sending} onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {read.isFetching || data === undefined ? <StateBlock subject={T.subject} state={{ kind: 'initial-loading' }} />
      : data.type !== 'ok-single' ? <StateBlock subject={T.subject} state={classifyOutcome(data)} onRetry={() => void read.refetch()} />
        : <><p>{T.intro}</p>{data.data.shares.map((share) => <WeightShare key={`${invoiceWeightShareKey(share)}:${share.version}`} share={share}
          lineNo={invoice.lines.find((line) => line.id === share.invoiceLineId)?.lineNo} locked={attempt.locked} submit={attempt.submit}
          canAnswer={hasCapability(shell, C.invoiceMatch)} canApprove={hasCapability(shell, C.invoiceApproveVariance)} />)}</>}
  </section>
}

function WeightShare({ share, lineNo, locked, submit, canAnswer, canApprove }: { readonly share: InvoiceWeightShare; readonly lineNo: number | undefined
  readonly locked: boolean; readonly submit: (command: InvoiceWeightCommand) => void; readonly canAnswer: boolean; readonly canApprove: boolean }) {
  const [correcting, setCorrecting] = useState(false)
  const identity = { expectedVersion: share.version, invoiceLineId: share.invoiceLineId, goodsAcceptanceId: share.goodsAcceptanceId,
    goodsAcceptanceLineId: share.goodsAcceptanceLineId }
  const asked = share.state !== 'NotAsked', open = share.state === 'AnswerMissing' || share.state === 'WeightMissing'
  return <article className={styles.card}>
    <h3>{T.share(lineNo, share.quantity, share.acceptedQuantity)}</h3>
    <p>{share.receiptKg === null ? T.receiptUnknown : T.receiptKg(share.receiptKg)}</p>
    {asked ? <p>{INVOICE_WEIGHT_STATE[share.state]}</p> : null}<p>{INVOICE_WEIGHT_BASIS[share.basis]}</p>
    {share.shareKg === null ? null : <p>{T.shareKg(share.shareKg)}</p>}
    {asked && share.equalShareKg !== null && share.basis !== 'EqualWeight' ? <p>{T.equalKg(share.equalShareKg)}</p> : null}
    <Decision item={share} locked={locked} canApprove={canApprove} decide={(approve, reason) => submit({ action: 'decision', request: { ...identity, approve, reason } })} />
    {!asked || !canAnswer ? null : open || correcting
      ? <AnswerForm share={share} name={invoiceWeightShareKey(share)} locked={locked} onCancel={open ? null : () => setCorrecting(false)}
        onAnswer={(answer) => submit({ action: 'answer', request: { ...identity, ...answer } })} />
      : <Button type="button" disabled={locked} onClick={() => setCorrecting(true)}>{T.correct}</Button>}
    {share.returns.map((item) => <ReturnWeight key={`${item.adjustmentId}:${item.version}`} item={item} locked={locked} canAnswer={canAnswer} canApprove={canApprove}
      submit={(request) => submit('approve' in request ? { action: 'decision', request: { ...identity, ...request, expectedVersion: item.version, adjustmentId: item.adjustmentId } }
        : { action: 'answer', request: { ...identity, ...request, expectedVersion: item.version, adjustmentId: item.adjustmentId } })} />)}
  </article>
}

/** ALS-D159: the documented weight of goods that went back before the invoice. */
function ReturnWeight({ item, locked, submit, canAnswer, canApprove }: { readonly item: InvoiceReturnWeight; readonly locked: boolean
  readonly submit: (request: Answer | { readonly approve: boolean; readonly reason: string | null }) => void; readonly canAnswer: boolean; readonly canApprove: boolean }) {
  const [correcting, setCorrecting] = useState(false), open = item.state === 'AnswerMissing', heading = T.returnHeading(item.quantity.replace('.', ','))
  return <section aria-label={heading} data-testid="return-weight"><h4>{heading}</h4><p>{T.returnIntro}</p>
    {item.returnedKg === null ? null : <p>{T.returnedKg(item.returnedKg)}</p>}
    <Decision item={item} returned locked={locked} canApprove={canApprove} decide={(approve, reason) => submit({ approve, reason })} />
    {!canAnswer ? null : open || correcting ? <AnswerForm share={{ ...item, suggestDifferent: false, equalShareKg: null }} name={item.adjustmentId} returned locked={locked}
      onCancel={open ? null : () => setCorrecting(false)} onAnswer={submit} />
      : <Button type="button" disabled={locked} onClick={() => setCorrecting(true)}>{T.correct}</Button>}
  </section>
}

function Decision({ item, returned = false, locked, canApprove, decide }: { readonly item: InvoiceWeightShare | InvoiceReturnWeight; readonly returned?: boolean
  readonly locked: boolean; readonly canApprove: boolean; readonly decide: (approve: boolean, reason: string | null) => void }) {
  const [note, setNote] = useState(''), [error, setError] = useState<string | null>(null)
  const pending = item.state === 'ApprovalPending', latest = item.steps.findLast((step) => step.kind === 'Answer')
  function send(approve: boolean) {
    if (!approve && note.trim() === '') { setError(T.invalidReason); return }
    setError(null); decide(approve, note.trim() || null)
  }
  return <>
    {item.blockedCode === null ? null : <p role="note">{invoiceWeightBlockedText(item.blockedCode)}</p>}
    {pending && latest?.hasDifference ? <p role="note">{T.difference}</p> : null}
    {item.steps.length === 0 ? null : <section aria-label={T.history}><h4>{T.history}</h4><ol>{item.steps.map((step) => <li key={step.stepNo}>
      {invoiceWeightStepText(step, returned)}{step.reason === null ? '' : ` — ${step.reason}`} (<time dateTime={step.recordedAtUtc}>{T.time(step.recordedAtUtc)}</time>)</li>)}</ol></section>}
    {error === null ? null : <p role="alert">{error}</p>}
    {!pending ? null : !item.canDecide ? <p>{T.ownEntry}</p> : !canApprove ? <p>{T.noApproval}</p> : <fieldset disabled={locked} className={styles.actions}>
      <legend>{INVOICE_WEIGHT_STATE.ApprovalPending}</legend>
      <Field label={T.decisionNote}>{(props) => <textarea {...props} maxLength={2000} value={note} onChange={(event) => setNote(event.target.value)} />}</Field>
      <Button type="button" disabled={item.blockedCode !== null} onClick={() => send(true)}>{T.approve}</Button><Button type="button" onClick={() => send(false)}>{T.reject}</Button>
    </fieldset>}
  </>
}

type Answer = Omit<Extract<InvoiceWeightCommand, { action: 'answer' }>['request'], 'expectedVersion' | 'invoiceLineId' | 'goodsAcceptanceId' | 'goodsAcceptanceLineId' | 'adjustmentId'>
function AnswerForm({ share, name, returned = false, locked, onAnswer, onCancel }: { readonly share: Pick<InvoiceWeightShare, 'steps' | 'suggestDifferent' | 'equalShareKg'>
  readonly name: string; readonly returned?: boolean; readonly locked: boolean
  readonly onAnswer: (answer: Answer) => void; readonly onCancel: (() => void) | null }) {
  // Coils start as "different"; for other goods nothing is chosen for the person.
  const [same, setSame] = useState<boolean | null>(returned || share.steps.length > 0 || share.suggestDifferent ? false : null)
  const [figures, setFigures] = useState<Readonly<Record<InvoiceWeightSource, string>>>({ Document: '', Scale: '', Label: '' })
  const [source, setSource] = useState<InvoiceWeightSource | ''>(''), [reason, setReason] = useState(''), [error, setError] = useState<string | null>(null)
  const labels: Readonly<Record<InvoiceWeightSource, string>> = { Document: T.documentKg, Scale: T.scaleKg, Label: T.labelKg }
  function save() {
    if (same === null) { setError(T.invalidAnswer); return }
    const [documentKg, scaleKg, labelKg] = INVOICE_WEIGHT_SOURCES.map((item) => weightText(figures[item]))
    if (documentKg === undefined || scaleKg === undefined || labelKg === undefined) { setError(T.invalidWeight); return }
    const known = { Document: documentKg, Scale: scaleKg, Label: labelKg }, entered = Object.values(known).some((value) => value !== null)
    if (returned && !entered) { setError(T.invalidWeight); return }
    if (!same && entered && (source === '' || known[source] === null)) { setError(T.invalidSource); return }
    if ((share.steps.length > 0 || (same ? Object.values(known).some((value) => value !== null && value !== share.equalShareKg) : entered)) && reason.trim() === '') { setError(T.invalidReason); return }
    setError(null)
    onAnswer({ sameWeight: same, documentKg, scaleKg, labelKg, source: same || !entered || source === '' ? null : source, reason: reason.trim() || null })
  }
  return <fieldset disabled={locked}><legend>{returned ? T.returnFigures : T.question}</legend>
    {returned ? null : <><label><input type="radio" name={`weight-${name}`} checked={same === true} onChange={() => setSame(true)} />{T.same}</label>
      <label><input type="radio" name={`weight-${name}`} checked={same === false} onChange={() => setSame(false)} />{T.different}</label>
      {share.suggestDifferent ? <p>{T.coilHint}</p> : null}<p>{T.figuresHint}</p></>}
    {INVOICE_WEIGHT_SOURCES.map((item) => <Field key={item} label={labels[item]}>{(props) => <input {...props} inputMode="decimal" value={figures[item]}
      onChange={(event) => setFigures({ ...figures, [item]: event.target.value })} />}</Field>)}
    {same === false ? <Field label={T.source}>{(props) => <select {...props} value={source}
      onChange={(event) => setSource(INVOICE_WEIGHT_SOURCES.find((item) => item === event.target.value) ?? '')}>
      <option value="">{T.choose}</option>{INVOICE_WEIGHT_SOURCES.map((item) => <option key={item} value={item}>{INVOICE_WEIGHT_SOURCE[item]}</option>)}</select>}</Field> : null}
    <Field label={T.reason}>{(props) => <textarea {...props} maxLength={2000} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
    {returned ? null : <p>{T.approvalNeeded}</p>}{error === null ? null : <p role="alert">{error}</p>}
    <div className={styles.actions}><Button type="button" onClick={save}>{T.save}</Button>
      {onCancel === null ? null : <Button type="button" onClick={onCancel}>{T.cancel}</Button>}</div>
  </fieldset>
}
