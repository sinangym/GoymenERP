/**
 * B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410) on S-08: the service (HZM) order lines of the filtered
 * customer account that can be invoiced without a dispatch note. Each line is chosen with a quantity (proposed: the server's
 * remaining quantity, a smaller one invoices part of it); the chosen lines join the draft of a shipment group of the same
 * customer (SAT-D101 key, the server decides whether they fit) or make a service-only draft here.
 *
 * Money-free: no price or amount; the remaining quantity is the server's and no cap is computed here. Read states come from the
 * shared StateBlock; the service-only create is the same keyed attempt as a group's (./invoiceDraft.ts).
 */
import { useId, useState } from 'react'
import { MAX_INVOICE_DRAFT_SHARES, SALES_INVOICES_PATH } from './invoiceDraftApi'
import { INVOICE_NOT_READY_CODE, invoiceDraftCreateNotice, useInvoiceDraftCreate } from './invoiceDraft'
import { INVOICE_DRAFT_CREATE_TEXT as CT, INVOICE_SERVICE_LINE_TEXT as ST } from './invoiceDraftText'
import type { SalesInvoiceDetail } from './invoiceFinalizationContract'
import { serviceLineLabel, type InvoiceServiceLineCandidate, type InvoiceServiceLineCandidates } from './invoiceServiceLineContract'
import { draftOf, serviceLineSelection, type ServiceLineDrafts } from './invoiceServiceLines'
import { INVOICE_FINALIZATION_TEXT as T } from './invoiceText'
import { usePoolDirty } from './poolAttempt'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { Button } from '../ui/Button'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import styles from './SalesPool.module.css'

export function SalesInvoiceServiceLines({
  companyAccountId,
  read,
  onRetry,
  drafts,
  onDraftsChange,
  canCreate,
  onCreated,
  onConflict,
  loadingMore = false,
  moreFailed = false,
  onLoadMore,
  hiddenChosen = 0,
}: {
  readonly companyAccountId: string
  /** The service-line read of the account (the pages read so far); undefined while the first read is in flight. */
  readonly read: ViewOutcome<InvoiceServiceLineCandidates> | undefined
  readonly onRetry: () => void
  /** The next page (the server's `nextCursor`) is being read / its read failed; the shown lines stay. */
  readonly loadingMore?: boolean
  readonly moreFailed?: boolean
  /** Reads the next page with the server's cursor; a failed page is retried with the SAME cursor, never automatically. */
  readonly onLoadMore?: () => void
  /** Chosen lines no longer shown (the first page was read again and dropped the next pages): kept, but not sent. */
  readonly hiddenChosen?: number
  readonly drafts: ServiceLineDrafts
  readonly onDraftsChange: (next: ServiceLineDrafts) => void
  readonly canCreate: boolean
  readonly onCreated: (detail: SalesInvoiceDetail) => void
  /** A conflict other than `invoice_not_ready`: the lists are read again. */
  readonly onConflict: () => void
}) {
  const headingId = useId()
  const data = read?.type === 'ok-single' ? read.data : null
  const header = (
    <>
      <h2 id={headingId} className={styles.subtitle}>{ST.heading}</h2>
      <p className={styles.muted}>{ST.intro}</p>
    </>
  )
  if (data === null) {
    const state: RemoteViewState<unknown> =
      read === undefined ? { kind: 'initial-loading' } : (classifyOutcome(read) as RemoteViewState<unknown>)
    return (
      <section className={styles.section} aria-labelledby={headingId} data-testid="sales-invoice-service-lines">
        {header}
        <StateBlock state={state} subject={ST.subject} onRetry={onRetry} />
      </section>
    )
  }
  return (
    <section className={styles.section} aria-labelledby={headingId} data-testid="sales-invoice-service-lines">
      {header}
      {data.items.length === 0 && data.nextCursor === null ? (
        <StateBlock state={{ kind: 'empty-filtered' }} subject={ST.subject} />
      ) : data.items.length === 0 ? null : (
        <ServiceLineTable lines={data.items} drafts={drafts} onDraftsChange={onDraftsChange} editable={canCreate} />
      )}
      {hiddenChosen > 0 ? (
        <p role="status" className={styles.notice} data-testid="sales-invoice-service-lines-hidden-chosen">
          {ST.hiddenChosen(hiddenChosen)}
        </p>
      ) : null}
      {moreFailed ? (
        <p role="alert" className={styles.notice} data-testid="sales-invoice-service-lines-more-failed">{ST.moreFailed}</p>
      ) : null}
      {data.nextCursor !== null && onLoadMore !== undefined ? (
        <div className={styles.actions}>
          <Button type="button" variant="secondary" disabled={loadingMore} onClick={onLoadMore}
            data-testid="sales-invoice-service-lines-load-more">
            {loadingMore ? ST.loadingMore : ST.loadMore}
          </Button>
        </div>
      ) : null}
      {canCreate && data.items.length > 0 ? (
        <ServiceOnlyCreate
          companyAccountId={companyAccountId}
          lines={data.items}
          drafts={drafts}
          onCreated={onCreated}
          onConflict={onConflict}
        />
      ) : null}
    </section>
  )
}

