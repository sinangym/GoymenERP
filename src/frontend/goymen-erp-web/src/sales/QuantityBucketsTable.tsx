import { DataTable, type DataTableColumn } from '../ui/DataTable'
import type { QuantityBuckets } from './quantityBuckets'
import { QUANTITY_BUCKETS_TEXT as T } from './salesText'

/** AG-049: one row per bağlantı or order line; the server's figures as they are ("Hesaplanamadı" for an unknown one). */
export interface QuantityBucketsRow {
  readonly key: string
  readonly label: string
  readonly unit: string
  readonly buckets: QuantityBuckets
}

const shown = (value: string | null, unit: string) => (value === null ? T.unknown : unit === '' ? value : `${value} ${unit}`)

export function QuantityBucketsTable({ label, rows, testId, of }: {
  readonly label: string
  readonly rows: readonly QuantityBucketsRow[]
  readonly testId: string
  /** Whose quantity the shipment counts to: the names of "counted" and "remaining" say it (SAT-D561). */
  readonly of: 'commitment' | 'orderLine'
}) {
  const columns: DataTableColumn<QuantityBucketsRow>[] = [
    { key: 'label', header: T.subject, cell: (row) => row.label },
    { key: 'undetermined', header: T.productUndetermined, align: 'end', cell: (row) => shown(row.buckets.productUndetermined, row.unit) },
    { key: 'not-requested', header: T.notRequested, align: 'end', cell: (row) => shown(row.buckets.notRequested, row.unit) },
    { key: 'open', header: T.openRequested, align: 'end', cell: (row) => shown(row.buckets.openRequested, row.unit) },
    { key: 'counted', header: T.countedShipped[of], align: 'end', cell: (row) => shown(row.buckets.countedShipped, row.unit) },
    { key: 'over', header: <>{T.overShipped}<br /><small>{T.overShippedNote[of]}</small></>, align: 'end', cell: (row) => shown(row.buckets.overShipped, row.unit) },
    { key: 'total', header: T.totalShipped, align: 'end', cell: (row) => shown(row.buckets.totalShipped, row.unit) },
    { key: 'beyond', header: T.requestedBeyondShare, align: 'end', cell: (row) => shown(row.buckets.requestedBeyondShare, row.unit) },
    { key: 'remaining', header: T.remaining[of], align: 'end', cell: (row) => shown(row.buckets.remaining, row.unit) },
    // The order has its own return section; the bağlantı shows the returns beside the share they never move by themselves.
    ...(of === 'commitment' ? [
      { key: 'returned', header: T.returned, align: 'end' as const, cell: (row: QuantityBucketsRow) => shown(row.buckets.returned, row.unit) },
      { key: 'with-customer', header: T.withCustomer, align: 'end' as const, cell: (row: QuantityBucketsRow) => shown(row.buckets.withCustomer, row.unit) },
    ] : []),
  ]
  return (
    <div data-testid={testId}>
      <DataTable label={label} columns={columns} rows={rows} rowKey={(row) => row.key}
        rowAttributes={(row) => ({ 'data-testid': `${testId}-${row.key}` })} />
      {of !== 'commitment' ? null : rows.filter((row) => row.buckets.shareCorrectionWaiting !== null && row.buckets.shareCorrectionWaiting !== '0').map((row) => (
        <p key={row.key} role="note" data-testid={`${testId}-${row.key}-correction`}>{T.shareCorrection(shown(row.buckets.shareCorrectionWaiting, row.unit))}</p>
      ))}
      <p>{T.note}</p>
    </div>
  )
}
