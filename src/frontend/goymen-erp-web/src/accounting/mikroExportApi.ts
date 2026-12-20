/**
 * İP-17 K1c — Mikro aktarım transport.
 *
 * Reads: `GET /accounting/mikro-export/row-details?status=&offset=` (one tab), `GET …/rows/{journalId}` (one row, any
 * position), `GET …/batches/{batchId}`. Commands (K3 skeleton on the server): `POST …/rows/preparation?afterJournalId=`,
 * `POST …/rows/{journalId}/reevaluation {expectedVersion}`, `POST …/batches {batchId, rows[{journalId, expectedVersion}]}`.
 *
 * Commands carry one `Idempotency-Key` the CALLER owns; an unknown outcome is re-sent with the same key (ADR-011). A
 * replay must agree with its headers; a refusal is branched on its stable `code` (and `field`), never on a title.
 */

import { ACCOUNTING_BASE, devHeaders } from './api'
import type { ViewOutcome } from '../shell/uiState'
import {
  decodeMikroBatch,
  decodeMikroPrepareResult,
  decodeMikroRowDetailFor,
  decodeMikroRowDetailPage,
  decodeReevaluatedRow,
  type MikroBatch,
  type MikroPrepareResult,
  type MikroRow,
  type MikroRowDetail,
  type MikroRowDetailPage,
  type MikroRowStatus,
} from './mikroExportContract'

export const MIKRO_EXPORT_BASE = `${ACCOUNTING_BASE}/mikro-export`

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  // A closed screen or a switched company never sends its request (#K1c review A P3-3).
  if (signal?.aborted) return { type: 'fence-stale' }
  let response: Response
  try {
    response = await fetch(url, { headers: { ...devHeaders(), 'X-Company-Id': companyId }, signal })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    body = null
  }
  if (response.status !== 200) return { type: 'http', status: response.status, body }
  const data = decode(body)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

export function fetchMikroRows(companyId: string, status: MikroRowStatus, offset: number, signal?: AbortSignal):
  Promise<ViewOutcome<MikroRowDetailPage>> {
  const query = new URLSearchParams({ status })
  if (offset > 0) query.set('offset', String(offset))
  return read(`${MIKRO_EXPORT_BASE}/row-details?${query.toString()}`, companyId, (body) => decodeMikroRowDetailPage(body, status), signal)
}

export function fetchMikroRow(companyId: string, journalId: string, signal?: AbortSignal): Promise<ViewOutcome<MikroRowDetail>> {
  return read(`${MIKRO_EXPORT_BASE}/rows/${encodeURIComponent(journalId)}`, companyId, (body) => decodeMikroRowDetailFor(body, journalId),
    signal)
}

export function fetchMikroBatch(companyId: string, batchId: string, signal?: AbortSignal): Promise<ViewOutcome<MikroBatch>> {
  return read(`${MIKRO_EXPORT_BASE}/batches/${encodeURIComponent(batchId)}`, companyId,
    (body) => decodeMikroBatch(body, companyId, batchId), signal)
}

// ---- commands ----------------------------------------------------------------------------------------------------------

export type MikroCommandFailure =
  | { readonly kind: 'validation'; readonly field: string | null }
  | { readonly kind: 'unauthenticated' }
  | { readonly kind: 'forbidden' }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'conflict'; readonly code: string; readonly field: string | null }
  | { readonly kind: 'unsupported-media' }

export type MikroCommandUnknown =
  | { readonly kind: 'offline' }
  | { readonly kind: 'network-error' }
  | { readonly kind: 'service-unavailable'; readonly status: number }
  | { readonly kind: 'undecodable'; readonly status: number }
  | { readonly kind: 'aborted' }

export type MikroCommandOutcome<T> =
  | { readonly type: 'applied'; readonly value: T; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly failure: MikroCommandFailure; readonly replayed: boolean }
  | { readonly type: 'unknown'; readonly unknown: MikroCommandUnknown }

export const MIKRO_CONFLICT_CODES: ReadonlySet<string> = new Set([
  'accounting_version_conflict',
  'accounting_concurrent_change',
  'idempotency_conflict',
  'mikro_export_state_conflict',
  'mikro_export_row_not_ready',
  'mikro_export_batch_exists',
])