function ServiceLineTable({
  lines,
  drafts,
  onDraftsChange,
  editable,
}: {
  readonly lines: readonly InvoiceServiceLineCandidate[]
  readonly drafts: ServiceLineDrafts
  readonly onDraftsChange: (next: ServiceLineDrafts) => void
  readonly editable: boolean
}) {
  const selection = serviceLineSelection(lines, drafts)
  const errors = selection.ok ? {} : selection.errors
  const change = (line: InvoiceServiceLineCandidate, next: Partial<{ chosen: boolean; quantity: string }>) =>
    onDraftsChange({ ...drafts, [line.salesOrderLineId]: { ...draftOf(drafts, line), ...next } })
  const chosenCount = lines.filter((line) => draftOf(drafts, line).chosen).length

  const columns: DataTableColumn<InvoiceServiceLineCandidate>[] = [
    {
      key: 'order',
      header: ST.order,
      pin: 'start',
      cell: (line) =>
        editable ? (
          <label>
            <input
              type="checkbox"
              checked={draftOf(drafts, line).chosen}
              onChange={(event) => change(line, { chosen: event.target.checked })}
              aria-label={ST.select(serviceLineLabel(line))}
              data-testid={`sales-invoice-service-line-${line.salesOrderLineId}-select`}
            />{' '}
            {serviceLineLabel(line)}
          </label>
        ) : (
          serviceLineLabel(line)
        ),
    },
    { key: 'product', header: ST.product, cell: (line) => `${line.productCode} ${line.productName}` },
    { key: 'unit', header: ST.unit, cell: (line) => line.unitCode },
    { key: 'ordered', header: ST.ordered, align: 'end', cell: (line) => <span className={styles.numeric}>{line.ordered}</span> },
    { key: 'invoiced', header: ST.invoiced, align: 'end', cell: (line) => <span className={styles.numeric}>{line.invoiced}</span> },
    { key: 'remaining', header: ST.remaining, align: 'end', cell: (line) => <span className={styles.numeric}>{line.remaining}</span> },
  ]
  if (editable) {
    columns.push({
      key: 'quantity',
      header: ST.quantity,
      align: 'end',
      cell: (line) => {
        const draft = draftOf(drafts, line)
        const error = errors[line.salesOrderLineId]
        const errorId = `sales-invoice-service-line-${line.salesOrderLineId}-quantity-error`
        return (
          <>
            <input
              type="text"
              inputMode="decimal"
              value={draft.quantity}
              disabled={!draft.chosen}
              aria-label={ST.quantityLabel(serviceLineLabel(line))}
              aria-invalid={error === undefined ? undefined : true}
              aria-describedby={error === undefined ? undefined : errorId}
              onChange={(event) => change(line, { quantity: event.target.value })}
              data-testid={`sales-invoice-service-line-${line.salesOrderLineId}-quantity`}
            />
            {error === undefined ? null : (
              <span id={errorId} role="alert" className={styles.notice}>{ST.quantityError[error]}</span>
            )}
          </>
        )
      },
    })
  }

  return (
    <>
      {editable ? <p className={styles.muted} data-testid="sales-invoice-service-lines-count">{ST.selectedCount(chosenCount)}</p> : null}
      <DataTable
        label={ST.caption}
        columns={columns}
        rows={lines}
        rowKey={(line) => line.salesOrderLineId}
        rowAttributes={(line) => ({ 'data-sales-order-line-id': line.salesOrderLineId })}
      />
    </>
  )
}

