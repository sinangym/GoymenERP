import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useLocation, useParams } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { DataTable } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { CUSTOMER_RECEIPT_REVERSE_CAPABILITY, CUSTOMER_RECEIPT_ROUTE, INVENTORY_STOCK_POSITIONS_CAPABILITY } from './capabilities'
import { fetchCustomerReceipt, reverseCustomerReceiptLine, type ReverseReceiptLineRequest } from './customerGoodsReceiptApi'
import type { CustomerReceipt, CustomerReceiptLine } from './customerGoodsReceiptContract'
import { dropAttempt, keepAttempt, recallUndo, undoPendingKey, type PendingAttempt } from './customerGoodsReceiptPending'
import { CUSTOMER_RECEIPT_TEXT as T, customerReceiptRefusal } from './customerGoodsReceiptText'
import { inventoryLabelDetailPath } from './labelDetailRoute'
import styles from './inventory.module.css'

export function CustomerGoodsReceiptDetailPage() {
  const shell = useShellState()
  const { receiptId } = useParams()
  const key = contextKey(shell)
  const context = shell.activeContext
  if (key === null || context?.scopeMode !== 'single' || context.companyId === null || !context.userId || receiptId === undefined) {
    return <div className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} /></div>
  }
  const namespace = contextKeyString(key)
  return <ReceiptDetail key={`${namespace}::${receiptId}::${shell.routeEntryGeneration}`} namespace={namespace}
    companyId={context.companyId} actorId={context.userId} receiptId={receiptId} />
}

