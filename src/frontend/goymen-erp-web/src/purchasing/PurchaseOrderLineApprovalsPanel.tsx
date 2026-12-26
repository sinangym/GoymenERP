import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import type { PurchaseOrderLine, PurchaseOrderSummary } from './contract'
import { fetchOrderLineApprovals, sendOrderLineApproval, type OrderLineApprovalOutcome } from './orderLineApprovalApi'
import type {
  OrderApprovalDepartment, OrderLineApproval, OrderLineApprovals, OrderLineApprovalStatus, OrderLineDecision,
} from './orderLineApprovalContract'
import {
  NO_OTHER_APPROVER_TEXT, ORDER_LINE_APPROVAL_TEXT as T, ORDER_LINE_KIND_LABEL, ORDER_LINE_STATUS_LABEL, ORDER_LINE_STEP_LABEL,
  orderLineBlockText, orderLineProblemText,
} from './orderLineApprovalText'
import {
  MAXIMUM_LINE_REASON_LENGTH, pendingOrderLineApprovalKey, recallPendingOrderLineApproval, releasePendingOrderLineApproval,
  reservePendingOrderLineApproval, type OrderLineApprovalCommand, type PendingOrderLineApproval,
} from './pendingLineApprovalStore'
import { purchaseServiceOrderDetailPath } from './capabilities'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { StatusIndicator, type StatusTone } from '../ui/StatusIndicator'
import pageStyles from './PurchaseOrderDetailPage.module.css'
import styles from './purchasing.module.css'

const NO_OTHER_APPROVER = 'purchasing_order_line_no_other_approver'
const TONE: Readonly<Record<OrderLineApprovalStatus, StatusTone>> = {
  Waiting: 'info', Approved: 'success', Rejected: 'danger', Blocked: 'warning',
}

type Attempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'sending'; readonly snapshot: PendingOrderLineApproval }
  | { readonly phase: 'unknown'; readonly snapshot: PendingOrderLineApproval; readonly reason: Extract<OrderLineApprovalOutcome, { type: 'unknown' }>['reason'] }
  | { readonly phase: 'applied'; readonly command: OrderLineApprovalCommand; readonly replayed: boolean }
  | { readonly phase: 'failed'; readonly status: number; readonly code: string | null }

/** Which steps the shell offers this user; every call is measured again by the server, which also knows the person. */
export interface OrderLineDecisionAccess {
  readonly stock: boolean
  readonly department: boolean
  readonly generalManager: boolean
  readonly secondManager: boolean
}

export interface PurchaseOrderLineApprovalsPanelProps {
  readonly sessionEpoch: number
  /** The query namespace and route entry this panel was opened in; a change drops any late answer. */
  readonly fenceKey: string
  readonly actorId: string | null
  readonly companyId: string
  readonly order: PurchaseOrderSummary
  readonly lines: readonly PurchaseOrderLine[]
  /** `purchasing.orders.create`; that only the preparer chooses is the server's rule. */
  readonly canClassify: boolean
  readonly canDecide: OrderLineDecisionAccess
  readonly canOpenServiceOrder: boolean
  /** Takes the user to the page's order approval; null while the page shows none. */
  readonly onGoToApproval: (() => void) | null
  /** Re-reads the order. */
  readonly onSettled: () => Promise<unknown>
}

function mayDecide(line: OrderLineApproval, access: OrderLineDecisionAccess): boolean {
  switch (line.nextStep) {
    case 'Owner': return line.kind === 'Stock' ? access.stock : line.kind === 'Department' && access.department
    case 'GeneralManager': return access.generalManager
    case 'SecondManager': return access.secondManager
    default: return false
  }
}

/** Presentation only: the instant in UTC, in Turkish order. */
function formatInstant(value: string): string {
  const iso = new Date(value).toISOString()
  return `${iso.slice(8, 10)}.${iso.slice(5, 7)}.${iso.slice(0, 4)} ${iso.slice(11, 16)}`
}