/** A draft of the chosen service lines only (no shipment share), under its own keyed attempt per customer account. */
function ServiceOnlyCreate({
  companyAccountId,
  lines,
  drafts,
  onCreated,
  onConflict,
}: {
  readonly companyAccountId: string
  readonly lines: readonly InvoiceServiceLineCandidate[]
  readonly drafts: ServiceLineDrafts
  readonly onCreated: (detail: SalesInvoiceDetail) => void
  readonly onConflict: () => void
}) {
  const identity = `service:${companyAccountId}`
  const [localError, setLocalError] = useState<string | null>(null)
  const attempt = useInvoiceDraftCreate(identity, [], (next) => {
    if (next.phase === 'completed') onCreated(next.result)
    else if (next.phase === 'failed' && next.failure === 'conflict' && next.problem?.code !== INVOICE_NOT_READY_CODE) onConflict()
  })
  usePoolDirty(`sales.invoice.create:${identity}`, attempt.frozen)
  const labelOf = (salesOrderLineId: string) => {
    const line = lines.find((candidate) => candidate.salesOrderLineId.toLowerCase() === salesOrderLineId.toLowerCase())
    return line === undefined ? null : serviceLineLabel(line)
  }
  const notice = invoiceDraftCreateNotice(attempt.state, attempt.blockedChange, () => null, labelOf)
  const locked = attempt.frozen || attempt.state.phase === 'completed'

  function create() {
    const selection = serviceLineSelection(lines, drafts)
    if (!selection.ok) {
      setLocalError(CT.serviceLinesInvalid)
      return
    }
    if (selection.choices.length === 0) {
      setLocalError(ST.noneSelected)
      return
    }
    if (selection.choices.length > MAX_INVOICE_DRAFT_SHARES) {
      setLocalError(CT.tooMany(MAX_INVOICE_DRAFT_SHARES))
      return
    }
    setLocalError(null)
    if (attempt.state.phase === 'failed' && attempt.state.unresolvedSince === undefined) attempt.reset()
    attempt.submit(SALES_INVOICES_PATH, { companyAccountId, shipmentIds: [], serviceLines: selection.choices })
  }

  return (
    <div className={styles.section} role="group" aria-label={ST.serviceOnlyHeading} data-testid="sales-invoice-service-only-draft">
      {localError === null ? null : (
        <p role="alert" className={styles.notice} data-testid="sales-invoice-service-only-draft-error">{localError}</p>
      )}
      <div className={styles.actions}>
        <Button type="button" variant="primary" disabled={locked} onClick={create} data-testid="sales-invoice-service-only-draft-create">
          {ST.serviceOnlyCreate}
        </Button>
      </div>
      {notice === null ? null : (
        <div role={notice.role} className={styles.notice} data-testid="sales-invoice-service-only-draft-notice">
          <p>{notice.message}</p>
          {notice.reasons.length > 0 ? (
            <ul aria-label={CT.notReady}>
              {notice.reasons.map((reason, position) => (
                <li key={`${position}:${reason}`}>{reason}</li>
              ))}
            </ul>
          ) : null}
        </div>
      )}
      {attempt.frozen && attempt.state.phase !== 'submitting' ? (
        <div className={styles.actions}>
          <Button type="button" variant="secondary" onClick={attempt.retry} data-testid="sales-invoice-service-only-draft-retry">
            {T.retry}
          </Button>
          <Button type="button" variant="ghost" onClick={attempt.leave} data-testid="sales-invoice-service-only-draft-abandon">
            {T.abandon}
          </Button>
        </div>
      ) : null}
    </div>
  )
}
