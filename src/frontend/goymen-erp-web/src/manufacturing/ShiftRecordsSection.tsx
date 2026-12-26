import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { orderDetailPath } from './capabilities'
import { inventoryLabelTracePath } from '../inventory/capabilities'
import { OUTPUT_CLASS_LABEL } from './manufacturingText'
import { fetchShiftRecords, type ShiftHours, type ShiftRecords } from './shiftRecordsApi'
import { SHIFT_RECORDS_TEXT as T, SHIFT_RECORD_KIND_LABEL } from './shiftRecordsText'
import styles from './OrderDetailPage.module.css'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'

interface ShiftRecordsProps {
  readonly namespace: string; readonly routeEntryGeneration: number; readonly companyId: string
  readonly workCenterId: string; readonly orderId: string; readonly orderVersion: number | string; readonly canOpenTrace: boolean
}

const range = (hours: ShiftHours) => `${hours.start}–${hours.end}`

/** URT-D125: the line's records of one shift day over all its orders, read when asked for; entry stays in the forms below. */
export function ShiftRecordsSection({ namespace, routeEntryGeneration, companyId, workCenterId, orderId, orderVersion, canOpenTrace }: ShiftRecordsProps) {
  const boundary = useAuthBoundary()
  const [day, setDay] = useState('')
  const [asked, setAsked] = useState<string | null>(null)
  const read = useQuery({
    // The order's version moves with every record, so the open list is read again after one.
    queryKey: ['manufacturing-shift-records', namespace, routeEntryGeneration, companyId, workCenterId, asked, orderVersion],
    enabled: asked !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchShiftRecords(companyId, workCenterId, asked ?? '', signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  return (
    <section aria-labelledby="mfg-shift-records-heading" className={styles.section}>
      <h2 id="mfg-shift-records-heading">{T.heading}</h2>
      <p className={styles.help}>{T.detail}</p>
      <div className={styles.formField}>
        <label htmlFor="mfg-shift-day">{T.day}</label>
        <input id="mfg-shift-day" type="date" value={day} onChange={(event) => setDay(event.target.value)} />
      </div>
      <Button type="button" variant="secondary" disabled={day === ''} onClick={() => { if (day === asked) void read.refetch(); else setAsked(day) }}>{T.show}</Button>
      {asked === null ? null : read.data === undefined
        ? <StateBlock state={{ kind: 'initial-loading' } as RemoteViewState<unknown>} subject={T.subject} />
        : read.data.type === 'ok-single'
          ? <ShiftRecordTable data={read.data.data} orderId={orderId} canOpenTrace={canOpenTrace} />
          : <StateBlock state={classifyOutcome(read.data) as RemoteViewState<unknown>} subject={T.subject} onRetry={() => void read.refetch()} />}
    </section>
  )
}

function ShiftRecordTable({ data, orderId, canOpenTrace }:
  { readonly data: ShiftRecords; readonly orderId: string; readonly canOpenTrace: boolean }) {
  const at = (value: string) => new Date(value).toLocaleString('tr-TR', { timeZone: data.timeZoneId, day: '2-digit', month: '2-digit',
    year: 'numeric', hour: '2-digit', minute: '2-digit' })
  return (
    <>
      <p>{data.shifts.length === 0 ? T.noShift : T.planned(data.shifts.map(range).join(', '))}</p>
      {data.records.length === 0 ? <p>{T.empty}</p> : (
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <caption>{`${T.heading}: ${data.day.split('-').reverse().join('.')}`}</caption>
            <thead><tr>{[T.shift, T.kind, T.order, T.kg, T.pieces, T.occurred, T.recorded, ...(canOpenTrace ? [T.trace] : [])].map((title) => <th scope="col" key={title}>{title}</th>)}</tr></thead>
            <tbody>
              {data.records.map((row) => (
                <tr key={`${row.kind}:${row.factId}`}>
                  <td>{row.shift !== null ? range(row.shift) : row.shiftStatus === 'OutsideShift' ? T.outside : T.unknown}</td>
                  <td>{SHIFT_RECORD_KIND_LABEL[row.kind]}{row.outputClass === null ? '' : ` · ${OUTPUT_CLASS_LABEL[row.outputClass]}`}</td>
                  <td>{row.orderId.toLowerCase() === orderId.toLowerCase() ? T.thisOrder
                    : <Link to={orderDetailPath(row.orderId)}>{T.openOrder(`…${row.orderId.slice(-8)}`)}</Link>}</td>
                  <td>{row.kg}{row.reversedKg === '0' ? '' : ` (${T.reversed(row.reversedKg)})`}</td>
                  <td>{row.pieceCount ?? '—'}</td>
                  <td>{at(row.occurredAtUtc)}</td>
                  <td>{at(row.recordedAtUtc)}</td>
                  {canOpenTrace ? <td><Link to={inventoryLabelTracePath(row.parentRollId, 'forward')}>{T.openTrace(`…${row.parentRollId.slice(-8)}`)}</Link></td> : null}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {data.hasMore ? <p role="status">{T.more}</p> : null}
    </>
  )
}
