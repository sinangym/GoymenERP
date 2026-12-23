/**
 * One production order: each parent roll's mass balance, and — for a holder of the
 * facts capability — the currently authorized fact forms (MFG-UI card, coordinator-approved).
 *
 * A technical, functional sub-view (card D1): published on the server since MFG-UI-F (#349,
 * after the `mfg` browser acceptance), and not a locked visual reference for the canonical
 * production screens (PR-09/13/14/15 are `DECISION_ONLY_REFERENCE_MISSING`).
 *
 * THE RULES THAT SHAPE THIS FILE
 *
 *  - The table is always the server's READ. A command's 200 body is the order as that
 *    command first saw it, and a replay repeats it verbatim; so after an accepted fact
 *    the order is re-read, and nothing is predicted locally (no `version + 1`, no sums).
 *  - Kilograms stay text end to end (Ö2). The client checks only the plain-decimal
 *    grammar; the company's kilogram profile decides the scale on the server, which
 *    refuses — never rounds — more decimals.
 *  - The unexplained difference is shown with its sign and is never called fire; the
 *    cost is a status ("Hesaplanmadı"), never 0.
 *  - A fact whose outcome is unknown freezes the forms until it is re-sent unchanged
 *    (./factAttempt.ts, ./pendingFactStore.ts).
 *  - Without `manufacturing.orders.facts` no form is drawn (card D3), and without
 *    `manufacturing.orders.close` no close button is drawn; the server enforces either way.
 *  - The close (MFG-ORD) sends the version this screen read, under its own frozen key. Settings supplies the
 *    tolerance; this screen supplies no percentage. A dedicated capability may answer the server's exception
 *    requirement with a frozen reason, while unexplained mass remains a missing fact.
 */

import { MassBalanceExplanationToggle } from './CalculationExplanationPanels'
import { useCallback, useEffect, useReducer, useRef, useState } from 'react'
import { useQueries, useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router'
import {
  fetchManufacturingOutputLocations,
  fetchManufacturingOutputProducts,
  fetchMassBalance,
  fetchOrder,
} from './api'
import {
  ORDER_DUE_DATE_CHANGED,
  changeOrderDueDate,
  closeOrder,
  recordFact,
  type FactFailure,
  type FactUnknown,
} from './commandApi'
import { fetchInventoryLabelDetail } from '../inventory/labelDetailApi'
import type { InventoryLabelDetailWithMovementTimeline } from '../inventory/labelDetailContract'
import { INVENTORY_STOCK_POSITIONS_CAPABILITY } from '../inventory/capabilities'
import {
  DEFAULT_OUTPUT_CLASS,
  DEFAULT_REMNANT_CLASSIFICATION,
  FACT_KINDS,
  INVENTORY_OUTPUT_CLASSES,
  OUTPUT_CLASSES,
  REMNANT_CLASSIFICATIONS,
  calendarDate,
  countsPieces,
  isKilogramText,
  outputLineKey,
  parsePieceCount,
  type CloseSnapshot,
  type EngineAnswer,
  type FactKind,
  type FactSnapshot,
  type MassBalanceView,
  type ManufacturingOutputLocationCandidate,
  type ManufacturingOutputProductCandidate,
  type OrderDueDateSnapshot,
  type ProductionOrderView,
  type RemnantClassification,
  type RollBalance,
} from './contract'
import {
  factAttemptReducer,
  initialFactAttempt,
  isUnresolved,
  restoredFactAttempt,
  type FactAttempt,
} from './factAttempt'
import { MANUFACTURING_CAPABILITY } from './capabilities'
import { OrderCostTracePanel } from './OrderCostTracePanel'
import { OutputPieceTable } from './OutputPieceTable'
import { orderRollOwners, rollOwnerOf } from './rollOwner'
import { RollOwnerNotice } from './RollOwnerNotice'
import { ROLL_OWNER_TEXT } from './rollOwnerText'
import { OUTPUT_PIECE_TEXT } from './outputPieceText'
import { OrderCostPanel } from './OrderCostPanel'
import { CostGenerationPanel } from './CostGenerationPanel'
import { OrderUsdCostPanel } from './OrderUsdCostPanel'
import { NonKgInputPanel } from './NonKgInputPanel'
import { OrderLineagePanel } from './OrderLineagePanel'
import { OutputCorrectionSection } from './OutputCorrectionSection'
import { OrderCancelSection } from './OrderCancelSection'
import { OrderReopenSection } from './OrderReopenSection'
import {
  pendingFactKey,
  recallPendingFact,
  releasePendingFact,
  reservePendingFact,
} from './pendingFactStore'
import {
  ACTUAL_UNIT_KG_NOTE,
  APPLIED_DETAIL,
  APPLIED_TITLE,
  CLOSED_ORDER_TEXT,
  CANCELLED_ORDER_TEXT,
  CLOSE_TEXT,
  COST_STATUS_TEXT,
  ENGINE_REFUSED,
  ENGINE_UNAVAILABLE,
  FACT_FORM_TEXT,
  FACT_KIND_HELP,
  FACT_KIND_LABEL,
  KG_FORMAT_ERROR,
  KG_FORMAT_HELP,
  INPUT_INVENTORY_TEXT,
  MASS_BALANCE_HEADING,
  MASS_BALANCE_HELP,
  MASS_BALANCE_TEXT,
  ORDER_DETAIL_TEXT,
  ORDER_STATUS_LABEL,
  OUTPUT_INVENTORY_TEXT,
  OUTPUT_CLASS_LABEL,
  REMAINING_UNAVAILABLE,
  REMNANT_CLASSIFICATION_LABEL,
  REPLAYED_DETAIL,
  REPLAYED_TITLE,
  ROLL_REQUIRED,
  SCRAP_PERCENT_NOTE,
  TARGET_BASIS_LABEL,
  TIME_REQUIRED,
  UNKNOWN_ACTION_HELP,
  closeFailureText,
  engineParameterLabel,
  failureText,
  unknownText,
} from './manufacturingText'
import { ORDER_DUE_DATE_TEXT, orderDueDateFailureText } from './orderDueDateText'
import { INPUT_RETURN_SOURCE_TEXT } from './inputReturnSourceText'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useShellDispatch, useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import styles from './OrderDetailPage.module.css'
import { Button } from '../ui/Button'
import { RecordNotesSection } from '../work/RecordNotesSection'

/** Registered with the shell so a company switch with an unsent fact warns first. */
const DIRTY_SCOPE = 'manufacturing.order.fact'

function newId(): string {
  const webCrypto = globalThis.crypto
  if (typeof webCrypto?.randomUUID === 'function') return webCrypto.randomUUID()
  // Fallback only where randomUUID is missing; still a v4-shaped id the server accepts.
  const hex = Array.from({ length: 32 }, () => Math.floor(Math.random() * 16).toString(16))
  hex[12] = '4'
  hex[16] = ((parseInt(hex[16], 16) & 0x3) | 0x8).toString(16)
  const s = hex.join('')
  return `${s.slice(0, 8)}-${s.slice(8, 12)}-${s.slice(12, 16)}-${s.slice(16, 20)}-${s.slice(20)}`
}

export function OrderDetailPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const { orderId } = useParams()
  // Remounted per context AND per order: a stale render must never put one company's
  // order, or a frozen expectedVersion, under another context.
  return (
    <OrderDetail key={`${namespace ?? 'no-context'}::${orderId ?? ''}`} namespace={namespace} />
  )
}

