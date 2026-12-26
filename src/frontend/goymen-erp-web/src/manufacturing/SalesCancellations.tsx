import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { planDetailPath } from './capabilities'
import type { ProductionPlanView } from './contract'
import { fetchUndecidedSalesCancellations } from './salesCancellationApi'
import { SALES_CANCELLATION_TEXT as T } from './salesCancellationText'
import list from './PlanListPage.module.css'
import styles from './PlanPage.module.css'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'

function useUndecided(companyId: string, plan: ProductionPlanView | null, enabled: boolean) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  return useQuery({
    // The plan's version and link revision move with every decision, so the notice is read again after one.
    queryKey: ['manufacturing-sales-cancellations', companyId, shell.activeContext?.userId ?? null, shell.routeEntryGeneration,
      plan?.planId ?? null, plan?.version ?? null, plan?.salesOrderLinkRevision ?? null],
    enabled,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchUndecidedSalesCancellations(companyId, plan?.planId ?? null, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
}

const instant = (value: string) => new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })

/** URT-D113: the planner's waiting decisions, above the plan list. Nothing is drawn while none waits. */
export function UndecidedSalesCancellations({ companyId, canOpen }: { readonly companyId: string; readonly canOpen: boolean }) {
  const read = useUndecided(companyId, null, true)
  if (read.data === undefined) return null
  if (read.data.type !== 'ok-single') {
    return <StateBlock state={classifyOutcome(read.data) as RemoteViewState<unknown>} subject={T.subject} onRetry={() => void read.refetch()} />
  }
  const { items, hasMore } = read.data.data
  if (items.length === 0) return null
  return (
    <section aria-labelledby="mfg-sales-cancellations-heading">
      <h2 id="mfg-sales-cancellations-heading">{T.heading}</h2>
      <div className={list.tableWrap}>
        <table className={list.table}>
          <caption className={list.caption}>{T.caption}</caption>
          <thead><tr><th scope="col">{T.plan}</th><th scope="col">{T.state}</th><th scope="col">{T.cancelledAt}</th></tr></thead>
          <tbody>
            {items.map((item) => (
              <tr key={item.planId}>
                <td>{canOpen ? <Link to={planDetailPath(item.planId)}>{T.open(`…${item.planId.slice(-8)}`)}</Link> : `…${item.planId.slice(-8)}`}</td>
                <td>{item.productionStarted ? T.started : T.notStarted}</td>
                <td>{instant(item.cancelledAtUtc)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {hasMore ? <p role="status">{T.more}</p> : null}
    </section>
  )
}

/** URT-D113: on the plan itself, what waits and the three ways out; each is a command this screen already has. */
export function PlanSalesCancellationNotice({ companyId, plan }: { readonly companyId: string; readonly plan: ProductionPlanView }) {
  const relevant = plan.salesOrderLink !== null && plan.status !== 'Cancelled'
  const read = useUndecided(companyId, plan, relevant)
  if (!relevant || read.data === undefined) return null
  if (read.data.type !== 'ok-single') {
    return <StateBlock state={classifyOutcome(read.data) as RemoteViewState<unknown>} subject={T.subject} onRetry={() => void read.refetch()} />
  }
  const waiting = read.data.data.items[0]
  if (waiting === undefined) return null
  return (
    <section role="status" aria-labelledby="mfg-plan-sales-cancellation-heading">
      <h2 id="mfg-plan-sales-cancellation-heading">{T.noticeHeading}</h2>
      <p className={styles.note}>{waiting.productionStarted ? T.noticeStarted : T.noticeNotStarted}</p>
      <ul>
        <li>{T.transfer}</li>
        <li>{T.keep}</li>
        <li>{waiting.productionStarted ? T.releaseStarted : waiting.orderId === null ? T.release : T.releaseOpenOrder}</li>
      </ul>
    </section>
  )
}
