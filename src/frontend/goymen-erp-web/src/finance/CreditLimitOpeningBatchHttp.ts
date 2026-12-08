/**
 * YOL-D76 transport — the customer credit limit opening batch (`/api/v1/finance/credit-limit-opening-batches`).
 *
 * | Call | Route | Permission |
 * |---|---|---|
 * | `previewCreditLimitOpeningBatch` | `POST …/preview` | `finance.credit-limits.propose` |
 * | `submitCreditLimitOpeningBatch` | `POST …` with `Idempotency-Key` (201 first, 200 replay) | propose |
 * | `fetchCreditLimitOpeningBatch` / `…Lines` | `GET …/{id}`, `GET …/{id}/lines` | propose |
 * | `fetchCreditLimitOpeningQueue` | `GET …/review-queue` | `finance.credit-limits.approve` |
 * | `fetchCreditLimitOpeningBatchForReview` / `…Lines` | `GET …/{id}/review`, `GET …/{id}/review/lines` | approve |
 * | `decideCreditLimitOpeningBatch` | `POST …/{id}/decision` with `Idempotency-Key` (200) | approve |
 * | `fetchCreditLimitOpeningPendingLines` | `GET …/{id}/pending-lines` | approve |
 * | `excludeCreditLimitOpeningLines` | `POST …/{id}/exclusions` with `Idempotency-Key` (200) | approve |
 *
 * The file travels as base64 bytes in JSON. 401/403 and every 503 are code-less; 400/404/409/422 carry a stable code and,
 * for refused lines, the issues. An unknown command outcome keeps the same key for the retry.
 */

import type { ViewOutcome } from '../shell/uiState'
import {
  decodeCreditLimitOpeningBatchView,
  decodeCreditLimitOpeningDecisionResult,
  decodeCreditLimitOpeningLines,
  decodeCreditLimitOpeningPendingLines,
  decodeCreditLimitOpeningPreview,
  decodeCreditLimitOpeningProblemIssues,
  decodeCreditLimitOpeningQueue,
  type CreditLimitOpeningBatchView,
  type CreditLimitOpeningDecisionResult,
  type CreditLimitOpeningIssue,
  type CreditLimitOpeningLines,
  type CreditLimitOpeningPendingLines,
  type CreditLimitOpeningPreview,
  type CreditLimitOpeningQueue,
} from './CreditLimitOpeningBatchContract'
import { API_BASE, devHeaders } from './http'

export const CREDIT_LIMIT_OPENING_PATH = `${API_BASE}/finance/credit-limit-opening-batches`

/** The server's own limit (`FinanceCreditLimitOpeningBatchFormatV1.MaximumFileBytes`); a larger file is refused before upload. */
export const CREDIT_LIMIT_OPENING_MAXIMUM_FILE_BYTES = 4 * 1024 * 1024
export const CREDIT_LIMIT_OPENING_LINES_PER_PAGE = 100

export function creditLimitOpeningBatchPath(batchId: string): string {
  return `${CREDIT_LIMIT_OPENING_PATH}/${encodeURIComponent(batchId)}`
}

function headers(companyId: string, json: boolean, idempotencyKey?: string): Record<string, string> {
  return {
    ...devHeaders(),
    'X-Company-Id': companyId,
    Accept: 'application/json',
    ...(json ? { 'Content-Type': 'application/json' } : {}),
    ...(idempotencyKey === undefined ? {} : { 'Idempotency-Key': idempotencyKey }),
  }
}

export interface CreditLimitOpeningFile {
  readonly fileName: string
  /** The file's exact bytes as base64 (the server hashes these bytes; nothing is re-encoded). */
  readonly contentBase64: string
}

type UnknownReason = 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type CreditLimitOpeningPreviewOutcome =
  | { readonly type: 'previewed'; readonly preview: CreditLimitOpeningPreview }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: UnknownReason }

export type CreditLimitOpeningCommandOutcome<T> =
  | { readonly type: 'applied'; readonly response: T; readonly replayed: boolean }
  | {
    readonly type: 'failed'; readonly status: number; readonly code: string | null
    readonly issues: readonly CreditLimitOpeningIssue[]
  }
  | { readonly type: 'unknown'; readonly reason: UnknownReason }

