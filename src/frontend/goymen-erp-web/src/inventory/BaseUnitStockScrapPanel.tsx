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
import { recallRecordedByViewer, recordedByViewerKey, rememberRecordedByViewer } from './recordedByViewerStore'
import { fetchBaseScraps, recordBaseScrap, decideBaseScrap, isBaseScrapQuantity, type BaseScrapRequest, type BaseScrapView } from './stockScrapBaseV2'
import type { StockScrapDecisionRequest } from './stockScrapContract'
import { BASE_SCRAP_TEXT as T } from './stockScrapBaseTextV2'
type Pending = { readonly kind: 'record'; readonly request: BaseScrapRequest } | { readonly kind: 'decision'; readonly original: BaseScrapView; readonly request: StockScrapDecisionRequest }
export function BaseUnitStockScrapPanel({ label, namespace, entry, actor, canRecord, canApprove, onChanged }: {
  readonly label: InventoryLabelPhysicalV2; readonly namespace: string; readonly entry: number; readonly actor: string | null;
  readonly canRecord: boolean; readonly canApprove: boolean; readonly onChanged: () => void
}) {
  const boundary = useAuthBoundary(); const [quantity, setQuantity] = useState(''), [reason, setReason] = useState(''), [invalid, setInvalid] = useState(false)
  const [notes, setNotes] = useState<Readonly<Record<string, string>>>({})
  const mineKey = recordedByViewerKey('stock-scrap', actor, label.companyId, label.labelId)
  const [mine, setMine] = useState(() => recallRecordedByViewer(mineKey))
  const scope = JSON.stringify([namespace, actor, label.companyId, 'base-scrap', label.labelId])
  const fence = JSON.stringify([scope, entry, label.labelVersion, canRecord, canApprove])
  const query = useQuery({ queryKey: [fence, 'base-scraps'], enabled: canRecord || canApprove, retry: false,
    queryFn: async ({ signal }) => { const captured = boundary.capture(), answer = await fetchBaseScraps(label, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, captured)
      return answer } })
  const attempt = useReceiptAdjustmentAttempt<Pending, BaseScrapView>(scope, fence, async (pending, key): Promise<AdjustmentOutcome<BaseScrapView>> => {
    const result = pending.kind === 'record' ? await recordBaseScrap(label, pending.request, key) : await decideBaseScrap(label, pending.original, pending.request, key)
    if (result.type === 'applied') return { type: 'applied', response: result.response }
    if (result.type === 'failed') return result
    return { type: 'unknown', reason: result.reason === 'offline' ? 'offline' : result.reason === 'service-unavailable' ? 'service-unavailable' : 'malformed' }
  }, () => { void query.refetch(); onChanged() })
  const note = (value: string) => value.trim().length > 0 && value.trim().length <= 1000
  const record = () => {
    if (!canRecord || actor === null || attempt.locked) return
    const parsed = parseQuantityInput(quantity)
    if (!parsed.ok || !isBaseScrapQuantity(parsed.value, label.quantityScale!) || !note(reason)) { setInvalid(true); return }
    setInvalid(false); const scrapId = crypto.randomUUID(); setMine(current => rememberRecordedByViewer(mineKey, scrapId, current))
    attempt.submit({ kind: 'record', request: { scrapId, labelId: label.labelId, expectedLabelVersion: label.labelVersion,
      scrapQuantity: parsed.value, scrappedAtUtc: new Date().toISOString(), reason: reason.trim() } })
  }
  const decide = (original: BaseScrapView, decision: 'Approve' | 'Reject') => {
    if (!canApprove || actor === null || attempt.locked || mine.has(original.scrapId)) return
    const reason = notes[original.scrapId] ?? ''; if (!note(reason)) { setInvalid(true); return }
    setInvalid(false); attempt.submit({ kind: 'decision', original, request: { decision, reason: reason.trim() } })
  }
  const retryAllowed = (attempt.snapshot?.payload as Pending | undefined)?.kind === 'record' ? canRecord : canApprove
  if (!canRecord && !canApprove) return null
  const data = !query.isFetching && query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-label={T.heading}><h2>{T.heading}</h2><p>{T.note}</p>
    {canRecord ? <fieldset disabled={attempt.locked}><legend>{T.record}</legend>
      <Field label={T.quantity}>{props => <input {...props} inputMode="decimal" value={quantity} onChange={event => setQuantity(event.target.value)} />}</Field>
      <Field label={T.reason}>{props => <textarea {...props} maxLength={1000} value={reason} onChange={event => setReason(event.target.value)} />}</Field>
      <Button type="button" onClick={record}>{T.record}</Button></fieldset> : null}
    {invalid ? <p role="alert">{T.invalid}</p> : null}
    {query.isFetching ? <StateBlock subject={T.heading} state={{ kind: 'initial-loading' }} /> : data === null
      ? <StateBlock subject={T.heading} state={classifyOutcome(query.data ?? { type: 'malformed' })} onRetry={attempt.locked ? undefined : () => void query.refetch()} />
      : <>{data.items.length === 0 ? <p>{T.empty}</p> : data.items.map(item => <article key={item.scrapId}>
        <p>{item.reason}</p><dl><dt>{T.book}</dt><dd>{item.bookQuantity}</dd><dt>{T.quantity}</dt><dd>{item.scrapQuantity}</dd>
          <dt>{T.remaining}</dt><dd>{item.remainingQuantity}</dd></dl><p>{item.status === 'PendingApproval' ? T.pending : item.status === 'Approved' ? T.approved : T.rejected}</p>
        {item.status !== 'PendingApproval' || !canApprove ? null : mine.has(item.scrapId) ? <p>{T.own}</p> : <fieldset disabled={attempt.locked}>
          <Field label={T.decisionReason}>{props => <textarea {...props} maxLength={1000} value={notes[item.scrapId] ?? ''} onChange={event => setNotes(current => ({ ...current, [item.scrapId]: event.target.value }))} />}</Field>
          <Button type="button" onClick={() => decide(item, 'Approve')}>{T.approve}</Button><Button type="button" onClick={() => decide(item, 'Reject')}>{T.reject}</Button>
        </fieldset>}</article>)}{data.windowFull ? <p>{T.more}</p> : null}</>}
    {attempt.snapshot !== null && !attempt.sending ? <div role="alert"><p>{T.unknown}</p><Button type="button" disabled={attempt.sending || !retryAllowed} onClick={attempt.retry}>{T.retry}</Button></div> : null}
    {attempt.outcome?.type === 'failed' ? <p role="alert">{T.failed} ({attempt.outcome.status})</p> : null}
    {attempt.outcome?.type === 'applied' ? <p role="status">{T.saved}</p> : null}
  </section>
}
