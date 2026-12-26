/**
 * YOL-D259 transport — the company's opening cut-off day (`/api/v1/accounting/opening-cutoff`).
 *
 * | Call | Route | Permission |
 * |---|---|---|
 * | `fetchOpeningCutoff` | `GET …` | either of the two below |
 * | `proposeOpeningCutoff` | `POST …/proposals` with `Idempotency-Key` | `accounting.normal-journal.draft.create` |
 * | `approveOpeningCutoff` | `POST …/approval` with `Idempotency-Key` | `accounting.normal-journal.draft.approve` |
 *
 * There is no rejection: a waiting proposal is replaced by proposing another day. The first day and a later change use the
 * same two calls. Every answer is decoded strictly; what cannot be read is never shown as "not set".
 */

import { isDateOnly } from '../finance/dateOnly'
import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

export const OPENING_CUTOFF_PATH = `${ACCOUNTING_BASE}/opening-cutoff`

export interface OpeningCutoff {
  readonly configured: boolean
  /** The approved day in force; while a change waits it is still the old one. */
  readonly cutoffDate: string | null
  readonly status: 'Proposed' | 'Approved' | null
  readonly pendingCutoffDate: string | null
  readonly proposedByUserId: string | null
  readonly proposedAtUtc: string | null
  readonly approvedByUserId: string | null
  readonly approvedAtUtc: string | null
  readonly approvedProposedByUserId: string | null
  readonly version: number
}

/** How many records stand in the way of a change, with their first and last document day (both or neither). */
export interface OpeningCutoffDependence {
  readonly count: number
  readonly earliestDocumentDate: string | null
  readonly latestDocumentDate: string | null
}

export type OpeningCutoffCommand =
  | { readonly kind: 'propose'; readonly cutoffDate: string; readonly expectedVersion: number }
  | { readonly kind: 'approve'; readonly cutoffDate: string; readonly expectedVersion: number }

export type OpeningCutoffUnknownReason = 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type OpeningCutoffOutcome =
  | { readonly type: 'applied'; readonly value: OpeningCutoff; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly status: number; readonly code: string | null; readonly dependence: OpeningCutoffDependence | null }
  | { readonly type: 'unknown'; readonly reason: OpeningCutoffUnknownReason }

const FIELDS = [
  'configured', 'cutoffDate', 'status', 'pendingCutoffDate', 'proposedByUserId', 'proposedAtUtc', 'approvedByUserId',
  'approvedAtUtc', 'approvedProposedByUserId', 'version',
] as const
const GUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const NIL_GUID = '00000000-0000-0000-0000-000000000000'
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const VERSION = /^(0|[1-9]\d*)$/

const record = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const nullOr = (check: (value: string) => boolean) => (value: unknown): value is string | null =>
  value === null || (typeof value === 'string' && check(value))
const day = nullOr(isDateOnly)
const person = nullOr((value) => GUID.test(value) && value.toLowerCase() !== NIL_GUID)
const instant = nullOr((value) => value.length <= 64 && INSTANT.test(value) && !Number.isNaN(Date.parse(value)))

export function decodeOpeningCutoff(value: unknown): OpeningCutoff | null {
  if (!record(value) || !exactKeys(value, FIELDS)) return null
  const { configured, cutoffDate, status, pendingCutoffDate, proposedByUserId, proposedAtUtc, approvedByUserId, approvedAtUtc,
    approvedProposedByUserId, version } = value
  if (typeof configured !== 'boolean' || !day(cutoffDate) || !(status === null || status === 'Proposed' || status === 'Approved') ||
    !day(pendingCutoffDate) || !person(proposedByUserId) || !instant(proposedAtUtc) || !person(approvedByUserId) ||
    !instant(approvedAtUtc) || !person(approvedProposedByUserId) || typeof version !== 'string' || !VERSION.test(version) ||
    !Number.isSafeInteger(Number(version))) return null
  // Nothing recorded, a waiting proposal and an approved day each carry what the screen shows of them, and nothing else.
  if ((status === null) !== (version === '0') || (status === 'Proposed') !== (pendingCutoffDate !== null)) return null
  if (status === null && (configured || cutoffDate !== null)) return null
  if (status === 'Proposed' && (proposedByUserId === null || proposedAtUtc === null)) return null
  if ((cutoffDate !== null) !== (approvedByUserId !== null) || (cutoffDate !== null) !== (approvedAtUtc !== null)) return null
  if (status === 'Approved' && (cutoffDate === null || !configured)) return null
  return { configured, cutoffDate, status, pendingCutoffDate, proposedByUserId, proposedAtUtc, approvedByUserId, approvedAtUtc,
    approvedProposedByUserId, version: Number(version) }
}

