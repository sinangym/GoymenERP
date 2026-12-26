/**
 * Q-04 B transport — the cash / bank opening batch (`/api/v1/finance/treasury-opening-batches`, `cash-bank-opening`).
 *
 * | Call | Route | Permission |
 * |---|---|---|
 * | `previewTreasuryOpeningBatch` | `POST …/preview` | `finance.opening-balances.propose` |
 * | `submitTreasuryOpeningBatch` | `POST …` with `Idempotency-Key` (201 first, 200 replay) | propose |
 * | `fetchTreasuryOpeningBatch` / `…Lines` | `GET …/{id}`, `GET …/{id}/lines` | propose |
 * | `fetchTreasuryOpeningQueue` | `GET …/review-queue` | `finance.opening-balances.approve` |
 * | `fetchTreasuryOpeningBatch(…, true)` / `…Lines(…, true)` | `GET …/{id}/review`, `GET …/{id}/review/lines` | approve |
 * | `decideTreasuryOpeningBatch` | `POST …/{id}/decision` with `Idempotency-Key` (200) | approve |
 * | `fetchTreasuryOpeningPendingLines` | `GET …/{id}/pending-lines` | approve |
 * | `excludeTreasuryOpeningLines` | `POST …/{id}/exclusions` with `Idempotency-Key` (200) | approve |
 *
 * There is no batch reversal: a recorded opening is reversed on the single-amount reversal route (FNS-D85).
 * The file travels as base64 bytes in JSON. 401/403 are code-less;
 * 400/404/409/422/503 carry a stable code and, for refused lines, the issues. An unknown command outcome keeps the same key
 * for the retry: the key is reserved in `sessionStorage` before the request leaves (see `claimTreasuryOpeningKey`).
 */

import type { ViewOutcome } from '../shell/uiState'
import {
  decodeTreasuryOpeningBatchView,
  decodeTreasuryOpeningDecisionResult,
  decodeTreasuryOpeningLines,
  decodeTreasuryOpeningPendingLines,
  decodeTreasuryOpeningPreview,
  decodeTreasuryOpeningProblemIssues,
  decodeTreasuryOpeningQueue,
  type TreasuryOpeningBatchView,
  type TreasuryOpeningDecisionResult,
  type TreasuryOpeningIssue,
  type TreasuryOpeningLines,
  type TreasuryOpeningPendingLines,
  type TreasuryOpeningPreview,
  type TreasuryOpeningQueue,
} from './TreasuryOpeningBatchContract'
import { API_BASE, devHeaders } from './http'

export const TREASURY_OPENING_PATH = `${API_BASE}/finance/treasury-opening-batches`

/** The server's own limit (`FinanceTreasuryOpeningBatchFormatV1.MaximumFileBytes`); a larger file is refused before upload. */
export const TREASURY_OPENING_MAXIMUM_FILE_BYTES = 1024 * 1024
export const TREASURY_OPENING_LINES_PER_PAGE = 100

export function treasuryOpeningBatchPath(batchId: string): string {
  return `${TREASURY_OPENING_PATH}/${encodeURIComponent(batchId)}`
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

export interface TreasuryOpeningFile {
  readonly fileName: string
  /** The file's exact bytes as base64 (the server hashes these bytes; nothing is re-encoded). */
  readonly contentBase64: string
}

export type TreasuryOpeningUnknownReason = 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type TreasuryOpeningPreviewOutcome =
  | { readonly type: 'previewed'; readonly preview: TreasuryOpeningPreview }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: TreasuryOpeningUnknownReason }

export type TreasuryOpeningCommandOutcome<T> =
  | { readonly type: 'applied'; readonly response: T; readonly replayed: boolean }
  | {
    readonly type: 'failed'; readonly status: number; readonly code: string | null
    readonly issues: readonly TreasuryOpeningIssue[]
  }
  | { readonly type: 'unknown'; readonly reason: TreasuryOpeningUnknownReason }

