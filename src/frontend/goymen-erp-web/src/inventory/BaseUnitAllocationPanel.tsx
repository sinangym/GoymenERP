import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { parseQuantityInput } from '../sales/wirePrimitives'
import { useReceiptAdjustmentAttempt } from '../purchasing/useReceiptAdjustmentAttempt'
import type { AdjustmentOutcome } from '../purchasing/receiptAdjustmentApi'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { isBaseScrapQuantity } from './stockScrapBaseV2'
import { fetchBaseLabelAllocations, releaseBaseAllocation, resizeBaseAllocation,
  type BaseAllocation, type BaseAllocationRelease, type BaseAllocationResize } from './baseAllocationV2'
import { BASE_ALLOCATION_TEXT as T } from './baseAllocationTextV2'

type Pending = { readonly kind: 'release'; readonly original: BaseAllocation; readonly request: BaseAllocationRelease }
  | { readonly kind: 'resize'; readonly original: BaseAllocation; readonly request: BaseAllocationResize }
export function BaseUnitAllocationPanel({ label, namespace, entry, actor, enabled, onChanged }: {
  readonly label: InventoryLabelPhysicalV2; readonly namespace: string; readonly entry: number; readonly actor: string | null;
  readonly enabled: boolean; readonly onChanged: () => void
}) {
  const boundary = useAuthBoundary()
  const [quantities, setQuantities] = useState<Readonly<Record<string, string>>>({})
  const [reasons, setReasons] = useState<Readonly<Record<string, string>>>({})
  const [invalid, setInvalid] = useState(false)
  const scope = JSON.stringify([namespace, actor, label.companyId, 'base-allocation', label.labelId])
  const fence = JSON.stringify([scope, entry, label.labelVersion, enabled])
  const query = useQuery({ queryKey: [fence, 'native-base-allocations'], enabled, retry: false,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture(), answer = await fetchBaseLabelAllocations(label, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, captured)
      return answer
    } })
  const attempt = useReceiptAdjustmentAttempt<Pending, BaseAllocation>(scope, fence, async (pending, key): Promise<AdjustmentOutcome<BaseAllocation>> => {
    const result = pending.kind === 'release' ? await releaseBaseAllocation(label, pending.original, pending.request, key)
      : await resizeBaseAllocation(label, pending.original, pending.request, key)
    if (result.type === 'applied') return { type: 'applied', response: result.response }
    if (result.type === 'failed') return result
    return { type: 'unknown', reason: result.reason === 'offline' ? 'offline' : result.reason === 'service-unavailable' ? 'service-unavailable' : result.reason === 'network-error' ? 'network-error' : 'malformed' }
  }, () => { void query.refetch(); onChanged() })
  const send = (original: BaseAllocation, kind: 'release' | 'resize') => {
    if (!enabled || actor === null || attempt.locked) return
    const reason = (reasons[original.allocationId] ?? '').trim()
    if (!reason || reason.length > 1000) { setInvalid(true); return }
    const common = { expectedAllocationVersion: original.version, reason }
    if (kind === 'release') { setInvalid(false); attempt.submit({ kind, original, request: common }); return }
    const quantity = parseQuantityInput(quantities[original.allocationId] ?? '')
    if (!quantity.ok || !isBaseScrapQuantity(quantity.value, original.quantityScale)) { setInvalid(true); return }
    setInvalid(false)
    attempt.submit({ kind, original, request: { ...common, salesOrderId: original.demandId, salesOrderLineId: original.demandLineId,
      targetLabelId: label.labelId, expectedTargetLabelVersion: label.labelVersion, quantity: quantity.value, newAllocationId: null } })
  }
  if (!enabled) return null
  const data = !query.isFetching && query.data?.type === 'ok-single' ? query.data.data : null
  const unresolved = attempt.snapshot !== null && !attempt.sending
  return <section aria-label={T.heading}><h2>{T.heading}</h2><p>{T.note}</p>
    <Button type="button" variant="secondary" disabled={attempt.locked} onClick={() => { void query.refetch(); onChanged() }}>{T.refresh}</Button>
    {query.isFetching ? <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} /> : data === null
      ? <StateBlock subject={T.heading} state={classifyOutcome(query.data ?? { type: 'malformed' })} />
      : <>{data.items.length === 0 ? <p>{T.empty}</p> : data.items.map(item => <article key={item.allocation.allocationId}>
        <p>{item.allocation.reason}</p><dl><dt>{T.allocated}</dt><dd>{item.allocation.allocatedQuantity}</dd><dt>{T.remaining}</dt><dd>{item.allocation.remainingQuantity}</dd></dl>
        <p>{item.allocation.status === 'Active' ? T.active : item.allocation.status === 'Consumed' ? T.consumed : T.released}</p>
        {item.allocation.status !== 'Active' ? null : <fieldset disabled={attempt.locked}><legend>{item.allocation.reason}</legend>
          <Field label={T.quantity}>{props => <input {...props} inputMode="decimal" value={quantities[item.allocation.allocationId] ?? ''}
            onChange={event => setQuantities(current => ({ ...current, [item.allocation.allocationId]: event.target.value }))} />}</Field>
          <Field label={T.reason}>{props => <textarea {...props} maxLength={1000} value={reasons[item.allocation.allocationId] ?? ''}
            onChange={event => setReasons(current => ({ ...current, [item.allocation.allocationId]: event.target.value }))} />}</Field>
          <Button type="button" onClick={() => send(item.allocation, 'resize')}>{T.resize}</Button>
          <Button type="button" onClick={() => send(item.allocation, 'release')}>{T.release}</Button>
        </fieldset>}
        {item.changes.length === 0 ? null : <details><summary>{T.history}</summary>{item.changes.map(change => <p key={change.changeId}>{change.sourceRemainingQuantity} → {change.targetRemainingQuantity} · {change.reason}</p>)}</details>}
      </article>)}{data.windowFull ? <p>{T.more}</p> : null}</>}
    {invalid ? <p role="alert">{T.invalid}</p> : null}
    {unresolved ? <div role="alert"><p>{T.unknown}</p><Button type="button" onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {attempt.outcome?.type === 'failed' ? <p role="alert">{T.failed} ({attempt.outcome.status})</p> : null}
    {attempt.outcome?.type === 'applied' ? <p role="status">{T.saved}</p> : null}
  </section>
}
