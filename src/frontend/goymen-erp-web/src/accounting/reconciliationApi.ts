/**
 * İP-08 / M2 — transport of the reconciliation screen.
 *
 * | Function | Endpoint |
 * |---|---|
 * | `fetchReconciliation` | `GET /accounting/reconciliation?asOf=` |
 * | `downloadReconciliation` | `GET /accounting/reconciliation/export?asOf=&format=csv|xlsx` |
 * | `fetchControlAccounts` | `GET /accounting/subledger-control-accounts` |
 * | `sendControlAccountCommand` | `POST /accounting/subledger-control-accounts`, `…/{id}/state`, `…/{id}/approval` |
 *
 * A read success is EXACTLY 200; everything else is the status with its problem body. A command sends its
 * `Idempotency-Key`; an outcome the client cannot know (no answer, 5xx, an unreadable or foreign body, replay headers
 * that disagree) is `unknown`, and the screen re-sends the SAME attempt. The company is only the verified shell company.
 */

import { attachmentFileName, saveOrderPdf } from '../sales/orderPdf'
import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders } from './api'
import {
  decodeControlAccount,
  decodeControlAccountList,
  decodeReconciliationReport,
  isReconciliationGuid,
  type ControlAccount,
  type ReconciliationReport,
  type SubledgerKind,
} from './reconciliationContract'

