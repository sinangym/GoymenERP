import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useReceiptAdjustmentAttempt } from '../purchasing/useReceiptAdjustmentAttempt'
import type { AdjustmentOutcome } from '../purchasing/receiptAdjustmentApi'
import { fetchBaseCandidates, createBaseAllocation, type BaseSalesSource, type BaseAllocationCandidate, type BaseAllocationCreate, type BaseAllocation } from '../inventory/baseAllocationV2'
import { isBaseScrapQuantity } from '../inventory/stockScrapBaseV2'
import { parseQuantityInput } from './wirePrimitives'
import { BASE_SALES_ALLOCATION_TEXT as T } from './baseUnitSalesAllocationText'
interface Pending { readonly source: BaseSalesSource; readonly candidate: BaseAllocationCandidate; readonly request: BaseAllocationCreate }
export function BaseUnitSalesAllocationPanel({ source, namespace, entry, actor, enabled }: {
  readonly source: BaseSalesSource; readonly namespace: string; readonly entry: number; readonly actor: string | null; readonly enabled: boolean
}) {
  const boundary = useAuthBoundary()
  const [open, setOpen] = useState(false), [selected, setSelected] = useState(''), [quantity, setQuantity] = useState(''), [reason, setReason] = useState(''), [invalid, setInvalid] = useState(false)
  const scope = JSON.stringify([namespace, actor, source.companyId, 'base-sales-allocation-create', source.salesOrderId, source.salesOrderLineId])
  const fence = JSON.stringify([scope, entry, source.productId, source.productVersion, source.orderUnitId, enabled])
  const query = useQuery({ queryKey: [fence, 'native-base-candidates'], enabled: enabled && actor !== null && open, retry: false,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture(), answer = await fetchBaseCandidates(source, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, captured)
      return answer
    } })
  const attempt = useReceiptAdjustmentAttempt<Pending, BaseAllocation>(scope, fence, async (pending, key): Promise<AdjustmentOutcome<BaseAllocation>> => {
    const result = await createBaseAllocation(pending.source, pending.candidate, pending.request, key)
    if (result.type === 'applied') return { type: 'applied', response: result.response }
    if (result.type === 'failed') return result
    return { type: 'unknown', reason: result.reason === 'offline' ? 'offline' : result.reason === 'service-unavailable' ? 'service-unavailable' : result.reason === 'network-error' ? 'network-error' : 'malformed' }
  }, () => { setSelected(''); setQuantity(''); void query.refetch() })
  const data = !query.isFetching && query.data?.type === 'ok-single' ? query.data.data : null
  const send = () => {
    if (!enabled || actor === null || attempt.locked) return
    const candidate = data?.items.find(item => item.labelId === selected), parsed = parseQuantityInput(quantity), trimmed = reason.trim()
    if (!candidate || !parsed.ok || !isBaseScrapQuantity(parsed.value, candidate.quantityScale) || !trimmed || trimmed.length > 1000) { setInvalid(true); return }
    setInvalid(false)
    attempt.submit({ source, candidate, request: { allocationId: crypto.randomUUID(), salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId,
      labelId: candidate.labelId, expectedLabelVersion: candidate.labelVersion, quantity: parsed.value, reason: trimmed, reservedUntilUtc: null } })
  }
  if (!enabled || actor === null) return null
  return <section aria-label={T.heading}><h4>{T.heading}</h4>
    {!open ? <Button type="button" onClick={() => setOpen(true)}>{T.open}</Button> : <><p>{T.note}</p>
      <Button type="button" variant="secondary" disabled={attempt.locked} onClick={() => { setSelected(''); void query.refetch() }}>{T.refresh}</Button>
      {query.isFetching ? <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} /> : data === null
        ? <StateBlock subject={T.heading} state={classifyOutcome(query.data ?? { type: 'malformed' })} />
        : <>{data.items.length === 0 ? <p>{T.empty}</p> : <fieldset disabled={attempt.locked}>
          <Field label={T.label}>{props => <select {...props} value={selected} onChange={event => setSelected(event.target.value)}><option value="">{T.pick}</option>
            {data.items.map(item => <option key={item.labelId} value={item.labelId}>{item.labelCode} · {T.available}: {item.unreservedQuantity}</option>)}
          </select>}</Field>
          <Field label={T.quantity}>{props => <input {...props} inputMode="decimal" value={quantity} onChange={event => setQuantity(event.target.value)} />}</Field>
          <Field label={T.reason}>{props => <textarea {...props} maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} />}</Field>
          <Button type="button" onClick={send}>{T.save}</Button>
        </fieldset>}{data.truncated ? <p>{T.more}</p> : null}</>}
      {invalid ? <p role="alert">{T.invalid}</p> : null}
      {attempt.snapshot !== null && !attempt.sending ? <div role="alert"><p>{T.unknown}</p><Button type="button" onClick={attempt.retry}>{T.retry}</Button></div> : null}
      {attempt.outcome?.type === 'failed' ? <p role="alert">{T.failed} ({attempt.outcome.status})</p> : null}
      {attempt.outcome?.type === 'applied' ? <p role="status">{T.saved}</p> : null}
    </>}
  </section>
}
