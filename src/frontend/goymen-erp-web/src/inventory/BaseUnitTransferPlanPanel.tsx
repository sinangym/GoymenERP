import { useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { fetchTransferPlanDestinations, TRANSFER_PLAN_CAPABILITY, type TransferPlanDestination } from './transferPlanApi'
import { transferDispatchUtc } from './transferDispatchApi'
import { fetchBasePlanCandidates, sendBasePlan } from './transferBaseV2Api'
import { isBasePlanRequest, type BasePlanCandidate, type BasePlanRequest, type BaseTransfer } from './transferBaseV2Contract'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
import styles from './inventory.module.css'

function source(row: BasePlanCandidate) {
  const positions = new Map(row.physical.balances.map(balance => [JSON.stringify([balance.locationId, balance.custodianKind, balance.custodianId]), balance]))
  return positions.size === 1 ? [...positions.values()][0]! : null
}
export function BaseUnitTransferPlanPanel({ onPlanned }: { readonly onPlanned: (transfer: BaseTransfer) => void }) {
  const shell = useShellState(), key = contextKey(shell), boundary = useAuthBoundary()
  if (key === null || shell.activeContext?.scopeMode !== 'single' || !shell.activeContext.companyId || !hasCapability(shell, TRANSFER_PLAN_CAPABILITY)) return null
  const namespace = `${contextKeyString(key)}:${JSON.stringify(boundary.capture())}`
  return <Plan key={`${namespace}:${shell.routeEntryGeneration}`} companyId={shell.activeContext.companyId} namespace={namespace} onPlanned={onPlanned} />
}
function Plan({ companyId, namespace, onPlanned }: { readonly companyId: string; readonly namespace: string; readonly onPlanned: (transfer: BaseTransfer) => void }) {
  const boundary = useAuthBoundary(), alive = useRef(false)
  useLayoutEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  const [q, setQ] = useState<string | null>(null), [query, setQuery] = useState('')
  const [destinationQuery, setDestinationQuery] = useState(''), [dq, setDq] = useState<string | null>(null)
  const [selected, setSelected] = useState<readonly BasePlanCandidate[]>([]), [target, setTarget] = useState<TransferPlanDestination | null>(null)
  const [at, setAt] = useState(''), [error, setError] = useState<string | null>(null)
  const attempt = useScopedCommandAttempt<BasePlanRequest, BaseTransfer>('inventory.transfer.plan.v2', (payload, key) => sendBasePlan(companyId, payload, key), isBasePlanRequest)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const labels = useQuery({ queryKey: [namespace, 'base-transfer-plan-labels', q], retry: false, queryFn: async ({ signal }) => {
    const capture = boundary.capture(), result = await fetchBasePlanCandidates(companyId, q, signal)
    if (result.type === 'http') boundary.report(result.status, capture)
    return result
  } })
  const destinations = useQuery({ queryKey: [namespace, 'base-transfer-plan-destinations', dq], retry: false, queryFn: async ({ signal }) => {
    const capture = boundary.capture(), result = await fetchTransferPlanDestinations(companyId, dq, signal)
    if (result.type === 'http') boundary.report(result.status, capture)
    return result
  } })
  const rows = labels.data?.type === 'ok-single' ? labels.data.data : null
  const targets = destinations.data?.type === 'ok-single' ? destinations.data.data : null
  const current = selected.every(row => rows?.items.some(actual => JSON.stringify(actual) === JSON.stringify(row)))
    && (target === null || targets?.items.some(actual => JSON.stringify(actual) === JSON.stringify(target)))
  const busy = frozen || labels.isFetching || destinations.isFetching
  function refresh() { if (frozen) return; setSelected([]); setTarget(null); void labels.refetch(); void destinations.refetch() }
  function search(event: FormEvent, side: 'label' | 'destination') {
    event.preventDefault(); if (frozen) return
    const value = (side === 'label' ? query : destinationQuery).trim()
    if (value.length > (side === 'label' ? 64 : 200) || [...value].some(character => character.charCodeAt(0) < 32 || character.charCodeAt(0) === 127)) { setError(T.invalid); return }
    if (side === 'label') { setSelected([]); setQ(value || null); if ((value || null) === q) void labels.refetch() }
    else { setTarget(null); setDq(value || null); if ((value || null) === dq) void destinations.refetch() }
  }
  async function execute(payload?: BasePlanRequest) {
    const result = payload === undefined ? await attempt.retry() : await attempt.run(payload)
    if (!alive.current || result.type !== 'applied') return
    setSelected([]); setTarget(null); setAt(''); setError(null); void labels.refetch(); onPlanned(result.data)
  }
  function submit(event: FormEvent) {
    event.preventDefault(); if (busy || !current || selected.length === 0 || target === null) return
    const places = selected.map(source), first = places[0]
    const date = at === '' ? null : new Date(at), utc = date !== null && Number.isFinite(date.getTime()) ? date.toISOString() : null
    if (first == null || places.some(place => place === null || place.locationId !== first.locationId || place.custodianKind !== first.custodianKind || place.custodianId !== first.custodianId)
      || target.locationId === first.locationId && target.custodianKind === first.custodianKind && target.custodianId === first.custodianId || !transferDispatchUtc(utc)) { setError(T.invalid); return }
    const payload: BasePlanRequest = { transferId: crypto.randomUUID(), sourceLocationId: first.locationId,
      sourceCustodianKind: first.custodianKind, sourceCustodianId: first.custodianId, destinationLocationId: target.locationId,
      destinationCustodianKind: target.custodianKind, destinationCustodianId: target.custodianId, plannedAtUtc: utc,
      lines: selected.map(row => ({ lineId: crypto.randomUUID(), labelId: row.physical.labelId, expectedLabelVersion: row.physical.labelVersion, plannedQuantity: row.physical.physicalQuantity })) }
    setError(null); void execute(payload)
  }
  return <section aria-label={T.heading} className={styles.lineCard}>
    <h2>{T.heading}</h2><p>{T.scope}</p>
    {attempt.status.kind === 'busy' ? <p role="status">{T.pending}</p> : null}
    {attempt.hasPendingRetry && attempt.status.kind !== 'busy' ? <div><p role="alert">{T.unknown}</p><Button type="button" onClick={() => void execute()}>{T.retry}</Button></div> : null}
    {attempt.status.kind === 'refused' ? <StateBlock subject={T.heading} state={classifyOutcome({ type: 'http', status: attempt.status.status })} /> : null}
    {attempt.status.kind === 'applied' ? <p role="status">{T.saved}</p> : null}
    {error ? <p role="alert">{error}</p> : null}{!current ? <p role="alert">{T.stale}</p> : null}
    <Button type="button" disabled={busy} onClick={refresh}>{T.refresh}</Button>
    <form onSubmit={event => search(event, 'label')}><fieldset disabled={busy}><legend>{T.labels}</legend>
      <Field label={T.query}>{control => <input {...control} type="search" maxLength={64} value={query} onChange={event => setQuery(event.target.value)} />}</Field><Button type="submit">{T.search}</Button>
    </fieldset></form>
    {labels.isFetching ? <StateBlock subject={T.labels} state={{ kind: 'initial-loading' }} /> : rows === null ? <StateBlock subject={T.labels} state={classifyOutcome(labels.data ?? { type: 'malformed' })} /> : <>
      {rows.searchWindowFull ? <p role="status">{T.window}</p> : null}{rows.items.length === 0 ? <p>{T.noLabels}</p> : null}
      <table><caption>{T.labels}</caption><thead><tr><th scope="col">{T.select}</th><th scope="col">{T.labels}</th><th scope="col">{T.quantity}</th><th scope="col">{T.unit}</th></tr></thead><tbody>
        {rows.items.map(row => <tr key={row.physical.labelId}><td><input type="checkbox" aria-label={`${T.select}: ${row.physical.labelCode}`}
          disabled={busy || source(row) === null} checked={selected.some(value => value.physical.labelId === row.physical.labelId)} onChange={event => {
            setSelected(previous => event.target.checked ? [...previous, row] : previous.filter(value => value.physical.labelId !== row.physical.labelId))
          }} /></td><td>{row.physical.labelCode}{source(row) === null ? <p>{T.mixed}</p> : null}{row.hasActiveAllocation ? <p>{T.allocated}</p> : null}</td>
          <td>{row.physical.physicalQuantity}</td><td><details><summary>{T.unit}</summary>{row.physical.unitId} · {row.physical.unitProfileId} · {row.physical.unitProfileVersion}</details></td></tr>)}
      </tbody></table>
    </>}
    <form onSubmit={event => search(event, 'destination')}><fieldset disabled={busy}><legend>{T.destinations}</legend>
      <Field label={T.destinationQuery}>{control => <input {...control} type="search" maxLength={200} value={destinationQuery} onChange={event => setDestinationQuery(event.target.value)} />}</Field><Button type="submit">{T.search}</Button>
    </fieldset></form>
    {targets?.searchWindowFull ? <p role="status">{T.window}</p> : null}
    {destinations.isFetching ? <StateBlock subject={T.destinations} state={{ kind: 'initial-loading' }} /> : targets === null ? <StateBlock subject={T.destinations} state={classifyOutcome(destinations.data ?? { type: 'malformed' })} /> : null}
    <form onSubmit={submit}><fieldset disabled={busy || !current || rows === null || targets === null}>
      <Field label={T.destination}>{control => <select {...control} value={target?.locationId ?? ''} onChange={event => setTarget(targets?.items.find(row => row.locationId === event.target.value) ?? null)}>
        <option value="">{T.choose}</option>{targets?.items.map(row => <option key={row.locationId} value={row.locationId}>{row.siteCode} / {row.locationCode} — {row.locationName}</option>)}
      </select>}</Field>
      <Field label={T.at}>{control => <input {...control} type="datetime-local" step="1" value={at} onChange={event => setAt(event.target.value)} />}</Field>
      <Button type="submit" disabled={selected.length === 0 || target === null}>{T.submit}</Button>
    </fieldset></form>
  </section>
}