/** Reads a file's bytes as base64 without any text decoding (the hash must be of the bytes the user chose). */
export async function readTreasuryFileAsBase64(file: Blob): Promise<string> {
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

// ---- Pending key store (an unknown outcome keeps its key across a reload of the same session) ----

export type TreasuryOpeningAction = 'submit' | 'decide' | 'exclude'

export interface TreasuryOpeningKeyBinding {
  readonly sessionBinding: string | null
  readonly actorId: string
  readonly companyId: string
}

const KEY_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/**
 * `goymen.finance.treasury-opening.<action>.v1:<sessionBinding>:<actorId>:<companyId>[:<batchId>]`; `null` while the
 * server gave no session binding (nothing is persisted then; the key lives in the component's state only).
 */
export function treasuryOpeningKeyStoreKey(binding: TreasuryOpeningKeyBinding, action: TreasuryOpeningAction,
  batchId?: string): string | null {
  if (binding.sessionBinding === null || binding.sessionBinding.length === 0) return null
  return `goymen.finance.treasury-opening.${action}.v1:${binding.sessionBinding}:${binding.actorId}:${binding.companyId}` +
    (batchId === undefined ? '' : `:${batchId.toLowerCase()}`)
}

interface PendingKey { readonly key: string; readonly fingerprint: string }

function recall(storeKey: string | null): PendingKey | null {
  if (storeKey === null) return null
  try {
    const raw = sessionStorage.getItem(storeKey)
    if (raw === null) return null
    const value = JSON.parse(raw) as unknown
    if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
    const candidate = value as Record<string, unknown>
    return typeof candidate.key === 'string' && KEY_RE.test(candidate.key) && typeof candidate.fingerprint === 'string'
      ? { key: candidate.key, fingerprint: candidate.fingerprint } : null
  } catch {
    return null
  }
}

/**
 * The key of a command: the reserved key when the SAME command (by fingerprint) is still pending, else a new key reserved
 * before the request leaves. Never a new key for the retry of an unknown outcome.
 */
export function claimTreasuryOpeningKey(storeKey: string | null, fingerprint: string): string {
  const pending = recall(storeKey)
  if (pending !== null && pending.fingerprint === fingerprint) return pending.key
  const key = globalThis.crypto.randomUUID()
  if (storeKey !== null) {
    try { sessionStorage.setItem(storeKey, JSON.stringify({ key, fingerprint })) } catch { /* component state keeps the key */ }
  }
  return key
}

/** A definite answer (applied or failed) releases the key it was sent with. */
export function releaseTreasuryOpeningKey(storeKey: string | null, key: string): void {
  if (storeKey === null) return
  try {
    const pending = recall(storeKey)
    if (pending === null || pending.key === key) sessionStorage.removeItem(storeKey)
  } catch { /* nothing to release */ }
}

// ---- Calls ----

async function bodyOf(response: Response): Promise<unknown> {
  try { return await response.json() } catch { return null }
}

function problemCode(body: unknown): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const code = (body as Record<string, unknown>).code
  return typeof code === 'string' && code.length > 0 ? code : null
}

function lost(): { readonly type: 'unknown'; readonly reason: TreasuryOpeningUnknownReason } {
  return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
}

export async function previewTreasuryOpeningBatch(companyId: string, file: TreasuryOpeningFile):
  Promise<TreasuryOpeningPreviewOutcome> {
  if (!navigator.onLine) return { type: 'unknown', reason: 'offline' }
  let response: Response
  try {
    response = await fetch(`${TREASURY_OPENING_PATH}/preview`, {
      method: 'POST', headers: headers(companyId, true), cache: 'no-store',
      body: JSON.stringify({ fileName: file.fileName, content: file.contentBase64 }),
    })
  } catch {
    return lost()
  }
  const body = await bodyOf(response)
  if (response.status === 200) {
    const preview = decodeTreasuryOpeningPreview(body)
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
  decode: (body: unknown) => T | null): Promise<TreasuryOpeningCommandOutcome<T>> {
  if (!navigator.onLine) return { type: 'unknown', reason: 'offline' }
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
      ? replayed && typeof originalHeader === 'string' && originalHeader.trim().length > 0
      : replayHeader === null && originalHeader === null && response.status === createdStatus
    return decoded === null || !headersMatch
      ? { type: 'unknown', reason: 'undecodable' }
      : { type: 'applied', response: decoded, replayed: isReplay }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status)) {
    const issues = response.status === 409 || response.status === 422 ? decodeTreasuryOpeningProblemIssues(body) : []
    if (issues === null) return { type: 'unknown', reason: 'undecodable' }
    return { type: 'failed', status: response.status, code: problemCode(body), issues }
  }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}

/** The fingerprint a submit's key is reserved under: the file name and the hash previewed. */
export function treasuryOpeningSubmitFingerprint(file: TreasuryOpeningFile, expectedContentSha256: string): string {
  return JSON.stringify([file.fileName, expectedContentSha256])
}

