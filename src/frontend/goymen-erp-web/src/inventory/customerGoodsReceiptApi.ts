import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, inventoryHeaders } from './api'
import {
  decodeOrganizationLocationCandidates,
  decodeProductStockCandidates,
  type OrganizationLocationCandidates,
  type ProductStockCandidates,
} from './contract'
import {
  decodeCustomerReceipt,
  decodeCustomerReceiptList,
  type CustomerReceipt,
  type CustomerReceiptList,
  type CustomerReceiptRequest,
} from './customerGoodsReceiptContract'

export const CUSTOMER_RECEIPTS_PATH = `${API_BASE}/inventory/customer-goods-receipts`
const CANDIDATE_LIMIT = '25'

async function read<T>(path: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(path, { headers: inventoryHeaders(companyId), cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const decoded = decode(body)
    return decoded === null ? { type: 'malformed' } : { type: 'ok-single', data: decoded }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

export function fetchCustomerReceipts(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<CustomerReceiptList>> {
  return read(CUSTOMER_RECEIPTS_PATH, companyId, (body) => {
    const list = decodeCustomerReceiptList(body)
    return list?.companyId === companyId ? list : null
  }, signal)
}

export function fetchCustomerReceipt(companyId: string, receiptId: string, signal?: AbortSignal): Promise<ViewOutcome<CustomerReceipt>> {
  return read(`${CUSTOMER_RECEIPTS_PATH}/${encodeURIComponent(receiptId)}`, companyId, (body) => {
    const receipt = decodeCustomerReceipt(body)
    return receipt?.companyId === companyId && receipt.receiptId === receiptId ? receipt : null
  }, signal)
}

export function fetchReceiptProducts(companyId: string, effectiveOn: string, q: string, signal?: AbortSignal): Promise<ViewOutcome<ProductStockCandidates>> {
  const query = new URLSearchParams({ effectiveOn, limit: CANDIDATE_LIMIT, ...(q.trim() === '' ? {} : { q: q.trim() }) })
  return read(`${CUSTOMER_RECEIPTS_PATH}/references/products?${query}`, companyId, decodeProductStockCandidates, signal)
}

export function fetchReceiptLocations(companyId: string, q: string, signal?: AbortSignal): Promise<ViewOutcome<OrganizationLocationCandidates>> {
  const query = new URLSearchParams({ limit: CANDIDATE_LIMIT, ...(q.trim() === '' ? {} : { q: q.trim() }) })
  return read(`${CUSTOMER_RECEIPTS_PATH}/references/locations?${query}`, companyId, decodeOrganizationLocationCandidates, signal)
}

export type CustomerReceiptOutcome =
  | { readonly type: 'applied'; readonly receipt: CustomerReceipt; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly status: number; readonly code: string | null; readonly lines: readonly number[] }
  | { readonly type: 'unknown' }

/** The form lines the server's refusal names (`lines[2].quantityKg` → 2), for a message next to what must be corrected. */
function refusedLines(body: unknown): readonly number[] {
  const issues: unknown = (body as { issues?: unknown } | null)?.issues
  if (!Array.isArray(issues)) return []
  const indexes = issues.flatMap((issue: unknown) => {
    const field: unknown = (issue as { field?: unknown } | null)?.field
    const match = typeof field === 'string' ? /^lines\[(\d+)\]/.exec(field) : null
    return match === null ? [] : [Number(match[1])]
  })
  return [...new Set(indexes)]
}

async function command(path: string, companyId: string, key: string, payload: unknown,
  describes: (receipt: CustomerReceipt) => boolean): Promise<CustomerReceiptOutcome> {
  let response: Response
  try {
    response = await fetch(path, {
      method: 'POST',
      headers: { ...inventoryHeaders(companyId), 'Content-Type': 'application/json', 'Idempotency-Key': key },
      body: JSON.stringify(payload),
    })
  } catch {
    return { type: 'unknown' }
  }
  const body: unknown = await response.json().catch(() => null)
  if (response.status === 200 || response.status === 201) {
    const receipt = decodeCustomerReceipt(body)
    const replayed = response.status === 200
    const header = response.headers.get('Idempotency-Replayed')?.trim().toLowerCase() ?? null
    const original = response.headers.get('Idempotency-Original-Correlation-Id')
    const headersMatch = replayed ? header === 'true' && original !== null && original.length > 0 : header === null && original === null
    return receipt !== null && receipt.companyId === companyId && headersMatch && describes(receipt)
      ? { type: 'applied', receipt, replayed } : { type: 'unknown' }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status)) {
    const code: unknown = (body as { code?: unknown } | null)?.code
    return { type: 'failed', status: response.status, code: typeof code === 'string' ? code : null, lines: refusedLines(body) }
  }
  return { type: 'unknown' }
}

export function recordCustomerReceipt(request: CustomerReceiptRequest, companyId: string, key: string): Promise<CustomerReceiptOutcome> {
  return command(CUSTOMER_RECEIPTS_PATH, companyId, key, request, (receipt) => receipt.receiptId === request.receiptId
    && receipt.ownerPartyId === request.ownerPartyId && receipt.lines.length === request.lines.length)
}

export interface ReverseReceiptLineRequest {
  readonly expectedLabelVersion: string
  readonly reason: string
}

export function reverseCustomerReceiptLine(receiptId: string, lineId: string, request: ReverseReceiptLineRequest,
  companyId: string, key: string): Promise<CustomerReceiptOutcome> {
  return command(`${CUSTOMER_RECEIPTS_PATH}/${encodeURIComponent(receiptId)}/lines/${encodeURIComponent(lineId)}/reversal`,
    companyId, key, request, (receipt) => receipt.receiptId === receiptId
      && receipt.lines.some((line) => line.lineId === lineId && line.reversal !== null))
}
