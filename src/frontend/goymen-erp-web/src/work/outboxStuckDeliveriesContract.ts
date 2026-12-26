/**
 * AG-064 "Takılan teslimler" (W-OUTBOX-01, Work shell 1.3): `GET /api/v1/work/outbox/stuck-deliveries?skip&pageSize` for a
 * holder of `work.outbox.stuck-deliveries` (permission `work.outbox.requeue`). Strict decoder: exact keys, anything off the
 * contract is `null` (fail closed). Two values are deliberately open: a dispatcher or delivery state this screen does not
 * know is kept as `unknown` and shown as "bilinmiyor", never guessed. A waiting count the server could not read is `null`
 * and is shown as "bilinmiyor", never as zero.
 */

export const STUCK_DELIVERIES_ROUTE = '/takilan-teslimler'
export const STUCK_DELIVERIES_PATH = '/work/outbox/stuck-deliveries'
export const STUCK_DELIVERIES_REQUEUE_PATH = '/work/outbox/stuck-deliveries/requeue'
/** The server's own page size (`WorkOutboxRequeueLimitsV1.DefaultPageSize`) and reason limit. */
export const STUCK_DELIVERIES_PAGE_SIZE = 50
export const STUCK_DELIVERIES_REASON_MAX = 500

export type DispatcherState = 'On' | 'Off' | 'BlockedMissingConsumer' | 'unknown'
export type DeliveryState = 'Poisoned' | 'Requeued' | 'Failing' | 'Delivered' | 'unknown'

export interface StuckDelivery {
  readonly sourceName: string; readonly consumerName: string; readonly messageId: string; readonly eventType: string
  readonly schemaVersion: number; readonly state: DeliveryState; readonly version: string
  readonly firstAttemptAtUtc: string; readonly lastAttemptAtUtc: string; readonly lastErrorCode: string | null
  readonly requeuedAtUtc: string | null
}
export interface WaitingEvent {
  readonly sourceName: string; readonly eventType: string; readonly schemaVersion: number
  readonly waitingCount: number | null; readonly isPartial: boolean; readonly oldestOccurredAtUtc: string | null
}
export interface StuckDeliveryPage {
  readonly companyId: string; readonly total: number; readonly skip: number; readonly items: readonly StuckDelivery[]
  readonly unsubscribedEvents: readonly WaitingEvent[]; readonly dispatcherState: DispatcherState
}
export interface RequeueStuckDelivery {
  readonly consumerName: string; readonly messageId: string; readonly expectedVersion: string; readonly reason: string
}

export const STUCK_DELIVERY_FIELDS = ['sourceName', 'consumerName', 'messageId', 'eventType', 'schemaVersion', 'state', 'version',
  'firstAttemptAtUtc', 'lastAttemptAtUtc', 'lastErrorCode', 'requeuedAtUtc'] as const
export const WAITING_EVENT_FIELDS = ['sourceName', 'eventType', 'schemaVersion', 'waitingCount', 'isPartial', 'oldestOccurredAtUtc'] as const
export const STUCK_PAGE_FIELDS = ['companyId', 'total', 'skip', 'items', 'unsubscribedEvents', 'dispatcherState'] as const
export const REQUEUE_FIELDS = ['consumerName', 'messageId', 'expectedVersion', 'reason'] as const

const DISPATCHER_STATES: readonly string[] = ['On', 'Off', 'BlockedMissingConsumer']
const DELIVERY_STATES: readonly string[] = ['Poisoned', 'Requeued', 'Failing', 'Delivered']

const object = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === 'object' && !Array.isArray(value)
const exact = (value: Record<string, unknown>, names: readonly string[]) =>
  Object.keys(value).length === names.length && names.every((name) => Object.hasOwn(value, name))
const guid = (value: unknown): value is string => typeof value === 'string'
  && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value) && value !== '00000000-0000-0000-0000-000000000000'
const instant = (value: unknown): value is string => typeof value === 'string' && value.length <= 64
  && /^\d{4}-\d\d-\d\dT.*(?:Z|[+-]\d\d:\d\d)$/.test(value) && Number.isFinite(Date.parse(value))
const name = (value: unknown, max: number): value is string => typeof value === 'string' && value.trim().length > 0
  && value.trim() === value && value.length <= max
const count = (value: unknown): value is number => typeof value === 'number' && Number.isSafeInteger(value) && value >= 0
const positive = (value: unknown): value is number => count(value) && value > 0
/** The version is the attempt count the list showed, as the server's invariant digits. */
export const isDeliveryVersion = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d{0,9})$/.test(value)
const stateText = (value: unknown): value is string => typeof value === 'string' && value.length > 0 && value.length <= 64

