import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { shortRef } from './accountingText'
import styles from './Accounting.module.css'
import { fetchProductionCosts, type ProductionCostOverview } from './productionCostApi'
import { PRODUCTION_COST_TEXT as T, productionCostReason } from './productionCostText'

/** Loads only when it is opened. It shows figures as they came and calculates none. */
export function ProductionCostPanel({ company, namespace }: { readonly company: string; readonly namespace: string }) {
  const [open, setOpen] = useState(false); const boundary = useAuthBoundary()
  const query = useQuery({ queryKey: [namespace, 'accounting-production-costs'], enabled: open, queryFn: async ({ signal }) => {
    const security = boundary.capture()
    const answer = await fetchProductionCosts(company, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<ProductionCostOverview>
  return <section aria-labelledby="production-cost-title"><h2 id="production-cost-title">{T.title}</h2>
    <button type="button" onClick={() => open ? void query.refetch() : setOpen(true)}>{open ? T.refresh : T.show}</button>
    {!open ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <><p>{T.note}</p>
      {state.data.orders.length === 0 ? <p>{T.empty}</p> : <>
        <dl><dt>{T.total}</dt><dd>{state.data.workInProgress} TL</dd><dt>{T.left}</dt><dd>{state.data.leftInOrders} TL</dd>
          <dt>{T.semiFinished}</dt><dd>{state.data.semiFinished} TL</dd></dl>
        {state.data.hasUnknownCost ? <p role="note">{T.unknownCost}</p> : null}
        {state.data.hasMoreOrders ? <p role="note">{T.more(state.data.orders.length)}</p> : null}
        <div className={styles.tableWrap}><table aria-labelledby="production-cost-title" className={styles.table}><thead><tr>
          {[T.order, T.day, T.issued, T.customer, T.material, T.closed, T.leftInProgress, T.rounding, T.reasons].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
          <tbody>{state.data.orders.map(order => <tr key={order.orderId}><td className={styles.mono} title={order.orderId}>{shortRef(order.orderId)}</td><td>{order.lastDay}</td>
            <td>{order.issuedKg}</td><td>{order.customerKg}</td><td>{order.material}</td><td>{order.closed}</td><td>{order.leftInProgress}</td><td>{order.roundingDifference}</td>
            <td>{order.reasons.length === 0 ? T.none : order.reasons.map(productionCostReason).join(' ')}</td></tr>)}</tbody></table></div></>}</>}
  </section>
}
