import { useLayoutEffect, useRef, useState } from 'react'
import { DecimalInputNote } from '../ui/DecimalInputNote'
import { useQuery } from '@tanstack/react-query'
import { fetchGoodsReceiptOptions, fetchGoodsReceiptQuantityComparison, fetchGoodsReceipts, recordGoodsReceipt } from './goodsReceiptApi'
import { receiptQuantityInput, type GoodsReceipt, type GoodsReceiptRequest, type GoodsReceiptResponse } from './goodsReceiptContract'
import { recallReceiptAttempt, receiptAttemptScope, receiptIdentity, reserveReceiptAttempt, settleReceiptAttempt, type ReceiptAttempt } from './goodsReceiptAttempt'
import { pieceCountInput } from './goodsReceiptBatchContract'
import { RECEIPT_COST_CLASS_AT_RECEIPT, RECEIPT_COST_CLASS_LABEL, RECEIPT_COST_CLASS_WARNING, receiptCostClassText,
  type ReceiptCostClass } from './receiptCostClass'
import { ReceiptCostClassSelect } from './ReceiptCostClassSelect'
import { GoodsReceiptQuantityComparison } from './GoodsReceiptQuantityComparison'
import { OverdeliveryFigures, OverdeliveryRequest } from './ReceiptOverdelivery'
import { RECEIPT_OVERDELIVERY_TEXT as O } from './receiptOverdeliveryText'
import { useOverdeliverySubmission } from './useOverdeliverySubmission'
import { PieceKilogramsComparison } from './PieceKilogramsComparison'
import { GOODS_RECEIPT_PROBLEM_TEXT, GOODS_RECEIPT_TEXT as T } from './goodsReceiptText'
import type { PurchaseOrderDetail, PurchaseOrderLine } from './contract'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { CERTIFICATE_REQUEST_LABEL } from '../ui/certificateRequest'
import { CertificateRequestText } from '../ui/CertificateRequest'
import styles from './purchasing.module.css'

/** The single receipt recorded nothing: this delivery goes on as a one-label bulk receipt that waits for the approver. */
const OVERDELIVERY_APPROVAL_REQUIRED = 'purchasing_goods_receipt_overdelivery_approval_required'

interface Props {
  readonly enabled: boolean
  /** The query namespace (capability generation + context revision): fences DATA reads only. */
  readonly binding: string
  /** The durable attempt identity (`receiptAttemptBinding`): binds a pending receipt across a capability refresh. */
  readonly attemptBinding: string
  readonly detail: PurchaseOrderDetail
  readonly onRecorded: () => void
}

export function GoodsReceiptPanel(props: Props) {
  if (!props.enabled || props.detail.lines.length === 0) return null
  return <ReceiptWorkspace {...props} />
}

