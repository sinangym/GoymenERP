import type { ViewOutcome } from '../shell/uiState'
import { API_BASE, inventoryHeaders } from './api'
import {
  decodeOpeningBatchDecisionResult,
  decodeOpeningBatchPendingLines,
  decodeOpeningBatchPreview,
  decodeOpeningBatchProblemIssues,
  decodeOpeningBatchQueue,
  decodeOpeningBatchView,
  type OpeningBatchDecisionResult,
  type OpeningBatchIssue,
  type OpeningBatchPendingLines,
  type OpeningBatchPreview,
  type OpeningBatchQueue,
  type OpeningBatchView,
} from './openingBatchContract'

/** W5-MIGRASYON/CUTOVER P2-b (YOL-D51): the opening batch routes. The file travels as base64 bytes in JSON. */
export const INVENTORY_OPENING_BATCHES_PATH = `${API_BASE}/inventory/opening-batches`

/** The server's own limit (`InventoryOpeningBatchFormatV1.MaximumFileBytes`); a larger file is refused before upload. */
export const OPENING_BATCH_MAXIMUM_FILE_BYTES = 8 * 1024 * 1024

export function openingBatchPath(batchId: string): string {
  return `${INVENTORY_OPENING_BATCHES_PATH}/${encodeURIComponent(batchId)}`
}

export interface OpeningBatchFile {
  readonly fileName: string
  readonly countedOn: string
  /** The file's exact bytes as base64 (the server hashes these bytes; nothing is re-encoded). */
  readonly contentBase64: string
}

export type OpeningBatchPreviewOutcome =
  | { readonly type: 'previewed'; readonly preview: OpeningBatchPreview }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status' }

export type OpeningBatchCommandOutcome<T> =
  | { readonly type: 'applied'; readonly response: T; readonly replayed: boolean }
  | {
    readonly type: 'failed'; readonly status: number; readonly code: string | null; readonly replayed: boolean
    readonly issues: readonly OpeningBatchIssue[]
  }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status' }