export function decodeOpeningCutoffDependence(value: unknown): OpeningCutoffDependence | null {
  if (!record(value) || !exactKeys(value, ['count', 'earliestDocumentDate', 'latestDocumentDate'])) return null
  const { count, earliestDocumentDate, latestDocumentDate } = value
  return !Number.isSafeInteger(count) || (count as number) < 1 || !day(earliestDocumentDate) || !day(latestDocumentDate) ||
    (earliestDocumentDate === null) !== (latestDocumentDate === null) ? null
    : { count: count as number, earliestDocumentDate, latestDocumentDate }
}

export const openingCutoffProblemCode = (body: unknown): string | null =>
  record(body) && typeof body.code === 'string' && body.code.length > 0 ? body.code : null

async function bodyOf(response: Response): Promise<unknown> {
  try { return await response.json() } catch { return null }
}

export async function fetchOpeningCutoff(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningCutoff>> {
  if (!navigator.onLine) return { type: 'offline' }
  try {
    const response = await fetch(OPENING_CUTOFF_PATH, {
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' }, cache: 'no-store', signal })
    const body = await bodyOf(response)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const value = decodeOpeningCutoff(body)
    return value === null ? { type: 'malformed' } : { type: 'ok-single', data: value }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

/** The answer to a fresh command states that command's own result; a replay may state a later one. */
function answers(command: OpeningCutoffCommand, value: OpeningCutoff): boolean {
  return value.version > command.expectedVersion && (command.kind === 'propose'
    ? value.status === 'Proposed' && value.pendingCutoffDate === command.cutoffDate
    : value.status === 'Approved' && value.cutoffDate === command.cutoffDate)
}

export async function sendOpeningCutoff(companyId: string, command: OpeningCutoffCommand, key: string): Promise<OpeningCutoffOutcome> {
  if (!navigator.onLine) return { type: 'unknown', reason: 'offline' }
  let response: Response
  try {
    response = await fetch(`${OPENING_CUTOFF_PATH}/${command.kind === 'propose' ? 'proposals' : 'approval'}`, {
      method: 'POST', cache: 'no-store',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json', 'Content-Type': 'application/json',
        'Idempotency-Key': key },
      body: JSON.stringify(command.kind === 'propose' ? { cutoffDate: command.cutoffDate, expectedVersion: command.expectedVersion }
        : { expectedVersion: command.expectedVersion }),
    })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  const body = await bodyOf(response)
  if (response.status === 200) {
    const value = decodeOpeningCutoff(body)
    const replay = response.headers.get('Idempotency-Replayed')
    const original = response.headers.get('Idempotency-Original-Correlation-Id')
    const replayed = replay?.trim().toLowerCase() === 'true'
    // Both replay headers, or neither.
    const headersMatch = replayed ? original !== null && original.trim().length > 0 : replay === null && original === null
    return value === null || !headersMatch || (!replayed && !answers(command, value))
      ? { type: 'unknown', reason: 'undecodable' } : { type: 'applied', value, replayed }
  }
  if ([400, 401, 403, 404, 409, 415, 422].includes(response.status))
    return { type: 'failed', status: response.status, code: openingCutoffProblemCode(body),
      dependence: decodeOpeningCutoffDependence(record(body) ? body.openingCutoffDependence : null) }
  return { type: 'unknown', reason: response.status >= 500 ? 'service-unavailable' : 'unexpected-status' }
}