function OrderDetail({ namespace }: { readonly namespace: string | null }) {
  const [reopenLocked, setReopenLocked] = useState(false)
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const { orderId } = useParams()
  const activeCompanyId = shell.activeContext?.companyId ?? null
  const singleCompanyContext =
    (shell.activeContext?.scopeMode ?? 'single') === 'single' && activeCompanyId !== null
  const canRecord = hasCapability(shell, MANUFACTURING_CAPABILITY.orderFacts)
  const canReadInventoryLabel = hasCapability(shell, INVENTORY_STOCK_POSITIONS_CAPABILITY)
  // A third authority (MFG-ORD): recording a fact never closes an order.
  const canClose = hasCapability(shell, MANUFACTURING_CAPABILITY.orderClose)
  const canApproveCloseException = hasCapability(
    shell,
    MANUFACTURING_CAPABILITY.orderCloseExceptionApprove,
  )
  // URT-D66 (5): the order's termin is changed under the order edit grant, a control of its own.
  const canChangeDueDate = hasCapability(shell, MANUFACTURING_CAPABILITY.orderDueDate)
  // URT-S19 (API-42): the cost trace is read under the reports grant, a control of its own; no write follows from it.
  const canReadCostTrace = hasCapability(shell, MANUFACTURING_CAPABILITY.orderCostTrace)
  // F-009 D6: correcting a recorded output and cancelling the order are authorities of their own, each a control.
  const canCorrectOutput = hasCapability(shell, MANUFACTURING_CAPABILITY.orderOutputCorrection)
  const canCancel = hasCapability(shell, MANUFACTURING_CAPABILITY.orderCancel)
  const storeKey = pendingFactKey(
    shell.sessionEpoch,
    shell.activeContext?.userId ?? null,
    activeCompanyId,
    orderId ?? '',
  )

  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'manufacturing-order', orderId ?? ''],
    enabled: namespace !== null && singleCompanyContext && (orderId ?? '').length > 0,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchOrder(activeCompanyId ?? '', orderId ?? '', signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })

  const refetch = query.refetch
  const refresh = useCallback(async () => {
    await refetch()
  }, [refetch])

  const state = (
    query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })
  ) as RemoteViewState<ProductionOrderView>

  if (!singleCompanyContext) {
    return (
      <Frame>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={ORDER_DETAIL_TEXT.contextSubject} />
      </Frame>
    )
  }

  if (state.kind !== 'ready') {
    return (
      <Frame>
        <StateBlock state={state} subject={ORDER_DETAIL_TEXT.subject} onRetry={() => void query.refetch()} />
        {recallPendingFact(storeKey) !== null ? (
          <div className={styles.noticeWarn} role="alert" data-outcome="outstanding">
            <p className={styles.noticeTitle}>{ORDER_DETAIL_TEXT.outstandingTitle}</p>
            <p>{ORDER_DETAIL_TEXT.outstandingDetail}</p>
          </div>
        ) : null}
      </Frame>
    )
  }

  const order = state.data
  return (
    <Frame>
      <OrderSummary order={order} />
      <RecordNotesSection recordType="manufacturing-order" recordId={order.orderId} />
      <RollTable rolls={order.rolls} />
      <OutputPieceTable outputs={order.outputPieces} />
      <MassBalancePanel
        namespace={namespace ?? 'no-context'}
        routeEntryGeneration={shell.routeEntryGeneration}
        companyId={activeCompanyId ?? ''}
        orderId={order.orderId}
        orderVersion={order.version}
      />
      {canReadCostTrace ? (
        <OrderCostTracePanel
          namespace={namespace ?? 'no-context'}
          routeEntryGeneration={shell.routeEntryGeneration}
          companyId={activeCompanyId ?? ''}
          orderId={order.orderId}
          orderVersion={order.version}
        />
      ) : null}
      {/* URT-S17 (SAT-D317): the recorded production cost, under the same control (order read + reports read). */}
      {canReadCostTrace ? (
        <OrderCostPanel
          namespace={namespace ?? 'no-context'}
          routeEntryGeneration={shell.routeEntryGeneration}
          companyId={activeCompanyId ?? ''}
          orderId={order.orderId}
          orderVersion={order.version}
        />
      ) : null}
      {canReadCostTrace && order.status === 'Closed' ? <OrderUsdCostPanel namespace={namespace ?? 'no-context'} routeEntryGeneration={shell.routeEntryGeneration}
        companyId={activeCompanyId ?? ''} orderId={order.orderId} orderVersion={order.version} /> : null}
      {canReadCostTrace && (order.status === 'Closed' || (order.reopenings?.length ?? 0) > 0) ? <CostGenerationPanel key={`${namespace}:${order.orderId}`} namespace={namespace ?? 'no-context'}
        routeEntryGeneration={shell.routeEntryGeneration}
        companyId={activeCompanyId ?? ''} orderId={order.orderId} orderVersion={order.version} closed={order.status === 'Closed'}
        canRecognize={canClose && !reopenLocked} onRefresh={refresh} /> : null}
      <OrderLineagePanel
        namespace={namespace ?? 'no-context'}
        routeEntryGeneration={shell.routeEntryGeneration}
        companyId={activeCompanyId ?? ''}
        orderId={order.orderId}
        orderVersion={order.version}
      />
      <NonKgInputPanel key={`${namespace}:${order.orderId}:non-kg`} namespace={namespace ?? 'no-context'} routeEntryGeneration={shell.routeEntryGeneration}
        companyId={activeCompanyId ?? ''} orderId={order.orderId} orderVersion={order.version}
        canRecord={canRecord && !reopenLocked && order.status === 'Open'} onRefresh={refresh} />
      {canRecord && !reopenLocked ? (
        <FactSection
          order={order}
          namespace={namespace ?? 'no-context'}
          routeEntryGeneration={shell.routeEntryGeneration}
          companyId={activeCompanyId ?? ''}
          canReadInventoryLabel={canReadInventoryLabel}
          storeKey={storeKey}
          refreshing={query.isFetching}
          onRefresh={refresh}
        />
      ) : null}
      {canCorrectOutput && !reopenLocked ? (
        <OutputCorrectionSection
          order={order}
          namespace={namespace ?? 'no-context'}
          routeEntryGeneration={shell.routeEntryGeneration}
          companyId={activeCompanyId ?? ''}
          canReadInventoryLabel={canReadInventoryLabel}
          pendingKey={storeKey}
          onRefresh={refresh}
        />
      ) : null}
      {canChangeDueDate && !reopenLocked ? (
        <OrderDueDateSection
          key={`${order.orderId}:${order.dueDateRevision}`}
          order={order}
          companyId={activeCompanyId ?? ''}
          onRefresh={refresh}
        />
      ) : null}
      {canClose && !reopenLocked ? (
        <CloseSection
          order={order}
          companyId={activeCompanyId ?? ''}
          canApproveException={canApproveCloseException}
          onRefresh={refresh}
        />
      ) : null}
      {canCancel && !reopenLocked ? (
        <OrderCancelSection order={order} companyId={activeCompanyId ?? ''} onRefresh={refresh} />
      ) : null}
      <OrderReopenSection key={`${namespace}:${order.orderId}`} order={order} companyId={activeCompanyId ?? ''}
        namespace={namespace ?? 'no-context'} allowed={hasCapability(shell, MANUFACTURING_CAPABILITY.orderReopen)}
        blocked={query.isFetching || recallPendingFact(storeKey) !== null} onRefresh={refresh} onLocked={setReopenLocked} />
    </Frame>
  )
}

/**
 * GDC-BAL/1 (BAL slice 2): the order through the one mass-balance calculator the close uses, read from its own GET.
 * Keyed by the order's VERSION, so every re-read of the order after an accepted fact reads the balance again — the
 * figures are the server's, never summed here. BAL-004 / BAL-006 show the engine's own answer: while the order cannot
 * supply their inputs they say "Hesaplanamıyor" and name the inputs, never a 0 or an estimate.
 */
