import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import type { IncomingInvoice } from './incomingInvoiceContract'
import { fetchUnorderedServiceMatchOptions, type UnorderedServiceSelection } from './unorderedServiceInvoiceMatchApi'
import { UNORDERED_MATCH_TEXT as T } from './unorderedInvoiceMatchText'
export function UnorderedServiceInvoiceMatchChoices({ company, namespace, entry, invoice, selected, locked, onSelected }: {
  readonly company: string; readonly namespace: string; readonly entry: number; readonly invoice: IncomingInvoice;
  readonly selected: readonly UnorderedServiceSelection[]; readonly locked: boolean; readonly onSelected: (value: readonly UnorderedServiceSelection[]) => void
}) {
  const shell = useShellState(), boundary = useAuthBoundary(), [open, setOpen] = useState(false), [page, setPage] = useState(0)
  const allowed = hasCapability(shell, C.invoiceMatch) && shell.activeContext?.companyId === company
    && shell.activeContext.scopeMode === 'single' && invoice.status === 'Recorded'
  const query = useQuery({ queryKey: [namespace, entry, 'unordered-service-match-options', invoice.id, invoice.version, allowed, page],
    enabled: allowed && open, retry: false, queryFn: async ({ signal }) => {
      const auth = boundary.capture(), result = await fetchUnorderedServiceMatchOptions(company, invoice, page, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, auth)
      return result
    } })
  if (!allowed) return null
  const data = !query.isFetching && query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-label={T.serviceHeading}><Button type="button" disabled={locked} onClick={() => setOpen(!open)}>{T.serviceOpen}</Button>
    {!open ? null : <><p>{T.serviceNote}</p>{query.isFetching ? <StateBlock subject={T.serviceHeading} state={{ kind: 'initial-loading' }} /> : data === null
      ? <StateBlock subject={T.serviceHeading} state={classifyOutcome(query.data ?? { type: 'malformed' })} onRetry={() => void query.refetch()} />
      : <><fieldset disabled={locked}><legend>{T.serviceHeading}</legend>{data.items.length === 0 ? <p>{T.empty}</p> : null}
        {data.items.flatMap(item => item.invoiceLineIds.map(lineId => {
          const choice = selected.find(x => x.controlId === item.controlId && x.invoiceLineId === lineId)
          return <div key={`${item.controlId}:${lineId}`}><p>{invoice.officialNumber} · {invoice.lines.find(line => line.id === lineId)?.lineNo}</p>
            <p>{T.quantity}: {item.acceptedQuantity} · {T.available}: {item.availableQuantity}</p>
            <details><summary>{T.evidence}</summary><p>{item.acceptanceId} / {item.acceptanceLineId}</p></details>
            <label><input type="checkbox" checked={choice !== undefined} onChange={event => onSelected(event.target.checked
              ? [...selected, { invoiceLineId: lineId, controlId: item.controlId, quantity: '' }]
              : selected.filter(x => x.controlId !== item.controlId || x.invoiceLineId !== lineId))} />{T.serviceSelect}</label>
            {choice === undefined ? null : <Field label={T.serviceQuantity}>{props => <input {...props} inputMode="decimal" value={choice.quantity}
              onChange={event => onSelected(selected.map(x => x.controlId === item.controlId && x.invoiceLineId === lineId
                ? { ...x, quantity: event.target.value.replace(',', '.') } : x))} />}</Field>}
          </div>
        }))}</fieldset>{data.hasMore ? <p>{T.more}</p> : null}
        <Button type="button" disabled={locked || page === 0} onClick={() => setPage(page - 1)}>{T.previous}</Button>
        <Button type="button" disabled={locked || !data.hasMore} onClick={() => setPage(page + 1)}>{T.next}</Button></>}
    </>}
  </section>
}
