import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { Field } from '../ui/Field'
import { Button } from '../ui/Button'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import type { UnorderedAcceptanceRecord } from './unorderedAcceptanceContract'
import type { UnorderedAcceptanceScope } from './unorderedAcceptanceApi'
import { fetchUnorderedPhysicalOptions, isUnorderedPhysicalRequest, recordUnorderedPhysicalReceipt,
  type UnorderedPhysicalReceipt as Receipt, type UnorderedPhysicalRequest, type UnorderedPhysicalOptions } from './unorderedPhysicalReceiptApi'
import { COST_CLASS_UNAVAILABLE, COST_CLASS_UNAVAILABLE_TEXT, RECEIPT_COST_CLASS_AT_RECEIPT, RECEIPT_COST_CLASS_LABEL, RECEIPT_COST_CLASS_WARNING, receiptCostClassText,
  type ReceiptCostClass } from './receiptCostClass'
import { ReceiptCostClassSelect } from './ReceiptCostClassSelect'
import { UNORDERED_PHYSICAL_TEXT as T } from './unorderedPhysicalReceiptText'

/** Consumes the actual newly recorded owner source. No arbitrary occurrence, product or profile identity input. */
export function UnorderedPhysicalReceipt({ scope, occurrence, readScope, onPendingChange, initialOptions }: {
  readonly initialOptions?: UnorderedPhysicalOptions
  readonly scope: UnorderedAcceptanceScope
  readonly occurrence: UnorderedAcceptanceRecord
  readonly readScope: () => UnorderedAcceptanceScope | null
  readonly onPendingChange: (pending: boolean) => void
}) {
  const live = useRef({ scope, occurrence, readScope })
  live.current = { scope, occurrence, readScope }
  const source = occurrence.source
  const [location, setLocation] = useState('')
  const [label, setLabel] = useState('')
  const [heat, setHeat] = useState('')
  const [coil, setCoil] = useState('')
  const [kg, setKg] = useState('')
  const [pieces, setPieces] = useState('')
  const [costClass, setCostClass] = useState<ReceiptCostClass>()
  const [invalid, setInvalid] = useState(false)
  const options = useQuery({
    queryKey: ['nopo-physical-options', scope.sessionBinding, scope.actorId, scope.companyId, scope.contextRevision, source.acceptanceId, source.acceptanceLineId],
    enabled: initialOptions === undefined, retry: false, gcTime: 0, staleTime: 0,
    queryFn: ({ signal }) => fetchUnorderedPhysicalOptions(scope, occurrence, readScope, signal),
  })
  const unknownRetry = useRef(false)
  const attempt = useScopedCommandAttempt<UnorderedPhysicalRequest, Receipt>(
    `purchasing.unordered-physical-receipt:${source.acceptanceId}:${source.acceptanceLineId}`,
    (request, key) => {
      const current = live.current
      return recordUnorderedPhysicalReceipt(current.scope, current.occurrence, request, key, current.readScope, unknownRetry.current)
    }, isUnorderedPhysicalRequest)
  useLayoutEffect(() => { unknownRetry.current = attempt.status.kind === 'unknown' }, [attempt.status.kind])
  useEffect(() => { onPendingChange(attempt.hasPendingRetry || attempt.status.kind === 'busy') }, [attempt.hasPendingRetry, attempt.status.kind, onPendingChange])
  const data = initialOptions ?? (options.data?.type === 'ok-single' && !options.isFetching ? options.data.data : null)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry || attempt.status.kind === 'applied' || data?.existingReceipt !== undefined
  const submit = () => {
    if (frozen || data === null || !data.locations.some(row => row.locationId === location)) return
    const request: UnorderedPhysicalRequest = {
      receiptId: crypto.randomUUID(), expectedAcceptanceVersion: String(data.occurrence.source.version),
      lotId: crypto.randomUUID(), labelId: crypto.randomUUID(), movementId: crypto.randomUUID(),
      locationId: location, labelCode: label, heatNumber: heat === '' ? null : heat,
      coilNumber: coil === '' ? null : coil, measuredQuantityKg: data.baseUnit === undefined ? kg : null,
      pieceCount: data.baseUnit !== undefined || pieces === '' ? null : /^[1-9][0-9]*$/.test(pieces) ? Number(pieces) : 0,
      ...(data.baseUnit === undefined ? {} : { baseQuantity: data.occurrence.source.acceptedQuantity }),
      ...(data.baseUnit !== undefined || costClass === undefined ? {} : { costClass }),
    }
    if (!isUnorderedPhysicalRequest(request)) { setInvalid(true); return }
    setInvalid(false)
    void attempt.run(request)
  }
  return <section aria-label={T.heading}>
    <h2>{T.heading}</h2>
    <p>{T.help}</p>
    <p>{T.accepted}: {source.acceptedQuantity}</p>
    {options.isFetching ? <p role="status">{T.loading}</p> : options.data !== undefined && options.data.type !== 'ok-single'
      ? <StateBlock state={classifyOutcome(options.data)} subject={T.heading} /> : null}
    {data?.existingReceipt !== undefined ? <>
      <p role="status">{T.done}</p>
      <p>{RECEIPT_COST_CLASS_AT_RECEIPT}: {receiptCostClassText(data.existingReceipt.physical.costClass)}</p>
    </> : null}
    <fieldset disabled={frozen || data === null}>
      <Field label={T.location}>{props => <select {...props} value={location} onChange={event => setLocation(event.target.value)}>
        <option value="">{T.choose}</option>
        {data?.locations.map(row => <option key={row.locationId} value={row.locationId}>
          {row.siteName} — {row.locationCode} — {row.locationName}
        </option>)}
      </select>}</Field>
      {data?.searchWindowFull ? <p>{T.locationsFull}</p> : null}
      <Field label={T.label}>{props => <input {...props} maxLength={64} value={label} onChange={event => setLabel(event.target.value)} />}</Field>
      <Field label={T.heat}>{props => <input {...props} maxLength={64} value={heat} onChange={event => setHeat(event.target.value)} />}</Field>
      <Field label={T.coil}>{props => <input {...props} maxLength={64} value={coil} onChange={event => setCoil(event.target.value)} />}</Field>
      {data?.baseUnit !== undefined ? <p>{T.baseQuantity}: {source.acceptedQuantity}</p> : <>
        <Field label={T.kg}>{props => <input {...props} inputMode="decimal" value={kg} onChange={event => setKg(event.target.value)} />}</Field>
        <Field label={T.pieces}>{props => <input {...props} inputMode="numeric" value={pieces} onChange={event => setPieces(event.target.value)} />}</Field>
        {/* Goods received outside kilograms take no class; the field is not offered there. */}
        <Field label={RECEIPT_COST_CLASS_LABEL}>{props => <ReceiptCostClassSelect control={props} value={costClass} onChange={setCostClass} />}</Field>
        {costClass === undefined && !frozen ? <p>{RECEIPT_COST_CLASS_WARNING}</p> : null}
      </>}
      <Button type="button" onClick={submit}>{T.save}</Button>
    </fieldset>
    {invalid ? <p role="alert">{T.invalid}</p> : null}
    {attempt.status.kind === 'busy' ? <p role="status">{T.sending}</p> : null}
    {attempt.status.kind === 'unknown' ? <p role="alert">{T.unknown}</p> : null}
    {attempt.status.kind === 'refused' ? <p role="alert">
      {attempt.status.code === COST_CLASS_UNAVAILABLE ? COST_CLASS_UNAVAILABLE_TEXT : `${T.refused} (${attempt.status.status})`}</p> : null}
    {attempt.hasPendingRetry ? <Button type="button" disabled={attempt.status.kind === 'busy'} onClick={() => void attempt.retry()}>{T.retry}</Button> : null}
    {attempt.status.kind === 'applied' ? <p role="status">{T.done}</p> : null}
  </section>
}