function MassBalancePanel({
  namespace,
  routeEntryGeneration,
  companyId,
  orderId,
  orderVersion,
}: {
  readonly namespace: string
  readonly routeEntryGeneration: number
  readonly companyId: string
  readonly orderId: string
  readonly orderVersion: number
}) {
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace, routeEntryGeneration, 'manufacturing-mass-balance', orderId, orderVersion],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchMassBalance(companyId, orderId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })
  const state = (
    query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })
  ) as RemoteViewState<MassBalanceView>

  return (
    <section aria-labelledby="mfg-balance-heading" className={styles.section} data-testid="mass-balance">
      <h2 id="mfg-balance-heading">{MASS_BALANCE_HEADING}</h2>
      <p className={styles.help}>{MASS_BALANCE_HELP}</p>
      {state.kind !== 'ready' ? (
        <StateBlock state={state} subject={MASS_BALANCE_TEXT.subject} onRetry={() => void query.refetch()} />
      ) : (
        <>
          <p className={styles.help} data-testid="mass-balance-formula">
            {state.data.formulaVersion}
          </p>
          <div className={styles.tableWrap}>
            <table className={styles.table}>
              <thead>
                <tr>
                  <th scope="col">{MASS_BALANCE_TEXT.parentRoll}</th>
                  <th scope="col">{MASS_BALANCE_TEXT.actualInput}</th>
                  <th scope="col">{MASS_BALANCE_TEXT.accounted}</th>
                  <th scope="col">{MASS_BALANCE_TEXT.difference}</th>
                  <th scope="col">{MASS_BALANCE_TEXT.reconciliation}</th>
                  <th scope="col">{MASS_BALANCE_TEXT.scrapPercent}</th>
                  <th scope="col">{MASS_BALANCE_TEXT.actualUnitKg}</th>
                </tr>
              </thead>
              <tbody>
                {state.data.rolls.map((roll) => (
                  <tr key={roll.parentRollId} data-balance-roll={roll.parentRollId}>
                    <th scope="row" className={styles.mono}>
                      {roll.parentRollId}
                    </th>
                    <td>{roll.difference.actualInputKg}</td>
                    <td>{roll.difference.accountedKg}</td>
                    <td>
                      <span data-testid="mass-difference">{roll.difference.differenceKg}</span>{' '}
                      {/* WP11: the server's own BAL-003 steps behind this difference, read only when asked for. */}
                      <MassBalanceExplanationToggle parentRollId={roll.parentRollId}
                        context={{ namespace, routeEntryGeneration, companyId, orderId, orderVersion: state.data.version }} />
                    </td>
                    <td>
                      <span
                        className={roll.difference.isFullyAccounted ? styles.badgeBalanced : styles.badgeDifference}
                        data-accounted={roll.difference.isFullyAccounted ? 'yes' : 'no'}
                      >
                        {roll.difference.isFullyAccounted ? ORDER_DETAIL_TEXT.balanced : ORDER_DETAIL_TEXT.different}
                      </span>
                    </td>
                    <td data-testid="scrap-percent">
                      <EngineAnswerCell answer={roll.scrapPercent} />
                    </td>
                    <td data-testid="actual-unit-kg">
                      <EngineAnswerCell answer={roll.actualUnitKg} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p className={styles.help}>{SCRAP_PERCENT_NOTE}</p>
          <p className={styles.help}>{ACTUAL_UNIT_KG_NOTE}</p>
        </>
      )}
    </section>
  )
}

/**
 * The close (MFG-ORD), a control of this screen for a holder of `manufacturing.orders.close`.
 *
 *  - The server selects the exact Settings tolerance. This screen never supplies a percentage. Only a holder
 *    of the separate exception capability can answer `manufacturing_closure_approval_required`, and must give
 *    a reason. An unexplained difference remains a missing fact and never enters that approval path.
 *  - The version sent is the one this screen READ. The attempt is frozen once — key and version
 *    together — so a re-send of an unknown outcome is the same command (ADR-011), never a second
 *    close. A new attempt is a new key.
 *  - After an accepted (or replayed) close the order is re-read; nothing is predicted locally.
 */
function CloseSection({
  order,
  companyId,
  canApproveException,
  onRefresh,
}: {
  readonly order: ProductionOrderView
  readonly companyId: string
  readonly canApproveException: boolean
  readonly onRefresh: () => Promise<void>
}) {
  const [attempt, setAttempt] = useState<CloseAttempt>({ phase: 'idle' })
  const [exceptionReason, setExceptionReason] = useState('')
  const [exceptionError, setExceptionError] = useState<string | null>(null)

  const send = async (snapshot: CloseSnapshot) => {
    setAttempt({ phase: 'sending', snapshot })
    const outcome = await closeOrder(companyId, order.orderId, snapshot)
    if (outcome.type === 'applied') {
      setAttempt({ phase: 'applied', replayed: outcome.replayed })
      await onRefresh()
      return
    }
    if (outcome.type === 'failed') {
      if (
        canApproveException &&
        outcome.failure.kind === 'rule' &&
        outcome.failure.code === 'manufacturing_closure_approval_required'
      ) {
        setExceptionReason('')
        setExceptionError(null)
        setAttempt({ phase: 'approval-required' })
        return
      }
      setAttempt({ phase: 'refused', failure: outcome.failure })
      // The order moved on, or another writer committed: the screen reads it again so the next
      // decision is taken on the current figures.
      if (outcome.failure.kind === 'version-conflict' || outcome.failure.kind === 'concurrent-change') {
        await onRefresh()
      }
      return
    }
    setAttempt({ phase: 'unknown', snapshot, unknown: outcome.unknown })
  }

  const approveException = () => {
    const reason = exceptionReason.trim()
    if (reason.length === 0) {
      setExceptionError(CLOSE_TEXT.exceptionReasonRequired)
      return
    }

    setExceptionError(null)
    void send({ idempotencyKey: newId(), expectedVersion: order.version, exceptionReason: reason })
  }

  return (
    <section aria-labelledby="mfg-close-heading" className={styles.section} data-testid="order-close">
      <h2 id="mfg-close-heading">{CLOSE_TEXT.heading}</h2>
      <p className={styles.help}>{CLOSE_TEXT.help}</p>
      {order.status !== 'Open' ? (
        <p className={styles.help} data-testid="order-already-closed">
          {order.status === 'Cancelled' ? CANCELLED_ORDER_TEXT : CLOSED_ORDER_TEXT}
          {order.closedAtUtc !== null ? ` ${CLOSE_TEXT.closedAt}: ${order.closedAtUtc}` : ''}
        </p>
      ) : attempt.phase === 'confirming' ? (
        <div className={styles.actions}>
          <p role="alert">{CLOSE_TEXT.confirmQuestion}</p>
          <Button
            type="button"
            onClick={() => void send({ idempotencyKey: newId(), expectedVersion: order.version })}
          >
            {CLOSE_TEXT.confirm}
          </Button>
          <Button type="button" onClick={() => setAttempt({ phase: 'idle' })}>
            {CLOSE_TEXT.cancel}
          </Button>
        </div>
      ) : attempt.phase === 'approval-required' ? (
        <div className={styles.section} data-testid="close-exception-approval">
          <h3>{CLOSE_TEXT.exceptionHeading}</h3>
          <p className={styles.help}>{CLOSE_TEXT.exceptionHelp}</p>
          <div className={styles.form}>
            <div className={styles.control}>
              <label htmlFor="mfg-close-exception-reason">{CLOSE_TEXT.exceptionReason}</label>
              <textarea
                id="mfg-close-exception-reason"
                value={exceptionReason}
                maxLength={256}
                rows={3}
                onChange={(event) => {
                  setExceptionReason(event.target.value)
                  setExceptionError(null)
                }}
              />
            </div>
          </div>
          {exceptionError === null ? null : <p role="alert">{exceptionError}</p>}
          <div className={styles.actions}>
            <Button type="button" onClick={approveException}>{CLOSE_TEXT.exceptionConfirm}</Button>
            <Button type="button" onClick={() => setAttempt({ phase: 'idle' })}>{CLOSE_TEXT.cancel}</Button>
          </div>
        </div>
      ) : attempt.phase === 'unknown' ? (
        <div className={styles.actions}>
          <Button type="button" onClick={() => void send(attempt.snapshot)}>
            {CLOSE_TEXT.resend}
          </Button>
        </div>
      ) : (
        <div className={styles.actions}>
          <Button
            type="button"
            onClick={() => setAttempt({ phase: 'confirming' })}
            disabled={attempt.phase === 'sending'}
            aria-busy={attempt.phase === 'sending'}
          >
            {attempt.phase === 'sending' ? CLOSE_TEXT.sending : CLOSE_TEXT.action}
          </Button>
        </div>
      )}
      {attempt.phase === 'applied' ? (
        <div className={styles.noticeOk} role="status" data-outcome={attempt.replayed ? 'replayed' : 'applied'}>
          <p className={styles.noticeTitle}>
            {attempt.replayed ? CLOSE_TEXT.replayedTitle : CLOSE_TEXT.appliedTitle}
          </p>
          <p>{attempt.replayed ? CLOSE_TEXT.replayedDetail : CLOSE_TEXT.appliedDetail}</p>
        </div>
      ) : null}
      {attempt.phase === 'refused' ? (
        <div className={styles.noticeError} role="alert" data-outcome="refused">
          <p className={styles.noticeTitle}>{CLOSE_TEXT.refusedTitle}</p>
          <p data-testid="close-refusal">{closeFailureText(attempt.failure)}</p>
        </div>
      ) : null}
      {attempt.phase === 'unknown' ? (
        <div className={styles.noticeWarn} role="alert" data-outcome="unknown">
          <p className={styles.noticeTitle}>{CLOSE_TEXT.unknownTitle}</p>
          <p>{unknownText(attempt.unknown)}</p>
          <p>{CLOSE_TEXT.unknownHelp}</p>
        </div>
      ) : null}
    </section>
  )
}

/**
 * URT-D66 (3): the order's own termin, a control of this screen for a holder of `manufacturing.orders.write`.
 *
 *  - The day is typed by the user; nothing here computes or compares it against "today". The server refuses a day earlier
 *    than the Europe/Istanbul business day (`manufacturing_due_date_in_past`), a closed order and a no-change request.
 *  - The termin revision sent is the one this screen READ; the attempt is frozen once (key, revision and day together),
 *    so a re-send of an unknown outcome is the same command. A new attempt is a new key.
 *  - After an accepted (or replayed) change, or a moved termin, the order is re-read; the plan's termin is never touched.
 *  - The section is keyed by the termin revision: a re-read with a new revision starts it afresh, and an outcome notice
 *    that belongs to the earlier revision is kept above it by the parent's re-read only through the summary.
 */
function OrderDueDateSection({
  order,
  companyId,
  onRefresh,
}: {
  readonly order: ProductionOrderView
  readonly companyId: string
  readonly onRefresh: () => Promise<void>
}) {
  const [attempt, setAttempt] = useState<OrderDueDateAttempt>({ phase: 'idle' })
  const [value, setValue] = useState(order.dueDate ?? '')

  const send = async (snapshot: OrderDueDateSnapshot) => {
    setAttempt({ phase: 'sending', snapshot })
    const outcome = await changeOrderDueDate(companyId, order.orderId, snapshot)
    if (outcome.type === 'applied') {
      setAttempt({ phase: 'applied', replayed: outcome.replayed })
      await onRefresh()
      return
    }
    if (outcome.type === 'failed') {
      setAttempt({ phase: 'refused', failure: outcome.failure })
      if (outcome.failure.kind === 'concurrent-change'
        || (outcome.failure.kind === 'rule' && outcome.failure.code === ORDER_DUE_DATE_CHANGED)) {
        await onRefresh()
      }
      return
    }
    setAttempt({ phase: 'unknown', snapshot, unknown: outcome.unknown })
  }

  const trimmed = value.trim()
  const valid = calendarDate(trimmed)
  const unchanged = valid && trimmed === order.dueDate
  const sending = attempt.phase === 'sending'
  const hintId = 'mfg-order-due-date-hint'

  return (
    <section aria-labelledby="mfg-order-due-date-heading" className={styles.section} data-testid="order-due-date">
      <h2 id="mfg-order-due-date-heading">{ORDER_DUE_DATE_TEXT.heading}</h2>
      <p className={styles.help}>{ORDER_DUE_DATE_TEXT.help}</p>
      {order.status !== 'Open' ? (
        <p className={styles.help} data-testid="order-due-date-closed">{ORDER_DUE_DATE_TEXT.closedReadOnly}</p>
      ) : attempt.phase === 'unknown' ? (
        <div className={styles.actions}>
          <Button type="button" onClick={() => void send(attempt.snapshot)}>
            {ORDER_DUE_DATE_TEXT.resend}
          </Button>
        </div>
      ) : attempt.phase === 'editing' || sending ? (
        <div className={styles.form}>
          <div className={styles.control}>
            <label htmlFor="mfg-order-due-date">{ORDER_DUE_DATE_TEXT.inputLabel}</label>
            <input
              id="mfg-order-due-date"
              type="date"
              value={value}
              disabled={sending}
              aria-invalid={!valid}
              aria-describedby={hintId}
              onChange={(event) => setValue(event.target.value)}
            />
          </div>
          <p id={hintId} className={valid ? styles.help : styles.error}>
            {!valid ? ORDER_DUE_DATE_TEXT.invalid : unchanged ? ORDER_DUE_DATE_TEXT.unchanged : ORDER_DUE_DATE_TEXT.inputHint}
          </p>
          <div className={styles.actions}>
            <Button
              type="button"
              disabled={sending || !valid || unchanged}
              aria-busy={sending}
              onClick={() => {
                if (!valid || unchanged) return
                void send({
                  idempotencyKey: newId(),
                  expectedDueDateRevision: order.dueDateRevision,
                  dueDate: trimmed,
                })
              }}
            >
              {sending ? ORDER_DUE_DATE_TEXT.saving : ORDER_DUE_DATE_TEXT.save}
            </Button>
            <Button type="button" disabled={sending} onClick={() => setAttempt({ phase: 'idle' })}>
              {ORDER_DUE_DATE_TEXT.dismiss}
            </Button>
          </div>
        </div>
      ) : (
        <div className={styles.actions}>
          <Button
            type="button"
            onClick={() => {
              setValue(order.dueDate ?? '')
              setAttempt({ phase: 'editing' })
            }}
          >
            {ORDER_DUE_DATE_TEXT.edit}
          </Button>
        </div>
      )}
      {attempt.phase === 'applied' ? (
        <div className={styles.noticeOk} role="status" data-outcome={attempt.replayed ? 'replayed' : 'applied'}>
          <p className={styles.noticeTitle}>
            {attempt.replayed ? ORDER_DUE_DATE_TEXT.replayedTitle : ORDER_DUE_DATE_TEXT.appliedTitle}
          </p>
          <p>{attempt.replayed ? ORDER_DUE_DATE_TEXT.replayedDetail : ORDER_DUE_DATE_TEXT.appliedDetail}</p>
        </div>
      ) : null}
      {attempt.phase === 'refused' ? (
        <div className={styles.noticeError} role="alert" data-outcome="refused">
          <p className={styles.noticeTitle}>{ORDER_DUE_DATE_TEXT.refusedTitle}</p>
          <p data-testid="order-due-date-refusal">{orderDueDateFailureText(attempt.failure)}</p>
        </div>
      ) : null}
      {attempt.phase === 'unknown' ? (
        <div className={styles.noticeWarn} role="alert" data-outcome="unknown">
          <p className={styles.noticeTitle}>{ORDER_DUE_DATE_TEXT.unknownTitle}</p>
          <p>{unknownText(attempt.unknown)}</p>
          <p>{ORDER_DUE_DATE_TEXT.unknownHelp}</p>
        </div>
      ) : null}
    </section>
  )
}

/** One order termin change on this screen; the snapshot is kept exactly while its outcome is unknown. */
type OrderDueDateAttempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'editing' }
  | { readonly phase: 'sending'; readonly snapshot: OrderDueDateSnapshot }
  | { readonly phase: 'applied'; readonly replayed: boolean }
  | { readonly phase: 'refused'; readonly failure: FactFailure }
  | { readonly phase: 'unknown'; readonly snapshot: OrderDueDateSnapshot; readonly unknown: FactUnknown }

/** One close attempt on this screen; the snapshot is kept exactly while its outcome is unknown. */
type CloseAttempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'confirming' }
  | { readonly phase: 'approval-required' }
  | { readonly phase: 'sending'; readonly snapshot: CloseSnapshot }
  | { readonly phase: 'applied'; readonly replayed: boolean }
  | { readonly phase: 'refused'; readonly failure: FactFailure }
  | { readonly phase: 'unknown'; readonly snapshot: CloseSnapshot; readonly unknown: FactUnknown }

