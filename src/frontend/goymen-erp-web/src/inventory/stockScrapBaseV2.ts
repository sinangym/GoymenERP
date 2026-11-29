import { API_BASE, inventoryHeaders } from './api'
import { sendStockScrapCommand } from './stockScrapApi'
import type { InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import type { ViewOutcome } from '../shell/uiState'
import type { StockScrapDecisionRequest } from './stockScrapContract'
export interface BaseScrapRequest { readonly scrapId: string; readonly labelId: string; readonly expectedLabelVersion: string; readonly scrapQuantity: string; readonly scrappedAtUtc: string; readonly reason: string }
export interface BaseScrapView {
  readonly scrapId: string; readonly companyId: string; readonly labelId: string; readonly labelVersion: string; readonly ownerKind: 'Company'; readonly ownerId: string;
  readonly custodianKind: 'Company'; readonly custodianId: string; readonly locationId: string; readonly productId: string; readonly block: 'Free' | 'Blocked';
  readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number;
  readonly bookQuantity: string; readonly scrapQuantity: string; readonly remainingQuantity: string; readonly scrappedAtUtc: string; readonly reason: string;
  readonly recordedAtUtc: string; readonly status: 'PendingApproval' | 'Approved' | 'Rejected';
  readonly decision: { readonly decision: 'Approved' | 'Rejected'; readonly decidedAtUtc: string; readonly reason: string; readonly scrapMovementId: string | null } | null
}
export interface BaseScrapList { readonly labelId: string; readonly items: readonly BaseScrapView[]; readonly windowFull: boolean }
const base = /\/api\/v1\/?$/.test(API_BASE) ? API_BASE.replace(/\/api\/v1\/?$/, '/api/v2') : null
const path = `${base}/inventory/stock-scraps`
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const guid = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(v) && v !== '00000000-0000-0000-0000-000000000000'
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9][0-9]{0,18}$/.test(v) && BigInt(v) <= 9223372036854775807n
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() === v && v.length > 0 && v.length <= 1000
const instant = (v: unknown): v is string => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T.*(Z|\+00:00)$/.test(v) && Number.isFinite(Date.parse(v))
export const isBaseScrapQuantity = (v: unknown, scale: number, positive = true): v is string => typeof v === 'string'
  && /^(0|[1-9][0-9]*)(\.[0-9]{0,17}[1-9])?$/.test(v) && (!positive || /[1-9]/.test(v)) && v.replace('.', '').length <= 29
  && (v.split('.')[1]?.length ?? 0) <= scale
const keys = ['scrapId','companyId','labelId','labelVersion','ownerKind','ownerId','custodianKind','custodianId','locationId','productId','block','unitId','unitProfileId','unitProfileVersion','quantityScale','bookQuantity','scrapQuantity','remainingQuantity','scrappedAtUtc','reason','recordedAtUtc','status','decision']
export function decodeBaseScrap(v: unknown, label: InventoryLabelPhysicalV2): BaseScrapView | null {
  if (!object(v) || !exact(v, keys) || label.quantityKind !== 'BaseUnit' || !guid(v.scrapId) || v.companyId !== label.companyId || v.labelId !== label.labelId
    || !version(v.labelVersion) || v.productId !== label.productId || v.ownerKind !== 'Company' || v.ownerId !== label.companyId
    || v.custodianKind !== 'Company' || v.custodianId !== label.companyId || !guid(v.locationId) || !['Free','Blocked'].includes(v.block as string)
    || v.unitId !== label.unitId || v.unitProfileId !== label.unitProfileId || v.unitProfileVersion !== String(label.unitProfileVersion)
    || v.quantityScale !== label.quantityScale || !isBaseScrapQuantity(v.bookQuantity, label.quantityScale!) || !isBaseScrapQuantity(v.scrapQuantity, label.quantityScale!)
    || !isBaseScrapQuantity(v.remainingQuantity, label.quantityScale!, false) || !instant(v.scrappedAtUtc) || !instant(v.recordedAtUtc) || !text(v.reason)) return null
  if (v.status === 'PendingApproval') { if (v.decision !== null) return null }
  else {
    if (!['Approved','Rejected'].includes(v.status as string) || !object(v.decision)
      || !exact(v.decision, ['decision','decidedAtUtc','reason','scrapMovementId']) || v.decision.decision !== v.status
      || !instant(v.decision.decidedAtUtc) || !text(v.decision.reason) || (v.status === 'Approved' ? !guid(v.decision.scrapMovementId) : v.decision.scrapMovementId !== null)) return null
  }
  return v as unknown as BaseScrapView
}
export async function fetchBaseScraps(label: InventoryLabelPhysicalV2, signal: AbortSignal): Promise<ViewOutcome<BaseScrapList>> {
  if (base === null) return { type: 'malformed' }
  try {
    const response = await fetch(`${base}/inventory/labels/${encodeURIComponent(label.labelId)}/stock-scraps`, { headers: inventoryHeaders(label.companyId), signal, cache: 'no-store' })
    const value: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body: value }
    if (!object(value) || !exact(value, ['labelId','items','windowFull']) || value.labelId !== label.labelId || !Array.isArray(value.items) || value.items.length > 50 || typeof value.windowFull !== 'boolean') return { type: 'malformed' }
    const items = value.items.map(item => decodeBaseScrap(item, label))
    if (items.some(item => item === null) || new Set(items.map(item => item?.scrapId)).size !== items.length) return { type: 'malformed' }
    return { type: 'ok-single', data: { labelId: label.labelId, items: items as BaseScrapView[], windowFull: value.windowFull } }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
export const recordBaseScrap = (label: InventoryLabelPhysicalV2, request: BaseScrapRequest, key: string) => base === null ? Promise.resolve({ type: 'unknown' as const, reason: 'undecodable' as const }) : sendStockScrapCommand(path, request,
  { companyId: label.companyId, idempotencyKey: key }, (view: BaseScrapView) => view.scrapId === request.scrapId && view.labelVersion === request.expectedLabelVersion
    && view.scrapQuantity === request.scrapQuantity && view.reason === request.reason && Date.parse(view.scrappedAtUtc) === Date.parse(request.scrappedAtUtc)
    && view.status === 'PendingApproval', value => decodeBaseScrap(value, label))
export const decideBaseScrap = (label: InventoryLabelPhysicalV2, original: BaseScrapView, request: StockScrapDecisionRequest, key: string) =>
  base === null ? Promise.resolve({ type: 'unknown' as const, reason: 'undecodable' as const }) : sendStockScrapCommand(`${path}/${encodeURIComponent(original.scrapId)}/decision`, request, { companyId: label.companyId, idempotencyKey: key },
    (view: BaseScrapView) => keys.filter(k => k !== 'status' && k !== 'decision').every(k => view[k as keyof BaseScrapView] === original[k as keyof BaseScrapView])
      && view.status === (request.decision === 'Approve' ? 'Approved' : 'Rejected') && view.decision?.reason === request.reason,
    value => decodeBaseScrap(value, label))
