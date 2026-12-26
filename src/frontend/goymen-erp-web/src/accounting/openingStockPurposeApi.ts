import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { decodeOpeningStockPurposeList, decodeOpeningStockPurposeSetResult, type OpeningStockPurposeList,
  type OpeningStockPurposeView } from './openingStockPurposeContract'

/** YOL-D151: the Mikro codes with their opening value, chosen purpose and the account the active mapping names. */
export async function fetchOpeningStockPurposes(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningStockPurposeList>> {
  let response: Response
  try {
    response = await fetch(`${ACCOUNTING_BASE}/opening-stock-purposes`,
      { headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' }, signal })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
  let body: unknown = null
  try { body = await response.json() } catch { if (signal?.aborted) return { type: 'fence-stale' } }
  if (response.status !== 200) return { type: 'http', status: response.status, body }
  const data = decodeOpeningStockPurposeList(body)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

export interface OpeningStockPurposeChoice { readonly mikroCode: string; readonly purpose: string; readonly expectedVersion: string }

export type OpeningStockPurposeCommandOutcome =
  | { readonly type: 'saved'; readonly items: readonly OpeningStockPurposeView[]; readonly replayed: boolean }
  | { readonly type: 'conflict'; readonly code: string | null }
  | { readonly type: 'http'; readonly status: number }
  | { readonly type: 'unknown'; readonly reason: 'network' | 'offline' | 'aborted' | 'malformed' }

/** One bulk command: every changed code with the version the person saw ("0" new); the key replays the first answer. */
export async function sendOpeningStockPurposes(companyId: string, idempotencyKey: string,
  items: readonly OpeningStockPurposeChoice[], signal?: AbortSignal): Promise<OpeningStockPurposeCommandOutcome> {
  let response: Response
  try {
    response = await fetch(`${ACCOUNTING_BASE}/opening-stock-purposes`, {
      method: 'POST',
      headers: { ...devHeaders(), 'Content-Type': 'application/json', 'X-Company-Id': companyId, 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify({ items }),
      signal,
    })
  } catch {
    if (signal?.aborted) return { type: 'unknown', reason: 'aborted' }
    return { type: 'unknown', reason: navigator.onLine ? 'network' : 'offline' }
  }
  let body: unknown = null
  try { body = await response.json() } catch { body = null }
  if (response.status === 200) {
    const saved = decodeOpeningStockPurposeSetResult(body)
    return saved === null ? { type: 'unknown', reason: 'malformed' }
      : { type: 'saved', items: saved, replayed: response.headers.get('Idempotency-Replayed') === 'true' }
  }
  if (response.status === 409) {
    const code = typeof body === 'object' && body !== null && typeof (body as Record<string, unknown>).code === 'string'
      ? (body as Record<string, string>).code : null
    return { type: 'conflict', code }
  }
  return { type: 'http', status: response.status }
}
