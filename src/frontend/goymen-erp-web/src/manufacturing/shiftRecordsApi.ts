import { MANUFACTURING_BASE, devHeaders } from './api'
import { OUTPUT_CLASSES } from './contract'
import type { OutputClass } from './contract'
import type { ViewOutcome } from '../shell/uiState'

/** URT-D125: what one work center consumed and produced on a business day, over all its orders, by the shift it happened in. */
export interface ShiftHours { readonly start: string; readonly end: string }
export const SHIFT_RECORD_KINDS = ['InputIssue', 'InputReturn', 'OutputDeclaration', 'WipMeasurement'] as const
export type ShiftRecordKind = (typeof SHIFT_RECORD_KINDS)[number]
export interface ShiftRecord {
  readonly factId: string; readonly kind: ShiftRecordKind; readonly orderId: string; readonly parentRollId: string
  readonly kg: string; readonly reversedKg: string; readonly outputClass: OutputClass | null; readonly pieceCount: number | null
  readonly occurredAtUtc: string; readonly recordedAtUtc: string
  readonly shiftStatus: 'Shift' | 'OutsideShift' | 'Unknown'; readonly shift: ShiftHours | null
}
export interface ShiftRecords {
  readonly workCenterId: string; readonly day: string; readonly timeZoneId: string
  readonly shifts: readonly ShiftHours[]; readonly records: readonly ShiftRecord[]; readonly hasMore: boolean
}

const GUID = /^(?!00000000-0000-0000-0000-000000000000)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const KG = /^(0|[1-9]\d{0,14})(\.\d{1,3})?$/
const HOUR = /^([01]\d|2[0-3]):[0-5]\d$/
const guid = (value: unknown): value is string => typeof value === 'string' && GUID.test(value)
const kg = (value: unknown): value is string => typeof value === 'string' && KG.test(value)
const moment = (value: unknown): value is string => typeof value === 'string' && value.length <= 64 && !Number.isNaN(Date.parse(value))
const exact = (value: unknown, keys: readonly string[]): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) && Object.keys(value).length === keys.length
    && keys.every((key) => Object.hasOwn(value, key)) ? value as Record<string, unknown> : null

function hours(value: unknown): boolean {
  const read = exact(value, ['start', 'end'])
  return read !== null && [read.start, read.end].every((hour) => typeof hour === 'string' && HOUR.test(hour)) && read.start !== read.end
}

function record(value: unknown): boolean {
  const row = exact(value, ['factId', 'kind', 'orderId', 'parentRollId', 'kg', 'reversedKg', 'outputClass', 'pieceCount', 'occurredAtUtc',
    'recordedAtUtc', 'shiftStatus', 'shift'])
  return row !== null && guid(row.factId) && guid(row.orderId) && guid(row.parentRollId) && kg(row.kg) && kg(row.reversedKg)
    && (SHIFT_RECORD_KINDS as readonly unknown[]).includes(row.kind)
    && (row.kind === 'OutputDeclaration' ? (OUTPUT_CLASSES as readonly unknown[]).includes(row.outputClass) : row.outputClass === null)
    && (row.pieceCount === null || (Number.isInteger(row.pieceCount) && (row.pieceCount as number) > 0))
    && moment(row.occurredAtUtc) && moment(row.recordedAtUtc)
    && (row.shiftStatus === 'Shift' ? hours(row.shift) : (row.shiftStatus === 'OutsideShift' || row.shiftStatus === 'Unknown') && row.shift === null)
}

export function decodeShiftRecords(value: unknown, workCenterId: string, day: string): ShiftRecords | null {
  const body = exact(value, ['workCenterId', 'day', 'timeZoneId', 'shifts', 'records', 'hasMore'])
  return body !== null && guid(body.workCenterId) && body.workCenterId.toLowerCase() === workCenterId.toLowerCase() && body.day === day
    && typeof body.timeZoneId === 'string' && body.timeZoneId !== '' && typeof body.hasMore === 'boolean'
    && Array.isArray(body.shifts) && body.shifts.every(hours) && Array.isArray(body.records) && body.records.every(record)
    ? body as unknown as ShiftRecords : null
}

/** `GET /manufacturing/shift-records`, under the order read's grant. */
export async function fetchShiftRecords(companyId: string, workCenterId: string, day: string, signal?: AbortSignal): Promise<ViewOutcome<ShiftRecords>> {
  let response: Response
  try {
    response = await fetch(`${MANUFACTURING_BASE}/shift-records?${new URLSearchParams({ workCenterId, day })}`,
      { headers: { ...devHeaders(), 'X-Company-Id': companyId }, cache: 'no-store', signal })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
  }
  if (response.status !== 200) return { type: 'http', status: response.status, body }
  const read = decodeShiftRecords(body, workCenterId, day)
  return read === null ? { type: 'malformed' } : { type: 'ok-single', data: read }
}