/** Reads a file's bytes as base64 without any text decoding (the hash must be of the bytes the user chose). */
export async function readCreditLimitFileAsBase64(file: Blob): Promise<string> {
  const buffer = await new Promise<ArrayBuffer>((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => reader.result instanceof ArrayBuffer ? resolve(reader.result) : reject(new Error('unreadable file'))
    reader.onerror = () => reject(reader.error ?? new Error('unreadable file'))
    reader.readAsArrayBuffer(file)
  })
  const bytes = new Uint8Array(buffer)
  let binary = ''
  const chunk = 0x8000
  for (let index = 0; index < bytes.length; index += chunk) {
    binary += String.fromCharCode(...bytes.subarray(index, index + chunk))
  }
  return btoa(binary)
}

async function bodyOf(response: Response): Promise<unknown> {
  try { return await response.json() } catch { return null }
}

function problemCode(body: unknown): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const code = (body as Record<string, unknown>).code
  return typeof code === 'string' && code.length > 0 ? code : null
}

function lost(): { readonly type: 'unknown'; readonly reason: UnknownReason } {
  return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
}

export async function previewCreditLimitOpeningBatch(companyId: string, file: CreditLimitOpeningFile):
  Promise<CreditLimitOpeningPreviewOutcome> {
  let response: Response
  try {
    response = await fetch(`${CREDIT_LIMIT_OPENING_PATH}/preview`, {
      method: 'POST', headers: headers(companyId, true), cache: 'no-store',
      body: JSON.stringify({ fileName: file.fileName, content: file.contentBase64 }),
    })
  } catch {
    return lost()
  }
  const body = await bodyOf(response)
  if (response.status === 200) {
    const preview = decodeCreditLimitOpeningPreview(body)
    return preview === null ? { type: 'unknown', reason: 'undecodable' } : { type: 'previewed', preview }
  }
  if ([400, 401, 403, 409, 415].includes(response.status)) return { type: 'refused', status: response.status, code: problemCode(body) }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

/**
 * A command answer: the submit's first apply is 201 (no replay headers) and its replay 200 with
 * `Idempotency-Replayed: true` and the original correlation; the decision and the exclusion answer 200 either way, and only
 * their replay carries the headers.
 */
async function command<T>(url: string, companyId: string, idempotencyKey: string, payload: unknown, createdStatus: 200 | 201,
  decode: (body: unknown) => T | null): Promise<CreditLimitOpeningCommandOutcome<T>> {
  let response: Response
  try {
    response = await fetch(url, { method: 'POST', cache: 'no-store', headers: headers(companyId, true, idempotencyKey),
      body: JSON.stringify(payload) })
  } catch {
    return lost()
  }
  const body = await bodyOf(response)
  const replayHeader = response.headers.get('Idempotency-Replayed')
  const originalHeader = response.headers.get('Idempotency-Original-Correlation-Id')
  const replayed = replayHeader?.trim().toLowerCase() === 'true'
  if (response.status === 200 || response.status === 201) {
    const decoded = decode(body)
    const isReplay = createdStatus === 201 ? response.status === 200 : replayed
    const headersMatch = isReplay
      ? replayed && typeof originalHeader === 'string' && originalHeader.length > 0
      : replayHeader === null && originalHeader === null && response.status === createdStatus
    return decoded === null || !headersMatch
      ? { type: 'unknown', reason: 'undecodable' }
      : { type: 'applied', response: decoded, replayed: isReplay }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status)) {
    const issues = response.status === 409 || response.status === 422 ? decodeCreditLimitOpeningProblemIssues(body) : []
    if (issues === null) return { type: 'unknown', reason: 'undecodable' }
    return { type: 'failed', status: response.status, code: problemCode(body), issues }
  }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

export function submitCreditLimitOpeningBatch(companyId: string, file: CreditLimitOpeningFile, expectedContentSha256: string,
  idempotencyKey: string): Promise<CreditLimitOpeningCommandOutcome<CreditLimitOpeningBatchView>> {
  return command(CREDIT_LIMIT_OPENING_PATH, companyId, idempotencyKey, {
    fileName: file.fileName, content: file.contentBase64, expectedContentSha256,
  }, 201, (body) => {
    const view = decodeCreditLimitOpeningBatchView(body)
    return view !== null && view.status === 'Submitted' && view.contentSha256 === expectedContentSha256 ? view : null
  })
}

export interface CreditLimitOpeningDecision {
  readonly approve: boolean
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly reason: string | null
}

export function decideCreditLimitOpeningBatch(companyId: string, batchId: string, decision: CreditLimitOpeningDecision,
  idempotencyKey: string): Promise<CreditLimitOpeningCommandOutcome<CreditLimitOpeningDecisionResult>> {
  return command(`${creditLimitOpeningBatchPath(batchId)}/decision`, companyId, idempotencyKey, decision, 200, (body) => {
    const result = decodeCreditLimitOpeningDecisionResult(body)
    return result !== null && result.batch.batchId.toLowerCase() === batchId.toLowerCase() &&
      result.batch.contentSha256 === decision.contentSha256 &&
      result.batch.status === (decision.approve ? 'Approved' : 'Rejected') ? result : null
  })
}

/** YOL-D55: the approver's exclusion of blocked pending lines, with a reason, at the version and hash shown. */
export interface CreditLimitOpeningExclusion {
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly lineNumbers: readonly number[]
  readonly reason: string
}

export function excludeCreditLimitOpeningLines(companyId: string, batchId: string, exclusion: CreditLimitOpeningExclusion,
  idempotencyKey: string): Promise<CreditLimitOpeningCommandOutcome<CreditLimitOpeningDecisionResult>> {
  return command(`${creditLimitOpeningBatchPath(batchId)}/exclusions`, companyId, idempotencyKey, exclusion, 200, (body) => {
    const result = decodeCreditLimitOpeningDecisionResult(body)
    return result !== null && result.batch.batchId.toLowerCase() === batchId.toLowerCase() &&
      result.batch.contentSha256 === exclusion.contentSha256 && result.batch.status === 'Approved' &&
      result.batch.version > exclusion.expectedVersion && result.batch.excludedLines >= exclusion.lineNumbers.length
      ? result : null
  })
}

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal):
  Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(url, { headers: headers(companyId, false), cache: 'no-store', signal })
    const body = await bodyOf(response)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const decoded = decode(body)
    return decoded === null ? { type: 'malformed' } : { type: 'ok-single', data: decoded }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

