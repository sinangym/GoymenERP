/** ALS-D9, ALS-D18, kural: the missing or another price, certificate request or rate of an approved order. The server decides who may approve and computes every amount. */
import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { parseDecimalInput } from '../sales/wirePrimitives'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { CertificateRequestSelect } from '../ui/CertificateRequest'
import { CERTIFICATE_REQUEST_TEXT, type CertificateRequest } from '../ui/certificateRequest'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { fetchPurchasingCurrencyCandidates } from './api'
import type { PurchaseOrderAcceptanceHistory } from './contract'
import { fetchOrderRevisions, submitOrderRevision } from './orderRevisionApi'
import type { OrderRevisionCommand, OrderRevisionItem, OrderRevisionResponse, OrderRevisions, RevisableLine, RevisionPrice, RevisionPriceInput } from './orderRevisionContract'
import { ORDER_REVISION_LINE_STATE, ORDER_REVISION_PROBLEM, ORDER_REVISION_STATE, ORDER_REVISION_TEXT as T, orderRevisionPrice, orderRevisionTotal } from './orderRevisionText'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'

const REASON_LENGTH = 1000
type Submit = (command: OrderRevisionCommand) => void
type Kind = 'none' | 'percent' | 'amount'
interface Draft { readonly unitPrice: string; readonly discountKind: Kind; readonly discount: string; readonly deferralKind: Kind; readonly deferral: string }
const EMPTY: Draft = { unitPrice: '', discountKind: 'none', discount: '', deferralKind: 'none', deferral: '' }

