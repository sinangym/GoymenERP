import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { shortRef } from './accountingText'
import styles from './Accounting.module.css'
import { fetchPurchaseCostReversals, type PurchaseCostReversalList } from './purchaseCostReversalApi'
import { PURCHASE_COST_REVERSAL_TEXT as T, purchaseCostReversalReason } from './purchaseCostReversalText'

const saleDays = (first: string | null, last: string | null) => first === null ? T.none : first === last ? first : `${first} – ${last}`

/** Loads only when it is opened. It shows figures as they came and calculates none. */
export function PurchaseCostReversalPanel({ company, namespace }: { readonly company: string; readonly namespace: string }) {
  const [open, setOpen] = useState(false); const boundary = useAuthBoundary()
  const query = useQuery({ queryKey: [namespace, 'accounting-purchase-cost-reversals'], enabled: open, queryFn: async ({ signal }) => {
    const security = boundary.capture()
    const answer = await fetchPurchaseCostReversals(company, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<PurchaseCostReversalList>
  return <section aria-labelledby="purchase-cost-reversal-title"><h2 id="purchase-cost-reversal-title">{T.title}</h2>
    <button type="button" onClick={() => open ? void query.refetch() : setOpen(true)}>{open ? T.refresh : T.show}</button>
    {!open ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <><p>{T.note}</p>
      {state.data.items.length === 0 ? <p>{T.empty}</p> : <>
        {state.data.hasMore ? <p role="note">{T.more(state.data.items.length)}</p> : null}
        <div className={styles.tableWrap}><table aria-labelledby="purchase-cost-reversal-title" className={styles.table}><thead><tr>
          {[T.invoice, T.cancelledOn, T.saleDays, T.parts, T.difference, T.sales, T.total, T.reasons].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
          <tbody>{state.data.items.map(item => <tr key={item.eventId}><td className={styles.mono} title={item.invoiceId}>{shortRef(item.invoiceId)}</td><td>{item.cancelledOn}</td>
            <td>{saleDays(item.firstSaleDay, item.lastSaleDay)}</td><td>{item.soldParts}</td><td>{item.reversedDifference}</td><td>{item.salesAdjustment}</td><td>{item.total}</td>
            <td>{item.reasons.map(purchaseCostReversalReason).join(' ')}</td></tr>)}</tbody></table></div></>}</>}
  </section>
}