function ReceiptWorkspace(props: Props) {
  const boundary = useAuthBoundary()
  const history = useQuery({
    queryKey: [props.binding, 'purchase-goods-receipts', props.detail.order.id, props.detail.order.version],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchGoodsReceipts(props.detail, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const refresh = () => { props.onRecorded(); void history.refetch() }
  return <section aria-label={T.heading}>
    <h2>{T.heading}</h2><p className={styles.note}>{T.note}</p>
    {props.detail.lines.map((line) => <ReceiptLine key={line.lineId} {...props} line={line} onRecorded={refresh} />)}
    <h3>{T.history}</h3>
    {history.data?.type === 'ok-single' ? <>
      {history.data.data.searchWindowFull ? <p>{T.limited}</p> : null}
      {history.data.data.items.length === 0 ? <p>{T.empty}</p> : <ul>{history.data.data.items.map((receipt) =>
        <ReceiptHistoryItem key={receipt.acceptanceId} binding={props.binding} detail={props.detail} receipt={receipt} />)}</ul>}
    </> : <StateBlock subject={T.history} state={history.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(history.data)}
      onRetry={() => void history.refetch()} />}
  </section>
}

function ReceiptHistoryItem({ binding, detail, receipt }: {
  readonly binding: string
  readonly detail: PurchaseOrderDetail
  readonly receipt: GoodsReceipt
}) {
  const boundary = useAuthBoundary()
  const comparison = useQuery({
    queryKey: [binding, 'purchase-goods-receipt-comparison', detail.order.companyId, detail.order.id,
      receipt.acceptanceId, receipt.purchaseOrderVersion],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchGoodsReceiptQuantityComparison(detail, receipt, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  return <li data-testid={`goods-receipt-${receipt.acceptanceId}`}>
    <strong>{receipt.labelCode}</strong>: {T.accepted} {receipt.acceptedQuantity}; {T.measured} {receipt.measuredQuantityKg}{receipt.pieceCount === undefined ? '' : `; ${T.countedPieces} ${receipt.pieceCount}`}; {RECEIPT_COST_CLASS_AT_RECEIPT}: {receiptCostClassText(receipt.costClass)}. {receipt.initialBlock === 'Free' ? T.initialFree : T.initialBlocked}
    {comparison.data?.type === 'ok-single'
      ? <GoodsReceiptQuantityComparison comparison={comparison.data.data} />
      : <StateBlock subject={T.comparisonHeading}
          state={comparison.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(comparison.data)}
          onRetry={() => void comparison.refetch()} />}
  </li>
}

function ReceiptLine({ binding, attemptBinding, detail, line, onRecorded }: Props & { readonly line: PurchaseOrderLine }) {
  const boundary = useAuthBoundary()
  const scope = receiptAttemptScope(attemptBinding, detail.order.id, line.lineId)
  const [initial] = useState(() => recallReceiptAttempt(scope))
  const [pending, setPending] = useState<ReceiptAttempt | null>(initial)
  const [phase, setPhase] = useState<'idle' | 'sending' | 'unknown' | 'failed' | 'done'>(initial === null ? 'idle' : 'unknown')
  const [answer, setAnswer] = useState<GoodsReceiptResponse | null>(null)
  const [failureCode, setFailureCode] = useState<string | null>(null)
  const [locationId, setLocationId] = useState(initial?.payload.locationId ?? '')
  const [accepted, setAccepted] = useState(initial?.payload.acceptedQuantity ?? '')
  const [measured, setMeasured] = useState(initial?.payload.measuredQuantityKg ?? '')
  const [pieces, setPieces] = useState(initial?.payload.pieceCount === undefined ? '' : String(initial.payload.pieceCount))
  const [costClass, setCostClass] = useState<ReceiptCostClass | undefined>(initial?.payload.costClass)
  const [piecesMissing, setPiecesMissing] = useState(false)
  const [labelCode, setLabelCode] = useState(initial?.payload.labelCode ?? '')
  const [heat, setHeat] = useState(initial?.payload.heatNumber ?? '')
  const [coil, setCoil] = useState(initial?.payload.coilNumber ?? '')
  const [invalid, setInvalid] = useState(false)
  const [chosenSlice, setChosenSlice] = useState(initial?.payload.deliverySliceId ?? '')
  const [sliceMissing, setSliceMissing] = useState(false)
  // AG-177: the delivery refused because it needs the overdelivery approval; nothing of it was recorded.
  const [refused, setRefused] = useState<GoodsReceiptRequest | null>(null)
  const approval = useOverdeliverySubmission({ attemptBinding, companyId: detail.order.companyId, orderId: detail.order.id,
    lineId: line.lineId, onSettled: () => { onRecorded(); void options.refetch() } })
  const inFlight = useRef(false)
  const generation = useRef(0)
  useLayoutEffect(() => {
    generation.current += 1
    return () => { generation.current += 1 }
  }, [scope])
  const active = detail.order.status === 'Approved' && line.remaining !== '0'
  const options = useQuery({
    queryKey: [binding, 'purchase-goods-receipt-options', detail.order.id, line.lineId, detail.order.version, line.productVersion],
    enabled: active,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchGoodsReceiptOptions(detail, line, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const locations = options.data?.type === 'ok-single' ? options.data.data.locations : []
  // KIM-D128: only the server knows whether this kilogram line's product is also counted in pieces.
  const countsPieces = options.data?.type === 'ok-single' && options.data.data.pieceCountRequired === true
  const slices = options.data?.type === 'ok-single' ? options.data.data.deliverySlices ?? [] : []
  const openSlices = slices.filter((slice) => slice.remainingQuantity !== '0')
  // One open slice is taken as it is and shown; with more than one the user chooses. A choice that is no longer open does not count.
  const slice = openSlices.length === 1 ? openSlices[0] : openSlices.find((candidate) => candidate.sliceId === chosenSlice)
  const waiting = refused !== null && refused.expectedPurchaseOrderVersion === detail.order.version ? refused : null
  const id = `goods-receipt-line-${line.lineNo}`

  async function send(snapshot: ReceiptAttempt) {
    if (inFlight.current || snapshot.binding !== scope) return
    inFlight.current = true
    const live = generation.current
    const wasUnknown = pending !== null
    const security = boundary.capture()
    reserveReceiptAttempt(snapshot)
    setPending(snapshot)
    setPhase('sending')
    const outcome = await recordGoodsReceipt(detail, line.lineId, snapshot.payload, snapshot.key)
    if (generation.current !== live) return
    inFlight.current = false
    if (outcome.type === 'failed') boundary.report(outcome.status, security)
    if (outcome.type === 'unknown' || outcome.type === 'failed' && wasUnknown) { setPhase('unknown'); return }
    settleReceiptAttempt(snapshot)
    setPending(null)
    if (outcome.type === 'applied') {
      setAnswer(outcome.response)
      setPhase('done')
      onRecorded()
      void options.refetch()
    } else {
      setFailureCode(outcome.code)
      if (outcome.code === OVERDELIVERY_APPROVAL_REQUIRED) setRefused(snapshot.payload)
      setPhase('failed')
      if (outcome.status === 409) { onRecorded(); void options.refetch() }
    }
  }

  function submit(event: React.FormEvent) {
    event.preventDefault()
    if (pending !== null || approval.blocked || !active || inFlight.current) return
    const acceptedQuantity = receiptQuantityInput(accepted)
    const measuredQuantityKg = receiptQuantityInput(measured)
    if (acceptedQuantity === null || measuredQuantityKg === null || !locations.some((location) => location.locationId === locationId)
      || labelCode.trim() === '' || labelCode.trim().length > 64 || heat.trim().length > 64 || coil.trim().length > 64) {
      setInvalid(true); return
    }
    setInvalid(false)
    const pieceCount = countsPieces ? pieceCountInput(pieces) : null
    if (countsPieces && pieceCount === null) { setPiecesMissing(true); return }
    setPiecesMissing(false)
    if (openSlices.length > 0 && slice === undefined) { setSliceMissing(true); return }
    setSliceMissing(false)
    setRefused(null)
    approval.reset()
    const payload: GoodsReceiptRequest = { expectedPurchaseOrderVersion: detail.order.version, expectedProductVersion: line.productVersion,
      acceptanceId: receiptIdentity(), acceptedQuantity, measuredQuantityKg, locationId,
      lotId: receiptIdentity(), labelId: receiptIdentity(), labelCode: labelCode.trim(), heatNumber: heat.trim() || null,
      coilNumber: coil.trim() || null, movementId: receiptIdentity(), occurredAtUtc: new Date().toISOString(),
      ...(slice === undefined ? {} : { deliverySliceId: slice.sliceId, deliveryScheduleVersion: slice.scheduleVersion }),
      ...(pieceCount === null ? {} : { pieceCount: Number(pieceCount) }), ...(costClass === undefined ? {} : { costClass }) }
    void send({ binding: scope, key: receiptIdentity(), payload })
  }

  return <section className={styles.actionCard} aria-labelledby={`${id}-heading`} data-testid={id}>
    <h3 id={`${id}-heading`}>{T.line} {line.lineNo}</h3>
    {line.certificateRequest === undefined || line.certificateRequest === 'NotSpecified' ? null
      : <p className={styles.note} data-testid={`${id}-certificate-request`}>{CERTIFICATE_REQUEST_LABEL}: <CertificateRequestText value={line.certificateRequest} />. {T.certificateSeparate}</p>}
    {phase === 'sending' ? <p role="status">{T.sending}</p> : null}
    {phase === 'unknown' && pending !== null ? <div className={styles.warningCard}><p role="alert">{T.unknown}</p>
      <Button type="button" onClick={() => void send(pending)}>{T.retry}</Button></div> : null}
    {phase === 'failed' ? <p role="alert" className={styles.error}>
      {failureCode !== null && Object.hasOwn(GOODS_RECEIPT_PROBLEM_TEXT, failureCode) ? GOODS_RECEIPT_PROBLEM_TEXT[failureCode] : T.failed}</p> : null}
    {phase === 'done' && answer !== null ? <p role="status" className={styles.success}>
      {answer.isReplay ? T.replayed : T.saved} {answer.receipt.labelCode}: {answer.receipt.initialBlock === 'Free' ? T.initialFree : T.initialBlocked}. {receiptCostClassText(answer.receipt.costClass)}
    </p> : null}
    <OverdeliveryRequest refused={waiting} phase={approval.phase} unit={options.data?.type === 'ok-single' ? options.data.data.lineUnitKind : undefined}
      slice={slices.find((candidate) => candidate.sliceId === waiting?.deliverySliceId)} lineRemaining={line.remaining}
      testId={`${id}-overdelivery-request`} onSend={approval.send} onRetry={approval.retry} />
    {phase === 'done' && answer?.overdelivery !== undefined && answer.overdelivery.outcome !== 'None'
      ? <div className={answer.overdelivery.outcome === 'Warning' ? styles.warningCard : undefined}>
        {answer.overdelivery.outcome === 'Warning' ? <p role="alert">{O.warning}</p> : null}
        <OverdeliveryFigures judged={answer.overdelivery} received={answer.receipt.acceptedQuantity} testId={`${id}-overdelivery`} />
      </div> : null}
    {phase === 'done' && answer?.pieceKilograms !== undefined
      ? <PieceKilogramsComparison comparison={answer.pieceKilograms} testId={`${id}-piece-kilograms`} /> : null}
    {phase === 'done' && answer !== null && answer.futureSupplyReleases.length > 0
      ? <div className={styles.warningCard} role="alert" data-testid={`${id}-future-supply-released`}>
        <p><strong>{T.futureSupplyReleasedHeading}</strong></p>
        <p>{T.futureSupplyReleasedNote}</p>
        <ul>{answer.futureSupplyReleases.map((release) => <li key={release.futureAllocationId}>
          {T.futureSupplyReleasedItem(release.releasedQuantity, T.futureSupplyReleaseReason[release.failureCode])}</li>)}</ul>
      </div> : null}
    {active && options.data?.type !== 'ok-single' ? <StateBlock subject={T.location}
      state={options.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(options.data)} onRetry={() => void options.refetch()} /> : null}
    {options.data?.type === 'ok-single' && options.data.data.searchWindowFull ? <p>{T.limited}</p> : null}
    {active && options.data?.type === 'ok-single' ? <aside className={styles.note} aria-label={T.futureSupplyHeading}
      data-testid={`${id}-future-supply-summary`}>
      <h4>{T.futureSupplyHeading}</h4>
      <p>{options.data.data.futureSupply.activeAllocatedQuantity === '0' ? T.futureSupplyNone
        : T.futureSupplyAllocated(options.data.data.futureSupply.activeAllocatedQuantity)}</p>
      <p>{T.futureSupplyAdvisory}</p>
    </aside> : null}
    {active && options.data?.type === 'ok-single' && locations.length === 0 ? <p>{T.noLocation}</p> : null}
    <form className={styles.createForm} onSubmit={submit} noValidate>
      <fieldset disabled={!active || pending !== null || approval.blocked || phase === 'sending'}><legend>{T.heading}</legend>
        <div className={styles.formGrid}>
          <label htmlFor={`${id}-location`}>{T.location}</label>
          <select id={`${id}-location`} value={locationId} onChange={(event) => setLocationId(event.target.value)}><option value="">{T.choose}</option>
            {locations.map((location) => <option key={location.locationId} value={location.locationId}>
              {location.siteName} / {location.locationCode} {location.locationName}</option>)}
          </select>
          {openSlices.length > 0 ? <>
            <label htmlFor={`${id}-slice`}>{O.slice}</label>
            <select id={`${id}-slice`} value={slice?.sliceId ?? ''} disabled={openSlices.length === 1} aria-describedby={`${id}-slice-note`}
              onChange={(event) => { setChosenSlice(event.target.value); setSliceMissing(false) }}>
              {openSlices.length > 1 ? <option value="">{T.choose}</option> : null}
              {openSlices.map((option) => <option key={option.sliceId} value={option.sliceId}>
                {O.sliceOption(option.sliceNo, option.deliveryDate, option.remainingQuantity)}</option>)}
            </select>
          </> : null}
          <label htmlFor={`${id}-accepted`}>{T.accepted}</label><input id={`${id}-accepted`} inputMode="decimal" value={accepted} onChange={(event) => setAccepted(event.target.value)} />
          <label htmlFor={`${id}-measured`}>{T.measured}</label><input id={`${id}-measured`} inputMode="decimal" value={measured} onChange={(event) => setMeasured(event.target.value)} />
          {countsPieces ? <>
            <label htmlFor={`${id}-pieces`}>{T.countedPieces}</label><input id={`${id}-pieces`} inputMode="numeric" value={pieces}
              aria-describedby={`${id}-pieces-note`} aria-invalid={piecesMissing || undefined}
              onChange={(event) => { setPieces(event.target.value); setPiecesMissing(false) }} />
          </> : null}
          <label htmlFor={`${id}-cost-class`}>{RECEIPT_COST_CLASS_LABEL}</label>
          <ReceiptCostClassSelect control={{ id: `${id}-cost-class`, 'aria-describedby': costClass === undefined ? `${id}-cost-class-note` : undefined }}
            value={costClass} onChange={setCostClass} />
          <label htmlFor={`${id}-label`}>{T.label}</label><input id={`${id}-label`} value={labelCode} maxLength={64} onChange={(event) => setLabelCode(event.target.value)} />
          <label htmlFor={`${id}-heat`}>{T.heat}</label><input id={`${id}-heat`} value={heat} maxLength={64} onChange={(event) => setHeat(event.target.value)} />
          <label htmlFor={`${id}-coil`}>{T.coil}</label><input id={`${id}-coil`} value={coil} maxLength={64} onChange={(event) => setCoil(event.target.value)} />
        </div>
        {slices.length > 0 ? <p id={`${id}-slice-note`} className={styles.note}>
          {openSlices.length === 0 ? O.sliceNone : openSlices.length === 1 ? O.sliceSingle : O.sliceChoose}</p> : null}
        {costClass === undefined ? <p id={`${id}-cost-class-note`} className={styles.warningCard}>{RECEIPT_COST_CLASS_WARNING}</p> : null}
        {countsPieces ? <p id={`${id}-pieces-note`} className={styles.note}>{T.countedPiecesNote}</p> : null}
        {piecesMissing ? <p role="alert">{T.countedPiecesRequired}</p> : null}
        {sliceMissing ? <p role="alert">{O.sliceRequired}</p> : null}
        {invalid ? <p role="alert">{T.invalid}</p> : null}<DecimalInputNote values={[accepted, measured]} />
        <Button type="submit" variant="primary" disabled={!locations.some((location) => location.locationId === locationId)}>{T.save}</Button>
      </fieldset>
    </form>
  </section>
}
