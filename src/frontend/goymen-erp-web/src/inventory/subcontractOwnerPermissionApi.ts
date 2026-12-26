import { headers, readFailure, request } from '../sales/api'
import { decodeProblem } from '../sales/contract'
import type { OrderCommandOutcome } from '../sales/orderAttempt'
import { isReferenceId } from '../sales/wirePrimitives'
import type { ViewOutcome } from '../shell/uiState'
import { isKilogramText } from './subcontractShipmentApi'

/** Q06: a customer's permission to send its goods to a subcontractor for one order. The server counts the kilograms; the screen shows them. */
export const OWNER_PERMISSIONS_PATH = '/inventory/subcontract-owner-permissions'
export const OWNER_PERMISSION_WRITE_CAPABILITY = 'inventory.stock-transfer.write'
export const OWNER_PERMISSION_DECIDE_CAPABILITY = 'purchasing.service-orders.approve'
const STATUSES = ['PendingApproval', 'Approved', 'Rejected'] as const
export type OwnerPermissionStatus = typeof STATUSES[number]
export interface OwnerPermission {
  readonly permissionId: string; readonly subcontractOrderId: string; readonly ownerPartyId: string; readonly quantityKg: string; readonly document: string | null
  readonly reason: string; readonly status: OwnerPermissionStatus; readonly isOwnRecord: boolean; readonly recordedAtUtc: string; readonly decisionReason: string | null
}
export interface OwnerPermissions { readonly items: readonly OwnerPermission[]; readonly windowFull: boolean }

const FIELDS = ['permissionId', 'subcontractOrderId', 'ownerPartyId', 'quantityKg', 'document', 'reason', 'status', 'isOwnRecord', 'recordedAtUtc', 'decisionReason']
const exact = (value: unknown, keys: readonly string[]): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) && Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
    ? value as Record<string, unknown> : null
const text = (value: unknown) => typeof value === 'string' && value.trim() !== ''
const same = (value: string, id: string) => value.toLowerCase() === id.toLowerCase()

export function decodeOwnerPermission(value: unknown): OwnerPermission | null {
  const row = exact(value, FIELDS)
  return row !== null && [row.permissionId, row.subcontractOrderId, row.ownerPartyId].every(isReferenceId) && isKilogramText(row.quantityKg) && row.quantityKg !== '0'
    && (row.document === null || text(row.document)) && text(row.reason) && STATUSES.includes(row.status as OwnerPermissionStatus) && typeof row.isOwnRecord === 'boolean'
    && typeof row.recordedAtUtc === 'string' && !Number.isNaN(Date.parse(row.recordedAtUtc))
    && (row.status === 'PendingApproval' ? row.decisionReason === null : text(row.decisionReason)) ? row as unknown as OwnerPermission : null
}

async function read(companyId: string, path: string, valid: (item: OwnerPermission) => boolean, signal?: AbortSignal): Promise<ViewOutcome<OwnerPermissions>> {
  const raw = await request(path, { headers: headers(companyId), cache: 'no-store' }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const row = exact(raw.body, ['items', 'windowFull'])
  return row !== null && typeof row.windowFull === 'boolean' && Array.isArray(row.items)
    && row.items.every((item) => { const permission = decodeOwnerPermission(item); return permission !== null && valid(permission) })
    ? { type: 'ok-single', data: row as unknown as OwnerPermissions } : { type: 'malformed' }
}
export const fetchOwnerPermissions = (companyId: string, orderId: string, signal?: AbortSignal) =>
  read(companyId, `${OWNER_PERMISSIONS_PATH}?${new URLSearchParams({ subcontractOrderId: orderId })}`, (item) => same(item.subcontractOrderId, orderId), signal)
export const fetchWaitingOwnerPermissions = (companyId: string, signal?: AbortSignal) =>
  read(companyId, `${OWNER_PERMISSIONS_PATH}/waiting`, (item) => item.status === 'PendingApproval', signal)

export type OwnerPermissionCommand =
  | { readonly kind: 'record'; readonly body: { readonly permissionId: string; readonly subcontractOrderId: string; readonly ownerPartyId: string
    readonly quantityKg: string; readonly document: string | null; readonly reason: string } }
  | { readonly kind: 'decide'; readonly permissionId: string; readonly body: { readonly approve: boolean; readonly reason: string } }
export const ownerPermissionCommandPath = (command: OwnerPermissionCommand) =>
  command.kind === 'record' ? OWNER_PERMISSIONS_PATH : `${OWNER_PERMISSIONS_PATH}/${encodeURIComponent(command.permissionId)}/decision`

export async function sendOwnerPermissionCommand(command: OwnerPermissionCommand,
  context: { readonly companyId: string; readonly idempotencyKey: string }): Promise<OrderCommandOutcome<OwnerPermission>> {
  const raw = await request(ownerPermissionCommandPath(command), {
    method: 'POST',
    headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey },
    body: JSON.stringify(command.body),
  }, undefined)
  if ('failure' in raw) return raw.failure === 'aborted' ? { type: 'aborted' } : raw.failure === 'offline' ? { type: 'offline' } : { type: 'network-error' }
  if (raw.status !== 200 && raw.status !== 201) {
    return raw.status >= 200 && raw.status < 300 ? { type: 'malformed' } : { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const stored = decodeOwnerPermission(raw.body)
  const [id, status] = command.kind === 'record' ? [command.body.permissionId, 'PendingApproval'] : [command.permissionId, command.body.approve ? 'Approved' : 'Rejected']
  if (stored === null || !same(stored.permissionId, id) || stored.status !== status
    || raw.replayed !== (raw.status === 200) || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: stored }
}
