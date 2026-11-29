import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, inventoryHeaders } from './api'
import { sendAllocationCommand } from './allocationChangeApi'
import { isBaseScrapQuantity } from './stockScrapBaseV2'
const base = /\/api\/v1\/?$/.test(API_BASE) ? API_BASE.replace(/\/api\/v1\/?$/, '/api/v2') : null
export interface BaseAllocation {
  readonly allocationId: string; readonly companyId: string; readonly version: string; readonly status: 'Active' | 'Consumed' | 'Released';
  readonly labelId: string; readonly productId: string; readonly demandKind: 'sales.order-line'; readonly demandId: string; readonly demandLineId: string; readonly demandProductVersion: string;
  readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number;
  readonly allocatedQuantity: string; readonly remainingQuantity: string; readonly reason: string; readonly reservedUntilUtc: string | null; readonly createdAtUtc: string; readonly updatedAtUtc: string
}
export interface BaseAllocationChange { readonly changeId: string; readonly kind: 'Resize' | 'Move'; readonly sourceAllocationId: string; readonly sourceVersion: string; readonly sourceLabelId: string; readonly sourceRemainingQuantity: string; readonly targetAllocationId: string; readonly targetLabelId: string; readonly targetRemainingQuantity: string; readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number; readonly reason: string; readonly changedAtUtc: string }
export interface BaseAllocationItem { readonly allocation: BaseAllocation; readonly releasedAtUtc: string | null; readonly releaseReason: string | null; readonly changes: readonly BaseAllocationChange[] }
export interface BaseLabelAllocations { readonly labelId: string; readonly labelVersion: string; readonly items: readonly BaseAllocationItem[]; readonly windowFull: boolean }
export interface BaseAllocationRelease { readonly expectedAllocationVersion: string; readonly reason: string }
export interface BaseAllocationResize extends BaseAllocationRelease { readonly salesOrderId: string; readonly salesOrderLineId: string; readonly targetLabelId: string; readonly expectedTargetLabelVersion: string; readonly quantity: string; readonly newAllocationId: null }
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const guid = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(v) && v !== '00000000-0000-0000-0000-000000000000'
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9][0-9]{0,18}$/.test(v) && BigInt(v) <= 9223372036854775807n
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() === v && v.length > 0 && v.length <= 1000 && !/[\u0000-\u001f\u007f]/.test(v)
const instant = (v: unknown): v is string => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T.*(Z|\+00:00)$/.test(v) && Number.isFinite(Date.parse(v))
const keys = ['allocationId','companyId','version','status','labelId','productId','demandKind','demandId','demandLineId','demandProductVersion','unitId','unitProfileId','unitProfileVersion','quantityScale','allocatedQuantity','remainingQuantity','reason','reservedUntilUtc','createdAtUtc','updatedAtUtc']
type BaseBinding = Pick<InventoryLabelPhysicalV2, 'companyId' | 'labelId' | 'productId' | 'quantityKind' | 'unitId' | 'unitProfileId' | 'quantityScale'> & { readonly unitProfileVersion: string | number | null }
export function decodeBaseAllocation(value: unknown, label: BaseBinding): BaseAllocation | null {
  if (!object(value) || !exact(value, keys) || label.quantityKind !== 'BaseUnit' || !guid(value.allocationId) || value.companyId !== label.companyId
    || value.labelId !== label.labelId || value.productId !== label.productId || !version(value.version) || !['Active','Consumed','Released'].includes(value.status as string)
    || value.demandKind !== 'sales.order-line' || !guid(value.demandId) || !guid(value.demandLineId) || !text(value.demandProductVersion)
    || value.unitId !== label.unitId || value.unitProfileId !== label.unitProfileId || value.unitProfileVersion !== String(label.unitProfileVersion)
    || value.quantityScale !== label.quantityScale || !isBaseScrapQuantity(value.allocatedQuantity, label.quantityScale!)
    || !isBaseScrapQuantity(value.remainingQuantity, label.quantityScale!, false) || ((value.status === 'Active') !== (value.remainingQuantity !== '0'))
    || !text(value.reason) || value.reservedUntilUtc !== null && !instant(value.reservedUntilUtc) || !instant(value.createdAtUtc) || !instant(value.updatedAtUtc)) return null
  return value as unknown as BaseAllocation
}
const changeKeys = ['changeId','kind','sourceAllocationId','sourceVersion','sourceLabelId','sourceRemainingQuantity','targetAllocationId','targetLabelId','targetRemainingQuantity','unitId','unitProfileId','unitProfileVersion','quantityScale','reason','changedAtUtc']
export function decodeBaseLabelAllocations(value: unknown, label: InventoryLabelPhysicalV2): BaseLabelAllocations | null {
  if (!object(value) || !exact(value, ['labelId','labelVersion','items','windowFull']) || value.labelId !== label.labelId || value.labelVersion !== label.labelVersion
    || !Array.isArray(value.items) || value.items.length > 50 || typeof value.windowFull !== 'boolean') return null
  const ids = new Set<string>()
  for (const item of value.items) {
    if (!object(item) || !exact(item, ['allocation','releasedAtUtc','releaseReason','changes'])) return null
    const allocation = decodeBaseAllocation(item.allocation, label)
    if (allocation === null || ids.has(allocation.allocationId) || !Array.isArray(item.changes)
      || (allocation.status === 'Released' ? !instant(item.releasedAtUtc) || !text(item.releaseReason) : item.releasedAtUtc !== null || item.releaseReason !== null)) return null
    ids.add(allocation.allocationId)
    const changes = new Set<string>()
    for (const change of item.changes) {
      if (!object(change) || !exact(change, changeKeys) || !guid(change.changeId) || changes.has(change.changeId) || !['Resize','Move'].includes(change.kind as string)
        || !guid(change.sourceAllocationId) || !guid(change.targetAllocationId) || !guid(change.sourceLabelId) || !guid(change.targetLabelId)
        || !version(change.sourceVersion) || change.sourceAllocationId !== allocation.allocationId && change.targetAllocationId !== allocation.allocationId
        || !isBaseScrapQuantity(change.sourceRemainingQuantity, allocation.quantityScale) || !isBaseScrapQuantity(change.targetRemainingQuantity, allocation.quantityScale)
        || change.unitId !== allocation.unitId || change.unitProfileId !== allocation.unitProfileId || change.unitProfileVersion !== allocation.unitProfileVersion
        || change.quantityScale !== allocation.quantityScale || !text(change.reason) || !instant(change.changedAtUtc)) return null
      changes.add(change.changeId)
    }
  }
  return value as unknown as BaseLabelAllocations
}
export async function fetchBaseLabelAllocations(label: InventoryLabelPhysicalV2, signal: AbortSignal): Promise<ViewOutcome<BaseLabelAllocations>> {
  if (base === null) return { type: 'malformed' }
  try {
    const response = await fetch(`${base}/inventory/labels/${encodeURIComponent(label.labelId)}/physical-allocations`, { headers: inventoryHeaders(label.companyId), signal, cache: 'no-store' })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const decoded = decodeBaseLabelAllocations(body, label)
    return decoded === null ? { type: 'malformed' } : { type: 'ok-single', data: decoded }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
const immutable = (view: BaseAllocation, original: BaseAllocation, resize: boolean) => keys
  .filter(key => !['version','status','remainingQuantity','updatedAtUtc', ...(resize ? ['allocatedQuantity'] : [])].includes(key))
  .every(key => view[key as keyof BaseAllocation] === original[key as keyof BaseAllocation])
export const releaseBaseAllocation = (label: InventoryLabelPhysicalV2, original: BaseAllocation, request: BaseAllocationRelease, key: string) =>
  base === null ? Promise.resolve({ type: 'unknown' as const, reason: 'undecodable' as const }) : sendAllocationCommand(`${base}/inventory/physical-allocations/${encodeURIComponent(original.allocationId)}/release`, request,
    { companyId: label.companyId, idempotencyKey: key }, value => decodeBaseAllocation(value, label),
    view => immutable(view, original, false) && view.status === 'Released' && view.remainingQuantity === '0' && BigInt(view.version) === BigInt(request.expectedAllocationVersion) + 1n)
export const resizeBaseAllocation = (label: InventoryLabelPhysicalV2, original: BaseAllocation, request: BaseAllocationResize, key: string) =>
  base === null ? Promise.resolve({ type: 'unknown' as const, reason: 'undecodable' as const }) : sendAllocationCommand(`${base}/inventory/physical-allocations/${encodeURIComponent(original.allocationId)}/change`, request,
    { companyId: label.companyId, idempotencyKey: key }, value => {
      if (!object(value) || !exact(value, ['kind','allocation','replaced']) || value.kind !== 'Resize' || value.replaced !== null) return null
      return decodeBaseAllocation(value.allocation, label)
    }, view => immutable(view, original, true) && view.status === 'Active' && view.remainingQuantity === request.quantity
      && BigInt(view.version) === BigInt(request.expectedAllocationVersion) + 1n)

export interface BaseSalesSource { readonly companyId: string; readonly salesOrderId: string; readonly salesOrderLineId: string; readonly productId: string; readonly productVersion: string; readonly orderUnitId: string }
export interface BaseAllocationCandidate { readonly labelId: string; readonly labelVersion: string; readonly labelCode: string; readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number; readonly unreservedQuantity: string }
export interface BaseAllocationCandidates extends BaseSalesSource { readonly items: readonly BaseAllocationCandidate[]; readonly truncated: boolean }
export interface BaseAllocationCreate { readonly allocationId: string; readonly salesOrderId: string; readonly salesOrderLineId: string; readonly labelId: string; readonly expectedLabelVersion: string; readonly quantity: string; readonly reason: string; readonly reservedUntilUtc: null }
const sourceKeys = ['companyId','salesOrderId','salesOrderLineId','productId','productVersion','orderUnitId'] as const
export function decodeBaseCandidates(value: unknown, source: BaseSalesSource): BaseAllocationCandidates | null {
  if (!object(value) || !exact(value, [...sourceKeys, 'items','truncated']) || !sourceKeys.every(key => value[key] === source[key])
    || !sourceKeys.filter(key => key !== 'productVersion').every(key => guid(source[key])) || !text(source.productVersion)
    || !Array.isArray(value.items) || value.items.length > 50 || typeof value.truncated !== 'boolean') return null
  const ids = new Set<string>()
  for (const item of value.items) {
    if (!object(item) || !exact(item, ['labelId','labelVersion','labelCode','unitId','unitProfileId','unitProfileVersion','quantityScale','unreservedQuantity'])
      || !guid(item.labelId) || ids.has(item.labelId) || !version(item.labelVersion) || !text(item.labelCode)
      || item.unitId !== source.orderUnitId || !guid(item.unitProfileId) || !version(item.unitProfileVersion)
      || typeof item.quantityScale !== 'number' || !Number.isInteger(item.quantityScale) || item.quantityScale < 0 || item.quantityScale > 28
      || !isBaseScrapQuantity(item.unreservedQuantity, item.quantityScale)) return null
    ids.add(item.labelId)
  }
  return value as unknown as BaseAllocationCandidates
}
export async function fetchBaseCandidates(source: BaseSalesSource, signal: AbortSignal): Promise<ViewOutcome<BaseAllocationCandidates>> {
  if (base === null) return { type: 'malformed' }
  try {
    const query = new URLSearchParams({ salesOrderId: source.salesOrderId, salesOrderLineId: source.salesOrderLineId })
    const response = await fetch(`${base}/inventory/physical-allocations/suggestions?${query}`, { headers: inventoryHeaders(source.companyId), signal, cache: 'no-store' })
    const value: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body: value }
    const decoded = decodeBaseCandidates(value, source)
    return decoded === null ? { type: 'malformed' } : { type: 'ok-single', data: decoded }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
export const createBaseAllocation = (source: BaseSalesSource, candidate: BaseAllocationCandidate, request: BaseAllocationCreate, key: string) =>
  base === null ? Promise.resolve({ type: 'unknown' as const, reason: 'undecodable' as const }) : sendAllocationCommand(`${base}/inventory/physical-allocations`, request, { companyId: source.companyId, idempotencyKey: key },
    value => decodeBaseAllocation(value, { ...candidate, companyId: source.companyId, productId: source.productId, quantityKind: 'BaseUnit' }),
    view => view.allocationId === request.allocationId && view.demandId === source.salesOrderId && view.demandLineId === source.salesOrderLineId
      && request.salesOrderId === source.salesOrderId && request.salesOrderLineId === source.salesOrderLineId
      && request.labelId === candidate.labelId && request.expectedLabelVersion === candidate.labelVersion
      && candidate.unitId === source.orderUnitId && view.demandProductVersion === source.productVersion && view.version === '1'
      && view.status === 'Active' && view.allocatedQuantity === request.quantity && view.remainingQuantity === request.quantity
      && view.reason === request.reason && view.reservedUntilUtc === null, 201)
