import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import type { ProductionPlanView } from './contract'
import { samePlanSalesOrderLine } from './planCommandApi'
import { SALES_ORDER_LINK_TEXT as T } from './salesOrderLinkText'
import styles from './PlanPage.module.css'
import { fetchDraftDetail, fetchDraftPage } from '../sales/api'
import { SALES_CAPABILITY } from '../sales/capabilities'
import { APPROVAL_STATE } from '../sales/contract'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'

export interface SalesOrderLine {
  readonly salesOrderId: string
  readonly salesOrderLineId: string
}

/**
 * AG-041 (U2-b / API-16): links the plan to an approved sales order line, moves the link, or removes it. Drawn only where
 * `canChange` (the plan save's grant) holds and the plan is not cancelled; the server decides again either way (a closed
 * order, another customer's goods and an unapproved order are its refusals). The orders and lines are Sales' own reads,
 * under Sales' own capabilities; without them the link can only be removed here.
 *
 * Like the termin control it only produces the request; the command (key, resend, conflict re-read) is the plan screen's.
 */
export function SalesOrderLinkEditor({ plan, canChange, busy, sending, onSubmit }: {
  readonly plan: ProductionPlanView
  readonly canChange: boolean
  readonly busy: boolean
  /** A link change of this screen is in flight. */
  readonly sending: boolean
  readonly onSubmit: (line: SalesOrderLine | null) => void
}) {
  const shell = useShellState()
  const [open, setOpen] = useState(false)
  if (!canChange || plan.status === 'Cancelled') return null
  const canReadOrders = hasCapability(shell, SALES_CAPABILITY.draftsList) && hasCapability(shell, SALES_CAPABILITY.draftsDetail)

  if (open && canReadOrders) {
    return <LinePicker plan={plan} busy={busy} onDismiss={() => setOpen(false)}
      onSubmit={(line) => { onSubmit(line); setOpen(false) }} />
  }
  return (
    <>
      <div className={styles.actions}>
        {canReadOrders ? (
          <Button type="button" disabled={busy} aria-busy={sending} onClick={() => setOpen(true)}>
            {sending ? T.saving : plan.salesOrderLink === null ? T.link : T.move}
          </Button>
        ) : null}
        {plan.salesOrderLink === null ? null : (
          <Button type="button" disabled={busy} onClick={() => onSubmit(null)}>{T.remove}</Button>
        )}
      </div>
      {canReadOrders ? null : <p className={styles.note}>{T.noOrderAccess}</p>}
    </>
  )
}

function LinePicker({ plan, busy, onDismiss, onSubmit }: {
  readonly plan: ProductionPlanView
  readonly busy: boolean
  readonly onDismiss: () => void
  readonly onSubmit: (line: SalesOrderLine) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [cursor, setCursor] = useState<string | null>(null)
  const [orderId, setOrderId] = useState('')
  const [lineId, setLineId] = useState('')

  async function read<R>(fetcher: () => Promise<ViewOutcome<R>>): Promise<ViewOutcome<R>> {
    const snapshot = boundary.capture()
    const outcome = await fetcher()
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
      boundary.report(outcome.status, snapshot)
    }
    return outcome
  }

  const scope = [plan.companyId, shell.activeContext?.userId ?? null, shell.routeEntryGeneration, 'manufacturing-plan-sales-orders'] as const
  const orders = useQuery({
    queryKey: [...scope, cursor],
    queryFn: ({ signal }) => read(() => fetchDraftPage(cursor, plan.companyId, signal, APPROVAL_STATE.approved)),
  })
  const detail = useQuery({
    queryKey: [...scope, 'detail', orderId],
    enabled: orderId !== '',
    queryFn: ({ signal }) => read(() => fetchDraftDetail(orderId, plan.companyId, signal)),
  })

  const page = orders.data?.type === 'ok-single' ? orders.data.data : null
  const linkable = page === null ? [] : page.items.filter((item) => item.state !== 'Cancelled')
  const lines = detail.data?.type === 'ok-single' ? detail.data.data.lines : null
  const chosen = orderId !== '' && lineId !== '' ? { salesOrderId: orderId, salesOrderLineId: lineId } : null
  const unchanged = chosen !== null && samePlanSalesOrderLine(plan.salesOrderLink, chosen)
  const turnPage = (next: string | null) => {
    setCursor(next)
    setOrderId('')
    setLineId('')
  }

  return (
    <div>
      <p className={styles.note}>{T.note}</p>
      {page === null ? (
        <StateBlock state={stateOf(orders.data)} subject={T.ordersSubject} onRetry={() => void orders.refetch()} />
      ) : (
        <>
          {linkable.length === 0 ? <p className={styles.note} role="status">{T.noOrders}</p> : (
            <>
              <label htmlFor="manufacturing-plan-link-order">{T.order}</label>
              <select id="manufacturing-plan-link-order" value={orderId} disabled={busy}
                onChange={(event) => { setOrderId(event.target.value); setLineId('') }}>
                <option value="">{T.choose}</option>
                {linkable.map((item) => (
                  <option key={item.id} value={item.id}>{T.orderOption(item.documentNo, item.partyDisplay.legalName)}</option>
                ))}
              </select>
            </>
          )}
          <div className={styles.actions}>
            {page.nextCursor === null ? null : (
              <Button type="button" disabled={busy} onClick={() => turnPage(page.nextCursor)}>{T.olderOrders}</Button>
            )}
            {cursor === null ? null : (
              <Button type="button" disabled={busy} onClick={() => turnPage(null)}>{T.firstOrders}</Button>
            )}
          </div>
        </>
      )}
      {orderId === '' ? null : lines === null ? (
        <StateBlock state={stateOf(detail.data)} subject={T.linesSubject} onRetry={() => void detail.refetch()} />
      ) : lines.length === 0 ? <p className={styles.note} role="status">{T.noLines}</p> : (
        <>
          <label htmlFor="manufacturing-plan-link-line">{T.line}</label>
          <select id="manufacturing-plan-link-line" value={lineId} disabled={busy}
            onChange={(event) => setLineId(event.target.value)}>
            <option value="">{T.choose}</option>
            {lines.map((line) => (
              <option key={line.lineId} value={line.lineId}>
                {T.lineOption(line.lineNo, line.productCode, line.productName, line.quantity, line.orderUnitCode ?? '')}
              </option>
            ))}
          </select>
        </>
      )}
      {unchanged ? <p className={styles.note}>{T.unchanged}</p> : null}
      <div className={styles.actions}>
        <Button type="button" disabled={busy || chosen === null || unchanged}
          onClick={() => { if (chosen !== null && !unchanged) onSubmit(chosen) }}>
          {T.save}
        </Button>
        <Button type="button" disabled={busy} onClick={onDismiss}>{T.dismiss}</Button>
      </div>
    </div>
  )
}

function stateOf(outcome: ViewOutcome<unknown> | undefined): RemoteViewState<unknown> {
  return outcome === undefined ? { kind: 'initial-loading' } : (classifyOutcome(outcome) as RemoteViewState<unknown>)
}
