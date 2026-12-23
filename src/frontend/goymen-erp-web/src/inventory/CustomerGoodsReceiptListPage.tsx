import { useQuery } from '@tanstack/react-query'
import { Link, useLocation } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { DataTable } from '../ui/DataTable'
import { CUSTOMER_RECEIPT_RECORD_CAPABILITY, CUSTOMER_RECEIPT_ROUTE, customerArrivalReceiptPath, customerReceiptPath } from './capabilities'
import { fetchCustomerArrivals, fetchCustomerReceipts } from './customerGoodsReceiptApi'
import type { CustomerArrivalList, CustomerReceiptList } from './customerGoodsReceiptContract'
import { CUSTOMER_RECEIPT_TEXT as T } from './customerGoodsReceiptText'
import styles from './inventory.module.css'

/** URT-D38 (AG-042): the newest customer goods receipts of the active company. */
export function CustomerGoodsReceiptListPage() {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const entry: unknown = useLocation().state
  const canRecord = hasCapability(shell, CUSTOMER_RECEIPT_RECORD_CAPABILITY)
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const query = useQuery({
    queryKey: ['inventory-customer-receipts', namespace, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null,
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCustomerReceipts(companyId!, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const waiting = useQuery({
    queryKey: ['inventory-customer-arrivals', namespace, shell.routeEntryGeneration],
    enabled: namespace !== null && companyId !== null,
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCustomerArrivals(companyId!, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const state: RemoteViewState<CustomerReceiptList> = companyId === null || namespace === null ? { kind: 'no-authorized-company' }
    : query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' }) as RemoteViewState<CustomerReceiptList>
  return <div className={styles.page}>
    <header className={styles.header}>
      <div><h1>{T.listTitle}</h1><p>{T.listIntro}</p></div>
      {canRecord ? <div className={styles.actions}>
        <Link className={styles.primaryLink} to={CUSTOMER_RECEIPT_ROUTE.create}>{T.newReceipt}</Link>
        <Link to={CUSTOMER_RECEIPT_ROUTE.arrival}>{T.newArrival}</Link></div> : null}
    </header>
    {(entry as { customerArrival?: unknown } | null)?.customerArrival === 'recorded'
      ? <p role="status" className={styles.successCard}>{T.arrivalRecorded}</p> : null}
    {companyId === null || namespace === null ? null : <Waiting canRecord={canRecord} onRetry={() => void waiting.refetch()}
      state={(waiting.isPending ? { kind: 'initial-loading' }
        : classifyOutcome(waiting.data ?? { type: 'malformed' })) as RemoteViewState<CustomerArrivalList>} />}
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
      : state.data.items.length === 0 ? <p role="status">{T.empty}</p>
        : <>
          {state.data.windowFull ? <p role="note">{T.windowFull}</p> : null}
          <DataTable label={T.listCaption} rows={state.data.items} rowKey={(row) => row.receiptId} columns={[
            { key: 'date', header: T.receivedOn, cell: (row) => row.receivedOn },
            { key: 'owner', header: T.owner, cell: (row) => row.ownerName ?? T.ownerUnnamed(row.ownerPartyId) },
            { key: 'document', header: T.document, cell: (row) => row.documentNumber ?? T.none },
            { key: 'lines', header: T.lineCount, align: 'end', cell: (row) => T.lineCountOf(row.lineCount, row.reversedLineCount) },
            { key: 'kg', header: T.totalKg, align: 'end', cell: (row) => row.totalKg },
            { key: 'open', header: T.open, cell: (row) => <Link to={customerReceiptPath(row.receiptId)}
              aria-label={`${T.open}: ${row.ownerName ?? T.ownerUnnamed(row.ownerPartyId)}, ${row.documentNumber ?? row.receivedOn}`}>{T.open}</Link> },
          ]} />
        </>}
  </div>
}

/** Goods that stand here without their papers, apart from the receipts: none of them is stock. */
function Waiting({ state, canRecord, onRetry }: {
  readonly state: RemoteViewState<CustomerArrivalList>; readonly canRecord: boolean; readonly onRetry: () => void
}) {
  return <section><h2>{T.waitingTitle}</h2><p>{T.waitingIntro}</p>
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.arrivalSubject} onRetry={onRetry} />
      : state.data.items.length === 0 ? <p>{T.waitingEmpty}</p>
        : <>
          {state.data.windowFull ? <p role="note">{T.waitingWindowFull}</p> : null}
          <DataTable label={T.waitingCaption} rows={state.data.items} rowKey={(row) => row.arrivalId} columns={[
            { key: 'reference', header: T.temporaryReference, cell: (row) => row.temporaryReference },
            { key: 'arrived', header: T.arrivedAt, cell: (row) => new Date(row.arrivedAtUtc).toLocaleString('tr-TR', { dateStyle: 'short', timeStyle: 'short' }) },
            { key: 'owner', header: T.owner, cell: (row) => row.ownerName ?? T.ownerUnnamed(row.ownerPartyId) },
            { key: 'missing', header: T.missing, cell: (row) => T.missingOf(row.documentMissing, row.weighingMissing) },
            { key: 'responsible', header: T.responsible, cell: (row) => row.responsiblePerson },
            { key: 'place', header: T.waitingPlace, cell: (row) => row.locationName ?? `…${row.locationId.slice(-8)}` },
            { key: 'declared', header: T.declared, align: 'end', cell: (row) => row.declaredKg ?? T.none },
            { key: 'accept', header: T.accept, cell: (row) => canRecord
              ? <Link to={customerArrivalReceiptPath(row.arrivalId)} aria-label={T.acceptOf(row.temporaryReference)}>{T.accept}</Link> : T.none },
          ]} />
        </>}
  </section>
}
