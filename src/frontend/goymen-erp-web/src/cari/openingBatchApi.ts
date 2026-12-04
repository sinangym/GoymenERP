import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, contractRequestHeader } from './clientContract'
import {
  decodeCariOpeningBatchDecisionResult,
  decodeCariOpeningBatchLines,
  decodeCariOpeningBatchPendingLines,
  decodeCariOpeningBatchPreview,
  decodeCariOpeningBatchProblemIssues,
  decodeCariOpeningBatchQueue,
  decodeCariOpeningBatchView,
  type CariOpeningBatchDecisionResult,
  type CariOpeningBatchIssue,
  type CariOpeningBatchLines,
  type CariOpeningBatchPendingLines,
  type CariOpeningBatchPreview,
  type CariOpeningBatchQueue,
  type CariOpeningBatchView,
} from './openingBatchContract'

/**
 * W5-MIGRASYON/CUTOVER P2-c (YOL-D51): the Cari opening batch routes. The file travels as base64 bytes in JSON; every
 * exchange carries the Cari client-contract declaration (a command without it is refused with 409).
 */
export const CARI_OPENING_BATCHES_PATH = `${API_BASE}/counterparties/opening-batches`

/** The server's own limits (`CounterpartyOpeningBatchFormatV1`); a larger file is refused before upload. */
export const CARI_OPENING_MAXIMUM_FILE_BYTES = 8 * 1024 * 1024
export const CARI_OPENING_LINES_PER_PAGE = 100

const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const DEV_IDENTITY_ENABLED = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'

export function cariOpeningBatchPath(batchId: string): string {
  return `${CARI_OPENING_BATCHES_PATH}/${encodeURIComponent(batchId)}`
}

function headers(companyId: string, json: boolean, idempotencyKey?: string): Record<string, string> {
  return {
    ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}),
    ...contractRequestHeader(),
    'X-Company-Id': companyId,
    ...(json ? { 'Content-Type': 'application/json' } : {}),
    ...(idempotencyKey === undefined ? {} : { 'Idempotency-Key': idempotencyKey }),
  }
}

export interface CariOpeningBatchFile {
  readonly fileName: string
  /** The file's exact bytes as base64 (the server hashes these bytes; nothing is re-encoded). */
  readonly contentBase64: string
}

type UnknownReason = 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type CariOpeningPreviewOutcome =
  | { readonly type: 'previewed'; readonly preview: CariOpeningBatchPreview }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: UnknownReason }

export type CariOpeningCommandOutcome<T> =
  | { readonly type: 'applied'; readonly response: T; readonly replayed: boolean }
  | {
    readonly type: 'failed'; readonly status: number; readonly code: string | null; readonly replayed: boolean
    readonly issues: readonly CariOpeningBatchIssue[]
  }
  | { readonly type: 'unknown'; readonly reason: UnknownReason }