export const RECONCILIATION_PATH = `${ACCOUNTING_BASE}/reconciliation`
export const CONTROL_ACCOUNTS_PATH = `${ACCOUNTING_BASE}/subledger-control-accounts`
export const RECONCILIATION_MEDIA_TYPE = {
  csv: 'text/csv',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
} as const
export type ReconciliationFileFormat = keyof typeof RECONCILIATION_MEDIA_TYPE

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null,
  signal?: AbortSignal): Promise<ViewOutcome<T>> {
  let response: Response
  try {
    response = await fetch(url, { headers: { ...devHeaders(), 'X-Company-Id': companyId }, cache: 'no-store', signal })
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
  }
  if (response.status !== 200) return { type: 'http', status: response.status, body }
  const data = decode(body)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

export function fetchReconciliation(companyId: string, asOf: string, signal?: AbortSignal): Promise<ViewOutcome<ReconciliationReport>> {
  return read(`${RECONCILIATION_PATH}?${new URLSearchParams({ asOf }).toString()}`, companyId,
    (body) => decodeReconciliationReport(body, asOf, companyId), signal)
}

export function fetchControlAccounts(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<readonly ControlAccount[]>> {
  return read(CONTROL_ACCOUNTS_PATH, companyId, decodeControlAccountList, signal)
}

export type ReconciliationDownloadOutcome =
  | { readonly type: 'saved'; readonly fileName: string }
  | { readonly type: 'failed'; readonly status: number | null }

/** The server writes the file from its own answer; the screen only saves the bytes it was given. */
export async function downloadReconciliation(companyId: string, asOf: string,
  format: ReconciliationFileFormat): Promise<ReconciliationDownloadOutcome> {
  try {
    const response = await fetch(`${RECONCILIATION_PATH}/export?${new URLSearchParams({ asOf, format }).toString()}`, {
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: RECONCILIATION_MEDIA_TYPE[format] },
      cache: 'no-store',
    })
    if (response.status !== 200) return { type: 'failed', status: response.status }
    const mediaType = (response.headers.get('Content-Type') ?? '').split(';')[0].trim().toLowerCase()
    if (mediaType !== RECONCILIATION_MEDIA_TYPE[format]) return { type: 'failed', status: null }
    const blob = await response.blob()
    if (blob.size === 0) return { type: 'failed', status: null }
    const fileName = attachmentFileName(response.headers.get('Content-Disposition')) ?? `mutabakat-${asOf}.${format}`
    saveOrderPdf(blob, fileName)
    return { type: 'saved', fileName }
  } catch {
    return { type: 'failed', status: null }
  }
}

export type ControlAccountCommand =
  | {
    readonly kind: 'create'
    readonly request: {
      readonly accountId: string
      readonly subledgerKind: SubledgerKind
      readonly scopeId: string | null
      readonly currencyId: string | null
    }
  }
  | { readonly kind: 'state'; readonly id: string; readonly request: { readonly expectedVersion: string; readonly isActive: boolean } }
  | { readonly kind: 'approve'; readonly id: string; readonly request: { readonly expectedVersion: string } }

export interface ControlAccountAttempt {
  readonly idempotencyKey: string
  readonly command: ControlAccountCommand
}

export type ControlAccountOutcome =
  | { readonly type: 'applied'; readonly row: ControlAccount; readonly replayed: boolean }
  | { readonly type: 'failed'; readonly status: 400 | 401 | 403 | 404 | 409 | 415 | 422; readonly code: string | null }
  | {
    readonly type: 'unknown'
    readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'
  }

const FAILED_STATUSES = [400, 401, 403, 404, 409, 415, 422] as const
const same = (left: string | null, right: string) => left !== null && left.toLowerCase() === right.toLowerCase()

function commandUrl(command: ControlAccountCommand): string {
  switch (command.kind) {
    case 'create':
      return CONTROL_ACCOUNTS_PATH
    case 'state':
      return `${CONTROL_ACCOUNTS_PATH}/${encodeURIComponent(command.id)}/state`
    case 'approve':
      return `${CONTROL_ACCOUNTS_PATH}/${encodeURIComponent(command.id)}/approval`
  }
}

/** The answer must be the row this command addressed, in the state this command asked for, by this actor. */
function answers(command: ControlAccountCommand, row: ControlAccount, actorId: string): boolean {
  switch (command.kind) {
    case 'create':
      return same(row.accountId, command.request.accountId) && row.subledgerKind === command.request.subledgerKind
        && (row.scopeId === null ? command.request.scopeId === null : same(command.request.scopeId, row.scopeId))
        && (row.currencyId === null ? command.request.currencyId === null : same(command.request.currencyId, row.currencyId))
    case 'state':
      return same(row.id, command.id) && BigInt(row.version) > BigInt(command.request.expectedVersion)
        && (row.pendingIsActive === null ? row.isActive === command.request.isActive
          : row.pendingIsActive === command.request.isActive && same(row.requestedByUserId, actorId))
    case 'approve':
      return same(row.id, command.id) && BigInt(row.version) > BigInt(command.request.expectedVersion)
        && row.pendingIsActive === null && same(row.approvedByUserId, actorId)
  }
}

export async function sendControlAccountCommand(companyId: string, actorId: string,
  attempt: ControlAccountAttempt): Promise<ControlAccountOutcome> {
  if (!navigator.onLine) return { type: 'unknown', reason: 'offline' }
  const { command } = attempt
  let response: Response
  try {
    response = await fetch(commandUrl(command), {
      method: 'POST',
      headers: {
        ...devHeaders(),
        'X-Company-Id': companyId,
        'Content-Type': 'application/json',
        'Idempotency-Key': attempt.idempotencyKey,
      },
      body: JSON.stringify(command.request),
    })
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    body = null
  }
  const expectedStatus = command.kind === 'create' ? 201 : 200
  if (response.status === expectedStatus) {
    const row = decodeControlAccount(body)
    const replayed = response.headers.get('Idempotency-Replayed') === 'true'
    const original = response.headers.get('Idempotency-Original-Correlation-Id')
    if (row === null || !isReconciliationGuid(actorId) || !answers(command, row, actorId)
      || (replayed && (original === null || original.trim() === ''))) return { type: 'unknown', reason: 'undecodable' }
    return { type: 'applied', row, replayed }
  }
  if (response.status >= 500) return { type: 'unknown', reason: 'service-unavailable' }
  if ((FAILED_STATUSES as readonly number[]).includes(response.status)) {
    const code = typeof body === 'object' && body !== null && typeof (body as Record<string, unknown>).code === 'string'
      ? (body as Record<string, string>).code : null
    return { type: 'failed', status: response.status as (typeof FAILED_STATUSES)[number], code }
  }
  return { type: 'unknown', reason: 'unexpected-status' }
}
