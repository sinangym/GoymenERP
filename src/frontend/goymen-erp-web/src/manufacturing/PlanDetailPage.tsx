import { PlanPaintSelectionSummary } from './PlanPaintSelectionSummary'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router'
import { fetchPlan, fetchPlanRevisions } from './api'
import { MANUFACTURING_CAPABILITY, orderDetailPath, orderListPath, planListPath } from './capabilities'
import {
  approvePlan,
  cancelPlan,
  changePlanDueDate,
  changePlanSalesOrderLink,
  createOrder,
  decisionReason,
  rejectPlan,
  revisePlan,
  samePlanSalesOrderLine,
  pendingPlanLifecycleKey,
  readPendingPlanLifecycle,
  releasePendingPlanLifecycle,
  reservePendingPlanLifecycle,
  type PendingPlanLifecycle,
  type PendingPlanSlot,
  type PlanLifecycleOutcome,
  type PlanLifecycleSnapshot,
  type RevisePlanRequest,
} from './planCommandApi'
import type { ProductionPlanView } from './contract'
import { TARGET_BASIS_LABEL } from './manufacturingText'
import { DUE_DATE_TEXT, dueDateFailureText } from './dueDateText'
import { DueDateEditor, DueDateFacts } from './DueDateEditor'
import { PlanSalesCancellationNotice } from './SalesCancellations'
import { SalesOrderLinkEditor } from './SalesOrderLinkEditor'
import { SALES_ORDER_LINK_TEXT, salesOrderLinkFailureText } from './salesOrderLinkText'
import { CUT_LINE_TEXT, PLAN_EDIT_TEXT, revisionFailureText } from './planEditText'
import { PLAN_STATUS_LABEL } from './planListText'
import { lifecycleFailureText, lifecycleUnknownText, PLAN_DETAIL_TEXT, PLAN_FORM_TEXT } from './planText'
import { currentRevision } from './planRevisionContract'
import { PlanEditForm } from './PlanEditForm'
import { PlanHistory } from './PlanHistory'
import { PlanReapprovalSection } from './PlanReapprovalSection'
import { PlanQueuePanel } from './PlanQueuePanel'
import { PlanAllocationShortfallPanel } from './PlanAllocationShortfallPanel'
import type { PlanAllocationShortfall } from './planAllocationShortfall'
import { PlanCalculationDetails } from './PlanPreviewPanel'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { operationName } from './outputWidthText'
import styles from './PlanPage.module.css'
import { Button } from '../ui/Button'
import { RecordNotesSection } from '../work/RecordNotesSection'

type Attempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'sending'; readonly pending: PendingPlanLifecycle }
  | { readonly phase: 'unknown'; readonly pending: PendingPlanLifecycle; readonly message: string }
  /** M01.3: the stored pending slot is unreadable; nothing may be sent for this context, the plan stays readable. */
  | { readonly phase: 'blocked'; readonly message: string }
  | { readonly phase: 'failed'; readonly message: string }
  | { readonly phase: 'refresh-needed'; readonly refresh: RefreshExpectation; readonly message: string }
  | { readonly phase: 'applied'; readonly message: string; readonly orderId?: string }

type RefreshExpectation =
  | { readonly kind: 'approved'; readonly approved: ProductionPlanView }
  | { readonly kind: 'revised'; readonly revised: ProductionPlanView }
  | { readonly kind: 'rejected'; readonly rejected: ProductionPlanView }
  | { readonly kind: 'cancelled'; readonly cancelled: ProductionPlanView }
  /** F-010a: the termin changed; the plan's version did not move, its termin revision did. */
  | { readonly kind: 'due-dated'; readonly dueDated: ProductionPlanView }
  /** AG-041: the sales order link changed; only its own revision moved. */
  | { readonly kind: 'sales-linked'; readonly linked: ProductionPlanView }
  | { readonly kind: 'conflict'; readonly failure: string }