export function submitTreasuryOpeningBatch(companyId: string, file: TreasuryOpeningFile, expectedContentSha256: string,
  idempotencyKey: string): Promise<TreasuryOpeningCommandOutcome<TreasuryOpeningBatchView>> {
  return command(TREASURY_OPENING_PATH, companyId, idempotencyKey, {
    fileName: file.fileName, content: file.contentBase64, expectedContentSha256,
  }, 201, (body) => {
    const view = decodeTreasuryOpeningBatchView(body)
    return view !== null && view.status === 'Submitted' && view.contentSha256 === expectedContentSha256 ? view : null
  })
}

export interface TreasuryOpeningDecision {
  readonly approve: boolean
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly reason: string | null
}

export function decideTreasuryOpeningBatch(companyId: string, batchId: string, decision: TreasuryOpeningDecision,
  idempotencyKey: string): Promise<TreasuryOpeningCommandOutcome<TreasuryOpeningDecisionResult>> {
  return command(`${treasuryOpeningBatchPath(batchId)}/decision`, companyId, idempotencyKey, decision, 200, (body) => {
    const result = decodeTreasuryOpeningDecisionResult(body)
    return result !== null && result.batch.batchId.toLowerCase() === batchId.toLowerCase() &&
      result.batch.contentSha256 === decision.contentSha256 &&
      result.batch.status === (decision.approve ? 'Approved' : 'Rejected') ? result : null
  })
}

/** YOL-D55: the approver's exclusion of blocked pending lines, with a reason, at the version and hash shown. */
export interface TreasuryOpeningExclusion {
  readonly expectedVersion: number
  readonly contentSha256: string
  readonly lineNumbers: readonly number[]
  readonly reason: string
}

export function excludeTreasuryOpeningLines(companyId: string, batchId: string, exclusion: TreasuryOpeningExclusion,
  idempotencyKey: string): Promise<TreasuryOpeningCommandOutcome<TreasuryOpeningDecisionResult>> {
  return command(`${treasuryOpeningBatchPath(batchId)}/exclusions`, companyId, idempotencyKey, exclusion, 200, (body) => {
    const result = decodeTreasuryOpeningDecisionResult(body)
    return result !== null && result.batch.batchId.toLowerCase() === batchId.toLowerCase() &&
      result.batch.contentSha256 === exclusion.contentSha256 && result.batch.status === 'Approved' &&
      result.batch.version > exclusion.expectedVersion && result.batch.excludedLines >= exclusion.lineNumbers.length
      ? result : null
  })
}

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal):
  Promise<ViewOutcome<T>> {
  if (!navigator.onLine) return { type: 'offline' }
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
    const view = decodeTreasuryOpeningBatchView(body)
    return view !== null && view.batchId.toLowerCase() === batchId.toLowerCase() ? view : null
  }
}

/** The stored batch: the preparer's route, or the approver's review route. A body for another batch is malformed. */
export function fetchTreasuryOpeningBatch(companyId: string, batchId: string, forDecision: boolean, signal?: AbortSignal):
  Promise<ViewOutcome<TreasuryOpeningBatchView>> {
  return read(`${treasuryOpeningBatchPath(batchId)}${forDecision ? '/review' : ''}`, companyId, sameBatch(batchId), signal)
}

/** A page of the batch's lines; the preparer reads `lines`, the approver `review/lines`. */
export function fetchTreasuryOpeningLines(companyId: string, batchId: string, forDecision: boolean, offset: number,
  signal?: AbortSignal): Promise<ViewOutcome<TreasuryOpeningLines>> {
  const route = `${treasuryOpeningBatchPath(batchId)}/${forDecision ? 'review/lines' : 'lines'}`
  return read(`${route}?offset=${offset}&limit=${TREASURY_OPENING_LINES_PER_PAGE}`, companyId, (body) => {
    const lines = decodeTreasuryOpeningLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() && lines.offset === offset &&
      lines.items.length <= TREASURY_OPENING_LINES_PER_PAGE ? lines : null
  }, signal)
}

export function fetchTreasuryOpeningPendingLines(companyId: string, batchId: string, signal?: AbortSignal):
  Promise<ViewOutcome<TreasuryOpeningPendingLines>> {
  return read(`${treasuryOpeningBatchPath(batchId)}/pending-lines`, companyId, (body) => {
    const lines = decodeTreasuryOpeningPendingLines(body)
    return lines !== null && lines.batchId.toLowerCase() === batchId.toLowerCase() ? lines : null
  }, signal)
}

export function fetchTreasuryOpeningQueue(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<TreasuryOpeningQueue>> {
  return read(`${TREASURY_OPENING_PATH}/review-queue`, companyId, decodeTreasuryOpeningQueue, signal)
}
