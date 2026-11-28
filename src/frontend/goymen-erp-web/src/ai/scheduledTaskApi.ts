import { API_BASE, devHeaders } from '../finance/http'
import { hasExactKeys, replayHeadersAgree } from '../finance/wireShape'
import { isBoundUuid } from '../finance/contract'
import { readJson, type CommandOutcome } from '../settings/discountLimitApi'
export const SCHEDULED_TASK_PATH = '/ai/scheduled-tasks'
export interface ScheduledTask {
  readonly companyId: string
  readonly taskId: string
  readonly ownerActorId: string
  readonly purpose: 'work.morning-summary.v1'
  readonly effect: 1 | 2
  readonly state: 1 | 2 | 3 | 4
  readonly version: string
  readonly scheduleVersion: string
  readonly createdAtUtc: string
  readonly updatedAtUtc: string
}
export interface ScheduledPage {
  readonly items: readonly ScheduledTask[]
  readonly hasMore: boolean
}
export type ScheduledCommand = {
  readonly action: 'create'
  readonly effect?: 1 | 2
  readonly taskId: string
  readonly scheduleVersion: string
} | {
  readonly action: 'run-current'
  readonly taskId: string
  readonly expectedVersion: string
  readonly slotUtc: string
  readonly scheduleVersion: string
} | {
  readonly action: 'resume'
  readonly effect?: 1 | 2
  readonly taskId: string
  readonly expectedVersion: string
  readonly scheduleVersion: string
} | {
  readonly action: 'pause' | 'close'
  readonly taskId: string
  readonly expectedVersion: string
}
export interface ScheduledReceipt {
  readonly task: ScheduledTask
  readonly isReplay: boolean
  readonly originalCorrelationId: string
  readonly run?: unknown
}
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const text = (v: unknown): v is string => typeof v === 'string' && v.length > 0 && v.length <= 256 && v === v.trim() && !/[\u0000-\u001f\u007f]/.test(v)
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9][0-9]*$/.test(v) && v.length <= 19 && BigInt(v) < 9223372036854775807n
/** Preserve all seven native fractional digits; no Date millisecond conversion or client clock. */
export function canonicalScheduledSlot(v: string): string | null {
  const match = /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?(?:Z|\+00:00)$/.exec(v)
  if (match === null || !Number.isFinite(Date.parse(v)) || new Date(v).toISOString().slice(0, 19) !== match[1])
    return null
  return `${match[1]}.${(match[2] ?? '').padEnd(7, '0')}+00:00`
}
export function decodeScheduledTask(v: unknown, company: string, actor: string): ScheduledTask | null {
  if (!object(v) || !hasExactKeys(v, ['companyId', 'taskId', 'ownerActorId', 'purpose', 'effect', 'state', 'version', 'scheduleVersion', 'createdAtUtc', 'updatedAtUtc'])
    || typeof v.companyId !== 'string' || v.companyId.toLowerCase() !== company.toLowerCase() || !isBoundUuid(v.companyId)
    || typeof v.taskId !== 'string' || !isBoundUuid(v.taskId) || v.ownerActorId !== actor || v.purpose !== 'work.morning-summary.v1' || (v.effect !== 1 && v.effect !== 2)
    || ![1, 2, 3, 4].includes(v.state as number) || !version(v.version) || !text(v.scheduleVersion)
    || typeof v.createdAtUtc !== 'string' || canonicalScheduledSlot(v.createdAtUtc) === null || typeof v.updatedAtUtc !== 'string' || canonicalScheduledSlot(v.updatedAtUtc) === null)
    return null
  return v as unknown as ScheduledTask
}
export function decodeScheduledPage(v: unknown, company: string, actor: string): ScheduledPage | null {
  if (!object(v) || !hasExactKeys(v, ['items', 'hasMore']) || !Array.isArray(v.items) || v.items.length > 20 || typeof v.hasMore !== 'boolean')
    return null
  const items = v.items.map(row => decodeScheduledTask(row, company, actor))
  return items.some(row => row === null) || new Set(items.map(row => row?.taskId.toLowerCase())).size !== items.length ? null : { items: items as ScheduledTask[], hasMore: v.hasMore }
}
export function fetchScheduledTasks(company: string, actor: string, offset: number, signal?: AbortSignal) {
  return readJson(`${SCHEDULED_TASK_PATH}?offset=${offset}&take=20`, company, raw => decodeScheduledPage(raw, company, actor), signal)
}
export function isScheduledCommand(v: unknown): v is ScheduledCommand {
  if (!object(v) || typeof v.taskId !== 'string' || !isBoundUuid(v.taskId))
    return false
  if (v.action === 'create')
    return hasExactKeys(v, ['action', 'taskId', 'scheduleVersion', ...(Object.hasOwn(v, 'effect') ? ['effect'] : [])]) && (v.effect === undefined || v.effect === 1 || v.effect === 2) && text(v.scheduleVersion)
  if (v.action === 'resume')
    return hasExactKeys(v, ['action', 'taskId', 'expectedVersion', 'scheduleVersion', ...(Object.hasOwn(v, 'effect') ? ['effect'] : [])]) && (v.effect === undefined || v.effect === 1 || v.effect === 2) && version(v.expectedVersion) && text(v.scheduleVersion)
  if (v.action === 'pause' || v.action === 'close')
    return hasExactKeys(v, ['action', 'taskId', 'expectedVersion']) && version(v.expectedVersion)
  return v.action === 'run-current' && hasExactKeys(v, ['action', 'taskId', 'expectedVersion', 'slotUtc', 'scheduleVersion']) && version(v.expectedVersion)
    && text(v.scheduleVersion) && typeof v.slotUtc === 'string' && canonicalScheduledSlot(v.slotUtc) === v.slotUtc
}
export function decodeScheduledReceipt(raw: unknown, company: string, actor: string, command: ScheduledCommand): ScheduledReceipt | null {
  if (!object(raw) || !hasExactKeys(raw, command.action === 'run-current' ? ['task', 'run', 'isReplay', 'originalCorrelationId'] : ['task', 'isReplay', 'originalCorrelationId'])
    || typeof raw.isReplay !== 'boolean' || !text(raw.originalCorrelationId))
    return null
  const task = decodeScheduledTask(raw.task, company, actor)
  const expected = command.action === 'create' ? '1' : command.action === 'run-current' ? command.expectedVersion : (BigInt(command.expectedVersion) + 1n).toString()
  if (task === null || task.taskId.toLowerCase() !== command.taskId.toLowerCase() || task.version !== expected
    || task.state !== (command.action === 'close' ? 3 : command.action === 'pause' ? 2 : 1)
    || ((command.action === 'create' || command.action === 'resume') && task.effect !== (command.effect ?? 1))
    || ('scheduleVersion' in command && task.scheduleVersion !== command.scheduleVersion))
    return null
  if (command.action === 'run-current') {
    const run = raw.run
    if (!object(run) || !hasExactKeys(run, ['companyId', 'taskId', 'ownerActorId', 'taskVersion', 'slotUtc', 'scheduleVersion', 'outcome', 'sourceReceiptId', 'recordedAtUtc', ...(Object.hasOwn(run, 'summary') ? ['summary'] : [])])
      || run.companyId !== task.companyId || run.taskId !== task.taskId || run.ownerActorId !== actor || run.taskVersion !== command.expectedVersion
      || typeof run.slotUtc !== 'string' || canonicalScheduledSlot(run.slotUtc) !== command.slotUtc || run.scheduleVersion !== command.scheduleVersion
      || typeof run.recordedAtUtc !== 'string' || canonicalScheduledSlot(run.recordedAtUtc) === null
      || !(task.effect === 1 && !Object.hasOwn(run, 'summary') && (run.outcome === 'read' && typeof run.sourceReceiptId === 'string' && isBoundUuid(run.sourceReceiptId) || run.outcome === 'no-content' && run.sourceReceiptId === null)
        || task.effect === 2 && decodeScheduledSummaryRun(run, company, actor, command.taskId) !== null))
      return null
  }
  return { task, isReplay: raw.isReplay, originalCorrelationId: raw.originalCorrelationId, ...(command.action === 'run-current' ? { run: raw.run } : {}) }
}
export async function sendScheduledCommand(company: string, actor: string, command: ScheduledCommand, key: string, onLateDenial?: (status: 403) => void): Promise<CommandOutcome<ScheduledReceipt>> {
  if (!isScheduledCommand(command))
    return { type: 'unknown', reason: 'unexpected' }
  const body = command.action === 'create' ? { purpose: 'work.morning-summary.v1', effect: command.effect ?? 1, scheduleVersion: command.scheduleVersion }
    : command.action === 'run-current' ? { expectedVersion: command.expectedVersion, slotUtc: command.slotUtc, scheduleVersion: command.scheduleVersion }
      : command.action === 'resume' ? { expectedVersion: command.expectedVersion, purpose: 'work.morning-summary.v1', effect: command.effect ?? 1, scheduleVersion: command.scheduleVersion, active: true } : { expectedVersion: command.expectedVersion }
  let response: Response
  try {
    response = await fetch(`${API_BASE}${SCHEDULED_TASK_PATH}/${command.taskId}${command.action === 'create' ? '' : `/${command.action === 'resume' ? 'update' : command.action}`}`, { method: 'POST', cache: 'no-store', headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': key }, body: JSON.stringify(body) })
  }
  catch {
    return { type: 'unknown', reason: 'network-error' }
  }
  const raw: unknown = await response.json().catch(() => null)
  if (response.status === (command.action === 'create' ? 201 : 200)) {
    const data = decodeScheduledReceipt(raw, company, actor, command)
    return data !== null && replayHeadersAgree(response.headers, data.isReplay, data.originalCorrelationId) ? { type: 'applied', data, replayed: data.isReplay } : { type: 'unknown', reason: 'unexpected' }
  }
  // A response-release denial can follow a committed command. Keep its original frozen key and payload.
  if (response.status === 403) {
    onLateDenial?.(403)
    return { type: 'unknown', reason: 'unexpected' }
  }
  const replayed = response.headers.get('Idempotency-Replayed')
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (replayed !== null && replayed !== 'true'
    || replayed === 'true' && (original === null || original.trim() === '')
    || replayed === null && original !== null)
    return { type: 'unknown', reason: 'unexpected' }
  if ([400, 401, 404, 409, 415].includes(response.status))
    return { type: 'refused', status: response.status, code: null, companyId: null, groupCode: null, replayed: replayed === 'true' }
  return { type: 'unknown', reason: 'server' }
}

export interface ScheduledSummaryRun {
  readonly taskId: string
  readonly taskVersion: string
  readonly slotUtc: string
  readonly summary: {
    readonly text: string
    readonly sourceSha256: string
    readonly policyVersion: string
    readonly citation: { readonly title: string; readonly targetId: string; readonly sourceVersion: string; readonly asOfUtc: string }
  }
}
export function decodeScheduledSummaryRun(raw: unknown, company: string, actor: string, taskId: string): ScheduledSummaryRun | null {
  if (!object(raw) || !hasExactKeys(raw, ['companyId', 'taskId', 'ownerActorId', 'taskVersion', 'slotUtc', 'scheduleVersion', 'outcome', 'sourceReceiptId', 'recordedAtUtc', 'summary'])
    || typeof raw.companyId !== 'string' || raw.companyId.toLowerCase() !== company.toLowerCase() || raw.ownerActorId !== actor
    || typeof raw.taskId !== 'string' || raw.taskId.toLowerCase() !== taskId.toLowerCase() || !isBoundUuid(raw.taskId)
    || !version(raw.taskVersion) || typeof raw.slotUtc !== 'string' || canonicalScheduledSlot(raw.slotUtc) === null
    || !text(raw.scheduleVersion) || raw.outcome !== 'summarized' || typeof raw.sourceReceiptId !== 'string' || !isBoundUuid(raw.sourceReceiptId)
    || typeof raw.recordedAtUtc !== 'string' || canonicalScheduledSlot(raw.recordedAtUtc) === null) return null
  const summary = raw.summary
  if (!object(summary) || !hasExactKeys(summary, ['text', 'sourceSha256', 'citation', 'policyVersion'])
    || typeof summary.text !== 'string' || summary.text.trim().length === 0 || !text(summary.policyVersion)
    || typeof summary.sourceSha256 !== 'string' || !/^[0-9a-f]{64}$/.test(summary.sourceSha256)) return null
  const citation = summary.citation
  if (!object(citation) || !hasExactKeys(citation, ['toolId', 'toolVersion', 'targetKind', 'targetId', 'title', 'sourceVersion', 'asOfUtc'])
    || citation.toolId !== 'work.scheduled-morning-summary' || citation.toolVersion !== 'v1' || citation.targetKind !== 'work.digest'
    || citation.targetId !== raw.sourceReceiptId || !text(citation.title) || citation.sourceVersion !== summary.sourceSha256
    || typeof citation.asOfUtc !== 'string' || canonicalScheduledSlot(citation.asOfUtc) !== canonicalScheduledSlot(raw.slotUtc)) return null
  return { taskId: raw.taskId, taskVersion: raw.taskVersion, slotUtc: raw.slotUtc,
    summary: { text: summary.text, sourceSha256: summary.sourceSha256, policyVersion: summary.policyVersion,
      citation: { title: citation.title, targetId: raw.sourceReceiptId, sourceVersion: summary.sourceSha256, asOfUtc: citation.asOfUtc } } }
}
export function fetchScheduledSummary(company: string, actor: string, taskId: string, signal?: AbortSignal) {
  return readJson(`${SCHEDULED_TASK_PATH}/${taskId}/summary`, company,
    raw => decodeScheduledSummaryRun(raw, company, actor, taskId), signal)
}