function newId(): string {
  const bytes = new Uint8Array(16)
  globalThis.crypto.getRandomValues(bytes)
  bytes[6] = (bytes[6] & 0x0f) | 0x40
  bytes[8] = (bytes[8] & 0x3f) | 0x80
  const hex = Array.from(bytes, (value) => value.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}

function failureText(
  kind: PlanLifecycleSnapshot['kind'],
  outcome: Extract<PlanLifecycleOutcome<unknown>, { type: 'failed' }>,
  process: string,
): string {
  if (kind === 'revise') return revisionFailureText(outcome.status, outcome.code, outcome.field, process)
  if (kind === 'due-date') return dueDateFailureText(outcome.status, outcome.code)
  if (kind === 'sales-order-link') return salesOrderLinkFailureText(outcome.status, outcome.code)
  return lifecycleFailureText(kind, outcome.status, outcome.code)
}

function unknownText(kind: PlanLifecycleSnapshot['kind']): string {
  if (kind === 'revise') return PLAN_EDIT_TEXT.unknown
  if (kind === 'due-date') return DUE_DATE_TEXT.unknown
  if (kind === 'sales-order-link') return SALES_ORDER_LINK_TEXT.unknown
  return lifecycleUnknownText(kind)
}

const BLOCKED_TEXT = PLAN_DETAIL_TEXT.blocked

/**
 * M01.3 r5 (#66/6187473245): the server answered `authenticationSessionBinding: null`. Without a server session identity
 * no pending command can be bound to this session, so none is stored or sent; the plan stays readable.
 */
const NO_SESSION_TEXT = PLAN_DETAIL_TEXT.noSession

const NOT_DURABLE_TEXT = PLAN_DETAIL_TEXT.notDurable

function initialAttempt(slot: PendingPlanSlot, sessionBinding: string | null): Attempt {
  if (slot.state === 'absent') return { phase: 'idle' }
  if (slot.state === 'pending') {
    return { phase: 'unknown', pending: slot.pending, message: unknownText(slot.pending.snapshot.kind) }
  }
  return { phase: 'blocked', message: sessionBinding === null ? NO_SESSION_TEXT : BLOCKED_TEXT }
}

export function PlanDetailPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const { planId = '' } = useParams<{ planId: string }>()
  return <PlanDetail key={`${namespace ?? 'no-context'}:${planId}`} namespace={namespace} planId={planId} />
}

