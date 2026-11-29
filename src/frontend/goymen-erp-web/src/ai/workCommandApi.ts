import { developmentIdentityHeaderEnabled } from '../shell/authMode'
import { isWellFormedId } from '../identity/capabilities'
import { WORK_RECORD_TYPES } from '../work/collaborationContract'
export const WORK_COMMAND_TOOLS = { create: 'work.task-create.v1', note: 'work.record-note-add.v1', complete: 'work.personal-task-complete.v1' } as const
export type WorkCommandTool = (typeof WORK_COMMAND_TOOLS)[keyof typeof WORK_COMMAND_TOOLS]
export const WORK_COMMAND_STATUSES = ['Disabled', 'Unavailable', 'Refused', 'Invalid', 'NotFound', 'Previewed', 'Approved', 'SecondApproved', 'Executed', 'Rejected', 'Invalidated', 'Unknown'] as const
export type WorkCommandStatus = (typeof WORK_COMMAND_STATUSES)[number]
export type WorkCommandPreview = { readonly previewId: string; readonly previewHash: string; readonly toolId: WorkCommandTool; readonly toolVersion: '1'; readonly targetKind: string;
  readonly targetId: string; readonly targetVersion: string; readonly canonicalCommandJson: string; readonly differenceJson: string;
  readonly expiresAtUtc: string; readonly requiresSecondApproval: boolean; readonly requiresStepUp: boolean }
export type WorkCommandResult = { readonly companyId: string; readonly status: WorkCommandStatus; readonly reasonCode: string | null; readonly preview: WorkCommandPreview | null;
  readonly approvalId: string | null; readonly resultVersion: string | null; readonly isReplay: boolean }
export type WorkCommandReply = { readonly type: 'ok'; readonly data: WorkCommandResult } | { readonly type: 'http'; readonly status: number } | { readonly type: 'unknown' }
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, names: readonly string[]) => Object.keys(v).length === names.length && names.every(name => Object.hasOwn(v, name))
const id = (v: unknown): v is string => typeof v === 'string' && isWellFormedId(v) && v !== '00000000-0000-0000-0000-000000000000'
const text = (v: unknown): v is string => typeof v === 'string' && v.trim().length > 0
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9][0-9]*$/.test(v) && v.length <= 19 && (v.length < 19 || v < '9223372036854775807')
export function workCommandArguments(tool: WorkCommandTool, json: string): Record<string, string | null> | null {
  try {
    const value: unknown = JSON.parse(json)
    if (!object(value)) return null
    if (tool === WORK_COMMAND_TOOLS.complete && exact(value, ['taskId', 'expectedVersion']) && id(value.taskId) && version(value.expectedVersion)) return value as Record<string, string>
    if (tool === WORK_COMMAND_TOOLS.note && exact(value, ['recordType', 'recordId', 'body']) && WORK_RECORD_TYPES.includes(value.recordType as never) && id(value.recordId) && text(value.body)) return value as Record<string, string>
    if (tool === WORK_COMMAND_TOOLS.create && exact(value, ['title', 'details', 'assigneeUserId', 'dueAtUtc', 'recordType', 'recordId'])
      && text(value.title) && (value.details === null || text(value.details)) && id(value.assigneeUserId) && typeof value.dueAtUtc === 'string' && /^\d{4}-\d{2}-\d{2}T.*(?:Z|\+00:00)$/.test(value.dueAtUtc) && Number.isFinite(Date.parse(value.dueAtUtc))
      && (value.recordType === null && value.recordId === null || WORK_RECORD_TYPES.includes(value.recordType as never) && id(value.recordId))) return value as Record<string, string | null>
  } catch { /* Invalid transport content is never a command. */ }
  return null
}
export function decodeWorkCommandResult(value: unknown, companyId: string): WorkCommandResult | null {
  if (!object(value) || !exact(value, ['companyId', 'status', 'reasonCode', 'preview', 'approvalId', 'resultVersion', 'isReplay']) || value.companyId !== companyId
    || !WORK_COMMAND_STATUSES.includes(value.status as never) || value.reasonCode !== null && !text(value.reasonCode)
    || value.approvalId !== null && !id(value.approvalId) || value.resultVersion !== null && !text(value.resultVersion) || typeof value.isReplay !== 'boolean') return null
  const p = value.preview
  if (p !== null) {
    if (!object(p) || !exact(p, ['previewId', 'previewHash', 'toolId', 'toolVersion', 'targetKind', 'targetId', 'targetVersion', 'canonicalCommandJson', 'differenceJson', 'expiresAtUtc', 'requiresSecondApproval', 'requiresStepUp'])
      || !id(p.previewId) || typeof p.previewHash !== 'string' || !/^[a-f0-9]{64}$/.test(p.previewHash) || !Object.values(WORK_COMMAND_TOOLS).includes(p.toolId as never)
      || p.toolVersion !== '1' || !id(p.targetId) || !text(p.targetVersion) || typeof p.canonicalCommandJson !== 'string' || typeof p.differenceJson !== 'string'
      || typeof p.expiresAtUtc !== 'string' || !Number.isFinite(Date.parse(p.expiresAtUtc)) || typeof p.requiresSecondApproval !== 'boolean' || typeof p.requiresStepUp !== 'boolean') return null
    const args = workCommandArguments(p.toolId as WorkCommandTool, p.canonicalCommandJson)
    if (args === null) return null
    if (p.toolId === WORK_COMMAND_TOOLS.create && (p.targetKind !== 'work.task-assignment' || p.targetId !== args.assigneeUserId || !/^new:[a-f0-9]{64}$/.test(p.targetVersion))) return null
    if (p.toolId === WORK_COMMAND_TOOLS.note && (p.targetKind !== 'work.record-note' || p.targetId !== args.recordId || !/^append:[a-f0-9]{64}$/.test(p.targetVersion))) return null
    if (p.toolId === WORK_COMMAND_TOOLS.complete && (p.targetKind !== 'work.personal-task' || p.targetId !== args.taskId || p.targetVersion !== args.expectedVersion)) return null
    try { if (!object(JSON.parse(p.differenceJson))) return null } catch { return null }
  }
  if (['Previewed', 'Approved', 'SecondApproved', 'Executed'].includes(value.status as string) && p === null
    || ['Approved', 'SecondApproved'].includes(value.status as string) && value.approvalId === null || value.status === 'Executed' && value.resultVersion === null) return null
  return value as unknown as WorkCommandResult
}
const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1'
export async function workCommandRequest(companyId: string, path: string, body?: object, signal?: AbortSignal): Promise<WorkCommandReply> {
  try {
    const response = await fetch(`${API_BASE}/ai/work-commands${path}`, { method: body === undefined ? 'GET' : 'POST', credentials: 'same-origin', cache: 'no-store', signal,
      headers: { 'X-Company-Id': companyId, ...(developmentIdentityHeaderEnabled() ? { 'X-Development-User': (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user' } : {}), ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
      ...(body === undefined ? {} : { body: JSON.stringify(body) }) })
    if (response.status !== 200) return { type: 'http', status: response.status }
    const data = decodeWorkCommandResult(await response.json(), companyId)
    return data === null ? { type: 'unknown' } : { type: 'ok', data }
  } catch { return { type: 'unknown' } }
}