function sameBatch(batchId: string) {
  return (body: unknown) => {
    const view = decodeCreditLimitOpeningBatchView(body)
    return view !== null && view.batchId.toLowerCase() === batchId.toLowerCase() ? view : null
  }
}

/** The stored batch: the preparer's route, or the approver's review route. */
export function fetchCreditLimitOpeningBatch(companyId: string, batchId: string, forDecision: boolean, signal?: AbortSignal):
  Promise<ViewOutcome<CreditLimitOpeningBatchView>> {
  return read(`${creditLimitOpeningBatchPath(batchId)}${forDecision ? '/review' : ''}`, companyId, sameBatch(batchId), signal)
}

/** A page of the batch's lines; the preparer reads `lines`, the approver `review/lines`. */
export function fetchCreditLimitOpeningLines(companyId: string, batchId: string, forDecision: boolean, offset: number,
  signal?: AbortSignal): Promise<ViewOutcome<CreditLimitOpeningLines>> {
  const route = `${creditLimitOpeningBatchPath(batchId)}/${forDecision ? 'review/lines' : 'lines'}`
  return read(`${route}?offset=${offset}&limit=${CREDIT_LIMIT_OPENING_LINES_PER_PAGE}`, companyId, (body) => {
    const lines = decodeCreditLimitOpeningLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() && lines.offset === offset &&
      lines.items.length <= CREDIT_LIMIT_OPENING_LINES_PER_PAGE ? lines : null
  }, signal)
}

export function fetchCreditLimitOpeningPendingLines(companyId: string, batchId: string, signal?: AbortSignal):
  Promise<ViewOutcome<CreditLimitOpeningPendingLines>> {
  return read(`${creditLimitOpeningBatchPath(batchId)}/pending-lines`, companyId, (body) => {
    const lines = decodeCreditLimitOpeningPendingLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() ? lines : null
  }, signal)
}

export function fetchCreditLimitOpeningQueue(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<CreditLimitOpeningQueue>> {
  return read(`${CREDIT_LIMIT_OPENING_PATH}/review-queue`, companyId, decodeCreditLimitOpeningQueue, signal)
}
