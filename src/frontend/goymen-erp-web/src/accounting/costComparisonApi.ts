import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

export const COST_ROLES = ['150', '151', '152', '153', '620', '621'] as const
export type CostRole = (typeof COST_ROLES)[number]
export const REASON_KINDS = ['labour-overhead', 'timing', 'return-cost', 'late-price', 'other'] as const
const STATES = ['source-missing', 'not-entered', 'difference', 'explained', 'incomplete', 'awaiting-control', 'matched'] as const
export interface CostReason { readonly kind: string; readonly amount: string; readonly text: string }
export interface CostNote { readonly code: string; readonly count: number | null; readonly amount: string | null }
export interface CostRow {
  readonly role: CostRole; readonly erp: string | null; readonly mikro: string | null; readonly difference: string | null; readonly explained: string; readonly unexplained: string | null
  readonly state: (typeof STATES)[number]; readonly notes: readonly CostNote[]; readonly reasons: readonly CostReason[]
}
export interface CostAct { readonly actorUserId: string; readonly atUtc: string; readonly note: string | null }
export interface CostComparison {
  readonly companyId: string; readonly fromMonth: string; readonly toMonth: string; readonly sequence: number; readonly erpFingerprint: string
  readonly rows: readonly CostRow[]; readonly entered: CostAct | null; readonly controlled: CostAct | null
}
export type CostAttempt = { readonly key: string; readonly command: 'entry' | 'control'; readonly body: { readonly fromMonth: string; readonly toMonth: string } & Record<string, unknown> }
export type CostOutcome = { readonly type: 'applied'; readonly data: CostComparison } | { readonly type: 'refused'; readonly status: number; readonly code: string } | { readonly type: 'unknown' }

const rec = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const guid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const money = (value: unknown) => typeof value === 'string' && /^-?[0-9]+\.[0-9]{2}$/.test(value)
const orNull = (value: unknown, check: (value: unknown) => boolean) => value === null || check(value)
// OpenAPI: AccountingCostComparisonViewV1 and the records inside it.
const isNote = (value: unknown) => rec(value) && exactKeys(value, ['code', 'count', 'amount']) && text(value.code)
  && orNull(value.count, count => Number.isSafeInteger(count) && (count as number) > 0) && orNull(value.amount, money)
const isReason = (value: unknown) => rec(value) && exactKeys(value, ['kind', 'amount', 'text']) && (REASON_KINDS as readonly unknown[]).includes(value.kind)
  && typeof value.amount === 'string' && /^-?[0-9]+(\.[0-9]{1,2})?$/.test(value.amount) && text(value.text)
const isAct = (value: unknown) => rec(value) && exactKeys(value, ['actorUserId', 'atUtc', 'note']) && guid(value.actorUserId)
  && typeof value.atUtc === 'string' && Number.isFinite(Date.parse(value.atUtc)) && orNull(value.note, text)
const isRow = (value: unknown, index: number) => rec(value) && exactKeys(value, ['role', 'erp', 'mikro', 'difference', 'explained', 'unexplained', 'state', 'notes', 'reasons'])
  && value.role === COST_ROLES[index] && orNull(value.erp, money) && orNull(value.mikro, money) && money(value.explained)
  && (value.erp === null || value.mikro === null ? value.difference === null && value.unexplained === null : money(value.difference) && money(value.unexplained))
  && (STATES as readonly unknown[]).includes(value.state) && Array.isArray(value.notes) && value.notes.every(isNote) && Array.isArray(value.reasons) && value.reasons.every(isReason)

export function decodeCostComparison(body: unknown, company: string, from: string, to: string): CostComparison | null {
  if (!rec(body) || !exactKeys(body, ['companyId', 'fromMonth', 'toMonth', 'sequence', 'erpFingerprint', 'rows', 'entered', 'controlled'])) return null
  if (!guid(body.companyId) || body.companyId.toLowerCase() !== company.toLowerCase() || !isDateOnly(from) || body.fromMonth !== from || body.toMonth !== to) return null
  if (!Number.isSafeInteger(body.sequence) || (body.sequence as number) < 0 || typeof body.erpFingerprint !== 'string' || !/^[0-9a-f]{64}$/i.test(body.erpFingerprint)) return null
  if (!Array.isArray(body.rows) || body.rows.length !== COST_ROLES.length || !body.rows.every(isRow) || !orNull(body.entered, isAct) || !orNull(body.controlled, isAct)) return null
  const view = body as unknown as CostComparison
  // A control has an entry of another person before it, and "matched" is only possible after one.
  if ((view.sequence === 0) !== (view.entered === null) || view.controlled !== null && (view.entered === null || view.controlled.actorUserId.toLowerCase() === view.entered.actorUserId.toLowerCase())) return null
  return view.rows.some(row => row.state === 'matched' && (view.controlled === null || row.difference !== '0.00')) ? null : view
}

export async function fetchCostComparison(company: string, from: string, to: string, signal?: AbortSignal): Promise<ViewOutcome<CostComparison>> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}/cost-comparison?fromMonth=${from}&toMonth=${to}`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeCostComparison(body, company, from, to)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}

/** One recorded command; the same attempt can be sent again, and an answer that cannot be trusted is "unknown", never "done". */
export async function sendCostComparison(company: string, attempt: CostAttempt): Promise<CostOutcome> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}/cost-comparison/${attempt.command}`, { method: 'POST',
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key }, body: JSON.stringify(attempt.body) })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) {
      const data = decodeCostComparison(body, company, attempt.body.fromMonth, attempt.body.toMonth)
      return data === null ? { type: 'unknown' } : { type: 'applied', data }
    }
    const code = rec(body) && typeof body.code === 'string' ? body.code : ''
    return [400, 401, 403, 404, 415].includes(response.status) || response.status === 409 && code.startsWith('accounting_') ? { type: 'refused', status: response.status, code } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
