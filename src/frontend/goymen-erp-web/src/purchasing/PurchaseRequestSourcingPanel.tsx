import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { formatDecimalTextTr } from '../finance/decimalText'
import { PURCHASING_CAPABILITY, purchaseOrderDetailPath } from './capabilities'
import { fetchRequestSourcing } from './requestSourcingApi'
import type { RequestLineSourcing, RequestSourcing } from './requestSourcingContract'
import { REQUEST_SOURCING_TEXT as T } from './requestSourcingText'
import { PURCHASE_ORDER_STATUS_LABEL } from './purchasingText'
import styles from './purchasing.module.css'

/** The server's decimal in Turkish digits; a negative remaining keeps its sign. Never recomputed. */
const quantity = (wire: string) => {
  const negative = wire.startsWith('-')
  const shown = formatDecimalTextTr(negative ? wire.slice(1) : wire) ?? wire
  return negative ? `-${shown}` : shown
}

/**
 * AG-010 "Siparişe bağlanma": on an approved request, each line's requested, ordered (approved and cancelled orders),
 * draft (information only) and remaining quantity, with the order lines bound to it. Read only, under the request's own
 * read; each order opens its own screen only for a holder of the order detail. Nothing is computed here.
 */
export function PurchaseRequestSourcingPanel({ namespace, companyId, requestId, requestVersion }: {
  readonly namespace: string | null
  readonly companyId: string
  readonly requestId: string
  /** The request version the detail shows: a new version reads the sourcing again. */
  readonly requestVersion: string
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'purchase-request-sourcing', requestId, requestVersion],
    enabled: namespace !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchRequestSourcing(companyId, requestId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const sourcing = query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-labelledby="purchase-request-sourcing-heading" data-testid="purchase-request-sourcing">
    <h2 id="purchase-request-sourcing-heading">{T.heading}</h2>
    <p className={styles.muted}>{T.note}</p>
    {sourcing === null
      ? <StateBlock state={query.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(query.data) as RemoteViewState<unknown>}
          subject={T.subject} onRetry={() => void query.refetch()} />
      : <SourcingTable sourcing={sourcing} canOpenOrder={hasCapability(shell, PURCHASING_CAPABILITY.orderDetail)} />}
  </section>
}

function SourcingTable({ sourcing, canOpenOrder }: { readonly sourcing: RequestSourcing; readonly canOpenOrder: boolean }) {
  return <div className={styles.tableWrap}><table>
    <caption>{T.caption}</caption>
    <thead><tr>
      <th scope="col">{T.lineNo}</th><th scope="col">{T.product}</th><th scope="col">{T.requested}</th><th scope="col">{T.ordered}</th>
      <th scope="col">{T.draft}</th><th scope="col">{T.remaining}</th><th scope="col">{T.orders}</th>
    </tr></thead>
    <tbody>{sourcing.lines.map((line) => <tr key={line.lineId} data-line-id={line.lineId}>
      <td>{line.lineNo}</td>
      <td data-testid={`sourcing-product-${line.lineNo}`}><ProductCell line={line} /></td>
      <td>{quantity(line.requestedQuantity)}</td>
      <td>{quantity(line.orderedQuantity)}</td>
      <td>{quantity(line.draftQuantity)}</td>
      <td data-testid={`sourcing-remaining-${line.lineNo}`}><Remaining line={line} /></td>
      <td>{line.orders.length === 0 ? T.noOrders : <ul>{line.orders.map((share) => <li key={share.orderLineId}>
        {canOpenOrder
          ? <Link to={purchaseOrderDetailPath(share.orderId)}>{share.documentNumber ?? T.orderWithoutNumber}</Link>
          : share.documentNumber ?? T.orderWithoutNumber}
        {' · '}{PURCHASE_ORDER_STATUS_LABEL[share.orderStatus]}{' · '}{quantity(share.quantity)}
      </li>)}</ul>}</td>
    </tr>)}</tbody>
  </table></div>
}

/** K-46: the product as its owner names it; a product that cannot be ordered now says why, in words. */
function ProductCell({ line }: { readonly line: RequestLineSourcing }) {
  const reason = line.productUnavailableReason
  return <>
    {line.productCode === null
      ? <span className={styles.muted}>{T.productUnreadable}</span>
      : <span>{line.productName === null ? line.productCode : `${line.productCode} — ${line.productName}`}</span>}
    {reason === null ? null : <><br /><span className={styles.warning} data-reason={reason}>
      {T.notPurchasable(Object.hasOwn(T.unavailableReason, reason) ? T.unavailableReason[reason] : T.unavailableOther)}</span></>}
  </>
}

function Remaining({ line }: { readonly line: RequestLineSourcing }) {
  const value = quantity(line.remainingQuantity)
  if (line.remainingQuantity.startsWith('-')) return <>{value} <span className={styles.warning}>{T.overSourced}</span></>
  if (!/[1-9]/.test(line.remainingQuantity)) return <>{value} <span className={styles.muted}>{T.closed}</span></>
  return <>{value}</>
}