function PlanDetail({ namespace, planId }: { readonly namespace: string | null; readonly planId: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const actorId = shell.activeContext?.userId ?? null
  const canApprove = hasCapability(shell, MANUFACTURING_CAPABILITY.planApprove)
  const canCreateOrder = hasCapability(shell, MANUFACTURING_CAPABILITY.planOrderCreate)
  // MFG-PLAN-EDIT: the Draft edit is its own control on the plan save's grant; the server decides again either way.
  const canEdit = hasCapability(shell, MANUFACTURING_CAPABILITY.planEdit)
  // U2-a: the rejection runs under the approval's grant (API-10); the cancellation has its own (API-11).
  const canCancel = hasCapability(shell, MANUFACTURING_CAPABILITY.planCancel)
  const canOpenOrder = hasCapability(shell, MANUFACTURING_CAPABILITY.orderDetail)
  // MFG-PLAN-LIST: back to the saved plans, only where the list itself is published to this actor.
  const canOpenPlanList = hasCapability(shell, MANUFACTURING_CAPABILITY.planList)
  const sessionBinding = shell.sessionBinding
  const storeKey = pendingPlanLifecycleKey(sessionBinding, actorId, companyId, planId)
  // Only a proven-empty slot opens idle; an unreadable one stays blocked for this mount, whatever the read shows.
  const [attempt, setAttempt] = useState<Attempt>(() => initialAttempt(readPendingPlanLifecycle(storeKey), sessionBinding))
  const [editing, setEditing] = useState(false)
  const [decision, setDecision] = useState<'reject' | 'cancel' | null>(null)
  const [reasonText, setReasonText] = useState('')
  const [allocationShortfall, setAllocationShortfall] = useState<PlanAllocationShortfall | null>(null)
  const generation = useRef(0)
  const inFlight = useRef(false)
  const queryKey = useMemo(
    () => [namespace ?? 'no-context', shell.routeEntryGeneration, 'manufacturing-plan', planId] as const,
    [namespace, planId, shell.routeEntryGeneration],
  )
  const query = useQuery({
    queryKey,
    enabled: namespace !== null && companyId !== null && planId !== '',
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchPlan(companyId ?? '', planId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })
  const plan = query.data?.type === 'ok-single' ? query.data.data : null
  // MFG-PLAN-EDIT: the plan's history, under the same read grant; its last entry is where an edit starts.
  const historyKey = useMemo(
    () => [namespace ?? 'no-context', shell.routeEntryGeneration, 'manufacturing-plan-revisions', planId] as const,
    [namespace, planId, shell.routeEntryGeneration],
  )
  const historyQuery = useQuery({
    queryKey: historyKey,
    enabled: namespace !== null && companyId !== null && planId !== '',
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchPlanRevisions(companyId ?? '', planId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })
  const history = historyQuery.data?.type === 'ok-single' ? historyQuery.data.data : null

  useEffect(() => () => {
    generation.current += 1
  }, [])

  const planProcess = plan?.process ?? ''
  const allowed = useCallback((kind: PlanLifecycleSnapshot['kind']) =>
    kind === 'approve' || kind === 'reject' ? canApprove
      : kind === 'cancel' ? canCancel
        : kind === 'revise' || kind === 'due-date' || kind === 'sales-order-link' ? canEdit : canCreateOrder,
  [canApprove, canCancel, canCreateOrder, canEdit])

  const refreshPlan = useCallback(async (expectation: RefreshExpectation) => {
    const security = boundary.capture()
    const refreshed = await fetchPlan(companyId ?? '', planId)
    if (refreshed.type === 'http' && (refreshed.status === 401 || refreshed.status === 403)) {
      boundary.report(refreshed.status, security)
    }
    const fresh = refreshed.type === 'ok-single' ? refreshed.data : null
    const isCurrent = fresh?.planId === planId && fresh.companyId === companyId
    if (isCurrent && expectation.kind === 'approved' && fresh.status === 'Approved' && fresh.version === expectation.approved.version) {
      queryClient.setQueryData(queryKey, refreshed)
      setAttempt({ phase: 'applied', message: PLAN_DETAIL_TEXT.approvedRefreshed })
      return
    }
    if (isCurrent && expectation.kind === 'revised' && fresh.status === expectation.revised.status && fresh.requiresReapproval === expectation.revised.requiresReapproval && fresh.version === expectation.revised.version) {
      // The history is read again too: the reopened plan shows the change and where it came from.
      queryClient.setQueryData(queryKey, refreshed)
      await queryClient.invalidateQueries({ queryKey: historyKey })
      setAttempt({ phase: 'applied', message: PLAN_EDIT_TEXT.applied(fresh.version) })
      return
    }
    if (isCurrent && expectation.kind === 'rejected' && fresh.status === 'Draft' && fresh.version === expectation.rejected.version) {
      queryClient.setQueryData(queryKey, refreshed)
      await queryClient.invalidateQueries({ queryKey: historyKey })
      setAttempt({ phase: 'applied', message: PLAN_DETAIL_TEXT.rejectedRefreshed })
      return
    }
    if (isCurrent && expectation.kind === 'cancelled' && fresh.status === 'Cancelled' && fresh.version === expectation.cancelled.version) {
      queryClient.setQueryData(queryKey, refreshed)
      await queryClient.invalidateQueries({ queryKey: historyKey })
      setAttempt({ phase: 'applied', message: PLAN_DETAIL_TEXT.cancelledRefreshed })
      return
    }
    if (isCurrent && expectation.kind === 'due-dated' && fresh.version === expectation.dueDated.version
      && fresh.dueDateRevision === expectation.dueDated.dueDateRevision
      && fresh.requestedDueDate === expectation.dueDated.requestedDueDate) {
      queryClient.setQueryData(queryKey, refreshed)
      setAttempt({
        phase: 'applied',
        message: fresh.requestedDueDate === null ? DUE_DATE_TEXT.clearedRefreshed : DUE_DATE_TEXT.setRefreshed,
      })
      return
    }
    if (isCurrent && expectation.kind === 'sales-linked' && fresh.version === expectation.linked.version
      && fresh.salesOrderLinkRevision === expectation.linked.salesOrderLinkRevision
      && samePlanSalesOrderLine(fresh.salesOrderLink, expectation.linked.salesOrderLink)) {
      queryClient.setQueryData(queryKey, refreshed)
      setAttempt({
        phase: 'applied',
        message: fresh.salesOrderLink === null ? SALES_ORDER_LINK_TEXT.removedRefreshed : SALES_ORDER_LINK_TEXT.linkedRefreshed,
      })
      return
    }
    if (isCurrent && expectation.kind === 'conflict') {
      queryClient.setQueryData(queryKey, refreshed)
      await queryClient.invalidateQueries({ queryKey: historyKey })
      setAttempt({ phase: 'failed', message: PLAN_DETAIL_TEXT.conflictRefreshed(expectation.failure) })
      return
    }
    setAttempt({
      phase: 'refresh-needed',
      refresh: expectation,
      message: expectation.kind === 'approved'
        ? PLAN_DETAIL_TEXT.approvedRefreshPending
        : expectation.kind === 'revised'
          ? PLAN_EDIT_TEXT.appliedRefreshPending
          : expectation.kind === 'rejected'
            ? PLAN_DETAIL_TEXT.rejectedRefreshPending
            : expectation.kind === 'cancelled'
              ? PLAN_DETAIL_TEXT.cancelledRefreshPending
              : expectation.kind === 'due-dated'
                ? DUE_DATE_TEXT.refreshPending
                : expectation.kind === 'sales-linked'
                ? SALES_ORDER_LINK_TEXT.refreshPending
                : PLAN_DETAIL_TEXT.conflictRefreshPending(expectation.failure),
    })
  }, [boundary, companyId, historyKey, planId, queryClient, queryKey])

  const send = useCallback(async (pending: PendingPlanLifecycle) => {
    if (companyId === null || actorId === null || inFlight.current) return
    if (pending.companyId !== companyId || pending.actorId !== actorId || pending.planId !== planId) return
    if (!allowed(pending.snapshot.kind)) return
    const reservation = reservePendingPlanLifecycle(storeKey, pending)
    if (reservation.type === 'occupied') {
      const held = reservation.pending
      setAttempt({ phase: 'unknown', pending: held, message: unknownText(held.snapshot.kind) })
      return
    }
    if (reservation.type === 'unreadable') {
      setAttempt({ phase: 'blocked', message: sessionBinding === null ? NO_SESSION_TEXT : BLOCKED_TEXT })
      return
    }
    if (reservation.type === 'not-durable') {
      setAttempt({ phase: 'failed', message: NOT_DURABLE_TEXT })
      return
    }
    inFlight.current = true
    setAllocationShortfall(null)
    const commandGeneration = ++generation.current
    setAttempt({ phase: 'sending', pending })
    const security = boundary.capture()
    const outcome = pending.snapshot.kind === 'approve'
      ? await approvePlan(companyId, planId, pending.snapshot)
      : pending.snapshot.kind === 'reject'
        ? await rejectPlan(companyId, planId, pending.snapshot)
        : pending.snapshot.kind === 'cancel'
          ? await cancelPlan(companyId, planId, pending.snapshot)
          : pending.snapshot.kind === 'revise'
            ? await revisePlan(companyId, planId, pending.snapshot)
            : pending.snapshot.kind === 'due-date'
              ? await changePlanDueDate(companyId, planId, pending.snapshot)
              : pending.snapshot.kind === 'sales-order-link'
              ? await changePlanSalesOrderLink(companyId, planId, pending.snapshot)
              : await createOrder(companyId, planId, pending.snapshot)
    if (commandGeneration !== generation.current) return
    inFlight.current = false
    if (outcome.type === 'failed' && (outcome.status === 401 || outcome.status === 403)) {
      boundary.report(outcome.status, security)
    }
    if (outcome.type === 'unknown') {
      setAttempt({ phase: 'unknown', pending, message: unknownText(pending.snapshot.kind) })
      return
    }
    releasePendingPlanLifecycle(storeKey, pending.snapshot.idempotencyKey)
    if (outcome.type === 'failed') {
      setAllocationShortfall(outcome.planAllocationShortfall ?? null)
      const message = failureText(pending.snapshot.kind, outcome, planProcess)
      if (outcome.status === 409) {
        // A stale edit is not continued on stale content: the form closes and reopens from the re-read plan.
        if (pending.snapshot.kind === 'revise') setEditing(false)
        await refreshPlan({ kind: 'conflict', failure: message })
        return
      }
      setAttempt({ phase: 'failed', message })
      return
    }
    if (pending.snapshot.kind === 'approve') {
      await refreshPlan({ kind: 'approved', approved: outcome.resource as ProductionPlanView })
      return
    }
    if (pending.snapshot.kind === 'reject' || pending.snapshot.kind === 'cancel') {
      setDecision(null)
      setReasonText('')
      await refreshPlan(pending.snapshot.kind === 'reject'
        ? { kind: 'rejected', rejected: outcome.resource as ProductionPlanView }
        : { kind: 'cancelled', cancelled: outcome.resource as ProductionPlanView })
      return
    }
    if (pending.snapshot.kind === 'due-date') {
      await refreshPlan({ kind: 'due-dated', dueDated: outcome.resource as ProductionPlanView })
      return
    }
    if (pending.snapshot.kind === 'sales-order-link') {
      await refreshPlan({ kind: 'sales-linked', linked: outcome.resource as ProductionPlanView })
      return
    }
    if (pending.snapshot.kind === 'revise') {
      setEditing(false)
      await refreshPlan({ kind: 'revised', revised: outcome.resource as ProductionPlanView })
      return
    }
    const orderId = pending.snapshot.orderId
    if (canOpenOrder) {
      navigate(orderDetailPath(orderId))
      return
    }
    setAttempt({
      phase: 'applied',
      orderId,
      message: outcome.replayed
        ? PLAN_DETAIL_TEXT.orderReplayed
        : PLAN_DETAIL_TEXT.orderCreated,
    })
  }, [actorId, allowed, boundary, canOpenOrder, companyId, navigate, planId, planProcess, refreshPlan, sessionBinding, storeKey])

  const start = (snapshot: PlanLifecycleSnapshot) => {
    if (companyId === null || actorId === null) return
    void send({ actorId, companyId, planId, snapshot })
  }

  if (companyId === null || namespace === null) {
    return (
      <main className={styles.page}>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={PLAN_DETAIL_TEXT.contextSubject} />
      </main>
    )
  }
  if (plan === null) {
    const state: RemoteViewState<unknown> =
      query.data === undefined
        ? { kind: 'initial-loading' }
        : (classifyOutcome(query.data) as RemoteViewState<unknown>)
    return (
      <main className={styles.page}>
        <StateBlock state={state} subject={PLAN_DETAIL_TEXT.subject} onRetry={() => void query.refetch()} />
      </main>
    )
  }

  const busy = attempt.phase === 'sending'
  const blocked = attempt.phase === 'blocked'
  const unresolved = attempt.phase === 'unknown' && allowed(attempt.pending.snapshot.kind)
  // The edit starts from the plan's current content: the last history entry, of exactly the version shown.
  const current = history === null ? null : currentRevision(history)
  const editable = canEdit && (plan.status === 'Draft' || (plan.status === 'Approved' && plan.requiresReapproval === true))
  const editReady = current !== null && (current.planVersion === plan.version || plan.requiresReapproval === true)
  // U2-d (URT-D2): the preparer of the current version may not approve or reject it. A null preparer is unknown, so
  // the controls stay and the server decides (422 manufacturing_plan_self_approval).
  const selfPrepared = plan.preparedBy !== null && actorId !== null
    && plan.preparedBy.toLowerCase() === actorId.toLowerCase()
  const cancellable = (plan.status === 'Draft' || (plan.status === 'Approved' && plan.orderId === null)) && canCancel
  const validReason = decisionReason(reasonText)
  const startRevision = (request: RevisePlanRequest) =>
    start({ kind: 'revise', idempotencyKey: newId(), request })

  return (
    <main className={styles.page} aria-labelledby="manufacturing-plan-heading">
      <header className={styles.header}>
        <div>
          <p className={styles.eyebrow}>{PLAN_FORM_TEXT.eyebrow}</p>
          <h1 id="manufacturing-plan-heading">{PLAN_DETAIL_TEXT.heading}</h1>
        </div>
        <div>
          {canOpenPlanList ? <Link to={planListPath()}>{PLAN_DETAIL_TEXT.backToPlans}</Link> : null}{' '}
          <Link to={orderListPath()}>{PLAN_FORM_TEXT.backToOrders}</Link>
        </div>
      </header>
      <PlanPaintSelectionSummary value={plan.processSpec} />
      <RecordNotesSection recordType="manufacturing-plan" recordId={plan.planId} />
      <dl className={styles.facts}>
        <div><dt>{PLAN_DETAIL_TEXT.plan}</dt><dd className={styles.mono}>{plan.planId}</dd></div>
        <div><dt>{PLAN_DETAIL_TEXT.status}</dt><dd>{PLAN_STATUS_LABEL[plan.status]}</dd></div>
        <div><dt>{PLAN_DETAIL_TEXT.version}</dt><dd>{plan.version}</dd></div>
        <div><dt>{PLAN_FORM_TEXT.workCenter}</dt><dd className={styles.mono}>{plan.workCenterId}</dd></div>
        <div><dt>{PLAN_DETAIL_TEXT.process}</dt><dd>{operationName(plan)}</dd></div>
        {/* U2-b / API-16: the link is what Sales answered when it was made (ids only, no customer name). */}
        <div>
          <dt>{PLAN_DETAIL_TEXT.salesOrderLink}</dt>
          <dd>
            {plan.salesOrderLink === null ? (
              <span className={styles.muted}>{PLAN_DETAIL_TEXT.salesOrderLinkNone}</span>
            ) : (
              <>
                <span className={styles.mono}>{plan.salesOrderLink.salesOrderId}</span>
                {` · ${PLAN_DETAIL_TEXT.salesOrderLinkLine} `}
                <span className={styles.mono}>{plan.salesOrderLink.salesOrderLineId}</span>
                {` · ${PLAN_DETAIL_TEXT.salesOrderLinkRevision} ${plan.salesOrderLink.lineRevision}`}
              </>
            )}
          </dd>
        </div>
        {/* F-010a (URT-D29): the termin a user entered by hand; never computed from line speed or a calendar. */}
        <DueDateFacts plan={plan} />
        <div>
          <dt>{PLAN_DETAIL_TEXT.target}</dt>
          <dd>
            {plan.target === null
              ? PLAN_FORM_TEXT.targetNone
              : `${TARGET_BASIS_LABEL[plan.target.basis] ?? plan.target.basis}: ${plan.target.kg} kg`}
          </dd>
        </div>
      </dl>
      <section aria-labelledby="manufacturing-plan-inputs-heading">
        <h2 id="manufacturing-plan-inputs-heading">{PLAN_DETAIL_TEXT.inputsHeading}</h2>
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <thead><tr><th scope="col">{PLAN_DETAIL_TEXT.rollLabel}</th><th scope="col">{PLAN_FORM_TEXT.plannedKg}</th><th scope="col">{PLAN_DETAIL_TEXT.technicalSource}</th></tr></thead>
            <tbody>
              {plan.inputs.map((input) => (
                <tr key={input.parentRollId}>
                  <th scope="row" className={styles.mono}>{input.parentRollId}</th>
                  <td>{input.plannedKg}</td>
                  <td>
                    {input.technicalSnapshot === null ? (
                      <span className={styles.muted}>{PLAN_DETAIL_TEXT.noTechnicalSnapshot}</span>
                    ) : (
                      <ul>
                        <li>{PLAN_DETAIL_TEXT.product} <span className={styles.mono}>{input.technicalSnapshot.productId}</span> · {PLAN_DETAIL_TEXT.productVersion} {input.technicalSnapshot.productVersion}</li>
                        <li>{PLAN_DETAIL_TEXT.family} {input.technicalSnapshot.family.familyCode} · {input.technicalSnapshot.family.sourceRevision}</li>
                        <li>{PLAN_DETAIL_TEXT.template} {input.technicalSnapshot.template.templateCode} · {input.technicalSnapshot.template.templateVersion}</li>
                        <li>{input.technicalSnapshot.thicknessMm} mm × {input.technicalSnapshot.widthMm} mm</li>
                        {/* The captured nominal length, exactly as stored; it is not a cut-line length. */}
                        <li>
                          {PLAN_DETAIL_TEXT.nominalLength}{' '}
                          {input.technicalSnapshot.lengthMm === null
                            ? <span className={styles.muted}>{PLAN_DETAIL_TEXT.notRecorded}</span>
                            : `${input.technicalSnapshot.lengthMm} mm`}
                        </li>
                        <li>{PLAN_DETAIL_TEXT.kgProfile} {input.technicalSnapshot.unitKg.profileVersion} · {input.technicalSnapshot.effectiveOn}</li>
                      </ul>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      {plan.slittingSpec === null ? null : (
        <section className={styles.commandCard} aria-labelledby="manufacturing-plan-slitting-spec-heading">
          <h2 id="manufacturing-plan-slitting-spec-heading">{PLAN_FORM_TEXT.slitting}</h2>
          <div className={styles.tableWrap}>
            <table className={styles.table}>
              <thead><tr><th scope="col">{PLAN_FORM_TEXT.sequence}</th><th scope="col">{PLAN_DETAIL_TEXT.bandWidth}</th><th scope="col">{CUT_LINE_TEXT.count}</th></tr></thead>
              <tbody>
                {plan.slittingSpec.lines.map((line, index) => (
                  <tr key={`${index}:${line.bandWidthMm}:${line.count}`}>
                    <th scope="row">{index + 1}</th><td>{line.bandWidthMm} mm</td><td>{line.count}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p>{PLAN_DETAIL_TEXT.windingTarget(plan.slittingSpec.windingTargetKg === null ? PLAN_DETAIL_TEXT.none : `${plan.slittingSpec.windingTargetKg} kg`)}</p>
        </section>
      )}

      {plan.cutToLengthSpec === null ? null : (
        // M01.2: the stored cut lines, read-only and in source order (never re-sorted by sequence), so they are seen
        // before an edit or the approval. The line id is the row's stable identity, not its visible content.
        <section className={styles.commandCard} aria-labelledby="manufacturing-plan-cut-to-length-spec-heading">
          <h2 id="manufacturing-plan-cut-to-length-spec-heading">{PLAN_DETAIL_TEXT.cutToLength}</h2>
          <div className={styles.tableWrap}>
            <table className={styles.table}>
              <thead><tr><th scope="col">{PLAN_FORM_TEXT.sequence}</th><th scope="col">{CUT_LINE_TEXT.length}</th><th scope="col">{CUT_LINE_TEXT.count}</th></tr></thead>
              <tbody>
                {plan.cutToLengthSpec.lines.map((line) => (
                  <tr key={line.lineId}>
                    <th scope="row">{line.sequence}</th><td>{line.lengthMm} mm</td><td>{line.count}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      <section className={styles.commandCard} aria-labelledby="manufacturing-stored-plan-calculation-heading">
        <h2 id="manufacturing-stored-plan-calculation-heading">{PLAN_DETAIL_TEXT.calculationHeading}</h2>
        {plan.calculation === null ? (
          <p className={styles.note}>{PLAN_DETAIL_TEXT.noCalculation}</p>
        ) : (
          <PlanCalculationDetails preview={plan.calculation} labelOf={(parentRollId) => parentRollId} />
        )}
      </section>

      {editing && editable && current !== null && editReady && !unresolved && !blocked ? (
        <PlanEditForm
          key={plan.version}
          companyId={companyId}
          plan={plan}
          current={current}
          busy={busy}
          onSubmit={startRevision}
          onCancel={() => setEditing(false)}
        />
      ) : null}

      <section className={styles.commandCard} aria-labelledby="manufacturing-plan-next-heading">
        <h2 id="manufacturing-plan-next-heading">{PLAN_DETAIL_TEXT.nextHeading}</h2>
        {allocationShortfall !== null ? <PlanAllocationShortfallPanel value={allocationShortfall} /> : null}
        {blocked ? (
          <p role="alert" className={styles.error}>{attempt.message}</p>
        ) : unresolved ? (
          <>
            <p role="alert" className={styles.error}>{attempt.message}</p>
            <div className={styles.actions}>
              <Button type="button" onClick={() => void send(attempt.pending)}>
                {PLAN_DETAIL_TEXT.resend}
              </Button>
            </div>
          </>
        ) : attempt.phase === 'refresh-needed' ? (
          <>
            <p role="alert" className={styles.error}>{attempt.message}</p>
            <div className={styles.actions}>
              <Button type="button" onClick={() => void refreshPlan(attempt.refresh)}>
                {PLAN_DETAIL_TEXT.reread}
              </Button>
            </div>
          </>
        ) : (
          <>
            {attempt.phase === 'failed' ? <p role="alert" className={styles.error}>{attempt.message}</p> : null}
            {attempt.phase === 'applied' ? (
              <p role="status" className={styles.success}>
                {attempt.message}{attempt.orderId === undefined ? '' : PLAN_DETAIL_TEXT.orderSuffix(attempt.orderId)}
              </p>
            ) : null}
            {!editing ? (
              <DueDateEditor
                key={`${plan.version}:${plan.dueDateRevision}`}
                namespace={namespace}
                routeEntryGeneration={shell.routeEntryGeneration}
                companyId={companyId}
                plan={plan}
                canChange={canEdit}
                busy={busy}
                sending={busy && attempt.phase === 'sending' && attempt.pending.snapshot.kind === 'due-date'}
                onSubmit={(requestedDueDate) => start({
                  kind: 'due-date',
                  idempotencyKey: newId(),
                  expectedVersion: plan.version,
                  expectedDueDateRevision: plan.dueDateRevision,
                  requestedDueDate,
                })}
              />
            ) : null}
            <PlanSalesCancellationNotice companyId={companyId} plan={plan} />
            {!editing ? (
              <SalesOrderLinkEditor
                key={`link:${plan.version}:${plan.salesOrderLinkRevision}`}
                plan={plan}
                canChange={canEdit}
                busy={busy}
                sending={busy && attempt.phase === 'sending' && attempt.pending.snapshot.kind === 'sales-order-link'}
                onSubmit={(line) => start({
                  kind: 'sales-order-link',
                  idempotencyKey: newId(),
                  expectedVersion: plan.version,
                  expectedLinkRevision: plan.salesOrderLinkRevision,
                  line,
                })}
              />
            ) : null}
            {editable && !editing ? (
              editReady ? (
                <div className={styles.actions}>
                  <Button type="button" disabled={busy} onClick={() => setEditing(true)}>
                    {PLAN_EDIT_TEXT.editButton}
                  </Button>
                </div>
              ) : (
                <p className={styles.note}>
                  {history === null ? PLAN_EDIT_TEXT.historyNotReady : PLAN_EDIT_TEXT.historyStale}
                </p>
              )
            ) : null}
            {plan.status === 'Approved' && canEdit ? <p className={styles.note}>{PLAN_EDIT_TEXT.approvedNote}</p> : null}

            {plan.status === 'Draft' && canApprove && selfPrepared ? (
              <p className={styles.note}>{PLAN_DETAIL_TEXT.selfApprovalNote}</p>
            ) : null}
            {/* URT-D66 (2): the server refuses an approval without a termin; the note only says so beforehand. */}
            {plan.status === 'Draft' && canApprove && !selfPrepared && !editing && plan.requestedDueDate === null ? (
              <p className={styles.note}>{DUE_DATE_TEXT.approvalNeedsTermin}</p>
            ) : null}
            {plan.status === 'Draft' && canApprove && !selfPrepared && !editing ? (
              <div className={styles.actions}>
                <Button
                  type="button"
                  disabled={busy}
                  aria-busy={busy}
                  onClick={() => start({ kind: 'approve', idempotencyKey: newId(), expectedVersion: plan.version })}
                >
                  {busy && attempt.phase === 'sending' && attempt.pending.snapshot.kind === 'approve'
                    ? PLAN_DETAIL_TEXT.approving : PLAN_DETAIL_TEXT.approve}
                </Button>
                <Button type="button" disabled={busy} onClick={() => { setDecision('reject'); setReasonText('') }}>
                  {busy && attempt.phase === 'sending' && attempt.pending.snapshot.kind === 'reject'
                    ? PLAN_DETAIL_TEXT.rejecting : PLAN_DETAIL_TEXT.reject}
                </Button>
              </div>
            ) : null}
            {cancellable && !editing ? (
              <div className={styles.actions}>
                <Button type="button" disabled={busy} onClick={() => { setDecision('cancel'); setReasonText('') }}>
                  {busy && attempt.phase === 'sending' && attempt.pending.snapshot.kind === 'cancel'
                    ? PLAN_DETAIL_TEXT.cancelling : PLAN_DETAIL_TEXT.cancel}
                </Button>
              </div>
            ) : null}
            {decision !== null && !editing && (decision === 'cancel' ? cancellable : plan.status === 'Draft' && canApprove && !selfPrepared) ? (
              <div>
                <label htmlFor="manufacturing-plan-decision-reason">{PLAN_DETAIL_TEXT.reasonLabel}</label>
                <input
                  id="manufacturing-plan-decision-reason"
                  type="text"
                  value={reasonText}
                  maxLength={256}
                  disabled={busy}
                  aria-describedby="manufacturing-plan-decision-hint"
                  onChange={(event) => setReasonText(event.target.value)}
                />
                <p id="manufacturing-plan-decision-hint" className={styles.note}>
                  {reasonText !== '' && validReason === null ? PLAN_DETAIL_TEXT.reasonInvalid : PLAN_DETAIL_TEXT.reasonHint}
                </p>
                <div className={styles.actions}>
                  <Button
                    type="button"
                    disabled={busy || validReason === null}
                    aria-busy={busy}
                    onClick={() => {
                      if (validReason === null) return
                      start({ kind: decision, idempotencyKey: newId(), expectedVersion: plan.version, reason: validReason })
                    }}
                  >
                    {decision === 'reject' ? PLAN_DETAIL_TEXT.rejectConfirm : PLAN_DETAIL_TEXT.cancelConfirm}
                  </Button>
                  <Button type="button" disabled={busy} onClick={() => { setDecision(null); setReasonText('') }}>
                    {PLAN_DETAIL_TEXT.dismiss}
                  </Button>
                </div>
              </div>
            ) : null}
            {plan.status === 'Cancelled' ? (
              <p className={styles.note}>
                {PLAN_DETAIL_TEXT.cancelledReadOnly}
                {plan.cancellation === null ? '' : ` ${PLAN_DETAIL_TEXT.cancelledBy}: ${plan.cancellation.reason}`}
              </p>
            ) : null}
            {plan.rejections.length === 0 ? null : (
              <div>
                <h3>{PLAN_DETAIL_TEXT.rejectionsHeading}</h3>
                <ul>
                  {plan.rejections.map((rejection) => (
                    <li key={rejection.number}>
                      {PLAN_DETAIL_TEXT.rejectionLine(rejection.number, rejection.reason, rejection.planVersion)}
                    </li>
                  ))}
                </ul>
              </div>
            )}
            {companyId !== null && namespace !== null ? <PlanQueuePanel
              key={`${namespace}:${companyId}:${plan.planId}:${plan.version}`} companyId={companyId} planId={plan.planId}
              planVersion={plan.version} namespace={namespace} canApprove={canApprove && !busy && plan.status !== 'Cancelled'}
              canReorder={hasCapability(shell, MANUFACTURING_CAPABILITY.planReorder) && !busy}
              onChanged={() => { void queryClient.invalidateQueries({ queryKey: [namespace, shell.routeEntryGeneration,
                'manufacturing-plan-due-date-suggestion', plan.planId] }) }} /> : null}
            {plan.status === 'Approved' && companyId !== null && namespace !== null ? (
              <PlanReapprovalSection plan={plan} companyId={companyId} namespace={namespace}
                canApprove={canApprove && !selfPrepared && !busy}
                onApplied={(approved) => refreshPlan({ kind: 'approved', approved })} />
            ) : null}
            {plan.status === 'Approved' && !plan.requiresReapproval && canCreateOrder ? (
              <div className={styles.actions}>
                <Button
                  type="button"
                  disabled={busy}
                  aria-busy={busy}
                  onClick={() => start({ kind: 'create-order', idempotencyKey: newId(), orderId: newId() })}
                >
                  {busy ? PLAN_DETAIL_TEXT.creatingOrder : PLAN_DETAIL_TEXT.createOrder}
                </Button>
              </div>
            ) : null}
            {plan.status === 'Approved' && !canCreateOrder ? (
              <p className={styles.note}>{PLAN_DETAIL_TEXT.approvedReadOnly}</p>
            ) : null}
            {plan.status === 'Draft' && !canApprove && !canEdit ? (
              <p className={styles.note}>{PLAN_DETAIL_TEXT.draftReadOnly}</p>
            ) : null}
          </>
        )}
      </section>

      {history === null ? (
        historyQuery.data !== undefined && historyQuery.data.type !== 'ok-single' ? (
          <p className={styles.muted} role="status">{PLAN_EDIT_TEXT.historyUnreadable}</p>
        ) : null
      ) : <PlanHistory history={history} />}
    </main>
  )
}
