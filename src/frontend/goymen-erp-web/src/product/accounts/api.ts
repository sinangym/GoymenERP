import type { ViewOutcome } from '../../shell/uiState'
import { decodeProductAccounts, decodeRule, type ProductAccountRule, type ProductAccounts } from './contract'
import { decodeMarks, type PostingMark } from './picker'

const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1'
const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const DEV_IDENTITY_ENABLED = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'

/** Accounting's read of the card's four roles for the active company (today, no location/branch narrowing). */
export async function fetchProductAccounts(companyId: string, productId: string, familyId: string | null,
  signal?: AbortSignal): Promise<ViewOutcome<ProductAccounts>> {
  // inceleme: the card's family is sent, so a group template answers (without it the server says group_unknown).
  const query = familyId === null ? '' : `?familyId=${encodeURIComponent(familyId)}`
  let response: Response
  try {
    response = await fetch(`${API_BASE}/accounting/product-accounts/${encodeURIComponent(productId)}${query}`, {
      headers: { ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}), 'X-Company-Id': companyId }, signal, cache: 'no-store' })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return { type: typeof navigator !== 'undefined' && !navigator.onLine ? 'offline' : 'network-error' }
  }
  if (response.status !== 200) {
    let body: unknown = null
    try { body = await response.json() } catch { /* No data envelope is released. */ }
    return { type: 'http', status: response.status, body }
  }
  try {
    const data = decodeProductAccounts(await response.json(), productId)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return { type: 'malformed' } }
}

export interface ProductAccountProposalLine {
  readonly productId: string
  readonly role: '150' | '151' | '152' | '153'
  readonly effect: 'Account' | 'NotApplicable' | 'Ended'
  readonly validFrom: string
  readonly accountId?: string
}
export type ProductAccountProposalOutcome =
  | { readonly type: 'applied'; readonly rules: readonly ProductAccountRule[]; readonly replayed: boolean }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null; readonly field: string | null }
  | { readonly type: 'unknown' }

const writeHeaders = (companyId: string, key: string): Record<string, string> => ({
  ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}), 'X-Company-Id': companyId, 'Content-Type': 'application/json', 'Idempotency-Key': key,
})

/** C's proposal (201, all or nothing). The key is never minted here: an unknown outcome is re-sent with the same key and body. */
export async function proposeProductAccounts(companyId: string, productId: string, reason: string, lines: readonly ProductAccountProposalLine[],
  key: string): Promise<ProductAccountProposalOutcome> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}/accounting/product-accounts`, { method: 'POST', headers: writeHeaders(companyId, key),
      body: JSON.stringify({ reason, lines }), cache: 'no-store' })
  } catch { return { type: 'unknown' } }
  let body: unknown = null
  try { body = await response.json() } catch { /* undecodable */ }
  if (response.status === 201 || response.status === 200) {
    const raw = typeof body === 'object' && body !== null && Array.isArray((body as { rules?: unknown }).rules) ? (body as { rules: unknown[] }).rules : null
    const rules = raw?.map((rule) => decodeRule(rule, productId))
    return rules === undefined || rules.some((rule) => rule === null) || rules.length !== lines.length ? { type: 'unknown' }
      : { type: 'applied', rules: rules as ProductAccountRule[], replayed: response.headers.get('Idempotency-Replayed') === 'true' }
  }
  if (response.status >= 500) return { type: 'unknown' }
  const problem = typeof body === 'object' && body !== null ? body as Record<string, unknown> : {}
  return { type: 'refused', status: response.status, code: typeof problem.code === 'string' ? problem.code : null,
    field: typeof problem.field === 'string' ? problem.field : null }
}

export async function fetchPostingMarks(companyId: string, signal?: AbortSignal): Promise<PostingMark[] | null> {
  try {
    const response = await fetch(`${API_BASE}/accounting/account-posting-marks`, {
      headers: { ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}), 'X-Company-Id': companyId }, signal, cache: 'no-store' })
    return response.status === 200 ? decodeMarks(await response.json()) : null
  } catch { return null }
}
