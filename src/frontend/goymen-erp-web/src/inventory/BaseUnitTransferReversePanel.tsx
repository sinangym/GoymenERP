import { useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { fetchBasePlanCandidates } from './transferBaseV2Api'
import { transferDispatchUtc } from './transferDispatchApi'
import type { BasePlanCandidate, BaseTransfer } from './transferBaseV2Contract'
import { eligibleReverseLabel, isBaseReverseRequest, sendBaseReverse, type BaseReverseRequest } from './transferBaseV2ReverseApi'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
import styles from './inventory.module.css'
interface Props { readonly transfer: BaseTransfer; readonly namespace: string; readonly onPlanned: (transfer: BaseTransfer) => void }
export function BaseUnitTransferReversePanel({ transfer, namespace, onPlanned }: Props) {
  const boundary = useAuthBoundary(), alive = useRef(false)
  useLayoutEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  const [occurrence, setOccurrence] = useState(''), [selected, setSelected] = useState<BasePlanCandidate | null>(null)
  const [query, setQuery] = useState(''), [q, setQ] = useState<string | null>(null)
  const [quantity, setQuantity] = useState(''), [at, setAt] = useState(''), [reason, setReason] = useState(''), [error, setError] = useState(false)
  const attempt = useScopedCommandAttempt<BaseReverseRequest, BaseTransfer>('inventory.transfer.reverse.v2',
    (payload,key) => sendBaseReverse(transfer.companyId,payload,key),isBaseReverseRequest)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const pending = attempt.pendingPayload, sameTarget = pending === null || pending.original.transferId === transfer.transferId && pending.original.companyId === transfer.companyId
  const candidates = useQuery({ queryKey:[namespace,'base-transfer-reverse-labels',transfer.transferId,transfer.version,q],retry:false,
    queryFn:async ({ signal }) => { const capture = boundary.capture(), result = await fetchBasePlanCandidates(transfer.companyId,q,signal)
      if (result.type === 'http') boundary.report(result.status,capture); return result } })
  const page = candidates.data?.type === 'ok-single' ? candidates.data.data : null
  const occurrences = transfer.lines.flatMap(line => (line.acceptances ?? []).map(receipt => ({ line,receipt,key:JSON.stringify([line.lineId,receipt.sequence]) })))
  const actual = occurrences.find(value => value.key === occurrence)
  const rows = actual === undefined ? [] : page?.items.filter(row => eligibleReverseLabel(transfer,actual.line.lineId,row)) ?? []
  const current = selected !== null && rows.some(row => JSON.stringify(row) === JSON.stringify(selected))
  async function execute(payload?: BaseReverseRequest) {
    if (payload === undefined && (!sameTarget || pending === null)) return
    const result = payload === undefined ? await attempt.retry() : await attempt.run(payload)
    if (!alive.current || result.type !== 'applied') return
    onPlanned(result.data)
  }
  function submit(event: FormEvent) {
    event.preventDefault()
    const date = at === '' ? null : new Date(at), utc = date !== null && Number.isFinite(date.getTime()) ? date.toISOString() : null
    if (frozen || candidates.isFetching || actual === undefined || selected === null || !current || !transferDispatchUtc(utc)) { setError(true); return }
    const payload: BaseReverseRequest = { original:transfer,currentLabel:selected,payload:{ reverseTransferId:crypto.randomUUID(),expectedOriginalVersion:transfer.version,
      plannedAtUtc:utc,reason:reason.trim(),lines:[{ lineId:crypto.randomUUID(),originalLineId:actual.line.lineId,originalAcceptanceSequence:actual.receipt.sequence,
        expectedLabelVersion:selected.physical.labelVersion,plannedQuantity:quantity }] } }
    if (!isBaseReverseRequest(payload)) { setError(true); return }; void execute(payload)
  }
  function search(event: FormEvent) {
    event.preventDefault(); if (frozen) return
    const next = query.trim()
    if (next.length > 64 || [...next].some(character => character.charCodeAt(0) < 32 || character.charCodeAt(0) === 127)) { setError(true); return }
    setSelected(null); setQ(next || null); if ((next || null) === q) void candidates.refetch()
  }
  if (occurrences.length === 0 && !attempt.hasPendingRetry) return null
  return <section aria-label={T.reverseHeading} className={styles.lineCard}>
    <h3>{T.reverseHeading}</h3><p>{T.reverseNote}</p>
    {attempt.status.kind === 'busy' ? <p role="status">{T.pending}</p> : null}
    {attempt.hasPendingRetry && sameTarget && attempt.status.kind !== 'busy' ? <><p role="alert">{T.unknown}</p><Button type="button" onClick={() => void execute()}>{T.retry}</Button></> : null}
    {!sameTarget && frozen ? <p role="alert">{T.otherReceiptPending}</p> : null}
    {attempt.status.kind === 'refused' ? <StateBlock subject={T.reverseHeading} state={classifyOutcome({ type:'http',status:attempt.status.status })} /> : null}
    {error ? <p role="alert">{T.reverseInvalid}</p> : null}
    <Field label={T.originalAcceptance}>{control => <select {...control} value={occurrence} disabled={frozen} onChange={event => { setOccurrence(event.target.value); setSelected(null); setQuantity('') }}>
      <option value="">{T.choose}</option>{occurrences.map(value => <option key={value.key} value={value.key}>
        {value.line.labelId} · {value.receipt.sequence} · {value.receipt.acceptedQuantity} · {value.receipt.acceptedAtUtc} · {value.receipt.receiptDocumentId}
      </option>)}
    </select>}</Field>
    <form onSubmit={search}><fieldset disabled={frozen}><legend>{T.currentReverseLabel}</legend>
      <Field label={T.query}>{control => <input {...control} type="search" value={query} maxLength={64} onChange={event => setQuery(event.target.value)} />}</Field><Button type="submit">{T.search}</Button>
    </fieldset></form>
    {candidates.isFetching ? <StateBlock subject={T.currentReverseLabel} state={{ kind:'initial-loading' }} /> : page === null
      ? <StateBlock subject={T.currentReverseLabel} state={classifyOutcome(candidates.data ?? { type:'malformed' })} /> : <>
        {page.searchWindowFull ? <p>{T.window}</p> : null}{actual !== undefined && rows.length === 0 ? <p>{T.reverseLabelMissing}</p> : null}
        <Field label={T.currentReverseLabel}>{control => <select {...control} disabled={frozen} value={current ? selected!.physical.labelId : ''} onChange={event => setSelected(rows.find(row => row.physical.labelId === event.target.value) ?? null)}>
          <option value="">{T.choose}</option>{rows.map(row => <option key={row.physical.labelId} value={row.physical.labelId}>{row.physical.labelCode} · {T.sourceVersion}: {row.physical.labelVersion}</option>)}
        </select>}</Field>
      </>}
    <form onSubmit={submit}><fieldset disabled={frozen || candidates.isFetching || !current}>
      <Field label={T.reverseQuantity}>{control => <input {...control} type="text" inputMode="decimal" value={quantity} onChange={event => setQuantity(event.target.value)} />}</Field>
      <Field label={T.reverseAt}>{control => <input {...control} type="datetime-local" step="1" value={at} onChange={event => setAt(event.target.value)} />}</Field>
      <Field label={T.reverseReason}>{control => <textarea {...control} maxLength={500} value={reason} onChange={event => setReason(event.target.value)} />}</Field>
      <Button type="submit">{T.reverseHeading}</Button>
    </fieldset></form>
  </section>
}
