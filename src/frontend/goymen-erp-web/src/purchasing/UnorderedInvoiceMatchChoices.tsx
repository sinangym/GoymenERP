import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import type { IncomingInvoice } from './incomingInvoiceContract'
import { fetchUnorderedMatchOptions, type UnorderedMatchOption } from './unorderedInvoiceMatchApi'
import { UNORDERED_MATCH_TEXT as T } from './unorderedInvoiceMatchText'
export function UnorderedInvoiceMatchChoices({ company, namespace, entry, invoice, selected, locked, onSelected }: {
  readonly company: string; readonly namespace: string; readonly entry: number; readonly invoice: IncomingInvoice;
  readonly selected: readonly UnorderedMatchOption[]; readonly locked: boolean; readonly onSelected: (value: readonly UnorderedMatchOption[]) => void
}) {
  const shell = useShellState(), boundary = useAuthBoundary(), [open, setOpen] = useState(false), [page, setPage] = useState(0)
  const allowed = hasCapability(shell, C.invoiceMatch) && shell.activeContext?.companyId === company && shell.activeContext.scopeMode === 'single' && invoice.status === 'Recorded'
  const query = useQuery({ queryKey: [namespace, entry, 'unordered-invoice-match-options', invoice.id, invoice.version, allowed, page],
    enabled: allowed && open, retry: false, queryFn: async ({ signal }) => {
      const auth = boundary.capture(), result = await fetchUnorderedMatchOptions(company, invoice, page, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, auth)
      return result
    } })
  if (!allowed) return null
  const data = !query.isFetching && query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-label={T.heading}><Button type="button" disabled={locked} onClick={() => setOpen(!open)}>{T.open}</Button>
    {!open ? null : <><p>{T.note}</p>{query.isFetching ? <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} /> : data === null
      ? <StateBlock subject={T.heading} state={classifyOutcome(query.data ?? { type: 'malformed' })} onRetry={() => void query.refetch()} />
      : <><fieldset disabled={locked}><legend>{T.heading}</legend>{data.items.length === 0 ? <p>{T.empty}</p> : null}
        {data.items.map(item => <div key={item.reviewId}><p>{invoice.officialNumber} · {invoice.lines.find(line => line.id === item.invoiceLineId)?.lineNo}</p>
          <p>{T.quantity}: {item.quantity}</p><details><summary>{T.evidence}</summary><p>{item.receiptId}</p></details>
          <label><input type="checkbox" checked={selected.some(value => value.reviewId === item.reviewId)} onChange={event => onSelected(event.target.checked
            ? [...selected.filter(value => value.invoiceLineId !== item.invoiceLineId
                || item.acceptedQuantity !== undefined && value.acceptedQuantity !== undefined), item] : selected.filter(value => value.reviewId !== item.reviewId))} />{T.select}</label></div>)}
        </fieldset>{data.hasMore ? <p>{T.more}</p> : null}
        <Button type="button" disabled={locked || page === 0} onClick={() => setPage(page - 1)}>{T.previous}</Button>
        <Button type="button" disabled={locked || !data.hasMore} onClick={() => setPage(page + 1)}>{T.next}</Button></>}
    </>}
  </section>
}