function ReceiptDetail({ namespace, companyId, actorId, receiptId }: {
  readonly namespace: string; readonly companyId: string; readonly actorId: string; readonly receiptId: string
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const entry: unknown = useLocation().state
  const arrived = (entry as { customerReceipt?: unknown } | null)?.customerReceipt
  const [undoing, setUndoing] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(arrived === 'recorded' ? T.recorded : arrived === 'replayed' ? T.replayed : null)
  const query = useQuery({
    queryKey: ['inventory-customer-receipt', namespace, receiptId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCustomerReceipt(companyId, receiptId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const state = (query.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<CustomerReceipt>
  if (state.kind !== 'ready') {
    return <div className={styles.page}>{message === null ? null : <p role="status">{message}</p>}
      <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} /></div>
  }
  const receipt = state.data
  const canUndo = hasCapability(shell, CUSTOMER_RECEIPT_REVERSE_CAPABILITY)
  const canOpenLabel = hasCapability(shell, INVENTORY_STOCK_POSITIONS_CAPABILITY)
  const selected = receipt.lines.find((line) => line.lineId === undoing && line.reversal === null)
  return <div className={styles.page}>
    <header className={styles.header}><h1>{T.detailTitle}</h1><Link to={CUSTOMER_RECEIPT_ROUTE.list}>{T.back}</Link></header>
    {message === null ? null : <p role="status" className={styles.successCard}>{message}</p>}
    <dl className={styles.facts}>
      <div><dt>{T.owner}</dt><dd>{receipt.ownerName ?? T.ownerUnnamed(receipt.ownerPartyId)}</dd></div>
      <div><dt>{T.location}</dt><dd>{receipt.locationName ?? `…${receipt.locationId.slice(-8)}`}</dd></div>
      <div><dt>{T.receivedOn}</dt><dd>{receipt.receivedOn}</dd></div>
      <div><dt>{T.documentNumber}</dt><dd>{receipt.documentNumber ?? T.none}</dd></div>
      <div><dt>{T.documentDate}</dt><dd>{receipt.documentDate ?? T.none}</dd></div>
      <div><dt>{T.weighingTicket}</dt><dd>{receipt.weighingTicketNumber ?? T.none}</dd></div>
      <div><dt>{T.totalKg}</dt><dd>{receipt.totalKg}</dd></div>
      {receipt.note === null ? null : <div><dt>{T.note}</dt><dd>{receipt.note}</dd></div>}
    </dl>
    <section><h2>{T.linesTitle}</h2>
      {canOpenLabel ? <p>{T.labelHint}</p> : null}
      <DataTable label={T.linesCaption} rows={receipt.lines} rowKey={(line) => line.lineId} columns={[
        { key: 'label', header: T.labelCode, cell: (line) => canOpenLabel
          ? <Link to={inventoryLabelDetailPath(line.labelId)}>{line.labelCode}</Link> : line.labelCode },
        { key: 'product', header: T.product, cell: (line) => `${line.productCode} - ${line.productName}` },
        { key: 'heat', header: T.heatCoil, cell: (line) => `${line.heatNumber ?? T.none} / ${line.coilNumber ?? T.none}` },
        { key: 'kg', header: T.kg, align: 'end', cell: (line) => line.quantityKg },
        { key: 'count', header: T.count, align: 'end', cell: (line) => line.pieceCount ?? T.none },
        { key: 'status', header: T.status, cell: (line) => line.reversal !== null ? T.reversed(line.reversal.reason)
          : canUndo ? <>{T.inStock} <Button type="button" size="sm" aria-label={T.undoTitle(line.labelCode)}
            onClick={() => { setMessage(null); setUndoing(line.lineId) }}>{T.undo}</Button></> : T.inStock },
      ]} />
    </section>
    {selected === undefined || !canUndo ? null : <UndoPanel key={selected.lineId} receiptId={receiptId} line={selected} companyId={companyId}
      pendingKey={undoPendingKey(shell.sessionEpoch, actorId, companyId, selected.lineId)} onClose={() => setUndoing(null)}
      onUndone={() => { setUndoing(null); setMessage(T.undone); void query.refetch() }} />}
  </div>
}

function UndoPanel({ receiptId, line, companyId, pendingKey, onClose, onUndone }: {
  readonly receiptId: string; readonly line: CustomerReceiptLine; readonly companyId: string; readonly pendingKey: string
  readonly onClose: () => void; readonly onUndone: () => void
}) {
  const boundary = useAuthBoundary()
  const [pending, setPending] = useState<PendingAttempt<ReverseReceiptLineRequest> | null>(() => recallUndo(pendingKey))
  const [unknown, setUnknown] = useState(pending !== null)
  const [reason, setReason] = useState(pending?.payload.reason ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const mounted = useRef(true)
  const inFlight = useRef(false)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (inFlight.current) return
    if (pending === null && reason.trim() === '') { setError(T.reasonRequired); return }
    const attempt = pending ?? { idempotencyKey: globalThis.crypto.randomUUID(),
      payload: { expectedLabelVersion: line.labelVersion, reason: reason.trim() } }
    inFlight.current = true
    keepAttempt(pendingKey, attempt)
    setPending(attempt); setBusy(true); setError(null)
    const security = boundary.capture()
    const outcome = await reverseCustomerReceiptLine(receiptId, line.lineId, attempt.payload, companyId, attempt.idempotencyKey)
    inFlight.current = false
    if (outcome.type === 'applied') dropAttempt(pendingKey)
    if (!mounted.current) return
    setBusy(false)
    if (outcome.type === 'applied') { onUndone(); return }
    if (outcome.type === 'unknown') { setUnknown(true); return }
    const refused = outcome.status === 401 || outcome.status === 403
    if (refused) boundary.report(outcome.status, security)
    setError(customerReceiptRefusal(outcome.status, outcome.code))
    if (refused && unknown) return
    dropAttempt(pendingKey); setPending(null); setUnknown(false)
  }

  return <form className={styles.warningCard} onSubmit={(event) => void submit(event)} aria-label={T.undoTitle(line.labelCode)} noValidate>
    <h2>{T.undoTitle(line.labelCode)}</h2>
    <p>{T.undoWarning}</p>
    {unknown ? <p role="alert">{T.unknownResult}</p> : null}
    <Field label={T.reason} error={error}>{(control) => <textarea {...control} value={reason} maxLength={1000} disabled={pending !== null || busy}
      onChange={(event) => setReason(event.target.value)} />}</Field>
    <div className={styles.actions}>
      <Button type="submit" variant="danger" disabled={busy}>{busy ? T.saving : unknown ? T.resend : T.undoConfirm}</Button>
      <Button type="button" disabled={busy} onClick={onClose}>{T.cancel}</Button>
    </div>
  </form>
}