function stringField(body: unknown, name: string): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const value = (body as Record<string, unknown>)[name]
  return typeof value === 'string' && value.length > 0 ? value : null
}

async function send<T>(companyId: string, url: string, idempotencyKey: string, body: unknown, success: number,
  decode: (value: unknown) => T | null, signal?: AbortSignal): Promise<MikroCommandOutcome<T>> {
  if (signal?.aborted) return { type: 'unknown', unknown: { kind: 'aborted' } }
  let response: Response
  try {
    response = await fetch(url, {
      method: 'POST',
      headers: {
        ...devHeaders(), 'X-Company-Id': companyId, 'Idempotency-Key': idempotencyKey,
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal,
    })
  } catch {
    if (signal?.aborted) return { type: 'unknown', unknown: { kind: 'aborted' } }
    return { type: 'unknown', unknown: navigator.onLine ? { kind: 'network-error' } : { kind: 'offline' } }
  }
  const replayed = (response.headers.get('Idempotency-Replayed') ?? '').trim().toLowerCase() === 'true'
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (response.status >= 500) return { type: 'unknown', unknown: { kind: 'service-unavailable', status: response.status } }
  let parsed: unknown = null
  try {
    parsed = await response.json()
  } catch {
    parsed = null
  }
  if (response.status === success) {
    // A replay names its first correlation; the two headers agree or the answer is not this command's.
    if (replayed !== (original !== null && original.trim().length > 0)) {
      return { type: 'unknown', unknown: { kind: 'undecodable', status: response.status } }
    }
    const value = decode(parsed)
    return value === null
      ? { type: 'unknown', unknown: { kind: 'undecodable', status: response.status } }
      : { type: 'applied', value, replayed }
  }
  if (response.status === 400) return { type: 'failed', failure: { kind: 'validation', field: stringField(parsed, 'field') }, replayed }
  if (response.status === 401) return { type: 'failed', failure: { kind: 'unauthenticated' }, replayed }
  if (response.status === 403) return { type: 'failed', failure: { kind: 'forbidden' }, replayed }
  if (response.status === 404) return { type: 'failed', failure: { kind: 'not-found' }, replayed }
  if (response.status === 415) return { type: 'failed', failure: { kind: 'unsupported-media' }, replayed }
  const code = stringField(parsed, 'code')
  if (response.status === 409 && code !== null && MIKRO_CONFLICT_CODES.has(code)) {
    return { type: 'failed', failure: { kind: 'conflict', code, field: stringField(parsed, 'field') }, replayed }
  }
  return { type: 'unknown', unknown: { kind: 'undecodable', status: response.status } }
}

export function prepareMikroRows(companyId: string, afterJournalId: string | null, idempotencyKey: string, signal?: AbortSignal):
  Promise<MikroCommandOutcome<MikroPrepareResult>> {
  const query = afterJournalId === null ? '' : `?afterJournalId=${encodeURIComponent(afterJournalId)}`
  return send(companyId, `${MIKRO_EXPORT_BASE}/rows/preparation${query}`, idempotencyKey, undefined, 200, decodeMikroPrepareResult, signal)
}

export function reevaluateMikroRow(companyId: string, journalId: string, expectedVersion: string, idempotencyKey: string,
  signal?: AbortSignal): Promise<MikroCommandOutcome<MikroRow>> {
  return send(companyId, `${MIKRO_EXPORT_BASE}/rows/${encodeURIComponent(journalId)}/reevaluation`, idempotencyKey,
    { expectedVersion }, 200, (body) => decodeReevaluatedRow(body, journalId), signal)
}

export interface MikroBatchSelection {
  readonly batchId: string
  readonly rows: readonly { readonly journalId: string; readonly expectedVersion: string }[]
}

export function createMikroBatch(companyId: string, selection: MikroBatchSelection, idempotencyKey: string, signal?: AbortSignal):
  Promise<MikroCommandOutcome<MikroBatch>> {
  return send(companyId, `${MIKRO_EXPORT_BASE}/batches`, idempotencyKey, selection, 201,
    (body) => decodeMikroBatch(body, companyId, selection.batchId), signal)
}
