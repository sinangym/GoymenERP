import { headers, readFailure, request } from '../sales/api'
import { decodeProblem } from '../sales/contract'
import type { OrderCommandOutcome } from '../sales/orderAttempt'
import type { ViewOutcome } from '../shell/uiState'

export const COST_CLASSES = ['Trade', 'Production', 'SemiFinished', 'FinishedProduced'] as const
export type CostClass = typeof COST_CLASSES[number]
export type CostClassKind = 'PurposeChange' | 'Correction'
export type CostClassCommand = 'Give' | 'GiveOutput' | 'Change'
/** How far the purchase price behind the goods is settled; null when it does not apply or is not known. */
export type CostStatus = 'Final' | 'Provisional' | 'Arriving' | 'Pending' | 'DistributionReview'
const COST_STATUSES: readonly unknown[] = ['Final', 'Provisional', 'Arriving', 'Pending', 'DistributionReview'] satisfies CostStatus[]
export interface CostClassChoice { readonly costClass: CostClass; readonly kinds: readonly CostClassKind[] }
/** The server says which command applies, whether the caller may send it, and what can be chosen. */
export interface LabelCostClass {
  readonly labelId: string
  readonly costClass: CostClass | null
  readonly command: CostClassCommand | null
  readonly allowed: boolean
  readonly choices: readonly CostClassChoice[]
  readonly costStatus: CostStatus | null
  /** Since when an invoice waits for goods on the way or outside; only with Arriving. */
  readonly costWaitingSinceUtc: string | null
}
export type CostClassRequest =
  | { readonly command: 'Give' | 'GiveOutput'; readonly to: CostClass; readonly reason: string }
  | { readonly command: 'Change'; readonly kind: CostClassKind; readonly from: CostClass; readonly to: CostClass; readonly reason: string }

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? value as Record<string, unknown> : null
const exact = (value: Record<string, unknown>, keys: readonly string[]) =>
  Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const costClass = (value: unknown): value is CostClass => COST_CLASSES.includes(value as CostClass)
const same = (value: unknown, id: string) => typeof value === 'string' && value.toLowerCase() === id.toLowerCase()

function choice(value: unknown): CostClassChoice | null {
  const row = record(value)
  return row !== null && exact(row, ['costClass', 'kinds']) && costClass(row.costClass) && Array.isArray(row.kinds)
    && row.kinds.every((kind) => kind === 'PurposeChange' || kind === 'Correction') ? row as unknown as CostClassChoice : null
}

export function decodeLabelCostClass(value: unknown, labelId: string): LabelCostClass | null {
  const row = record(value)
  if (row === null || !exact(row, ['labelId', 'costClass', 'command', 'allowed', 'choices', 'costStatus', 'costWaitingSinceUtc']) || !same(row.labelId, labelId)
    || !(row.costClass === null || costClass(row.costClass)) || typeof row.allowed !== 'boolean'
    || !(row.command === null || row.command === 'Give' || row.command === 'GiveOutput' || row.command === 'Change')
    || !(row.costStatus === null || COST_STATUSES.includes(row.costStatus))
    || (row.costStatus === 'Arriving' ? typeof row.costWaitingSinceUtc !== 'string' || Number.isNaN(Date.parse(row.costWaitingSinceUtc))
      : row.costWaitingSinceUtc !== null)
    || !Array.isArray(row.choices) || row.choices.some((item) => choice(item) === null)) return null
  const view = row as unknown as LabelCostClass
  // Give is for goods without a class, Change for goods with one; a command always comes with something to choose.
  if (view.command === null ? view.choices.length > 0 || view.allowed
    : view.choices.length === 0 || (view.command === 'Change') !== (view.costClass !== null)
      || view.choices.some((item) => (item.kinds.length > 0) !== (view.command === 'Change'))) return null
  return view
}

const labelPath = (labelId: string) => `/inventory/labels/${encodeURIComponent(labelId)}/cost-class`
export const costClassCommandPath = (labelId: string, command: CostClassCommand) => command === 'Give' ? labelPath(labelId)
  : command === 'Change' ? `${labelPath(labelId)}-changes` : `/inventory/output-account-classes/${encodeURIComponent(labelId)}`

export async function fetchLabelCostClass(companyId: string, labelId: string, signal?: AbortSignal): Promise<ViewOutcome<LabelCostClass>> {
  const raw = await request(labelPath(labelId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const data = decodeLabelCostClass(raw.body, labelId)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

function bodyOf(payload: CostClassRequest) {
  if (payload.command === 'Change') return { kind: payload.kind, fromCostClass: payload.from, toCostClass: payload.to, reason: payload.reason }
  return payload.command === 'Give' ? { costClass: payload.to, reason: payload.reason } : { accountClass: payload.to, reason: payload.reason }
}

export async function sendLabelCostClass(labelId: string, payload: CostClassRequest,
  context: { readonly companyId: string; readonly idempotencyKey: string }): Promise<OrderCommandOutcome<{ readonly isReplay: boolean }>> {
  const raw = await request(costClassCommandPath(labelId, payload.command), {
    method: 'POST',
    headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey },
    body: JSON.stringify(bodyOf(payload)),
  }, undefined)
  if ('failure' in raw) return raw.failure === 'aborted' ? { type: 'aborted' } : raw.failure === 'offline' ? { type: 'offline' } : { type: 'network-error' }
  if (raw.status !== 200 && raw.status !== 201) {
    return raw.status >= 200 && raw.status < 300 ? { type: 'malformed' } : { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const answer = record(raw.body)
  const recorded = answer !== null && (payload.command === 'GiveOutput'
    ? same(answer.labelId, labelId) && answer.accountClass === payload.to
    : Array.isArray(answer.labelIds) && answer.labelIds.some((id) => same(id, labelId)) && answer.toCostClass === payload.to)
  if (!recorded || raw.replayed !== (raw.status === 200) || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: { isReplay: raw.replayed } }
}