/** The order's own lines by their number; a bound service order's lines, which the order read does not carry, by their place in this list. */
function lineLabels(approvals: OrderLineApprovals, lines: readonly PurchaseOrderLine[]): ReadonlyMap<string, string> {
  const numbers = new Map(lines.map((line) => [line.lineId, line.lineNo] as const))
  const bound = approvals.lines.filter((line) => line.serviceOrderId !== undefined)
  return new Map(approvals.lines.map((line) => {
    const lineNo = numbers.get(line.lineId)
    return [line.lineId, line.serviceOrderId !== undefined
      ? T.serviceLineLabel(bound.indexOf(line) + 1)
      : lineNo === undefined ? T.unknownLine : T.lineLabel(lineNo)] as const
  }))
}

const HISTORY_COLUMNS: readonly DataTableColumn<OrderLineDecision>[] = [
  { key: 'step', header: T.step, cell: (item) => ORDER_LINE_STEP_LABEL[item.step] },
  { key: 'result', header: T.result, cell: (item) => item.approved ? T.approved : item.droppedWholeDocument === true ? T.wholeDocumentDropped : T.rejected },
  { key: 'by', header: T.decidedBy, cell: (item) => item.decidedBy },
  { key: 'at', header: T.decidedAt, cell: (item) => <time dateTime={item.decidedAtUtc}>{formatInstant(item.decidedAtUtc)}</time> },
  { key: 'reason', header: T.reason, cell: (item) => item.reason ?? T.none },
  { key: 'validity', header: T.validity, cell: (item) => item.current ? T.current : T.voided },
]

/**
 * AG-031 (ALS-D140, ALS-D141, ALS-D160): the order's lines, each with the approval it waits for and its recorded decisions; the
 * preparer's choice of a service or expense line's kind; and one approval step of one line. The panel computes no total, limit or
 * approver: it sends the version, kind and step the user saw and shows the server's answer. An unresolved attempt is resent unchanged.
 * While the company's setting is off only recorded history is shown, and nothing at all without it.
 */