function EngineAnswerCell({ answer }: { readonly answer: EngineAnswer }) {
  if (answer.outcome === 'Computed') return <span data-outcome="computed">{answer.value}</span>
  if (answer.outcome === 'Unavailable') {
    return (
      <span data-outcome="unavailable">
        {ENGINE_UNAVAILABLE} {answer.missingParameters.map((name) => engineParameterLabel(name)).join(', ')}
      </span>
    )
  }
  return (
    <span data-outcome="refused">
      {ENGINE_REFUSED} {answer.refusalCode}
      {answer.refusedParameter !== null ? ` (${engineParameterLabel(answer.refusedParameter)})` : ''}
    </span>
  )
}

function Frame({ children }: { readonly children: React.ReactNode }) {
  return (
    <section aria-labelledby="mfg-order-heading" className={styles.page}>
      <h1 id="mfg-order-heading">{ORDER_DETAIL_TEXT.heading}</h1>
      {children}
    </section>
  )
}

function OrderSummary({ order }: { readonly order: ProductionOrderView }) {
  const remaining = order.remainingTarget
  return (
    <dl className={styles.card} aria-label={ORDER_DETAIL_TEXT.summary}>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.order}</dt>
        <dd className={styles.mono}>{order.orderId}</dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.status}</dt>
        <dd>
          <span
            className={order.status === 'Open' ? styles.badgeOpen : styles.badgeClosed}
            data-status={order.status}
          >
            {ORDER_STATUS_LABEL[order.status]}
          </span>
        </dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.plan}</dt>
        <dd className={styles.mono}>{order.planId}</dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.workCenter}</dt>
        <dd className={styles.mono}>{order.workCenterId}</dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.process}</dt>
        <dd>{order.process}</dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.target}</dt>
        <dd>
          {order.target === null
            ? ORDER_DETAIL_TEXT.targetUndeclared
            : `${TARGET_BASIS_LABEL[order.target.basis] ?? order.target.basis}: ${order.target.kg} kg`}
        </dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.remainingTarget}</dt>
        <dd data-testid="remaining-target">
          {remaining.basis === null
            ? REMAINING_UNAVAILABLE
            : ORDER_DETAIL_TEXT.remaining(remaining.remainingKg, remaining.achievedKg, remaining.targetKg)}
        </dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DUE_DATE_TEXT.label}</dt>
        <dd data-testid="order-due-date-value">
          {order.dueDate === null ? (
            ORDER_DUE_DATE_TEXT.none
          ) : (
            <>
              <span className={styles.mono}>{order.dueDate}</span>
              {` · ${ORDER_DUE_DATE_TEXT.revision} ${order.dueDateRevision}`}
            </>
          )}
          {order.dueDateDiffersFromPlan ? (
            <>
              {' '}
              <span className={styles.badgeDifference} data-testid="order-due-date-differs">
                {ORDER_DUE_DATE_TEXT.differsFromPlan}
              </span>
            </>
          ) : null}
        </dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DUE_DATE_TEXT.planLabel}</dt>
        <dd data-testid="order-plan-due-date">
          {order.planDueDate === null ? ORDER_DUE_DATE_TEXT.none : <span className={styles.mono}>{order.planDueDate}</span>}
        </dd>
      </div>
      <div className={styles.field}>
        <dt>{ORDER_DETAIL_TEXT.cost}</dt>
        <dd data-testid="cost-status">{COST_STATUS_TEXT}</dd>
      </div>
    </dl>
  )
}

