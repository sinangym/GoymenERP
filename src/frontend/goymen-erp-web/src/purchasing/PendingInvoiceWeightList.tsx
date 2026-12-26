/** ALS-D162: the entered weights of all invoices that wait for a second person, with what stops them. Nothing is shown while none waits. */
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchPendingInvoiceWeights } from './incomingInvoiceApi'
import { pendingWeightKey } from './invoiceWeightContract'
import { INVOICE_WEIGHT_TEXT as T, invoiceWeightBlockedText } from './invoiceWeightText'

export function PendingInvoiceWeightList({ company, namespace, entry }: { readonly company: string; readonly namespace: string; readonly entry: number }) {
  const boundary = useAuthBoundary()
  const read = useQuery({ queryKey: [namespace, 'incoming-invoices', entry, 'pending-weights'], retry: false,
    queryFn: async ({ signal }) => {
      const fence = boundary.capture(), answer = await fetchPendingInvoiceWeights(company, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, fence)
      return answer
    } })
  const data = read.data
  if (read.isFetching || data === undefined || data.type === 'ok-single' && data.data.items.length === 0) return null
  return <section aria-labelledby="pending-weights-heading" data-testid="pending-weights">
    <h2 id="pending-weights-heading">{T.pendingHeading}</h2>
    {data.type !== 'ok-single' ? <StateBlock subject={T.pendingHeading} state={classifyOutcome(data)} onRetry={() => void read.refetch()} />
      : <><ul>{data.data.items.map((item) => <li key={pendingWeightKey(item)}>
        <Link to={`/satinalma/faturalar/${encodeURIComponent(item.invoiceId)}`}>{item.officialNumber}</Link>, {T.pendingLine(item.lineNo)}{item.adjustmentId === null ? '' : `, ${T.pendingReturn}`} (<time
          dateTime={item.enteredAtUtc}>{T.time(item.enteredAtUtc)}</time>){item.ownEntry ? <p>{T.pendingOwn}</p> : null}
        {item.blockedCode === null ? null : <p role="note">{invoiceWeightBlockedText(item.blockedCode)}</p>}</li>)}</ul>
      {data.data.truncated ? <p>{T.pendingMore}</p> : null}</>}
  </section>
}