export function PurchaseOrderLineApprovalsPanel({
  sessionEpoch, fenceKey, actorId, companyId, order, lines, canClassify, canDecide, canOpenServiceOrder, onGoToApproval, onSettled,
}: PurchaseOrderLineApprovalsPanelProps) {
  const boundary = useAuthBoundary()
  const headingId = useId()
  const storeKey = pendingOrderLineApprovalKey(sessionEpoch, actorId, companyId, order.id)
  const [attempt, setAttempt] = useState<Attempt>(() => {
    const recalled = recallPendingOrderLineApproval(storeKey)
    return recalled === null ? { phase: 'idle' } : { phase: 'unknown', snapshot: recalled, reason: 'network-error' }
  })
  const inFlight = useRef(false)
  const responseGeneration = useRef(0)
  const heading = useRef<HTMLHeadingElement>(null)
  const notice = useRef<HTMLDivElement>(null)
  const announce = useRef(false)
  useEffect(() => { inFlight.current = false; return () => { responseGeneration.current += 1 } }, [fenceKey])
  // The button that was pressed is gone or changed once an answer is in; the keyboard goes to the answer.
  useEffect(() => {
    if (!announce.current || attempt.phase === 'sending') return
    announce.current = false
    notice.current?.focus()
  }, [attempt])

  const query = useQuery({
    queryKey: [fenceKey, 'purchase-order-line-approvals', order.id, order.version],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOrderLineApprovals(companyId, order.id, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const { refetch } = query
  const reload = useCallback(async () => { await onSettled(); await refetch() }, [onSettled, refetch])
  const reloadByUser = () => { heading.current?.focus(); setAttempt({ phase: 'idle' }); void reload() }

  const send = useCallback(async (snapshot: PendingOrderLineApproval) => {
    if (inFlight.current || snapshot.actorId !== actorId || snapshot.companyId !== companyId || snapshot.orderId !== order.id) return
    inFlight.current = true
    const generation = ++responseGeneration.current
    reservePendingOrderLineApproval(storeKey, snapshot)
    setAttempt({ phase: 'sending', snapshot })
    const security = boundary.capture()
    const result = await sendOrderLineApproval(snapshot)
    if (responseGeneration.current !== generation) return
    inFlight.current = false
    announce.current = true
    if (result.type === 'failed' && (result.status === 401 || result.status === 403)) boundary.report(result.status, security)
    if (result.type === 'unknown') { setAttempt({ phase: 'unknown', snapshot, reason: result.reason }); return }
    releasePendingOrderLineApproval(storeKey, snapshot.idempotencyKey)
    if (result.type === 'failed') { setAttempt({ phase: 'failed', status: result.status, code: result.code }); return }
    setAttempt({ phase: 'applied', command: snapshot.command, replayed: result.replayed })
    await reload()
  }, [actorId, boundary, companyId, order.id, reload, storeKey])

  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<OrderLineApprovals>
  const approvals = state.kind === 'ready' ? state.data : null
  const pending = attempt.phase === 'sending' || attempt.phase === 'unknown' ? attempt.snapshot : null
  const recorded = approvals === null ? [] : approvals.lines.filter((line) => line.decisions.length > 0)
  if (approvals !== null && !approvals.enabled && recorded.length === 0 && attempt.phase === 'idle') return null

  const busy = attempt.phase === 'sending'
  const labels = approvals === null ? new Map<string, string>() : lineLabels(approvals, lines)
  const start = (expectedVersion: string, lineId: string, command: OrderLineApprovalCommand) => {
    if (actorId === null) return
    void send({ actorId, companyId, orderId: order.id, lineId, expectedVersion, idempotencyKey: globalThis.crypto.randomUUID(), command })
  }

  return <section className={pageStyles.section} aria-labelledby={headingId} aria-busy={busy} data-testid="purchase-order-line-approvals">
    <h2 ref={heading} id={headingId} tabIndex={-1}>{T.heading}</h2>
    <div ref={notice} tabIndex={-1}>
      <AttemptNotice attempt={attempt} />
      {attempt.phase === 'failed' && attempt.status === 409
        ? <Button type="button" variant="secondary" onClick={reloadByUser}>{T.reload}</Button>
        : null}
      {pending === null ? null : <>
        {labels.has(pending.lineId) ? <p>{labels.get(pending.lineId)}</p> : null}
        <Button type="button" variant="primary" disabled={busy} onClick={() => void send(pending)}>{busy ? T.sending : T.retry}</Button>
      </>}
    </div>
    {approvals === null
      ? <StateBlock state={state} subject={T.subject} onRetry={() => void refetch()} />
      : !approvals.enabled
        ? recorded.length === 0 ? null : <>
          <p>{T.historyOnlyNote}</p>
          {recorded.map((line) => <section key={line.lineId}>
            <h3>{labels.get(line.lineId)}</h3>
            <DecisionHistory label={labels.get(line.lineId) ?? T.unknownLine} decisions={line.decisions} />
          </section>)}
        </>
        : approvals.lines.length === 0
          ? <StateBlock state={{ kind: 'empty-no-data' }} subject={T.subject} />
          : <>
            <p>{T.note}</p>
            {approvals.readyToComplete === true ? <>
              <p role="status" className={styles.success}>{T.readyToComplete}</p>
              {onGoToApproval === null ? null : <Button type="button" variant="secondary" onClick={onGoToApproval}>{T.goToApproval}</Button>}
            </> : null}
            {/* The two reads met different versions of the order: nothing is decided until both are read again. */}
            {pending === null && approvals.orderVersion !== order.version && !query.isFetching ? <div role="status">
              <p className={styles.warning}>{T.changed}</p>
              <Button type="button" variant="secondary" onClick={reloadByUser}>{T.reload}</Button>
            </div> : null}
            <LineTable approvals={approvals} labels={labels} canOpenServiceOrder={canOpenServiceOrder} />
            {approvals.lines.map((line) => {
              const open = pending === null && actorId !== null && order.status === 'Draft' && approvals.orderVersion === order.version
              const label = labels.get(line.lineId) ?? T.unknownLine
              return <section key={`${line.lineId}:${approvals.orderVersion}`} className={styles.decisionCard}
                aria-label={label} data-testid={`purchase-order-line-approval-${line.lineId}`}>
                <h3>{label}</h3>
                {line.decisions.length === 0 ? <p>{T.historyEmpty}</p> : <DecisionHistory label={label} decisions={line.decisions} />}
                {/* A goods line is always stock; only a service or expense line has a kind to choose. */}
                {open && canClassify && line.kind !== 'Stock'
                  ? <ClassifyForm label={label} line={line} departments={approvals.departments ?? []}
                    onSubmit={(command) => start(approvals.orderVersion, line.lineId, command)} />
                  : null}
                {open && line.status === 'Waiting' && line.blockedBy === null && mayDecide(line, canDecide)
                  ? <DecisionForm label={label} line={line} onSubmit={(command) => start(approvals.orderVersion, line.lineId, command)} />
                  : null}
              </section>
            })}
          </>}
  </section>
}

function AttemptNotice({ attempt }: { readonly attempt: Attempt }) {
  if (attempt.phase === 'applied') {
    return <p role="status" className={styles.success}>{attempt.replayed ? T.replayed
      : attempt.command.type === 'classify' ? T.classified : attempt.command.approved ? T.lineApproved : T.lineRejected}</p>
  }
  if (attempt.phase === 'unknown') return <p role="alert" className={styles.warning}>{T.unknownReason[attempt.reason]} {T.unknown}</p>
  if (attempt.phase !== 'failed') return null
  // ALS-D160: nobody else being left is a wait, also when it is the answer to a decision.
  if (attempt.code === NO_OTHER_APPROVER) return <p role="status" className={styles.warning}>{NO_OTHER_APPROVER_TEXT}</p>
  return <p role="alert" className={styles.error}>{T.notSaved} {orderLineProblemText(attempt.status, attempt.code)}</p>
}

function LineTable({ approvals, labels, canOpenServiceOrder }: {
  readonly approvals: OrderLineApprovals
  readonly labels: ReadonlyMap<string, string>
  readonly canOpenServiceOrder: boolean
}) {
  const departments = new Map((approvals.departments ?? []).map((item) => [item.departmentId, item.name] as const))
  const columns: readonly DataTableColumn<OrderLineApproval>[] = [
    { key: 'line', header: T.line, cell: (line) => {
      const label = labels.get(line.lineId) ?? T.unknownLine
      return line.serviceOrderId === undefined ? label : <>
        {canOpenServiceOrder
          ? <Link to={purchaseServiceOrderDetailPath(line.serviceOrderId)} aria-label={T.openService(label)}>{label}</Link> : label}
        <br />{T.boundService}
      </>
    } },
    { key: 'kind', header: T.kind, cell: (line) => line.kind === null ? T.kindMissing : ORDER_LINE_KIND_LABEL[line.kind] },
    { key: 'department', header: T.department, cell: (line) => line.departmentId === null ? T.none : departments.get(line.departmentId) ?? T.departmentUnknown },
    { key: 'status', header: T.status, cell: (line) => <>
      <StatusIndicator tone={TONE[line.status]}>{ORDER_LINE_STATUS_LABEL[line.status]}</StatusIndicator>
      {line.blockedBy === null ? null : <><br />{orderLineBlockText(line.blockedBy)}</>}
    </> },
    { key: 'step', header: T.awaitedStep, cell: (line) => line.nextStep === null ? T.none : ORDER_LINE_STEP_LABEL[line.nextStep] },
  ]
  return <DataTable label={T.tableLabel} columns={columns} rows={approvals.lines} rowKey={(line) => line.lineId} />
}

function DecisionHistory({ label, decisions }: { readonly label: string; readonly decisions: readonly OrderLineDecision[] }) {
  return <>
    <h4>{T.historyHeading}</h4>
    <DataTable label={T.historyLabel(label)} columns={HISTORY_COLUMNS} rows={decisions} rowKey={(item) => `${item.orderVersion}:${item.step}`} />
  </>
}

function ClassifyForm({ label, line, departments, onSubmit }: {
  readonly label: string
  readonly line: OrderLineApproval
  readonly departments: readonly OrderApprovalDepartment[]
  readonly onSubmit: (command: OrderLineApprovalCommand) => void
}) {
  const [kind, setKind] = useState<string>(line.kind ?? '')
  const [department, setDepartment] = useState(departments.some((item) => item.departmentId === line.departmentId) ? line.departmentId ?? '' : '')
  const [checked, setChecked] = useState(false)
  const submit = () => {
    setChecked(true)
    if (kind === 'Investment') onSubmit({ type: 'classify', kind, departmentId: null })
    else if (kind === 'Department' && department !== '') onSubmit({ type: 'classify', kind, departmentId: department })
  }
  return <form aria-label={T.classifyHeading(label)} noValidate onSubmit={(event) => { event.preventDefault(); submit() }}>
    <h4>{T.classifyHeading(label)}</h4>
    <p className={styles.hint}>{T.classifyHint}</p>
    <Field label={T.classifySelect} error={checked && kind === '' ? T.kindRequired : undefined}>{(control) =>
      <select {...control} required value={kind} onChange={(event) => setKind(event.target.value)}>
        <option value="">{T.choose}</option>
        <option value="Department">{ORDER_LINE_KIND_LABEL.Department}</option>
        <option value="Investment">{ORDER_LINE_KIND_LABEL.Investment}</option>
      </select>}</Field>
    {kind === 'Department' ? <Field label={T.departmentSelect} help={departments.length === 0 ? T.noDepartments : undefined}
      error={checked && department === '' ? T.departmentRequired : undefined}>{(control) =>
        <select {...control} required value={department} onChange={(event) => setDepartment(event.target.value)}>
          <option value="">{T.choose}</option>
          {departments.map((item) => <option key={item.departmentId} value={item.departmentId}>{item.name}</option>)}
        </select>}</Field> : null}
    <Button type="submit" variant="secondary">{T.classify}</Button>
  </form>
}

function DecisionForm({ label, line, onSubmit }: {
  readonly label: string
  readonly line: OrderLineApproval
  readonly onSubmit: (command: OrderLineApprovalCommand) => void
}) {
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string>()
  const { kind, nextStep: step } = line
  if (kind === null || step === null) return null
  const heading = T.decideHeading(label, ORDER_LINE_STEP_LABEL[step])
  const reject = () => {
    if (reason.trim().length === 0) { setReasonError(T.reasonRequired); return }
    if (reason.length > MAXIMUM_LINE_REASON_LENGTH) { setReasonError(T.reasonTooLong); return }
    onSubmit({ type: 'decide', kind, step, approved: false, reason })
  }
  return <div role="group" aria-label={heading} className={styles.decisionReason}>
    <h4>{heading}</h4>
    <Button type="button" variant="primary" onClick={() => onSubmit({ type: 'decide', kind, step, approved: true, reason: null })}>{T.approve}</Button>
    <Field label={T.reasonLabel} help={T.reasonHint} error={reasonError}>{(control) =>
      <textarea {...control} rows={3} value={reason} onChange={(event) => { setReason(event.target.value); setReasonError(undefined) }} />}</Field>
    {line.serviceOrderId === undefined ? null : <p className={styles.hint}>{T.wholeDocumentHint}</p>}
    <Button type="button" variant="danger" onClick={reject}>{T.reject}</Button>
  </div>
}
