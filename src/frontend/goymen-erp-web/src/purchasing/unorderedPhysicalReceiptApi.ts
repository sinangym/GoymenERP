import { COST_CLASS_UNAVAILABLE, costClassAbsentOrKnown, type ReceiptCostClass } from './receiptCostClass'
import type { CommandOutcome } from '../settings/discountLimitApi'
import type { ViewOutcome } from '../shell/uiState'
import { replayHeadersAgree } from '../finance/wireShape'
import { API_BASE, purchasingHeaders } from './api'
import { decodeUnorderedAcceptanceRecord, unorderedGuid, type UnorderedAcceptanceRecord } from './unorderedAcceptanceContract'
import type { UnorderedAcceptanceScope } from './unorderedAcceptanceApi'

export interface UnorderedPhysicalRequest {
  readonly receiptId: string
  readonly expectedAcceptanceVersion: string
  readonly lotId: string
  readonly labelId: string
  readonly labelCode: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly locationId: string
  readonly movementId: string
  readonly measuredQuantityKg: string | null
  readonly baseQuantity?: string
  readonly pieceCount: number | null
  /** URT-D128: the picked cost class; left out (never null) when not picked. */
  readonly costClass?: ReceiptCostClass
}
export interface UnorderedPhysicalOptions {
  readonly occurrence: UnorderedAcceptanceRecord
  readonly locations: readonly { readonly locationId: string; readonly locationCode: string; readonly locationName: string; readonly siteName: string }[]
  readonly searchWindowFull: boolean
  readonly baseUnit?: { readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: number; readonly scale: number }
  readonly existingReceipt?: UnorderedPhysicalReceipt['record']
}
export interface UnorderedPhysicalReceipt {
  readonly record: {
    readonly occurrence: UnorderedAcceptanceRecord
    readonly physical: UnorderedPhysicalRequest
    readonly stock: Readonly<Record<string, unknown>>
    readonly recordedBy: string
    readonly recordedAtUtc: string
  }
  readonly isReplay: boolean
  readonly originalCorrelationId: string
}
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() !== '' && v === v.trim() && v.length <= 256
const quantity = (v: unknown): v is string => typeof v === 'string' && /^(0|[1-9][0-9]{0,17})(?:\.[0-9]{0,5}[1-9])?$/.exec(v)?.[0] === v && v !== '0'
function same(a: unknown, b: unknown): boolean {
  if (a === b) return true
  if (Array.isArray(a) && Array.isArray(b)) return a.length === b.length && a.every((v, i) => same(v, b[i]))
  return object(a) && object(b) && Object.keys(a).length === Object.keys(b).length
    && Object.keys(a).every(k => Object.hasOwn(b, k) && same(a[k], b[k]))
}
const requestKeys = ['receiptId', 'expectedAcceptanceVersion', 'lotId', 'labelId', 'labelCode', 'heatNumber', 'coilNumber', 'locationId', 'movementId', 'measuredQuantityKg', 'pieceCount']
export function isUnorderedPhysicalRequest(v: unknown): v is UnorderedPhysicalRequest {
  return object(v) && exact(v, [...requestKeys, ...(v.baseQuantity === undefined ? [] : ['baseQuantity']), ...(v.costClass === undefined ? [] : ['costClass'])])
    && costClassAbsentOrKnown(v) && ['receiptId', 'lotId', 'labelId', 'locationId', 'movementId'].every(k => unorderedGuid(v[k]))
    && typeof v.expectedAcceptanceVersion === 'string' && /^[1-9][0-9]{0,18}$/.test(v.expectedAcceptanceVersion) && BigInt(v.expectedAcceptanceVersion) <= 9223372036854775807n
    && text(v.labelCode) && v.labelCode.length <= 64
    && ['heatNumber', 'coilNumber'].every(k => v[k] === null || text(v[k]) && (v[k] as string).length <= 64)
    && (v.baseQuantity !== undefined ? quantity(v.baseQuantity) && v.measuredQuantityKg === null && v.pieceCount === null && v.costClass === undefined
      : quantity(v.measuredQuantityKg) && (v.pieceCount === null || typeof v.pieceCount === 'number' && Number.isInteger(v.pieceCount) && v.pieceCount > 0 && v.pieceCount <= 2147483647))
}
function path(record: UnorderedAcceptanceRecord) {
  return `${API_BASE}/purchasing/unordered-acceptances/${record.source.acceptanceId}/lines/${record.source.acceptanceLineId}`
}
function current(scope: UnorderedAcceptanceScope, read: () => UnorderedAcceptanceScope | null, signal?: AbortSignal) {
  const live = read()
  return !signal?.aborted && live !== null && live.companyId === scope.companyId && live.actorId === scope.actorId
    && live.sessionBinding === scope.sessionBinding && live.contextRevision === scope.contextRevision
}
export function decodeUnorderedPhysicalOptions(v: unknown, original: UnorderedAcceptanceRecord): UnorderedPhysicalOptions | null {
  if (!object(v) || !exact(v, ['occurrence', 'locations', 'searchWindowFull', ...(v.baseUnit === undefined ? [] : ['baseUnit']), ...(v.existingReceipt === undefined ? [] : ['existingReceipt'])]) || !same(v.occurrence, original)
    || !Array.isArray(v.locations) || v.locations.length > 100 || typeof v.searchWindowFull !== 'boolean') return null
  if (!v.locations.every(row => object(row) && exact(row, ['locationId', 'locationCode', 'locationName', 'siteName'])
    && unorderedGuid(row.locationId) && text(row.locationCode) && text(row.locationName) && text(row.siteName))
    || new Set(v.locations.map(row => row.locationId.toLowerCase())).size !== v.locations.length) return null
  if (v.baseUnit !== undefined && (!object(v.baseUnit) || !exact(v.baseUnit, ['unitId', 'unitProfileId', 'unitProfileVersion', 'scale'])
    || v.baseUnit.unitId !== original.source.unitId || v.baseUnit.unitProfileId !== original.unitProfile.profileId
    || v.baseUnit.unitProfileVersion !== original.unitProfile.version || typeof v.baseUnit.scale !== 'number'
    || !Number.isInteger(v.baseUnit.scale) || v.baseUnit.scale < 0 || v.baseUnit.scale > 28)) return null
  if (v.existingReceipt !== undefined) {
    if (v.baseUnit !== undefined || v.locations.length !== 0 || v.searchWindowFull || !object(v.existingReceipt)
      || !isUnorderedPhysicalRequest(v.existingReceipt.physical) || !text(v.existingReceipt.recordedBy) || !object(v.existingReceipt.stock)
      || !text(v.existingReceipt.stock.originalCorrelationId)
      || decodeUnorderedPhysicalReceipt({ record: v.existingReceipt, isReplay: false,
        originalCorrelationId: v.existingReceipt.stock.originalCorrelationId }, original, v.existingReceipt.physical, v.existingReceipt.recordedBy) === null) return null
  }
  return v as unknown as UnorderedPhysicalOptions
}
export function decodeUnorderedPhysicalReceipt(v: unknown, original: UnorderedAcceptanceRecord, request: UnorderedPhysicalRequest,
  actor: string): UnorderedPhysicalReceipt | null {
  if (!isUnorderedPhysicalRequest(request) || !object(v) || !exact(v, ['record', 'isReplay', 'originalCorrelationId'])
    || typeof v.isReplay !== 'boolean' || !text(v.originalCorrelationId) || !object(v.record)
    || !exact(v.record, ['occurrence', 'physical', 'stock', 'recordedBy', 'recordedAtUtc']) || !same(v.record.occurrence, original)
    || !same(v.record.physical, request) || v.record.recordedBy !== actor || !object(v.record.stock)
    || typeof v.record.recordedAtUtc !== 'string' || !Number.isFinite(Date.parse(v.record.recordedAtUtc))) return null
  const s = original.source, r = v.record.stock
  if (!exact(r, ['companyId', 'receiptId', 'acceptanceId', 'acceptanceLineId', 'acceptanceVersion', 'productId', 'productVersion', 'unitId',
    'unitProfileId', 'unitProfileVersion', 'acceptedQuantity', 'businessDate', 'occurredAtUtc', 'lotId', 'labelId', 'labelVersion', 'movementId', 'quantityKg', 'pieceCount', 'originalCorrelationId', ...(request.baseQuantity === undefined ? [] : ['baseQuantity'])])
    || s.subject.kind !== 'Goods' || s.declaration === undefined
    || r.companyId !== s.companyId || r.receiptId !== request.receiptId || r.acceptanceId !== s.acceptanceId || r.acceptanceLineId !== s.acceptanceLineId
    || r.acceptanceVersion !== request.expectedAcceptanceVersion || r.productId !== s.subject.productId || r.productVersion !== s.subject.productVersion
    || r.unitId !== s.unitId || r.unitProfileId !== original.unitProfile.profileId || r.unitProfileVersion !== original.unitProfile.version
    || r.acceptedQuantity !== s.acceptedQuantity || r.businessDate !== s.declaration.businessDate || r.occurredAtUtc !== s.occurredAtUtc
    || r.lotId !== request.lotId || r.labelId !== request.labelId || !text(r.labelVersion) || r.movementId !== request.movementId
    || r.baseQuantity !== request.baseQuantity || request.baseQuantity !== undefined && request.baseQuantity !== s.acceptedQuantity
    || r.quantityKg !== request.measuredQuantityKg || r.pieceCount !== request.pieceCount || r.originalCorrelationId !== v.originalCorrelationId) return null
  return v as unknown as UnorderedPhysicalReceipt
}
export async function fetchUnorderedPhysicalOptions(scope: UnorderedAcceptanceScope, original: UnorderedAcceptanceRecord,
  readScope: () => UnorderedAcceptanceScope | null, signal?: AbortSignal): Promise<ViewOutcome<UnorderedPhysicalOptions>> {
  if (!current(scope, readScope, signal) || scope.companyId !== original.source.companyId) return { type: 'fence-stale' }
  try {
    const response = await fetch(`${path(original)}/physical-options`, { headers: purchasingHeaders(scope.companyId), cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (!current(scope, readScope, signal)) return { type: 'fence-stale' }
    if (response.status !== 200) return response.status >= 200 && response.status < 300
      ? { type: 'malformed' } : { type: 'http', status: response.status, body }
    const data = decodeUnorderedPhysicalOptions(body, original)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return current(scope, readScope, signal) ? { type: 'network-error' } : { type: 'fence-stale' } }
}
export async function fetchUnorderedPhysicalOptionsById(scope: UnorderedAcceptanceScope, acceptanceId: string, lineId: string,
  readScope: () => UnorderedAcceptanceScope | null, signal?: AbortSignal): Promise<ViewOutcome<UnorderedPhysicalOptions>> {
  if (!current(scope, readScope, signal)) return { type: 'fence-stale' }
  if (!unorderedGuid(acceptanceId) || !unorderedGuid(lineId)) return { type: 'malformed' }
  try {
    const response = await fetch(`${API_BASE}/purchasing/unordered-acceptances/${acceptanceId}/lines/${lineId}/physical-options`,
      { headers: purchasingHeaders(scope.companyId), cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (!current(scope, readScope, signal)) return { type: 'fence-stale' }
    if (response.status !== 200) return response.status >= 200 && response.status < 300
      ? { type: 'malformed' } : { type: 'http', status: response.status, body }
    const original = object(body) ? decodeUnorderedAcceptanceRecord(body.occurrence, scope.companyId, acceptanceId, lineId) : null
    const data = original?.source.subject.kind === 'Goods' && original.source.declaration !== undefined
      ? decodeUnorderedPhysicalOptions(body, original) : null
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return current(scope, readScope, signal) ? { type: 'network-error' } : { type: 'fence-stale' } }
}
export async function recordUnorderedPhysicalReceipt(scope: UnorderedAcceptanceScope, original: UnorderedAcceptanceRecord,
  request: UnorderedPhysicalRequest, key: string, readScope: () => UnorderedAcceptanceScope | null,
  unknownRetry = false): Promise<CommandOutcome<UnorderedPhysicalReceipt>> {
  if (!current(scope, readScope) || scope.companyId !== original.source.companyId || !isUnorderedPhysicalRequest(request)
    || request.expectedAcceptanceVersion !== String(original.source.version)) return { type: 'unknown', reason: 'unexpected' }
  try {
    const response = await fetch(`${path(original)}/physical-receipt`, { method: 'POST', headers: { ...purchasingHeaders(scope.companyId),
      'Content-Type': 'application/json', 'Idempotency-Key': key }, body: JSON.stringify(request), cache: 'no-store' })
    const body: unknown = await response.json().catch(() => null)
    if (!current(scope, readScope)) return { type: 'unknown', reason: 'unexpected' }
    if (response.status === 201) {
      const data = decodeUnorderedPhysicalReceipt(body, original, request, scope.actorId)
      return data !== null && replayHeadersAgree(response.headers, data.isReplay, data.originalCorrelationId)
        ? { type: 'applied', data, replayed: data.isReplay } : { type: 'unknown', reason: 'unexpected' }
    }
    // A late response authority fence can follow a committed transaction. Keep the original key and body.
    if ([401, 403].includes(response.status)) return { type: 'unknown', reason: 'unexpected' }
    // Refused after the replay read found nothing, so nothing was received under this key.
    if (response.status === 422 && object(body) && body.code === COST_CLASS_UNAVAILABLE)
      return { type: 'refused', status: 422, code: COST_CLASS_UNAVAILABLE, companyId: null, groupCode: null, replayed: false }
    // Replay lookup can fail without disproving an earlier committed attempt.
    if (unknownRetry && [409, 422].includes(response.status)) return { type: 'unknown', reason: 'unexpected' }
    // These native host refusals precede commit and leave no physical receipt. A known refusal
    // must release the form so a duplicate label or invalid quantity can be corrected.
    // Same-key payload mismatch and unrecognized conflicts cannot settle an unknown attempt.
    if (object(body) && (response.status === 409 && body.code === 'concurrent_change'
      || response.status === 422 && body.code === 'validation_failed'))
      return { type: 'refused', status: response.status, code: body.code as string, companyId: null, groupCode: null, replayed: false }
    if ([409, 422].includes(response.status)) return { type: 'unknown', reason: 'unexpected' }
    if ([400, 404, 415].includes(response.status))
      return { type: 'refused', status: response.status, code: null, companyId: null, groupCode: null, replayed: false }
    return { type: 'unknown', reason: 'server' }
  } catch { return { type: 'unknown', reason: 'network-error' } }
}
