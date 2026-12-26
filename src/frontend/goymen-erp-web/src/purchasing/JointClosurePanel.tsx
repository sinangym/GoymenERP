/** ALS-D167: closes the undelivered goods of an order together with the undone work bought for them. The server decides and computes. */
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { fetchJointClosure, submitJointClosure } from './jointClosureApi'
import type { JointClosingLine, JointClosure, JointClosureCommand, JointClosureItem, JointClosureResponse, JointOpenLine, JointServiceOrder } from './jointClosureContract'
import { JOINT_CLOSURE_PROBLEM, JOINT_CLOSURE_STATE, JOINT_CLOSURE_TEXT as T, jointClosureAmount, jointClosureLineText, jointClosureOpenText, jointMaterialText } from './jointClosureText'
import { useReceiptAdjustmentAttempt } from './useReceiptAdjustmentAttempt'
import styles from './purchasing.module.css'

const REASON_LENGTH = 1000
type Submit = (command: JointClosureCommand) => void
/** The order's supplier as the page names it, and the way to another firm's card for whoever may open it. */
interface Firms { readonly supplierPartyId: string; readonly supplier: ReactNode; readonly cardPath: ((partyId: string) => string) | null }

export function JointClosurePanel({ company, fenceKey, orderId, orderVersion, firms, onSettled }: { readonly company: string; readonly fenceKey: string
  readonly orderId: string; readonly orderVersion: string; readonly firms: Firms; readonly onSettled: () => void }) {
  const boundary = useAuthBoundary(), client = useQueryClient(), root = [fenceKey, 'joint-closure', orderId]
  const read = useQuery({ queryKey: [...root, orderVersion], retry: false, queryFn: async ({ signal }) => {
    const fence = boundary.capture(), answer = await fetchJointClosure(company, orderId, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
    return answer
  } })
  const attempt = useReceiptAdjustmentAttempt<JointClosureCommand, JointClosureResponse>(JSON.stringify([fenceKey, 'joint-closure', orderId]), fenceKey,
    (command, key) => submitJointClosure(company, orderId, command, key),
    // A closure of the work alone leaves the order's version as it is, so this read is refreshed by itself too.
    () => { void client.invalidateQueries({ queryKey: root }); onSettled() })
  const data = read.data, answer = attempt.outcome
  // Without a bound service document the order has no such question; a failed read is never shown as "no question".
  if (!read.isFetching && data?.type === 'ok-single' && !attempt.locked && answer === null
    && (!data.data.isJoint || !data.data.canRequest && data.data.closures.length === 0)) return null
  const settled = answer?.type === 'applied' ? answer.response.order.closures.find((item) => item.closureId === answer.response.closureId)?.state : undefined
  return <section aria-labelledby="joint-closure-heading" data-testid="joint-closure">
    <h2 id="joint-closure-heading">{T.heading}</h2>
    {settled === undefined ? null : <p role="status">{settled === 'Requested' ? T.requested : settled === 'Approved' ? T.approved : T.refused}</p>}
    {answer?.type === 'failed' ? <p role="alert">{answer.code !== null && Object.hasOwn(JOINT_CLOSURE_PROBLEM, answer.code) ? JOINT_CLOSURE_PROBLEM[answer.code]
      : answer.status === 409 ? T.conflict : T.rejected}</p> : null}
    {attempt.locked ? <div role="status"><p>{attempt.sending ? T.sending : T.unknown}</p>
      <Button type="button" disabled={attempt.sending} onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {read.isFetching || data === undefined ? <StateBlock subject={T.subject} state={{ kind: 'initial-loading' }} />
      : data.type !== 'ok-single' ? <StateBlock subject={T.subject} state={classifyOutcome(data)} onRetry={() => void read.refetch()} />
        : <Body key={[data.data.orderVersion, ...data.data.serviceOrders.map((item) => item.version), data.data.closures.length].join(':')} view={data.data}
          firms={firms} locked={attempt.locked} submit={attempt.submit} />}
  </section>
}

function Body({ view, firms, locked, submit }: { readonly view: JointClosure; readonly firms: Firms; readonly locked: boolean; readonly submit: Submit }) {
  const pending = view.closures.find((item) => item.state === 'Requested'), earlier = view.closures.filter((item) => item.state !== 'Requested')
  return <><p>{T.intro}</p><p>{T.limits}</p>
    {pending === undefined ? null : <Pending item={pending} documents={view.serviceOrders} firms={firms} locked={locked} submit={submit} />}
    {view.canRequest ? <RequestForm view={view} firms={firms} locked={locked} submit={submit} /> : null}
    {earlier.length === 0 ? null : <section aria-label={T.history}><h3>{T.history}</h3>{earlier.map((item) => <article key={item.closureId}>
      <p>{JOINT_CLOSURE_STATE[item.state]}{item.decidedAtUtc === null ? null : <> (<time dateTime={item.decidedAtUtc}>{T.time(item.decidedAtUtc)}</time>)</>}</p>
      <Closing item={item} />{item.decisionReason === null ? null : <p>{item.decisionReason}</p>}</article>)}</section>}
  </>
}

function RequestForm({ view, firms, locked, submit }: { readonly view: JointClosure; readonly firms: Firms; readonly locked: boolean; readonly submit: Submit }) {
  // Only the single pair is offered as picked; with more lines nothing is chosen for the person.
  const [goods, setGoods] = useState<string | null>(view.isSuggested ? view.goods.find((line) => line.canSelect)?.lineId ?? null : null)
  const [work, setWork] = useState<readonly string[]>(view.isSuggested ? view.services.filter((line) => line.canSelect).map((line) => line.lineId) : [])
  const [noLink, setNoLink] = useState(false), [reason, setReason] = useState(''), [error, setError] = useState<string | null>(null)
  const services = view.services.filter((line) => work.includes(line.lineId)), own = view.goods.find((line) => line.lineId === goods)
  const oneSided = own === undefined ? services.length > 0 && view.goods.length > 0 : services.length === 0 && view.services.length > 0
  const documents = view.serviceOrders.filter((item) => services.some((line) => line.serviceOrderId === item.serviceOrderId))
  const blocked = documents.some((item) => item.materialState !== 'None')
  function send() {
    if (own === undefined && services.length === 0) { setError(T.invalidLines); return }
    if (oneSided && !noLink) { setError(T.invalidLink); return }
    if (reason.trim() === '') { setError(T.invalidReason); return }
    setError(null)
    submit({ action: 'request', request: { expectedVersion: view.orderVersion, goodsLineId: own?.lineId ?? null,
      serviceOrders: documents.map((item) => ({ serviceOrderId: item.serviceOrderId, expectedVersion: item.version })),
      serviceLineIds: services.map((line) => line.lineId), noLinkedLine: oneSided, reason: reason.trim() } })
  }
  const preview = [...(own === undefined ? [] : [own]), ...services].map((line) => ({ ...line, closing: line.remaining }))
  return <fieldset disabled={locked}><legend>{view.isSuggested ? T.suggested : T.choose}</legend>
    {view.goods.length === 0 ? null : <div role="radiogroup" aria-label={T.goods}><h3>{T.goods}</h3>
      {view.goods.map((line) => <Choice key={line.lineId} line={line} type="radio" checked={goods === line.lineId} onChange={() => setGoods(line.lineId)} />)}
      <label><input type="radio" name="joint-goods" checked={goods === null} onChange={() => setGoods(null)} />{T.noGoods}</label></div>}
    {view.services.length === 0 ? null : <div role="group" aria-label={T.services}><h3>{T.services}</h3>
      {view.services.map((line) => <Choice key={line.lineId} line={line} type="checkbox" checked={work.includes(line.lineId)}
        onChange={(checked) => setWork(checked ? [...work, line.lineId] : work.filter((id) => id !== line.lineId))} />)}</div>}
    {oneSided ? <label><input type="checkbox" checked={noLink} onChange={(event) => setNoLink(event.target.checked)} />{T.noLinked}</label> : null}
    {preview.length === 0 ? null : <Lines label={T.preview} lines={preview} />}
    <Materials documents={documents} firms={firms} />
    <Field label={T.reason}>{(props) => <textarea {...props} maxLength={REASON_LENGTH} value={reason} onChange={(event) => setReason(event.target.value)} />}</Field>
    <p>{T.approvalNeeded}</p>{error === null ? null : <p role="alert">{error}</p>}
    <Button type="button" disabled={blocked} onClick={send}>{T.request}</Button>
  </fieldset>
}

function Choice({ line, type, checked, onChange }: { readonly line: JointOpenLine; readonly type: 'radio' | 'checkbox'; readonly checked: boolean; readonly onChange: (checked: boolean) => void }) {
  return <div><label><input type={type} name={type === 'radio' ? 'joint-goods' : undefined} checked={checked} disabled={!line.canSelect}
    onChange={(event) => onChange(event.target.checked)} />{jointClosureOpenText(line)}</label>{line.canSelect ? null : <p>{T.waiting}</p>}</div>
}

function Pending({ item, documents, firms, locked, submit }: { readonly item: JointClosureItem; readonly documents: readonly JointServiceOrder[]
  readonly firms: Firms; readonly locked: boolean; readonly submit: Submit }) {
  const [note, setNote] = useState(''), [error, setError] = useState<string | null>(null)
  const own = documents.filter((document) => item.services.some((line) => line.serviceOrderId === document.serviceOrderId))
  function decide(approved: boolean) {
    if (!approved && note.trim() === '') { setError(T.invalidReason); return }
    setError(null); submit({ action: 'decision', closureId: item.closureId, request: { approved, reason: note.trim() || null } })
  }
  return <section aria-label={T.pending} data-testid="joint-closure-pending"><h3>{T.pending}</h3>
    <Closing item={item} /><Materials documents={own} firms={firms} />
    {item.balanceChanged ? <p role="note">{T.changed}</p> : item.canApprove ? null : <p role="note">{T.otherPerson}</p>}
    {error === null ? null : <p role="alert">{error}</p>}
    {!item.canApprove && !item.canRefuse ? null : <fieldset disabled={locked}><legend>{JOINT_CLOSURE_STATE.Requested}</legend>
      <Field label={T.note}>{(props) => <textarea {...props} maxLength={REASON_LENGTH} value={note} onChange={(event) => setNote(event.target.value)} />}</Field>
      {item.canApprove ? <Button type="button" disabled={own.some((document) => document.materialState !== 'None')} onClick={() => decide(true)}>{T.approve}</Button> : null}
      {item.canRefuse ? <Button type="button" onClick={() => decide(false)}>{T.refuse}</Button> : null}</fieldset>}
  </section>
}

/** What was picked, what came, what closes and why: the approver sees the same facts the person saw. */
function Closing({ item }: { readonly item: JointClosureItem }) {
  return <><Lines label={T.preview} lines={[...(item.goods === null ? [] : [item.goods]), ...item.services]} />
    {item.noLinkedLine ? <p role="note">{T.statedNoLink}</p> : null}
    <p>{T.reason}: {item.reason} (<time dateTime={item.requestedAtUtc}>{T.time(item.requestedAtUtc)}</time>)</p></>
}

const COLUMNS: readonly DataTableColumn<JointClosingLine>[] = [
  { key: 'line', header: T.columns.line, cell: jointClosureLineText },
  { key: 'ordered', header: T.columns.ordered, align: 'end', cell: (line) => jointClosureAmount(line.ordered, line) },
  { key: 'accepted', header: T.columns.accepted, align: 'end', cell: (line) => jointClosureAmount(line.accepted, line) },
  { key: 'closing', header: T.columns.closing, align: 'end', cell: (line) => jointClosureAmount(line.closing, line) },
]
function Lines({ label, lines }: { readonly label: string; readonly lines: readonly JointClosingLine[] }) {
  return <DataTable label={label} columns={COLUMNS} rows={lines} rowKey={(line) => line.lineId} />
}

function Materials({ documents, firms }: { readonly documents: readonly JointServiceOrder[]; readonly firms: Firms }) {
  return <>{documents.filter((item) => item.materialState !== 'None').map((item) => <div key={item.serviceOrderId} role="note" className={styles.warning}>
    <p>{item.materialState === 'Unavailable' ? T.materialUnknown(item.documentNumber) : T.materialHeading(item.documentNumber)}</p>
    {item.materials.length === 0 ? null : <ul>{item.materials.map((material) => <li key={`${material.transferId}:${material.labelCode}`}>
      {jointMaterialText(material)} {T.firm}: {material.subcontractorPartyId.toLowerCase() === firms.supplierPartyId.toLowerCase() ? firms.supplier
        : <>{T.otherFirm}{firms.cardPath === null ? null : <> (<Link to={firms.cardPath(material.subcontractorPartyId)}>{T.openFirm}</Link>)</>}</>}</li>)}</ul>}
  </div>)}</>
}
