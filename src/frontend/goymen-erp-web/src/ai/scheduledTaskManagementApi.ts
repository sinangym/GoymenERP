import { API_BASE, devHeaders } from '../finance/http'
import { isBoundUuid } from '../finance/contract'
import { hasExactKeys, replayHeadersAgree } from '../finance/wireShape'
import { readJson, type CommandOutcome } from '../settings/discountLimitApi'
import { canonicalScheduledSlot, decodeScheduledTask, type ScheduledTask } from './scheduledTaskApi'

const PATH = '/ai/scheduled-task-management'
const object = (raw: unknown): raw is Record<string, unknown> => raw !== null && typeof raw === 'object' && !Array.isArray(raw)
const owner = (raw: unknown): raw is string => typeof raw === 'string' && raw.length > 0 && raw.length <= 128 && raw === raw.trim() && !/[\u0000-\u001f\u007f]/.test(raw)
const version = (raw: unknown): raw is string => typeof raw === 'string' && /^[1-9]\d{0,18}$/.test(raw) && BigInt(raw) < 9223372036854775807n
export interface ManagedScheduledTask {
  readonly task: ScheduledTask
  readonly lastRunSlotUtc: string | null
  readonly lastRunAtUtc?: string | null
  readonly stopReason: 'stopped-authority' | null
}
export interface ManagedScheduledPage { readonly items: readonly ManagedScheduledTask[]; readonly hasMore: boolean }
export interface CloseManagedScheduledTask { readonly taskId: string; readonly ownerActorId: string; readonly expectedVersion: string }
export interface ManagedCloseReceipt { readonly task: ScheduledTask; readonly isReplay: boolean; readonly originalCorrelationId: string }

export function decodeManagedScheduledPage(raw: unknown, company: string): ManagedScheduledPage | null {
  if (!object(raw) || !hasExactKeys(raw, ['items', 'hasMore']) || !Array.isArray(raw.items) || raw.items.length > 20 || typeof raw.hasMore !== 'boolean') return null
  const items: ManagedScheduledTask[] = []
  for (const item of raw.items) {
    if (!object(item) || !hasExactKeys(item, ['task', 'lastRunSlotUtc', 'stopReason'], ['lastRunAtUtc']) || !object(item.task) || !owner(item.task.ownerActorId)
      || !(item.lastRunSlotUtc === null || typeof item.lastRunSlotUtc === 'string' && canonicalScheduledSlot(item.lastRunSlotUtc) !== null)
      || !(item.lastRunAtUtc === undefined || item.lastRunAtUtc === null || typeof item.lastRunAtUtc === 'string' && canonicalScheduledSlot(item.lastRunAtUtc) !== null)
      || !(item.stopReason === null || item.stopReason === 'stopped-authority')) return null
    const task = decodeScheduledTask(item.task, company, item.task.ownerActorId)
    if (task === null || items.some(previous => previous.task.taskId.toLowerCase() === task.taskId.toLowerCase())) return null
    items.push({ task, lastRunSlotUtc: item.lastRunSlotUtc, stopReason: item.stopReason,
      ...(item.lastRunAtUtc !== undefined ? { lastRunAtUtc: item.lastRunAtUtc as string | null } : {}) })
  }
  return { items, hasMore: raw.hasMore }
}
export function fetchManagedScheduledTasks(company: string, offset: number, signal?: AbortSignal) {
  return readJson(`${PATH}?offset=${offset}&take=20`, company, raw => decodeManagedScheduledPage(raw, company), signal)
}
export function isManagedClose(raw: unknown): raw is CloseManagedScheduledTask {
  return object(raw) && hasExactKeys(raw, ['taskId', 'ownerActorId', 'expectedVersion'])
    && typeof raw.taskId === 'string' && isBoundUuid(raw.taskId) && owner(raw.ownerActorId) && version(raw.expectedVersion)
}
export async function closeManagedScheduledTask(company: string, body: CloseManagedScheduledTask, key: string,
  lateDenial: (status: 401 | 403) => void): Promise<CommandOutcome<ManagedCloseReceipt>> {
  if (!isManagedClose(body)) return { type: 'unknown', reason: 'unexpected' }
  let response: Response
  try {
    response = await fetch(`${API_BASE}${PATH}/${body.taskId}/close`, { method: 'POST', cache: 'no-store', headers: {
      ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': key,
    }, body: JSON.stringify({ ownerActorId: body.ownerActorId, expectedVersion: body.expectedVersion }) })
  } catch { return { type: 'unknown', reason: 'network-error' } }
  const raw: unknown = await response.json().catch(() => null)
  if (response.status === 200) {
    if (!object(raw) || !hasExactKeys(raw, ['task', 'isReplay', 'originalCorrelationId']) || typeof raw.isReplay !== 'boolean' || !owner(raw.originalCorrelationId))
      return { type: 'unknown', reason: 'unexpected' }
    const task = decodeScheduledTask(raw.task, company, body.ownerActorId)
    if (task === null || task.taskId !== body.taskId || task.state !== 3 || task.version !== (BigInt(body.expectedVersion) + 1n).toString()
      || !replayHeadersAgree(response.headers, raw.isReplay, raw.originalCorrelationId)) return { type: 'unknown', reason: 'unexpected' }
    return { type: 'applied', data: { task, isReplay: raw.isReplay, originalCorrelationId: raw.originalCorrelationId }, replayed: raw.isReplay }
  }
  if (response.status === 403) { lateDenial(403); return { type: 'unknown', reason: 'unexpected' } }
  if (response.status === 401) lateDenial(401)
  const replayed = response.headers.get('Idempotency-Replayed')
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (replayed !== null && replayed !== 'true'
    || replayed === 'true' && (original === null || original.trim() === '')
    || replayed === null && original !== null) return { type: 'unknown', reason: 'unexpected' }
  if ([400, 401, 404, 409, 415].includes(response.status))
    return { type: 'refused', status: response.status, code: null, companyId: null, groupCode: null, replayed: replayed === 'true' }
  return { type: 'unknown', reason: 'server' }
}