export function OrderRevisionPanel({ company, fenceKey, orderId, orderVersion, receipts = [], onSettled }: { readonly company: string; readonly fenceKey: string
  readonly orderId: string; readonly orderVersion: string; readonly receipts?: readonly PurchaseOrderAcceptanceHistory[]; readonly onSettled: () => void }) {
  const boundary = useAuthBoundary(), client = useQueryClient(), root = [fenceKey, 'order-revision', orderId]
  const read = useQuery({ queryKey: [...root, orderVersion], retry: false, queryFn: async ({ signal }) => {
    const fence = boundary.capture(), answer = await fetchOrderRevisions(company, orderId, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
    return answer
  } })
  const attempt = useReceiptAdjustmentAttempt<OrderRevisionCommand, OrderRevisionResponse>(JSON.stringify([fenceKey, 'order-revision', orderId]), fenceKey,
    (command, key) => submitOrderRevision(company, orderId, command, key),
    // A proposal or a refusal leaves the order's version as it is, so this read is refreshed by itself too.
    () => { void client.invalidateQueries({ queryKey: root }); onSettled() })
  const data = read.data, answer = attempt.outcome
  if (!read.isFetching && data?.type === 'ok-single' && !attempt.locked && answer === null && data.data.lines.length === 0 && data.data.revisions.length === 0) return null
  const settled = answer?.type === 'applied' ? answer.response.order.revisions.find((item) => item.revisionId === answer.response.revisionId)?.state : undefined
  return <section aria-labelledby="order-revision-heading" data-testid="order-revision">
    <h2 id="order-revision-heading">{T.heading}</h2>
    {settled === undefined ? null : <p role="status">{settled === 'Requested' ? T.requested : settled === 'Approved' ? T.approved : T.refused}</p>}
    {answer?.type === 'failed' ? <p role="alert">{answer.code !== null && Object.hasOwn(ORDER_REVISION_PROBLEM, answer.code) ? ORDER_REVISION_PROBLEM[answer.code]
      : answer.status === 409 ? T.conflict : T.rejected}</p> : null}
    {attempt.locked ? <div role="status"><p>{attempt.sending ? T.sending : T.unknown}</p>
      <Button type="button" disabled={attempt.sending} onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {read.isFetching || data === undefined ? <StateBlock subject={T.subject} state={{ kind: 'initial-loading' }} />
      : data.type !== 'ok-single' ? <StateBlock subject={T.subject} state={classifyOutcome(data)} onRetry={() => void read.refetch()} />
        : <Body key={`${data.data.orderVersion}:${data.data.revisions.length}`} company={company} view={data.data} receipts={receipts} locked={attempt.locked} submit={attempt.submit} />}
  </section>
}

function Body({ company, view, receipts, locked, submit }: { readonly company: string; readonly view: OrderRevisions
  readonly receipts: readonly PurchaseOrderAcceptanceHistory[]; readonly locked: boolean; readonly submit: Submit }) {
  const pending = view.revisions.find((item) => item.state === 'Requested'), earlier = view.revisions.filter((item) => item.state !== 'Requested')
  const currency = view.currency?.currencyCode ?? null, certified = receipts.filter((item) => item.certificateRequest !== undefined)
  return <><p>{T.inForce(view.revisionNo)}</p>{pending?.revisionNo == null ? null : <p><strong>{T.waiting(pending.revisionNo)}</strong></p>}
    <p>{T.intro}</p>{view.priceDisclosure === 'Withheld' ? <p role="note">{T.withheld}</p> : null}
    {view.lines.length === 0 ? null : <ul aria-label={T.lines}>{view.lines.map((line) => <li key={line.lineId}>
      {T.lineFacts(line)} — {orderRevisionPrice(line.price, line.pricePending, currency)}{line.state === 'Open' ? null : <> ({ORDER_REVISION_LINE_STATE[line.state]})</>}</li>)}</ul>}
    {view.exchangeRate === null ? null : <p>{T.rateInForce(view.exchangeRate)}{view.rateState === 'Invoiced' ? ` ${T.rateInvoiced}` : view.rateState === 'NeedsLineApproval' ? ` ${T.rateNeedsLineApproval}` : ''}</p>}
    {certified.length === 0 ? null : <section aria-label={T.receipts}><h3>{T.receipts}</h3><ul>{certified.map((item) => <li key={item.acceptanceId}>
      <time dateTime={item.recordedAtUtc}>{T.time(item.recordedAtUtc)}</time> — {item.quantity.replace('.', ',')} — {CERTIFICATE_REQUEST_TEXT[item.certificateRequest!]}</li>)}</ul></section>}
    {pending === undefined ? null : <Pending item={pending} visible={view.priceDisclosure === 'Visible'} locked={locked} submit={submit} />}
    {view.canRequest ? <RequestForm company={company} view={view} locked={locked} submit={submit} /> : null}
    {earlier.length === 0 ? null : <section aria-label={T.history}><h3>{T.history}</h3>{earlier.map((item) => <article key={item.revisionId}>
      <p>{item.revisionNo === null ? '' : `Rev ${item.revisionNo} — `}{ORDER_REVISION_STATE[item.state]}
        {item.decidedAtUtc === null ? null : <> (<time dateTime={item.decidedAtUtc}>{T.time(item.decidedAtUtc)}</time>)</>}</p>
      <Changes item={item} />{item.decisionReason === null ? null : <p>{item.decisionReason}</p>}</article>)}</section>}
  </>
}

function RequestForm({ company, view, locked, submit }: { readonly company: string; readonly view: OrderRevisions; readonly locked: boolean; readonly submit: Submit }) {
  const open = view.lines.filter((line) => line.state === 'Open')
  // The only line without a price is what the person came for; nothing else is picked for them.
  const [drafts, setDrafts] = useState<Readonly<Record<string, Draft>>>(open.length === 1 && open[0].pricePending ? { [open[0].lineId]: EMPTY } : {})
  const [certificates, setCertificates] = useState<Readonly<Record<string, CertificateRequest>>>({}), [rate, setRate] = useState(''), [rateDate, setRateDate] = useState('')
  const certifiable = view.lines.filter((line) => line.certificateRequest !== null), rateShown = view.rateState === 'Open' || view.currency === null && open.length > 0
  const [currency, setCurrency] = useState(''), [reason, setReason] = useState(''), [error, setError] = useState<string | null>(null)
  function toggle(line: RevisableLine, on: boolean) {
    setDrafts(on ? { ...drafts, [line.lineId]: EMPTY } : Object.fromEntries(Object.entries(drafts).filter(([id]) => id !== line.lineId)))
  }
  function send() {
    const picked = open.filter((line) => Object.hasOwn(drafts, line.lineId))
    const asked = certifiable.flatMap((line) => { const chosen = certificates[line.lineId]
      return chosen === undefined || chosen === line.certificateRequest ? [] : [{ lineId: line.lineId, certificateRequest: chosen }] })
    const rated = rateShown && (rate.trim() !== '' || rateDate !== ''), number = parseDecimalInput(rate)
    if (picked.length === 0 && asked.length === 0 && !rated) { setError(T.invalidLines); return }
    const prices = picked.map((line) => ({ lineId: line.lineId, price: priceOf(drafts[line.lineId]) }))
    if (prices.some((item) => item.price === null)) { setError(T.invalidPrice); return }
    if (rated && (!number.ok || rateDate === '')) { setError(T.invalidRate); return }
    if (picked.length > 0 && view.currency === null && currency === '') { setError(T.invalidCurrency); return }
    if (reason.trim() === '') { setError(T.invalidReason); return }
    setError(null)
    submit({ action: 'request', request: { expectedVersion: view.orderVersion, prices: prices.flatMap((item) => item.price === null ? [] : [{ lineId: item.lineId, price: item.price }]),
      reason: reason.trim(), ...(picked.length > 0 && view.currency === null ? { currencyId: currency } : {}),
      ...(asked.length === 0 ? {} : { certificates: asked }), ...(rated && number.ok ? { exchangeRate: { rate: number.value, rateDate } } : {}) } })
  }
  return <fieldset disabled={locked}><legend>{T.form}</legend>
    {open.map((line) => { const draft = drafts[line.lineId] as Draft | undefined; return <div key={line.lineId} role="group" aria-label={T.line(line.lineNo)}>
      <label><input type="checkbox" checked={draft !== undefined} onChange={(event) => toggle(line, event.target.checked)} />{T.pick(line)}</label>
      {draft === undefined ? null : <PriceFields draft={draft} onChange={(next) => setDrafts({ ...drafts, [line.lineId]: next })} />}</div> })}
    {open.some((line) => !line.pricePending && Object.hasOwn(drafts, line.lineId)) ? <p>{T.replaces}</p> : null}
    {view.currency === null && open.length > 0 ? <CurrencyChoice company={company} value={currency} onChange={setCurrency} /> : null}
    {rateShown ? <><Field label={T.rate} help={view.currency === null ? T.rateFirst : undefined}>{(props) =>
      <input {...props} inputMode="decimal" value={rate} onChange={(event) => setRate(event.target.value)} />}</Field>
      <Field label={T.rateDate}>{(props) => <input {...props} type="date" value={rateDate} onChange={(event) => setRateDate(event.target.value)} />}</Field></> : null}
    {certifiable.map((line) => <Field key={line.lineId} label={T.certificate(line)}>{(props) => <CertificateRequestSelect control={props}
      value={certificates[line.lineId] ?? line.certificateRequest!} onChange={(next) => setCertificates({ ...certificates, [line.lineId]: next })} />}</Field>)}
    {certifiable.length === 0 ? null : <p>{T.certificateNote}</p>}
    <Field label={T.reason}>{(props) => <textarea {...props} maxLength={REASON_LENGTH} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
    {error === null ? null : <p role="alert">{error}</p>}
    <Button type="button" onClick={send}>{T.request}</Button>
  </fieldset>
}

/** The typed numbers as the server's plain texts, or null when one of them is not a number. */
function priceOf(draft: Draft): RevisionPriceInput | null {
  const unit = parseDecimalInput(draft.unitPrice), discount = draft.discountKind === 'none' ? null : parseDecimalInput(draft.discount)
  const deferral = draft.deferralKind === 'none' ? null : parseDecimalInput(draft.deferral)
  if (!unit.ok || discount?.ok === false || deferral?.ok === false) return null
  return { unitPrice: unit.value, ...(discount === null ? {} : draft.discountKind === 'percent' ? { discountPercent: discount.value } : { discountAmount: discount.value }),
    ...(deferral === null ? {} : draft.deferralKind === 'percent' ? { deferralPercent: deferral.value } : { deferralAmount: deferral.value }) }
}

function PriceFields({ draft, onChange }: { readonly draft: Draft; readonly onChange: (draft: Draft) => void }) {
  const kind = (label: string, value: Kind, set: (value: Kind) => void) => <Field label={label}>{(props) => <select {...props} value={value}
    onChange={(event) => set(event.target.value as Kind)}><option value="none">{T.none}</option><option value="percent">{T.percent}</option><option value="amount">{T.perUnit}</option></select>}</Field>
  const number = (label: string, value: string, set: (value: string) => void) => <Field label={label}>{(props) =>
    <input {...props} inputMode="decimal" value={value} onChange={(event) => set(event.target.value)} />}</Field>
  return <>{number(T.unitPrice, draft.unitPrice, (unitPrice) => onChange({ ...draft, unitPrice }))}
    {kind(T.discountKind, draft.discountKind, (discountKind) => onChange({ ...draft, discountKind }))}
    {draft.discountKind === 'none' ? null : number(T.discount, draft.discount, (discount) => onChange({ ...draft, discount }))}
    {kind(T.deferralKind, draft.deferralKind, (deferralKind) => onChange({ ...draft, deferralKind }))}
    {draft.deferralKind === 'none' ? null : number(T.deferral, draft.deferral, (deferral) => onChange({ ...draft, deferral }))}</>
}

function CurrencyChoice({ company, value, onChange }: { readonly company: string; readonly value: string; readonly onChange: (value: string) => void }) {
  const boundary = useAuthBoundary()
  const read = useQuery({ queryKey: [company, 'order-revision-currencies'], retry: false, queryFn: async ({ signal }) => {
    const fence = boundary.capture(), answer = await fetchPurchasingCurrencyCandidates(company, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
    return answer
  } })
  if (read.isPending) return <p role="status">{T.currencyLoading}</p>
  if (read.data?.type !== 'ok-single') return <p role="alert">{T.currencyFailed}</p>
  const { items } = read.data.data
  return <Field label={T.currency} help={T.currencyNote}>{(props) => <select {...props} value={value} onChange={(event) => onChange(event.target.value)}>
    <option value="">{T.choose}</option>{items.map((item) => <option key={item.currencyId} value={item.currencyId}>{item.displayLabel}</option>)}</select>}</Field>
}

function Pending({ item, visible, locked, submit }: { readonly item: OrderRevisionItem; readonly visible: boolean; readonly locked: boolean; readonly submit: Submit }) {
  const [note, setNote] = useState(''), [error, setError] = useState<string | null>(null)
  function decide(approved: boolean) {
    if (!approved && note.trim() === '') { setError(T.invalidReason); return }
    setError(null); submit({ action: 'decision', revisionId: item.revisionId, request: { approved, reason: note.trim() || null } })
  }
  return <section aria-label={ORDER_REVISION_STATE.Requested} data-testid="order-revision-pending">
    <Changes item={item} />
    {item.changed ? <p role="note">{T.changed}</p> : item.canApprove || !visible ? null : <p role="note">{T.otherPerson}</p>}
    {error === null ? null : <p role="alert">{error}</p>}
    {!item.canApprove && !item.canRefuse ? null : <fieldset disabled={locked}><legend>{ORDER_REVISION_STATE.Requested}</legend>
      <Field label={T.note}>{(props) => <textarea {...props} maxLength={REASON_LENGTH} value={note} onChange={(event) => setNote(event.target.value)} />}</Field>
      {item.canApprove ? <Button type="button" onClick={() => decide(true)}>{T.approve}</Button> : null}
      {item.canRefuse ? <Button type="button" onClick={() => decide(false)}>{T.refuse}</Button> : null}</fieldset>}
  </section>
}

/** Before, after and why: the approver sees the same facts the person wrote. */
function Changes({ item }: { readonly item: OrderRevisionItem }) {
  const columns: readonly DataTableColumn<RevisionPrice>[] = [
    { key: 'line', header: T.columns.line, cell: (price) => T.line(price.lineNo) },
    { key: 'before', header: T.columns.before, align: 'end', cell: (price) => orderRevisionPrice(price.previousPrice, price.wasPending, item.currencyCode) },
    { key: 'after', header: T.columns.after, align: 'end', cell: (price) => orderRevisionPrice(price.price, false, item.currencyCode) },
    { key: 'total', header: T.columns.total, align: 'end', cell: (price) => orderRevisionTotal(price.price, item.currencyCode) },
  ]
  return <>{item.prices.length === 0 ? null : <DataTable label={T.changes} columns={columns} rows={item.prices} rowKey={(price) => price.lineId} />}
    {item.certificates.length === 0 ? null : <ul aria-label={T.certificates}>{item.certificates.map((entry) => <li key={entry.lineId}>
      {T.line(entry.lineNo)}: {CERTIFICATE_REQUEST_TEXT[entry.previous]} → {CERTIFICATE_REQUEST_TEXT[entry.current]}</li>)}</ul>}
    {item.exchangeRate === null ? null : <p>{T.rateChange(item.exchangeRate.previous, item.exchangeRate.current)}</p>}
    <p>{T.reason}: {item.reason} (<time dateTime={item.requestedAtUtc}>{T.time(item.requestedAtUtc)}</time>)</p></>
}