function decodeDelivery(raw: unknown): StuckDelivery | null {
  if (!object(raw) || !exact(raw, STUCK_DELIVERY_FIELDS) || !name(raw.sourceName, 128) || !name(raw.consumerName, 128)
    || !guid(raw.messageId) || !name(raw.eventType, 256) || !positive(raw.schemaVersion) || !stateText(raw.state)
    || !isDeliveryVersion(raw.version) || !instant(raw.firstAttemptAtUtc) || !instant(raw.lastAttemptAtUtc)
    || !(raw.lastErrorCode === null || name(raw.lastErrorCode, 256)) || !(raw.requeuedAtUtc === null || instant(raw.requeuedAtUtc))) return null
  const state = (DELIVERY_STATES.includes(raw.state) ? raw.state : 'unknown') as DeliveryState
  return { ...(raw as unknown as StuckDelivery), state }
}

function decodeWaiting(raw: unknown): WaitingEvent | null {
  if (!object(raw) || !exact(raw, WAITING_EVENT_FIELDS) || !name(raw.sourceName, 128) || !name(raw.eventType, 256)
    || !positive(raw.schemaVersion) || !(raw.waitingCount === null || count(raw.waitingCount)) || typeof raw.isPartial !== 'boolean'
    || !(raw.oldestOccurredAtUtc === null || instant(raw.oldestOccurredAtUtc))) return null
  // A partial count is a lower bound of a count that was read: it cannot stand without one.
  if (raw.isPartial && raw.waitingCount === null) return null
  return raw as unknown as WaitingEvent
}

export function decodeStuckDeliveryPage(raw: unknown, companyId: string, skip: number): StuckDeliveryPage | null {
  if (!object(raw) || !exact(raw, STUCK_PAGE_FIELDS) || typeof raw.companyId !== 'string'
    || raw.companyId.toLowerCase() !== companyId.toLowerCase() || raw.skip !== skip || !count(raw.total)
    || !Array.isArray(raw.items) || raw.items.length > 200 || !Array.isArray(raw.unsubscribedEvents) || raw.unsubscribedEvents.length > 500
    || !stateText(raw.dispatcherState)) return null
  if (raw.items.length > 0 && skip + raw.items.length > raw.total) return null
  const items: StuckDelivery[] = []
  for (const entry of raw.items) {
    const item = decodeDelivery(entry)
    if (item === null) return null
    items.push(item)
  }
  const waiting: WaitingEvent[] = []
  for (const entry of raw.unsubscribedEvents) {
    const item = decodeWaiting(entry)
    if (item === null) return null
    waiting.push(item)
  }
  if (new Set(items.map((item) => `${item.consumerName}|${item.messageId.toLowerCase()}`)).size !== items.length
    || new Set(waiting.map((item) => `${item.sourceName}|${item.eventType}|${item.schemaVersion}`)).size !== waiting.length) return null
  const dispatcherState = (DISPATCHER_STATES.includes(raw.dispatcherState) ? raw.dispatcherState : 'unknown') as DispatcherState
  return { companyId, total: raw.total, skip, items, unsubscribedEvents: waiting, dispatcherState }
}

/** The requeue answer is the delivery itself; it must be the very delivery that was asked for. */
export function decodeRequeuedDelivery(raw: unknown, body: RequeueStuckDelivery): StuckDelivery | null {
  const row = decodeDelivery(raw)
  if (row === null || row.consumerName !== body.consumerName || row.messageId.toLowerCase() !== body.messageId.toLowerCase()) return null
  // A requeued delivery keeps its requeue time while it waits or keeps failing. The dispatcher can process it before the answer
  // is read (WorkOutboxDispatcher): a delivered row, or one that failed again to the poison state, comes back without a requeue
  // time. Only those two states may carry none; a Requeued or Failing row without one is not the answer.
  if (row.requeuedAtUtc === null && row.state !== 'Delivered' && row.state !== 'Poisoned') return null
  return row
}

export const isRequeueStuckDelivery = (value: unknown): value is RequeueStuckDelivery => object(value) && exact(value, REQUEUE_FIELDS)
  && name(value.consumerName, 128) && guid(value.messageId) && isDeliveryVersion(value.expectedVersion)
  && typeof value.reason === 'string' && value.reason.trim() === value.reason && value.reason.length > 0
  && value.reason.length <= STUCK_DELIVERIES_REASON_MAX

/** Stuck deliveries of this page, grouped by event (type + schema), oldest first attempt per group. */
export function groupByEvent(items: readonly StuckDelivery[]): readonly { readonly eventType: string; readonly schemaVersion: number
  readonly count: number; readonly oldestAtUtc: string }[] {
  const groups = new Map<string, { eventType: string; schemaVersion: number; count: number; oldestAtUtc: string }>()
  for (const item of items) {
    const key = `${item.eventType}|${item.schemaVersion}`
    const group = groups.get(key)
    if (group === undefined) groups.set(key, { eventType: item.eventType, schemaVersion: item.schemaVersion, count: 1, oldestAtUtc: item.firstAttemptAtUtc })
    else {
      group.count += 1
      if (Date.parse(item.firstAttemptAtUtc) < Date.parse(group.oldestAtUtc)) group.oldestAtUtc = item.firstAttemptAtUtc
    }
  }
  return [...groups.values()]
}
