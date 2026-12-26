import { headers, readFailure, request } from '../sales/api'
import type { ViewOutcome } from '../shell/uiState'

/** Why goods of a lot cannot be used yet. */
export type LotTraceHold = 'DocumentsPending' | 'QualityControlPending'
/** One lot the goods came from. The declared quality is the supplier's word, not what was ordered and not the result of a control. */
export interface LotTraceSource {
  readonly lotId: string
  readonly labelId: string
  readonly labelCode: string
  readonly productId: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly acceptanceId: string | null
  readonly originCountryCode: string | null
  readonly declaredQuality: string | null
  readonly traceHold: LotTraceHold | null
  readonly lotTraceVersion: string
}
/** Not complete: the goods have too many sources to list. */
export interface LabelLotTrace { readonly labelId: string; readonly complete: boolean; readonly sources: readonly LotTraceSource[] }

const SOURCE = ['lotId', 'labelId', 'labelCode', 'productId', 'heatNumber', 'coilNumber', 'acceptanceId', 'originCountryCode', 'declaredQuality', 'traceHold',
  'lotTraceVersion'] as const
const GUID = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? value as Record<string, unknown> : null
const exact = (value: Record<string, unknown>, keys: readonly string[]) =>
  Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const guid = (value: unknown) => typeof value === 'string' && GUID.test(value)
const text = (value: unknown) => typeof value === 'string' && value !== ''
const optional = (value: unknown, valid: (value: unknown) => boolean) => value === null || valid(value)

function source(value: unknown): value is LotTraceSource {
  const row = record(value)
  return row !== null && exact(row, SOURCE) && guid(row.lotId) && guid(row.labelId) && guid(row.productId) && text(row.labelCode)
    && optional(row.heatNumber, text) && optional(row.coilNumber, text) && optional(row.acceptanceId, guid) && optional(row.declaredQuality, text)
    && optional(row.originCountryCode, (code) => typeof code === 'string' && /^[A-Z]{2}$/.test(code))
    && (row.traceHold === null || row.traceHold === 'DocumentsPending' || row.traceHold === 'QualityControlPending')
    && typeof row.lotTraceVersion === 'string' && /^(?:0|[1-9]\d*)$/.test(row.lotTraceVersion)
}

export function decodeLabelLotTrace(value: unknown, labelId: string): LabelLotTrace | null {
  const row = record(value)
  return row !== null && exact(row, ['labelId', 'complete', 'sources']) && typeof row.labelId === 'string' && row.labelId.toLowerCase() === labelId.toLowerCase()
    && typeof row.complete === 'boolean' && Array.isArray(row.sources) && row.sources.every(source) && (row.complete || row.sources.length === 0)
    ? row as unknown as LabelLotTrace : null
}

export async function fetchLabelLotTrace(companyId: string, labelId: string, signal?: AbortSignal): Promise<ViewOutcome<LabelLotTrace>> {
  const raw = await request(`/inventory/labels/${encodeURIComponent(labelId)}/lot-trace`, { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const data = decodeLabelLotTrace(raw.body, labelId)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}