/** Reads a file's bytes as base64 without any text decoding (the hash must be of the bytes the user chose). */
export async function readFileAsBase64(file: Blob): Promise<string> {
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

function jsonHeaders(companyId: string, idempotencyKey?: string): Record<string, string> {
  return {
    ...inventoryHeaders(companyId),
    'Content-Type': 'application/json',
    ...(idempotencyKey === undefined ? {} : { 'Idempotency-Key': idempotencyKey }),
  }
}

export async function previewOpeningBatch(companyId: string, file: OpeningBatchFile): Promise<OpeningBatchPreviewOutcome> {
  let response: Response
  try {
    response = await fetch(`${INVENTORY_OPENING_BATCHES_PATH}/preview`, {
      method: 'POST', headers: jsonHeaders(companyId), cache: 'no-store',
      body: JSON.stringify({ fileName: file.fileName, countedOn: file.countedOn, content: file.contentBase64 }),
    })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  const body = await bodyOf(response)
  if (response.status === 200) {
    const preview = decodeOpeningBatchPreview(body)
    return preview === null || preview.countedOn !== file.countedOn
      ? { type: 'unknown', reason: 'undecodable' }
      : { type: 'previewed', preview }
  }
  if ([400, 401, 403, 415].includes(response.status)) return { type: 'refused', status: response.status, code: problemCode(body) }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

/**
 * A command answer: 201 is the first apply (no replay headers), 200 a replay of the same key and payload
 * (`Idempotency-Replayed: true` + the original correlation) — except the decision, whose first apply is already 200.
 */
const OPENING_PERIOD_UNAVAILABLE = 'inventory_opening_period_unavailable'

async function command<T>(
  url: string, companyId: string, idempotencyKey: string, payload: unknown, createdStatus: 200 | 201,
  decode: (body: unknown) => T | null,
): Promise<OpeningBatchCommandOutcome<T>> {
  let response: Response
  try {
    response = await fetch(url, { method: 'POST', headers: jsonHeaders(companyId, idempotencyKey), body: JSON.stringify(payload) })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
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
    const issues = response.status === 409 || response.status === 422 ? decodeOpeningBatchProblemIssues(body) : []
    if (issues === null) return { type: 'unknown', reason: 'undecodable' }
    return { type: 'failed', status: response.status, code: problemCode(body), replayed, issues }
  }
  // The opening period gate refuses before any write ("Dönem kaydı girilmemiş" or unreadable): a known refusal, not an
  // unknown outcome, so the screen names it and the pending key is released.
  if (response.status === 503 && problemCode(body) === OPENING_PERIOD_UNAVAILABLE) {
    return { type: 'failed', status: 503, code: OPENING_PERIOD_UNAVAILABLE, replayed, issues: [] }
  }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

export function submitOpeningBatch(
  companyId: string, file: OpeningBatchFile, expectedContentSha256: string, idempotencyKey: string,
): Promise<OpeningBatchCommandOutcome<OpeningBatchView>> {
  return command(INVENTORY_OPENING_BATCHES_PATH, companyId, idempotencyKey, {
    fileName: file.fileName, countedOn: file.countedOn, content: file.contentBase64, expectedContentSha256,
  }, 201, (body) => {
    const view = decodeOpeningBatchView(body)
    return view !== null && view.status === 'Submitted' && view.contentSha256 === expectedContentSha256 &&
      view.countedOn === file.countedOn ? view : null
  })
}

export interface OpeningBatchDecision {
  readonly approve: boolean
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly reason: string | null
}

export function decideOpeningBatch(
  companyId: string, batchId: string, decision: OpeningBatchDecision, idempotencyKey: string,
): Promise<OpeningBatchCommandOutcome<OpeningBatchDecisionResult>> {
  return command(`${openingBatchPath(batchId)}/decision`, companyId, idempotencyKey, decision, 200, (body) => {
    const result = decodeOpeningBatchDecisionResult(body)
    return result !== null && result.batch.batchId === batchId && result.batch.contentSha256 === decision.contentSha256 &&
      result.batch.status === (decision.approve ? 'Approved' : 'Rejected') ? result : null
  })
}

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(url, { headers: inventoryHeaders(companyId), cache: 'no-store', signal })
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
    const view = decodeOpeningBatchView(body)
    return view !== null && view.batchId.toLowerCase() === batchId.toLowerCase() ? view : null
  }
}

/** The preparer's read (record name). */
export function fetchOpeningBatch(companyId: string, batchId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningBatchView>> {
  return read(openingBatchPath(batchId), companyId, sameBatch(batchId), signal)
}

/** The approver's review read (approve name). */
export function fetchOpeningBatchForReview(companyId: string, batchId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningBatchView>> {
  return read(`${openingBatchPath(batchId)}/review`, companyId, sameBatch(batchId), signal)
}

/** YOL-D55: the approver's exclusion of pending lines, with a reason, at the version and hash shown; the rest is applied. */
export interface OpeningBatchExclusion {
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly lineNumbers: readonly number[]
  readonly reason: string
}

export function excludeOpeningBatchLines(
  companyId: string, batchId: string, exclusion: OpeningBatchExclusion, idempotencyKey: string,
): Promise<OpeningBatchCommandOutcome<OpeningBatchDecisionResult>> {
  return command(`${openingBatchPath(batchId)}/exclusions`, companyId, idempotencyKey, exclusion, 200, (body) => {
    const result = decodeOpeningBatchDecisionResult(body)
    // The answer is the approved batch after the exclusion: it moved past the shown version and excludes at least these lines.
    return result !== null && result.batch.batchId === batchId && result.batch.contentSha256 === exclusion.contentSha256 &&
      result.batch.status === 'Approved' && result.batch.version > exclusion.expectedVersion &&
      result.batch.excludedPieces >= exclusion.lineNumbers.length ? result : null
  })
}

/** YOL-D55: the pending lines of an approved, incomplete batch and what blocks each now (approve name). */
export function fetchOpeningBatchPendingLines(companyId: string, batchId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningBatchPendingLines>> {
  return read(`${openingBatchPath(batchId)}/pending-lines`, companyId, (body) => {
    const lines = decodeOpeningBatchPendingLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() ? lines : null
  }, signal)
}

/** The approver's queue of batches waiting for a decision (approve name). */
export function fetchOpeningBatchQueue(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningBatchQueue>> {
  return read(`${INVENTORY_OPENING_BATCHES_PATH}/review-queue`, companyId, decodeOpeningBatchQueue, signal)
}
