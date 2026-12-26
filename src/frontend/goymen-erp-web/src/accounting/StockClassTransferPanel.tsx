import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { shortRef } from './accountingText'
import styles from './Accounting.module.css'
import { fetchStockClassTransfers, type StockClassTransferList } from './stockClassTransferApi'
import { STOCK_CLASS_TRANSFER_TEXT as T, stockClassChange, stockClassName, stockClassTransferReason } from './stockClassTransferText'

/** Loads only when it is opened. It shows figures as they came and calculates none. */
export function StockClassTransferPanel({ company, namespace }: { readonly company: string; readonly namespace: string }) {
  const [open, setOpen] = useState(false); const boundary = useAuthBoundary()
  const query = useQuery({ queryKey: [namespace, 'accounting-stock-class-transfers'], enabled: open, queryFn: async ({ signal }) => {
    const security = boundary.capture()
    const answer = await fetchStockClassTransfers(company, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, security)
    return answer
  } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<StockClassTransferList>
  return <section aria-labelledby="stock-class-transfer-title"><h2 id="stock-class-transfer-title">{T.title}</h2>
    <button type="button" onClick={() => open ? void query.refetch() : setOpen(true)}>{open ? T.refresh : T.show}</button>
    {!open ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /> : <><p>{T.note}</p>
      {state.data.items.length === 0 ? <p>{T.empty}</p> : <>
        {state.data.hasMore ? <p role="note">{T.more(state.data.items.length)}</p> : null}
        <div className={styles.tableWrap}><table aria-labelledby="stock-class-transfer-title" className={styles.table}><thead><tr>
          {[T.day, T.product, T.change, T.classes, T.kg, T.out, T.in, T.sales, T.moved, T.rounding, T.reasons].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
          <tbody>{state.data.items.map(item => <tr key={item.changeId}><td>{item.changedOn}</td><td className={styles.mono} title={item.productId}>{shortRef(item.productId)}</td>
            <td>{stockClassChange(item.kind)}</td><td>{stockClassName(item.fromClass)} → {stockClassName(item.toClass)}</td><td>{item.quantityKg}</td>
            <td>{item.valueOut ?? T.waiting}</td><td>{item.valueIn ?? T.waiting}</td><td>{item.salesAdjustment ?? T.waiting}</td><td>{item.soldCostMoved ?? T.waiting}</td>
            <td>{item.roundingDifference ?? T.waiting}</td><td>{item.reasons.map(stockClassTransferReason).join(' ')}
              {item.firstSaleDay === null || item.lastSaleDay === null ? null : ` ${T.saleDays(item.firstSaleDay, item.lastSaleDay)}.`}</td></tr>)}</tbody></table></div></>}</>}
  </section>
}