/** Reads a file's bytes as base64 without any text decoding (the hash must be of the bytes the user chose). */
export async function readCariFileAsBase64(file: Blob): Promise<string> {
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

export async function previewCariOpeningBatch(companyId: string, file: CariOpeningBatchFile): Promise<CariOpeningPreviewOutcome> {
  let response: Response
  try {
    response = await fetch(`${CARI_OPENING_BATCHES_PATH}/preview`, {
      method: 'POST', headers: headers(companyId, true), cache: 'no-store',
      body: JSON.stringify({ fileName: file.fileName, content: file.contentBase64 }),
    })
  } catch {
    return lost()
  }
  const body = await bodyOf(response)
  if (response.status === 200) {
    const preview = decodeCariOpeningBatchPreview(body)
    return preview === null ? { type: 'unknown', reason: 'undecodable' } : { type: 'previewed', preview }
  }
  if ([400, 401, 403, 409, 415].includes(response.status)) return { type: 'refused', status: response.status, code: problemCode(body) }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

/**
 * A command answer: 201 is the first submit (no replay headers), 200 a replay of the same key and payload
 * (`Idempotency-Replayed: true` + the original correlation) — except the decision and the exclusion, whose first apply is 200.
 */
async function command<T>(
  url: string, companyId: string, idempotencyKey: string, payload: unknown, createdStatus: 200 | 201,
  decode: (body: unknown) => T | null,
): Promise<CariOpeningCommandOutcome<T>> {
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
    const issues = response.status === 409 || response.status === 422 ? decodeCariOpeningBatchProblemIssues(body) : []
    if (issues === null) return { type: 'unknown', reason: 'undecodable' }
    return { type: 'failed', status: response.status, code: problemCode(body), replayed, issues }
  }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

export function submitCariOpeningBatch(
  companyId: string, file: CariOpeningBatchFile, expectedContentSha256: string, idempotencyKey: string,
): Promise<CariOpeningCommandOutcome<CariOpeningBatchView>> {
  return command(CARI_OPENING_BATCHES_PATH, companyId, idempotencyKey, {
    fileName: file.fileName, content: file.contentBase64, expectedContentSha256,
  }, 201, (body) => {
    const view = decodeCariOpeningBatchView(body)
    return view !== null && view.status === 'Submitted' && view.contentSha256 === expectedContentSha256 ? view : null
  })
}

export interface CariOpeningBatchDecision {
  readonly approve: boolean
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly reason: string | null
}

export function decideCariOpeningBatch(
  companyId: string, batchId: string, decision: CariOpeningBatchDecision, idempotencyKey: string,
): Promise<CariOpeningCommandOutcome<CariOpeningBatchDecisionResult>> {
  return command(`${cariOpeningBatchPath(batchId)}/decision`, companyId, idempotencyKey, decision, 200, (body) => {
    const result = decodeCariOpeningBatchDecisionResult(body)
    return result !== null && result.batch.batchId.toLowerCase() === batchId.toLowerCase() &&
      result.batch.contentSha256 === decision.contentSha256 &&
      result.batch.status === (decision.approve ? 'Approved' : 'Rejected') ? result : null
  })
}

/** YOL-D55: the approver's exclusion of pending lines, with a reason, at the version and hash shown; the rest is applied. */
export interface CariOpeningBatchExclusion {
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly lineNumbers: readonly number[]
  readonly reason: string
}

export function excludeCariOpeningBatchLines(
  companyId: string, batchId: string, exclusion: CariOpeningBatchExclusion, idempotencyKey: string,
): Promise<CariOpeningCommandOutcome<CariOpeningBatchDecisionResult>> {
  return command(`${cariOpeningBatchPath(batchId)}/exclusions`, companyId, idempotencyKey, exclusion, 200, (body) => {
    const result = decodeCariOpeningBatchDecisionResult(body)
    // The answer is the approved batch after the exclusion: past the shown version and excluding at least these lines.
    return result !== null && result.batch.batchId.toLowerCase() === batchId.toLowerCase() &&
      result.batch.contentSha256 === exclusion.contentSha256 && result.batch.status === 'Approved' &&
      result.batch.version > exclusion.expectedVersion && result.batch.excludedLines >= exclusion.lineNumbers.length
      ? result : null
  })
}

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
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
    const view = decodeCariOpeningBatchView(body)
    return view !== null && view.batchId.toLowerCase() === batchId.toLowerCase() ? view : null
  }
}

/** The preparer's read (`counterparty.parties.create`). */
export function fetchCariOpeningBatch(companyId: string, batchId: string, signal?: AbortSignal): Promise<ViewOutcome<CariOpeningBatchView>> {
  return read(cariOpeningBatchPath(batchId), companyId, sameBatch(batchId), signal)
}

/** The approver's review read (`counterparty.opening-batches.approve`). */
export function fetchCariOpeningBatchForReview(companyId: string, batchId: string, signal?: AbortSignal): Promise<ViewOutcome<CariOpeningBatchView>> {
  return read(`${cariOpeningBatchPath(batchId)}/review`, companyId, sameBatch(batchId), signal)
}

/** A page of the batch's lines; the preparer reads `lines`, the approver `review/lines`. */
export function fetchCariOpeningBatchLines(
  companyId: string, batchId: string, forDecision: boolean, offset: number, signal?: AbortSignal,
): Promise<ViewOutcome<CariOpeningBatchLines>> {
  const route = `${cariOpeningBatchPath(batchId)}/${forDecision ? 'review/lines' : 'lines'}`
  return read(`${route}?offset=${offset}&limit=${CARI_OPENING_LINES_PER_PAGE}`, companyId, (body) => {
    const lines = decodeCariOpeningBatchLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() && lines.offset === offset &&
      lines.items.length <= CARI_OPENING_LINES_PER_PAGE ? lines : null
  }, signal)
}

/** YOL-D55: the pending lines of an approved, incomplete batch and what blocks each now (approve name). */
export function fetchCariOpeningBatchPendingLines(
  companyId: string, batchId: string, signal?: AbortSignal,
): Promise<ViewOutcome<CariOpeningBatchPendingLines>> {
  return read(`${cariOpeningBatchPath(batchId)}/pending-lines`, companyId, (body) => {
    const lines = decodeCariOpeningBatchPendingLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() ? lines : null
  }, signal)
}

/** The approver's queue of batches waiting for a decision or a continuation (approve name). */
export function fetchCariOpeningBatchQueue(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<CariOpeningBatchQueue>> {
  return read(`${CARI_OPENING_BATCHES_PATH}/review-queue`, companyId, decodeCariOpeningBatchQueue, signal)
}
