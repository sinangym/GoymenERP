import { API_BASE, logisticsHeaders } from './api'
import { isReferenceId } from './contract'

export interface SendBackDocument {
  readonly sendBackId: string
  readonly customerReturnId: string
  readonly quantity: string
  readonly unit: 'Kilogram' | 'Piece'
  readonly pieceCount: number | null
  readonly measuredKg: string | null
  readonly reason: string
  readonly recordedBy: string
  readonly occurredAtUtc: string
  readonly status: 'Recorded' | 'Cancelled'
  readonly version: string
  readonly cancelledBy: string | null
  readonly cancelledAtUtc: string | null
  readonly cancellationReason: string | null
}

export interface SendBackList {
  readonly customerReturnId: string
  readonly returnStatus: 'Pending' | 'Approved' | 'Rejected'
  readonly returnQuantity: string
  readonly unit: 'Kilogram' | 'Piece'
  readonly sentBackQuantity: string
  readonly returnPieceCount: number | null
  readonly documents: readonly SendBackDocument[]
}

const DOCUMENT_KEYS = ['sendBackId', 'customerReturnId', 'quantity', 'unit', 'pieceCount', 'measuredKg', 'reason', 'recordedBy',
  'occurredAtUtc', 'status', 'version', 'cancelledBy', 'cancelledAtUtc', 'cancellationReason']
const LIST_KEYS = ['customerReturnId', 'returnStatus', 'returnQuantity', 'unit', 'sentBackQuantity', 'returnPieceCount', 'documents']
const AMOUNT = /^\d+(\.\d+)?$/

function exact(value: unknown, keys: readonly string[]): Record<string, unknown> | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const found = Object.keys(value)
  return found.length === keys.length && keys.every((key) => found.includes(key)) ? (value as Record<string, unknown>) : null
}

const amount = (value: unknown) => typeof value === 'string' && AMOUNT.test(value)
const unit = (value: unknown) => value === 'Kilogram' || value === 'Piece'
const count = (value: unknown) => value === null || (Number.isInteger(value) && (value as number) > 0)
const optional = (value: unknown) => value === null || typeof value === 'string'

function decodeDocument(value: unknown): SendBackDocument | null {
  const o = exact(value, DOCUMENT_KEYS)
  if (o === null || !isReferenceId(o.sendBackId) || !isReferenceId(o.customerReturnId) || !amount(o.quantity) || !unit(o.unit)
    || !count(o.pieceCount) || !(o.measuredKg === null || amount(o.measuredKg)) || typeof o.reason !== 'string'
    || typeof o.recordedBy !== 'string' || typeof o.occurredAtUtc !== 'string' || Number.isNaN(Date.parse(o.occurredAtUtc))
    || (o.status !== 'Recorded' && o.status !== 'Cancelled') || typeof o.version !== 'string'
    || !optional(o.cancelledBy) || !optional(o.cancelledAtUtc) || !optional(o.cancellationReason)) return null
  return o as unknown as SendBackDocument
}

export function decodeSendBackList(value: unknown): SendBackList | null {
  const o = exact(value, LIST_KEYS)
  if (o === null || !isReferenceId(o.customerReturnId)
    || (o.returnStatus !== 'Pending' && o.returnStatus !== 'Approved' && o.returnStatus !== 'Rejected')
    || !amount(o.returnQuantity) || !unit(o.unit) || !amount(o.sentBackQuantity) || !count(o.returnPieceCount)
    || !Array.isArray(o.documents) || o.documents.length > 200) return null
  const documents = o.documents.map(decodeDocument)
  return documents.includes(null) ? null : { ...(o as unknown as SendBackList), documents: documents as SendBackDocument[] }
}

export async function fetchSendBacks(companyId: string, customerReturnId: string):
  Promise<{ type: 'ok'; data: SendBackList } | { type: 'failed' | 'forbidden' }> {
  try {
    const response = await fetch(`${API_BASE}/logistics/customer-returns/${encodeURIComponent(customerReturnId)}/send-backs`,
      { credentials: 'include', headers: { Accept: 'application/json', ...logisticsHeaders(companyId) } })
    if (response.status === 403) return { type: 'forbidden' }
    if (response.status !== 200) return { type: 'failed' }
    const data = decodeSendBackList(await response.json())
    return data === null ? { type: 'failed' } : { type: 'ok', data }
  } catch {
    return { type: 'failed' }
  }
}

export interface SendBackAttempt {
  readonly path: string
  readonly key: string
  readonly body: string
}

/** 'unknown' keeps the attempt: the same key and body are sent again, never a second departure. */
export type SendBackOutcome = { type: 'ok' } | { type: 'unknown' } | { type: 'refused'; code: string | null; status: number }

/**
 * These answers are given before the key is looked up (sign-in, permission, a stopped flow, too many requests): they say
 * nothing about an earlier send of the same key.
 */
const BEFORE_THE_KEY: readonly number[] = [401, 403, 408, 423, 429]

/** @param again The attempt was sent before and its result is not known: an answer given before the key keeps it unknown. */
export async function sendBackCommand(companyId: string, attempt: SendBackAttempt, again = false): Promise<SendBackOutcome> {
  try {
    const response = await fetch(`${API_BASE}${attempt.path}`, {
      method: 'POST', credentials: 'include', body: attempt.body,
      headers: { Accept: 'application/json', 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key, ...logisticsHeaders(companyId) },
    })
    if (response.status === 200 || response.status === 201) return { type: 'ok' }
    if (response.status >= 500 || response.status < 400) return { type: 'unknown' }
    if (again && BEFORE_THE_KEY.includes(response.status)) return { type: 'unknown' }
    let code: string | null = null
    try {
      const problem = (await response.json()) as { code?: unknown }
      code = typeof problem.code === 'string' ? problem.code : null
    } catch { code = null }
    return { type: 'refused', code, status: response.status }
  } catch {
    return { type: 'unknown' }
  }
}
