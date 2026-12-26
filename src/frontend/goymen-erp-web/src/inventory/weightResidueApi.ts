import { headers, readFailure, request } from '../sales/api'
import { decodeProblem } from '../sales/contract'
import type { OrderCommandOutcome } from '../sales/orderAttempt'
import { isPositiveDecimalString, isReferenceId, isVersionString } from '../sales/wirePrimitives'
import type { ViewOutcome } from '../shell/uiState'

export const WEIGHT_RESIDUES_PATH = '/inventory/weight-residues'
export const WEIGHT_RESIDUE_APPROVALS_PATH = `${WEIGHT_RESIDUES_PATH}/approvals`
/** The server's window and the most labels of one approval. */
export const WEIGHT_RESIDUE_WINDOW = 100

export interface WeightResidue {
  readonly labelId: string
  readonly labelCode: string
  readonly labelVersion: string
  readonly productId: string
  readonly locationId: string
  readonly quantityKg: string
  readonly lastShipmentBookedKg: string
  /** Rounded for display; whether a residue may go with others is `approvableTogether`, never this figure. */
  readonly sharePercent: string
  readonly shippedAtUtc: string
  readonly approvableTogether: boolean
  readonly readerMayApprove: boolean
  readonly weigherKnown: boolean
}
export interface WeightResidues { readonly togetherBelowPercent: string; readonly items: readonly WeightResidue[]; readonly windowFull: boolean }
export interface WeightResidueApproval {
  readonly labels: readonly { readonly labelId: string; readonly expectedLabelVersion: string }[]
  readonly reason: string
}

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? value as Record<string, unknown> : null
const exact = (value: Record<string, unknown>, keys: readonly string[]) =>
  Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const percent = (value: unknown) => typeof value === 'string' && /^(0|[1-9]\d*)(\.\d+)?$/.test(value)
const FIELDS = ['labelId', 'labelCode', 'labelVersion', 'productId', 'locationId', 'quantityKg', 'lastShipmentBookedKg', 'sharePercent', 'shippedAtUtc',
  'approvableTogether', 'readerMayApprove', 'weigherKnown'] as const

function residue(value: unknown): WeightResidue | null {
  const row = record(value)
  return row !== null && exact(row, FIELDS) && isReferenceId(row.labelId) && isReferenceId(row.productId) && isReferenceId(row.locationId)
    && typeof row.labelCode === 'string' && row.labelCode !== '' && isVersionString(row.labelVersion)
    && isPositiveDecimalString(row.quantityKg) && isPositiveDecimalString(row.lastShipmentBookedKg) && percent(row.sharePercent)
    && typeof row.shippedAtUtc === 'string' && !Number.isNaN(Date.parse(row.shippedAtUtc))
    && typeof row.approvableTogether === 'boolean' && typeof row.readerMayApprove === 'boolean' && typeof row.weigherKnown === 'boolean'
    && !(row.approvableTogether && !row.weigherKnown) ? row as unknown as WeightResidue : null
}

export function decodeWeightResidues(value: unknown): WeightResidues | null {
  const row = record(value)
  if (row === null || !exact(row, ['togetherBelowPercent', 'items', 'windowFull']) || !percent(row.togetherBelowPercent)
    || typeof row.windowFull !== 'boolean' || !Array.isArray(row.items) || row.items.length > WEIGHT_RESIDUE_WINDOW
    || row.items.some((item) => residue(item) === null)) return null
  const view = row as unknown as WeightResidues
  return new Set(view.items.map((item) => item.labelId)).size === view.items.length ? view : null
}

export async function fetchWeightResidues(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<WeightResidues>> {
  const raw = await request(WEIGHT_RESIDUES_PATH, { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const data = decodeWeightResidues(raw.body)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

export async function approveWeightResidues(payload: WeightResidueApproval, context: { readonly companyId: string; readonly idempotencyKey: string }):
Promise<OrderCommandOutcome<{ readonly count: number; readonly isReplay: boolean }>> {
  const raw = await request(WEIGHT_RESIDUE_APPROVALS_PATH, {
    method: 'POST',
    headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey },
    body: JSON.stringify(payload),
  }, undefined)
  if ('failure' in raw) return raw.failure === 'aborted' ? { type: 'aborted' } : raw.failure === 'offline' ? { type: 'offline' } : { type: 'network-error' }
  if (raw.status !== 200 && raw.status !== 201) {
    return raw.status >= 200 && raw.status < 300 ? { type: 'malformed' } : { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const labels = record(raw.body)?.labels
  const closed = new Set(Array.isArray(labels) ? labels.map((label) => String(record(label)?.labelId).toLowerCase()) : [])
  if (closed.size !== payload.labels.length || !payload.labels.every((label) => closed.has(label.labelId.toLowerCase()))
    || raw.replayed !== (raw.status === 200) || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: { count: closed.size, isReplay: raw.replayed } }
}