function RollTable({ rolls }: { readonly rolls: readonly RollBalance[] }) {
  return (
    <section aria-labelledby="mfg-rolls-heading" className={styles.section}>
      <h2 id="mfg-rolls-heading">{ORDER_DETAIL_TEXT.rollsHeading}</h2>
      <p className={styles.help}>
        {ORDER_DETAIL_TEXT.rollsHelp}
      </p>
      <div className={styles.tableWrap}>
        <table className={styles.table}>
          <thead>
            <tr>
              <th scope="col">{ORDER_DETAIL_TEXT.parentRoll}</th>
              <th scope="col">{ORDER_DETAIL_TEXT.planned}</th>
              <th scope="col">{ORDER_DETAIL_TEXT.issued}</th>
              <th scope="col">{ORDER_DETAIL_TEXT.returned}</th>
              <th scope="col">{ORDER_DETAIL_TEXT.netIssued}</th>
              {OUTPUT_CLASSES.map((outputClass) => (
                <th scope="col" key={outputClass}>
                  {OUTPUT_CLASS_LABEL[outputClass]}
                </th>
              ))}
              <th scope="col">{ORDER_DETAIL_TEXT.workInProgress}</th>
              <th scope="col">{ORDER_DETAIL_TEXT.unexplained}</th>
              <th scope="col">{ORDER_DETAIL_TEXT.reconciliation}</th>
            </tr>
          </thead>
          <tbody>
            {rolls.map((roll) => (
              <tr key={roll.parentRollId} data-roll={roll.parentRollId}>
                <th scope="row" className={styles.mono}>
                  {roll.parentRollId}
                </th>
                <td>{roll.plannedKg}</td>
                <td>{roll.issuedKg}</td>
                <td>{roll.returnedKg}</td>
                <td>{roll.netIssuedKg}</td>
                {OUTPUT_CLASSES.map((outputClass) => (
                  <td key={outputClass}>{roll.outputsKg[outputClass]}</td>
                ))}
                <td>{roll.workInProgressKg}</td>
                <td data-testid="unexplained">{roll.unexplainedKg}</td>
                <td>
                  <span
                    className={roll.isFullyAccounted ? styles.badgeBalanced : styles.badgeDifference}
                    data-accounted={roll.isFullyAccounted ? 'yes' : 'no'}
                  >
                    {roll.isFullyAccounted ? ORDER_DETAIL_TEXT.balanced : ORDER_DETAIL_TEXT.different}
                  </span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}

interface FormValues {
  readonly kind: FactKind
  readonly parentRollId: string
  readonly sourceIssueMovementId: string
  readonly kg: string
  /** `datetime-local` value, read as the browser's local time and sent as UTC. */
  readonly occurredAt: string
  readonly outputClass: '' | (typeof INVENTORY_OUTPUT_CLASSES)[number]
  readonly outputLine: string
  /** URT-S16 (BS-14): sent only when the output class is UsableRemnant. */
  readonly remnantClassification: RemnantClassification
  readonly productId: string
  readonly locationId: string
  readonly labelCode: string
  /** AK-7 (URT-D112): the counted pieces; empty sends none (an uncounted product). */
  readonly pieceCount: string
  readonly heatNumber: string
  readonly coilNumber: string
  readonly requiredDocuments: string
  readonly initialBlock: '' | 'Free' | 'Blocked'
  readonly productSearch: string
  readonly locationSearch: string
}

const EMPTY_FORM: FormValues = {
  kind: 'input-issues',
  parentRollId: '',
  sourceIssueMovementId: '',
  kg: '',
  occurredAt: '',
  // URT-D43 (2): a new output starts as a good product; BS-14: a usable remnant starts as second quality.
  outputClass: DEFAULT_OUTPUT_CLASS,
  outputLine: '',
  remnantClassification: DEFAULT_REMNANT_CLASSIFICATION,
  productId: '',
  locationId: '',
  labelCode: '',
  pieceCount: '',
  heatNumber: '',
  coilNumber: '',
  requiredDocuments: '',
  initialBlock: '',
  productSearch: '',
  locationSearch: '',
}

function formFromSnapshot(snapshot: FactSnapshot): FormValues {
  const at = new Date(snapshot.occurredAtUtc)
  const local = new Date(at.getTime() - at.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
  return {
    kind: snapshot.kind,
    parentRollId: snapshot.parentRollId,
    sourceIssueMovementId: snapshot.kind === 'input-returns' ? (snapshot.sourceIssueMovementId ?? '') : '',
    kg: snapshot.kg,
    occurredAt: local,
    outputClass: snapshot.kind === 'outputs' ? snapshot.outputClass : DEFAULT_OUTPUT_CLASS,
    outputLine: snapshot.kind === 'outputs' && snapshot.outputLine != null ? outputLineKey(snapshot.outputLine) : '',
    remnantClassification: snapshot.kind === 'outputs'
      ? (snapshot.remnantClassification ?? DEFAULT_REMNANT_CLASSIFICATION)
      : DEFAULT_REMNANT_CLASSIFICATION,
    productId: snapshot.kind === 'outputs' ? snapshot.productId : '',
    locationId: snapshot.kind === 'outputs' ? snapshot.locationId : '',
    labelCode: snapshot.kind === 'outputs' ? (snapshot.labelCode ?? '') : '',
    pieceCount: 'pieceCount' in snapshot && snapshot.pieceCount != null ? String(snapshot.pieceCount) : '',
    heatNumber: snapshot.kind === 'outputs' ? (snapshot.heatNumber ?? '') : '',
    coilNumber: snapshot.kind === 'outputs' ? (snapshot.coilNumber ?? '') : '',
    requiredDocuments: snapshot.kind === 'outputs' ? snapshot.requiredDocuments.join('\n') : '',
    initialBlock: snapshot.kind === 'outputs' ? snapshot.initialBlock : '',
    productSearch: '',
    locationSearch: '',
  }
}

function factTiming(value: string): { readonly occurredAtUtc: string; readonly effectiveOn: string } | null {
  const milliseconds = value.length === 0 ? Number.NaN : new Date(value).getTime()
  if (Number.isNaN(milliseconds)) return null
  const occurredAtUtc = new Date(milliseconds).toISOString()
  return { occurredAtUtc, effectiveOn: occurredAtUtc.slice(0, 10) }
}

function cleanOptional(value: string): string | null {
  const cleaned = value.trim()
  return cleaned.length === 0 ? null : cleaned
}

function documents(value: string): readonly string[] {
  return value.split(/\r?\n/).map((item) => item.trim()).filter((item) => item.length > 0)
}

interface OutputOwnershipSnapshot {
  readonly ownerKind: 'Company' | 'Counterparty'
  readonly ownerId: string
  readonly custodianKind: 'Company' | 'Counterparty'
  readonly custodianId: string
}

/**
 * The output's owner/custodian, derived from this order's own immutable input-issue trace, or why it cannot be:
 * the timeline was truncated (`windowFull`), so the trace cannot be proved complete; or the trace is missing or
 * names more than one full position. Only `ready` lets an output be sent.
 */
type IssuedOwnership =
  | { readonly kind: 'ready'; readonly snapshot: OutputOwnershipSnapshot }
  | { readonly kind: 'truncated' }
  | { readonly kind: 'unresolved' }

function issuedOutputOwnership(
  detail: InventoryLabelDetailWithMovementTimeline,
  orderId: string,
): IssuedOwnership {
  if (detail.movementTimeline.windowFull) return { kind: 'truncated' }
  const positions = detail.movementTimeline.entries
    .filter((entry) =>
      entry.kind === 'Issue' && entry.sourceKind === 'manufacturing.input-issue' &&
      entry.sourceId === orderId && entry.sourceGrain === 'Line' && entry.sourceLineId !== null)
    .flatMap((entry) => entry.lines.filter((line) => line.direction === 'Out'))
  if (positions.length === 0) return { kind: 'unresolved' }
  const distinct = new Map<string, (typeof positions)[number]>()
  for (const position of positions) {
    const key = JSON.stringify([
      position.ownerKind, position.ownerId, position.custodianKind, position.custodianId,
      position.locationId, position.productId, position.block,
    ])
    distinct.set(key, position)
  }
  if (distinct.size !== 1) return { kind: 'unresolved' }
  const [position] = distinct.values()
  return {
    kind: 'ready',
    snapshot: {
      ownerKind: position.ownerKind,
      ownerId: position.ownerId,
      custodianKind: position.custodianKind,
      custodianId: position.custodianId,
    },
  }
}

/** Why an output cannot be sent yet, in the user's words; a truncated trace is named as truncated. */
function ownershipRefusal(ownership: IssuedOwnership | null): string {
  return ownership?.kind === 'truncated'
    ? OUTPUT_INVENTORY_TEXT.issuedOwnershipTruncated
    : OUTPUT_INVENTORY_TEXT.issuedOwnershipRequired
}

function partyLabel(kind: 'Company' | 'Counterparty', id: string, companyId: string): string {
  if (kind === 'Company') {
    return id === companyId ? OUTPUT_INVENTORY_TEXT.partyThisCompany : OUTPUT_INVENTORY_TEXT.partyCompany
  }
  return OUTPUT_INVENTORY_TEXT.partyCounterparty
}

/**
 * The derived issued ownership, READ-ONLY: the output command carries exactly these values, and nothing on this
 * screen can change them. Shown so the person sees whose material and whose custody the new label will record.
 */
function IssuedOwnershipFacts({
  snapshot,
  companyId,
  testId,
}: {
  readonly snapshot: OutputOwnershipSnapshot
  readonly companyId: string
  readonly testId: string
}) {
  return (
    <div data-testid={testId}>
      <p className={styles.help}>{OUTPUT_INVENTORY_TEXT.issuedOwnershipHeading}</p>
      <dl>
        <div>
          <dt>{OUTPUT_INVENTORY_TEXT.owner}</dt>
          <dd>
            {partyLabel(snapshot.ownerKind, snapshot.ownerId, companyId)}{' '}
            <span className={styles.mono} data-party="owner" data-kind={snapshot.ownerKind}>{snapshot.ownerId}</span>
          </dd>
        </div>
        <div>
          <dt>{OUTPUT_INVENTORY_TEXT.custodian}</dt>
          <dd>
            {partyLabel(snapshot.custodianKind, snapshot.custodianId, companyId)}{' '}
            <span className={styles.mono} data-party="custodian" data-kind={snapshot.custodianKind}>
              {snapshot.custodianId}
            </span>
          </dd>
        </div>
      </dl>
    </div>
  )
}

function restored(storeKey: string | null): FactAttempt {
  const pending = recallPendingFact(storeKey)
  return pending === null ? initialFactAttempt : restoredFactAttempt(pending.snapshot, pending.resends)
}

function FactSection({
  order,
  namespace,
  routeEntryGeneration,
  companyId,
  canReadInventoryLabel,
  storeKey,
  refreshing,
  onRefresh,
}: {
  readonly order: ProductionOrderView
  readonly namespace: string
  readonly routeEntryGeneration: number
  readonly companyId: string
  readonly canReadInventoryLabel: boolean
  readonly storeKey: string | null
  readonly refreshing: boolean
  readonly onRefresh: () => Promise<void>
}) {
  const shellDispatch = useShellDispatch()
  const boundary = useAuthBoundary()
  const [attempt, dispatch] = useReducer(factAttemptReducer, storeKey, restored)
  // A restored snapshot shows the values it was sent with, not an empty form.
  const [form, setForm] = useState<FormValues>(() => {
    const pending = recallPendingFact(storeKey)
    return pending === null ? EMPTY_FORM : formFromSnapshot(pending.snapshot)
  })
  const [error, setError] = useState<string | null>(null)
  const noticeRef = useRef<HTMLDivElement>(null)

  const unresolved = isUnresolved(attempt)
  const returnSelected = form.kind === 'input-returns'
  const outputSelected = form.kind === 'outputs'
  const detailedOutputLines = (order.outputLines ?? []).filter((line) => line.kind !== 'ClassLine')
  const selectableOutputLines = (order.outputLines ?? []).filter((line) =>
    form.outputClass === 'GoodProduct' && detailedOutputLines.length > 0 ? line.kind !== 'ClassLine' : line.kind === 'ClassLine')
  const selectedOutputLine = selectableOutputLines.find((line) => outputLineKey(line) === form.outputLine)
  const outputEnabled = canReadInventoryLabel
  const needsInventoryState = (returnSelected || outputSelected) && canReadInventoryLabel
  const timing = factTiming(form.occurredAt)
  const effectiveOn = timing?.effectiveOn ?? null
  const labelRead = (parentRollId: string, enabled: boolean) => ({
    queryKey: ['manufacturing-parent-label', companyId, parentRollId],
    enabled,
    queryFn: async ({ signal }: { readonly signal: AbortSignal }) => {
      const security = boundary.capture()
      const outcome = await fetchInventoryLabelDetail(companyId, parentRollId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const labelQuery = useQuery(labelRead(form.parentRollId, needsInventoryState && form.parentRollId.length > 0))
  // Only an output or a process loss of an order with several rolls can be booked on another owner's material.
  // Read once a roll is chosen, together with its own label read, so the chosen roll is asked for once.
  const needsOwners = canReadInventoryLabel && order.rolls.length > 1 && form.parentRollId.length > 0
    && (outputSelected || form.kind === 'process-losses')
  const ownerReads = useQueries({
    queries: order.rolls.map((roll) => labelRead(roll.parentRollId, needsOwners)),
  })
  const owners = needsOwners
    ? ownerReads.map((read) => read.data === undefined ? undefined
      : read.data.type === 'ok-single' ? rollOwnerOf(read.data.data, order.orderId) : null)
    : []
  const rollOwners = orderRollOwners(owners).kind
  const selectedOwner = owners[order.rolls.findIndex((roll) => roll.parentRollId === form.parentRollId)] ?? null
  const [ownerQuestion, setOwnerQuestion] = useState(false)
  const labelState = !needsInventoryState || form.parentRollId.length === 0
    ? null
    : (labelQuery.isPending
        ? { kind: 'initial-loading' }
        : classifyOutcome(labelQuery.data ?? { type: 'malformed' })) as RemoteViewState<InventoryLabelDetailWithMovementTimeline>
  const issuedOwnership = labelState?.kind === 'ready'
    ? issuedOutputOwnership(labelState.data, order.orderId)
    : null
  const outputOwnership = issuedOwnership?.kind === 'ready' ? issuedOwnership.snapshot : null
  const returnSources = labelState?.kind === 'ready' ? labelState.data.movementTimeline.entries.filter(entry =>
    entry.kind === 'Issue' && entry.sourceKind === 'manufacturing.input-issue'
      && entry.sourceId.toLowerCase() === order.orderId.toLowerCase() && entry.sourceGrain === 'Line'
      && entry.sourceLineId !== null && entry.lines.some(line => line.direction === 'Out')) : []

  const productQuery = useQuery({
    queryKey: [namespace, routeEntryGeneration, 'manufacturing-output-products', effectiveOn, form.productSearch],
    enabled: outputSelected && outputEnabled && effectiveOn !== null,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchManufacturingOutputProducts(companyId, effectiveOn ?? '', form.productSearch, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const locationQuery = useQuery({
    queryKey: [namespace, routeEntryGeneration, 'manufacturing-output-locations', form.locationSearch],
    enabled: outputSelected && outputEnabled,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchManufacturingOutputLocations(companyId, form.locationSearch, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const products = productQuery.data?.type === 'ok-single' ? productQuery.data.data : null
  const locations = locationQuery.data?.type === 'ok-single' ? locationQuery.data.data : null
  const selectedProduct: ManufacturingOutputProductCandidate | undefined = products?.items.find(
    (item) => item.productId === form.productId,
  )
  const selectedLocation: ManufacturingOutputLocationCandidate | undefined = locations?.items.find(
    (item) => item.locationId === form.locationId,
  )

  const busy = attempt.phase === 'submitting'
  const closed = order.status !== 'Open'

  // K3 P2-7: dirty means "differs from the empty form", not "any non-empty field" — the output class and remnant
  // classification start with their decided defaults (URT-D43, BS-14) and are not user edits.
  const dirty = unresolved || (Object.keys(form) as (keyof FormValues)[])
    .some((key) => key !== 'kind' && form[key] !== EMPTY_FORM[key])
  useEffect(() => {
    shellDispatch({ type: dirty ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: DIRTY_SCOPE })
  }, [dirty, shellDispatch])
  useEffect(() => () => shellDispatch({ type: 'DIRTY_CLEAR', scope: DIRTY_SCOPE }), [shellDispatch])

  // Settled snapshots release exactly their own slot.
  useEffect(() => {
    if (attempt.phase === 'applied' || attempt.phase === 'failed') {
      releasePendingFact(storeKey, attempt.snapshot.idempotencyKey)
    } else if (attempt.phase === 'unknown') {
      reservePendingFact(storeKey, { snapshot: attempt.snapshot, resends: attempt.resends })
    }
  }, [attempt, storeKey])

  const phase = attempt.phase
  useEffect(() => {
    if (phase === 'applied' || phase === 'failed' || phase === 'unknown') noticeRef.current?.focus()
  }, [phase])

  const refetchLabel = labelQuery.refetch
  const refreshReads = useCallback(async (snapshot: FactSnapshot) => {
    if ((snapshot.kind !== 'input-issues' && snapshot.kind !== 'input-returns' && snapshot.kind !== 'outputs')
      || !canReadInventoryLabel) {
      await onRefresh()
      return
    }
    await Promise.all([onRefresh(), refetchLabel()])
  }, [canReadInventoryLabel, onRefresh, refetchLabel])

  const send = useCallback(
    async (snapshot: FactSnapshot, resends: number, clearRoll: boolean) => {
      // RESERVE FIRST, synchronously, before the request can be in flight.
      reservePendingFact(storeKey, { snapshot, resends })
      const security = boundary.capture()
      const outcome = await recordFact(companyId, order.orderId, snapshot)
      if (outcome.type === 'failed') {
        if (outcome.failure.kind === 'unauthenticated') boundary.report(401, security)
        if (outcome.failure.kind === 'forbidden') boundary.report(403, security)
      }
      dispatch({ type: 'SETTLE', outcome, idempotencyKey: snapshot.idempotencyKey })
      if (outcome.type === 'applied') {
        setForm((current) => ({
          ...current, kg: '', labelCode: current.kind === 'outputs' ? '' : current.labelCode,
          pieceCount: '',
        }))
        await refreshReads(snapshot)
        // A mixed order never keeps the last roll chosen: the next record starts with the roll and its owner.
        if (clearRoll) setForm((current) =>
          current.parentRollId === snapshot.parentRollId ? { ...current, parentRollId: '' } : current)
      } else if (
        outcome.type === 'failed' &&
        (outcome.failure.kind === 'version-conflict' || outcome.failure.kind === 'label-version-conflict' ||
          outcome.failure.kind === 'concurrent-change')
      ) {
        // An owner record moved on: re-read every state this command is authorized to use.
        await refreshReads(snapshot)
      }
    },
    [boundary, companyId, order.orderId, refreshReads, storeKey],
  )

  const submit = (event: React.FormEvent) => {
    event.preventDefault()
    record(false)
  }

  const record = (ownerConfirmed: boolean) => {
    setOwnerQuestion(false)
    if (busy || unresolved || closed) return
    // A submit refused here mints NO id and NO key: nothing was attempted.
    if (form.parentRollId.length === 0) return setError(ROLL_REQUIRED)
    if (!isKilogramText(form.kg)) return setError(KG_FORMAT_ERROR)
    if ((returnSelected || outputSelected) && !canReadInventoryLabel) return
    if (needsInventoryState && labelState?.kind !== 'ready') return setError(INPUT_INVENTORY_TEXT.loadingRequired)
    if (returnSelected && form.sourceIssueMovementId !== ''
      && !returnSources.some(source => source.movementId === form.sourceIssueMovementId))
      return setError(INPUT_RETURN_SOURCE_TEXT.stale)
    if (outputSelected && outputOwnership === null) return setError(ownershipRefusal(issuedOwnership))
    if (timing === null) return setError(TIME_REQUIRED)
    if (outputSelected && selectableOutputLines.length > 0 && selectedOutputLine === undefined)
      return setError(OUTPUT_INVENTORY_TEXT.outputLineRequired)
    if (outputSelected && form.outputClass === '') return setError(OUTPUT_INVENTORY_TEXT.classRequired)
    if (outputSelected && selectedProduct === undefined) return setError(OUTPUT_INVENTORY_TEXT.productRequired)
    if (outputSelected && selectedLocation === undefined) return setError(OUTPUT_INVENTORY_TEXT.locationRequired)
    if (outputSelected && form.initialBlock === '') return setError(OUTPUT_INVENTORY_TEXT.blockRequired)
    // AK-7b (URT-D112): the selector said what the declaration will ask of this product. Only a
    // counted product carries a piece count, with or without a theoretical kg/piece on its card.
    const counted = outputSelected && countsPieces(selectedProduct?.pieceCounting)
    const inventoryInput = form.kind === 'input-issues' || returnSelected
    const pieceCount = counted ? parsePieceCount(form.pieceCount, 1)
      : inventoryInput ? parsePieceCount(form.pieceCount, 0) : null
    if (pieceCount === undefined) return setError(inventoryInput ? FACT_FORM_TEXT.pieceCountFormat : OUTPUT_PIECE_TEXT.pieceCountFormat)
    if (counted && pieceCount === null) return setError(OUTPUT_PIECE_TEXT.pieceCountRequired)
    if (rollOwners === 'loading') return setError(ROLL_OWNER_TEXT.loading)
    setError(null)
    if (rollOwners === 'mixed' && !ownerConfirmed) return setOwnerQuestion(true)
    const common = {
      factId: newId(),
      idempotencyKey: newId(),
      expectedVersion: order.version,
      parentRollId: form.parentRollId,
      kg: form.kg,
      occurredAtUtc: timing.occurredAtUtc,
    }
    const snapshot: FactSnapshot = form.kind === 'input-issues'
      ? { ...common, kind: form.kind, movementId: newId(), expectedParentLabelVersion: null,
          ...(pieceCount == null ? {} : { pieceCount }) }
      : form.kind === 'input-returns'
        ? {
            ...common,
            kind: form.kind,
            movementId: newId(),
            expectedParentLabelVersion: labelState?.kind === 'ready' ? labelState.data.labelVersion : '',
            ...(form.sourceIssueMovementId === '' ? {} : { sourceIssueMovementId: form.sourceIssueMovementId }),
            ...(pieceCount == null ? {} : { pieceCount }),
          }
        : form.kind === 'outputs'
          ? {
              ...common,
              kind: form.kind,
              movementId: newId(),
              expectedParentLabelVersion: labelState?.kind === 'ready' ? labelState.data.labelVersion : '',
              outputClass: form.outputClass as (typeof INVENTORY_OUTPUT_CLASSES)[number],
              ...(selectedOutputLine === undefined ? {} : { outputLine: selectedOutputLine }),
              remnantClassification: form.outputClass === 'UsableRemnant' ? form.remnantClassification : null,
              productId: selectedProduct?.productId ?? '',
              expectedProductVersion: selectedProduct?.productVersion ?? '',
              lotId: newId(),
              labelId: newId(),
              // URT-S21 (URT-D62): empty sends null and the server numbers the output label from Ayarlar.
              labelCode: cleanOptional(form.labelCode),
              heatNumber: cleanOptional(form.heatNumber),
              coilNumber: cleanOptional(form.coilNumber),
              requiredDocuments: documents(form.requiredDocuments),
              ownerKind: outputOwnership!.ownerKind,
              ownerId: outputOwnership!.ownerId,
              custodianKind: outputOwnership!.custodianKind,
              custodianId: outputOwnership!.custodianId,
              locationId: selectedLocation?.locationId ?? '',
              initialBlock: form.initialBlock as 'Free' | 'Blocked',
              // AK-7b (URT-D112): sent only for a counted product; never for an uncounted or unreadable one.
              ...(pieceCount == null ? {} : { pieceCount }),
            }
          : { ...common, kind: form.kind, movementId: null, expectedParentLabelVersion: null }
    dispatch({ type: 'SUBMIT', snapshot })
    void send(snapshot, 0, rollOwners === 'mixed')
  }

  const resend = useCallback(() => {
    if (attempt.phase !== 'unknown') return
    const { snapshot, resends } = attempt
    dispatch({ type: 'RESEND' })
    void send(snapshot, resends + 1, rollOwners === 'mixed')
  }, [attempt, rollOwners, send])

  const frozen = busy || unresolved || closed
  const update = (patch: Partial<FormValues>) => {
    if (attempt.phase === 'applied' || attempt.phase === 'failed') dispatch({ type: 'RESET' })
    setOwnerQuestion(false)
    setForm((current) => ({ ...current, ...patch }))
  }

  return (
    <section aria-labelledby="mfg-facts-heading" className={styles.section}>
      <h2 id="mfg-facts-heading">{FACT_FORM_TEXT.heading}</h2>
      {closed ? <p className={styles.help}>{order.status === 'Cancelled' ? CANCELLED_ORDER_TEXT : CLOSED_ORDER_TEXT}</p> : null}

      <AttemptNotice
        attempt={attempt}
        refreshing={refreshing || labelQuery.isFetching || productQuery.isFetching || locationQuery.isFetching}
        noticeRef={noticeRef}
      />

      <form className={styles.section} onSubmit={submit} noValidate aria-describedby="mfg-fact-help">
        <fieldset className={styles.kinds} disabled={frozen}>
          <legend className={styles.help}>{FACT_FORM_TEXT.kind}</legend>
          {FACT_KINDS.filter((kind) =>
            (kind !== 'input-returns' && kind !== 'outputs') || canReadInventoryLabel).map((kind) => (
            <label key={kind}>
              <input
                type="radio"
                name="fact-kind"
                value={kind}
                checked={form.kind === kind}
                onChange={() => update({ kind, pieceCount: '' })}
              />
              {FACT_KIND_LABEL[kind]}
            </label>
          ))}
        </fieldset>
        <p id="mfg-fact-help" className={styles.help}>
          {FACT_KIND_HELP[form.kind]}
        </p>
        <div className={styles.form}>
          {/* Each label names only its control (htmlFor): a wrapping label would fold the options and
              the help text into the accessible name. */}
          <div className={styles.control}>
            <label htmlFor="mfg-fact-roll">{FACT_FORM_TEXT.parentRoll}</label>
            <select
              id="mfg-fact-roll"
              value={form.parentRollId}
              disabled={frozen}
              onChange={(event) => update({ parentRollId: event.target.value, sourceIssueMovementId: '', pieceCount: '' })}
            >
              <option value="">{FACT_FORM_TEXT.choose}</option>
              {order.rolls.map((roll) => (
                <option key={roll.parentRollId} value={roll.parentRollId}>
                  {roll.parentRollId}
                </option>
              ))}
            </select>
          </div>
          <div className={styles.control}>
            <label htmlFor="mfg-fact-kg">{FACT_FORM_TEXT.kg}</label>
            <input
              id="mfg-fact-kg"
              type="text"
              inputMode="decimal"
              autoComplete="off"
              value={form.kg}
              disabled={frozen}
              aria-describedby="mfg-kg-help"
              onChange={(event) => update({ kg: event.target.value })}
            />
            <span id="mfg-kg-help" className={styles.help}>
              {KG_FORMAT_HELP}
            </span>
          </div>
          {form.kind === 'input-issues' || returnSelected ? <div className={styles.control}>
            <label htmlFor="mfg-input-piece-count">{FACT_FORM_TEXT.pieceCount}</label>
            <input id="mfg-input-piece-count" type="text" inputMode="numeric" autoComplete="off"
              value={form.pieceCount} disabled={frozen} aria-describedby="mfg-input-piece-help"
              onChange={event => update({ pieceCount: event.target.value })} />
            <span id="mfg-input-piece-help" className={styles.help}>{FACT_FORM_TEXT.pieceCountHelp}</span>
          </div> : null}
          <div className={styles.control}>
            <label htmlFor="mfg-fact-occurred-at">{FACT_FORM_TEXT.time}</label>
            <input
              id="mfg-fact-occurred-at"
              type="datetime-local"
              value={form.occurredAt}
              disabled={frozen}
              onChange={(event) => update({ occurredAt: event.target.value })}
            />
          </div>
        </div>
        {returnSelected ? <div className={styles.control}>
          <label htmlFor="mfg-return-source-issue">{INPUT_RETURN_SOURCE_TEXT.label}</label>
          <select id="mfg-return-source-issue" value={form.sourceIssueMovementId}
            disabled={frozen || labelState?.kind !== 'ready'}
            onChange={event => update({ sourceIssueMovementId: event.target.value })}>
            <option value="">{INPUT_RETURN_SOURCE_TEXT.choose}</option>
            {returnSources.map(source => <option key={source.movementId} value={source.movementId}>
              {source.occurredAtUtc} · {source.movementId}
            </option>)}
            {unresolved && form.sourceIssueMovementId !== '' && !returnSources.some(source => source.movementId === form.sourceIssueMovementId)
              ? <option value={form.sourceIssueMovementId}>{form.sourceIssueMovementId}</option> : null}
          </select>
          <p className={styles.help}>{INPUT_RETURN_SOURCE_TEXT.help}</p>
          {labelState?.kind === 'ready' && returnSources.length === 0 ? <p role="status">{INPUT_RETURN_SOURCE_TEXT.unavailable}</p> : null}
          {labelState?.kind === 'ready' && labelState.data.movementTimeline.windowFull ? <p role="status">{INPUT_RETURN_SOURCE_TEXT.truncated}</p> : null}
        </div> : null}
        {outputSelected ? (
          <section aria-labelledby="mfg-output-heading" className={styles.section} data-testid="output-form">
            <h3 id="mfg-output-heading">{OUTPUT_INVENTORY_TEXT.heading}</h3>
            <p className={styles.help}>{OUTPUT_INVENTORY_TEXT.issuedOwnershipHelp}</p>
            {outputOwnership !== null
              ? <IssuedOwnershipFacts snapshot={outputOwnership} companyId={companyId} testId="output-issued-ownership" />
              : null}
            <div className={styles.form}>
              <div className={styles.control}>
                <label htmlFor="mfg-output-class">{OUTPUT_INVENTORY_TEXT.outputClass}</label>
                <select
                  id="mfg-output-class"
                  value={form.outputClass}
                  disabled={frozen}
                  onChange={(event) => update({
                    outputClass: event.target.value as FormValues['outputClass'], outputLine: '',
                  })}
                >
                  <option value="">{FACT_FORM_TEXT.choose}</option>
                  {INVENTORY_OUTPUT_CLASSES.map((outputClass) => (
                    <option key={outputClass} value={outputClass}>{OUTPUT_CLASS_LABEL[outputClass]}</option>
                  ))}
                </select>
              </div>
              {selectableOutputLines.length > 0 ? (
                <div className={styles.control}>
                  <label htmlFor="mfg-output-line">{OUTPUT_INVENTORY_TEXT.outputLine}</label>
                  <select id="mfg-output-line" value={form.outputLine} disabled={frozen}
                    onChange={(event) => update({ outputLine: event.target.value })}>
                    <option value="">{FACT_FORM_TEXT.choose}</option>
                    {selectableOutputLines.map((line) => <option key={outputLineKey(line)} value={outputLineKey(line)}>
                      {OUTPUT_INVENTORY_TEXT.outputLineLabel(line.kind, line.slitLineSequence, line.cutLineId)}
                    </option>)}
                  </select>
                </div>
              ) : null}
              {form.outputClass === 'UsableRemnant' ? (
                <div className={styles.control}>
                  <label htmlFor="mfg-output-remnant-classification">
                    {OUTPUT_INVENTORY_TEXT.remnantClassification}
                  </label>
                  <select
                    id="mfg-output-remnant-classification"
                    aria-describedby="mfg-output-remnant-classification-help"
                    value={form.remnantClassification}
                    disabled={frozen}
                    onChange={(event) => update({
                      remnantClassification: event.target.value as RemnantClassification,
                    })}
                  >
                    {REMNANT_CLASSIFICATIONS.map((classification) => (
                      <option key={classification} value={classification}>
                        {REMNANT_CLASSIFICATION_LABEL[classification]}
                      </option>
                    ))}
                  </select>
                  <p id="mfg-output-remnant-classification-help" className={styles.help}>
                    {OUTPUT_INVENTORY_TEXT.remnantClassificationHelp}
                  </p>
                </div>
              ) : null}
              <div className={styles.control}>
                <label htmlFor="mfg-output-product-search">{OUTPUT_INVENTORY_TEXT.productSearch}</label>
                <input
                  id="mfg-output-product-search"
                  value={form.productSearch}
                  disabled={frozen}
                  onChange={(event) => update({ productSearch: event.target.value, productId: '', pieceCount: '' })}
                />
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-product">{OUTPUT_INVENTORY_TEXT.product}</label>
                <select
                  id="mfg-output-product"
                  value={form.productId}
                  disabled={frozen || products === null}
                  onChange={(event) => update({ productId: event.target.value, pieceCount: '' })}
                >
                  <option value="">{FACT_FORM_TEXT.choose}</option>
                  {products?.items.map((product) => (
                    <option key={product.productId} value={product.productId}>
                      {product.code} — {product.name} · {product.stockUnitCode}
                    </option>
                  ))}
                </select>
                {effectiveOn === null ? <span className={styles.help}>{OUTPUT_INVENTORY_TEXT.effectiveOnRequired}</span> : null}
                {productQuery.isFetching ? <span role="status">{OUTPUT_INVENTORY_TEXT.productLoading}</span> : null}
                {productQuery.data !== undefined && productQuery.data.type !== 'ok-single'
                  ? <span role="alert">{OUTPUT_INVENTORY_TEXT.productUnavailable}</span> : null}
                {products?.searchWindowFull ? <span className={styles.help}>{OUTPUT_INVENTORY_TEXT.moreMatches}</span> : null}
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-location-search">{OUTPUT_INVENTORY_TEXT.locationSearch}</label>
                <input
                  id="mfg-output-location-search"
                  value={form.locationSearch}
                  disabled={frozen}
                  onChange={(event) => update({ locationSearch: event.target.value, locationId: '' })}
                />
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-location">{OUTPUT_INVENTORY_TEXT.location}</label>
                <select
                  id="mfg-output-location"
                  value={form.locationId}
                  disabled={frozen || locations === null}
                  onChange={(event) => update({ locationId: event.target.value })}
                >
                  <option value="">{FACT_FORM_TEXT.choose}</option>
                  {locations?.items.map((location) => (
                    <option key={location.locationId} value={location.locationId}>
                      {location.siteCode} / {location.locationCode} — {location.locationName}
                    </option>
                  ))}
                </select>
                {locationQuery.isFetching ? <span role="status">{OUTPUT_INVENTORY_TEXT.locationLoading}</span> : null}
                {locationQuery.data !== undefined && locationQuery.data.type !== 'ok-single'
                  ? <span role="alert">{OUTPUT_INVENTORY_TEXT.locationUnavailable}</span> : null}
                {locations?.searchWindowFull ? <span className={styles.help}>{OUTPUT_INVENTORY_TEXT.moreMatches}</span> : null}
              </div>
              {countsPieces(selectedProduct?.pieceCounting) ? (
                <div className={styles.control}>
                  <label htmlFor="mfg-output-piece-count">{OUTPUT_PIECE_TEXT.pieceCount}</label>
                  <input
                    id="mfg-output-piece-count"
                    type="text"
                    inputMode="numeric"
                    autoComplete="off"
                    value={form.pieceCount}
                    disabled={frozen}
                    required
                    aria-required="true"
                    aria-describedby="mfg-output-piece-count-help"
                    onChange={(event) => update({ pieceCount: event.target.value })}
                  />
                  <span id="mfg-output-piece-count-help" className={styles.help}>{OUTPUT_PIECE_TEXT.pieceCountHelp}</span>
                </div>
              ) : null}
              {selectedProduct?.pieceCounting === 'SourceMissing' ? (
                <p role="status" data-testid="mfg-output-piece-source-missing">{OUTPUT_PIECE_TEXT.sourceMissing}</p>
              ) : null}
              {selectedProduct?.pieceCounting === 'Unavailable' ? (
                <p role="status" data-testid="mfg-output-piece-unavailable">{OUTPUT_PIECE_TEXT.unavailable}</p>
              ) : null}
              <div className={styles.control}>
                <label htmlFor="mfg-output-label-code">{OUTPUT_INVENTORY_TEXT.labelCode}</label>
                <input
                  id="mfg-output-label-code"
                  value={form.labelCode}
                  disabled={frozen}
                  aria-describedby="mfg-output-label-code-help"
                  onChange={(event) => update({ labelCode: event.target.value })}
                />
                <span id="mfg-output-label-code-help" className={styles.help}>{OUTPUT_INVENTORY_TEXT.labelCodeHelp}</span>
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-heat">{OUTPUT_INVENTORY_TEXT.heatNumber}</label>
                <input
                  id="mfg-output-heat"
                  value={form.heatNumber}
                  disabled={frozen}
                  onChange={(event) => update({ heatNumber: event.target.value })}
                />
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-coil">{OUTPUT_INVENTORY_TEXT.coilNumber}</label>
                <input
                  id="mfg-output-coil"
                  value={form.coilNumber}
                  disabled={frozen}
                  onChange={(event) => update({ coilNumber: event.target.value })}
                />
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-documents">{OUTPUT_INVENTORY_TEXT.documents}</label>
                <textarea
                  id="mfg-output-documents"
                  value={form.requiredDocuments}
                  disabled={frozen}
                  onChange={(event) => update({ requiredDocuments: event.target.value })}
                />
              </div>
              <div className={styles.control}>
                <label htmlFor="mfg-output-block">{OUTPUT_INVENTORY_TEXT.initialBlock}</label>
                <select
                  id="mfg-output-block"
                  value={form.initialBlock}
                  disabled={frozen}
                  onChange={(event) => update({ initialBlock: event.target.value as FormValues['initialBlock'] })}
                >
                  <option value="">{FACT_FORM_TEXT.choose}</option>
                  <option value="Free">{OUTPUT_INVENTORY_TEXT.blockFree}</option>
                  <option value="Blocked">{OUTPUT_INVENTORY_TEXT.blockBlocked}</option>
                </select>
              </div>
            </div>
          </section>
        ) : null}
        {labelState !== null ? (
          <ParentLabelState
            state={labelState}
            outputSelected={outputSelected}
            issuedOwnership={issuedOwnership}
            companyId={companyId}
            onRetry={() => void labelQuery.refetch()}
          />
        ) : null}
        {rollOwners === 'mixed' ? (
          <RollOwnerNotice
            owner={selectedOwner}
            companyId={companyId}
            confirming={ownerQuestion && !frozen}
            onConfirm={() => record(true)}
            onCancel={() => setOwnerQuestion(false)}
          />
        ) : null}
        {rollOwners === 'unreadable' ? <p role="status" className={styles.noticeWarn}>{ROLL_OWNER_TEXT.unreadable}</p> : null}
        {error !== null ? (
          <p className={styles.error} role="alert">
            {error}
          </p>
        ) : null}
        <div className={styles.actions}>
          {attempt.phase === 'unknown' ? (
            <Button type="button" onClick={resend}>
              {FACT_FORM_TEXT.resend}
            </Button>
          ) : (
            <Button variant="primary"
              type="submit"
              disabled={frozen || (needsInventoryState && labelState?.kind !== 'ready') ||
                (outputSelected && outputOwnership === null)}
            >
              {busy ? FACT_FORM_TEXT.sending : FACT_FORM_TEXT.save}
            </Button>
          )}
        </div>
      </form>
    </section>
  )
}

function ParentLabelState({
  state,
  outputSelected,
  issuedOwnership,
  companyId,
  onRetry,
}: {
  readonly state: RemoteViewState<InventoryLabelDetailWithMovementTimeline>
  readonly outputSelected: boolean
  readonly issuedOwnership: IssuedOwnership | null
  readonly companyId: string
  readonly onRetry: () => void
}) {
  if (state.kind !== 'ready') {
    return (
      <section aria-labelledby="mfg-parent-label-heading" className={styles.section}>
        <h3 id="mfg-parent-label-heading">{INPUT_INVENTORY_TEXT.heading}</h3>
        <StateBlock state={state} subject={INPUT_INVENTORY_TEXT.subject} onRetry={onRetry} />
      </section>
    )
  }
  const detail = state.data
  return (
    <section aria-labelledby="mfg-parent-label-heading" className={styles.section} data-testid="parent-label-state">
      <h3 id="mfg-parent-label-heading">{INPUT_INVENTORY_TEXT.heading}</h3>
      <dl>
        <div><dt>{INPUT_INVENTORY_TEXT.label}</dt><dd className={styles.mono}>{detail.identity.code}</dd></div>
        <div><dt>{INPUT_INVENTORY_TEXT.version}</dt><dd>{detail.labelVersion}</dd></div>
        <div><dt>{INPUT_INVENTORY_TEXT.physical}</dt><dd>{detail.balances.physicalKg} kg</dd></div>
        <div><dt>{INPUT_INVENTORY_TEXT.free}</dt><dd>{detail.balances.freeKg} kg</dd></div>
        <div><dt>{INPUT_INVENTORY_TEXT.blocked}</dt><dd>{detail.balances.blockedKg} kg</dd></div>
      </dl>
      {issuedOwnership?.kind === 'ready'
        ? <IssuedOwnershipFacts
          snapshot={issuedOwnership.snapshot}
          companyId={companyId}
          testId="parent-label-issued-ownership"
        />
        : null}
      {outputSelected && issuedOwnership?.kind !== 'ready'
        ? <p role="alert" className={styles.noticeWarn}>{ownershipRefusal(issuedOwnership)}</p>
        : null}
    </section>
  )
}

function AttemptNotice({
  attempt,
  refreshing,
  noticeRef,
}: {
  readonly attempt: FactAttempt
  readonly refreshing: boolean
  readonly noticeRef: React.RefObject<HTMLDivElement | null>
}) {
  if (attempt.phase === 'applied') {
    return (
      <div ref={noticeRef} tabIndex={-1} className={styles.noticeOk} role="status" data-outcome={attempt.replayed ? 'replayed' : 'applied'}>
        <p className={styles.noticeTitle}>{attempt.replayed ? REPLAYED_TITLE : APPLIED_TITLE}</p>
        <p>{attempt.replayed ? REPLAYED_DETAIL : APPLIED_DETAIL}</p>
        {refreshing ? <p>{FACT_FORM_TEXT.refreshing}</p> : null}
      </div>
    )
  }
  if (attempt.phase === 'failed') {
    return (
      <div ref={noticeRef} tabIndex={-1} className={styles.noticeError} role="alert" data-outcome="failed" data-failure={attempt.failure.kind}>
        <p className={styles.noticeTitle}>{FACT_FORM_TEXT.failedTitle}</p>
        <p>{failureText(attempt.failure)}</p>
      </div>
    )
  }
  if (attempt.phase === 'unknown') {
    return (
      <div ref={noticeRef} tabIndex={-1} className={styles.noticeWarn} role="alert" data-outcome="unknown">
        <p className={styles.noticeTitle}>{FACT_FORM_TEXT.unknownTitle}</p>
        <p>{unknownText(attempt.unknown)}</p>
        {attempt.lastRefusal !== null ? <p>{FACT_FORM_TEXT.lastRefusal(failureText(attempt.lastRefusal))}</p> : null}
        <p>{UNKNOWN_ACTION_HELP}</p>
      </div>
    )
  }
  return null
}
