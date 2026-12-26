/**
 * Peşin müşteri kuralı, Adım 1 — the working terms transport (`/api/v1/finance/working-terms`).
 *
 * | Function | Route |
 * |---|---|
 * | `fetchWorkingTerms` | `GET /finance/working-terms/parties/{partyId}/accounts/{companyAccountId}` |
 * | `set` | `POST /finance/working-terms` with `Idempotency-Key` (approver, one step) |
 * | `propose` | `POST /finance/working-terms/proposals` with `Idempotency-Key` |
 * | `approve` | `POST …/proposals/{proposalId}/approval` with `Idempotency-Key` |
 * | `reject` | `POST …/proposals/{proposalId}/rejection` with `Idempotency-Key` |
 *
 * The same reply rules as ./CreditLimitHttp.ts: a decoded result on 200 / 409 / 422 whose replay headers agree with it; a
 * status-only refusal on 400 / 401 / 403 / 404 / 415; anything else is UNKNOWN and is resent with the SAME key.
 */

import type { ViewOutcome } from '../shell/uiState'
import { isBoundUuid } from './contract'
import { API_BASE, devHeaders } from './http'
import {
  decodeWorkingTermsAccount,
  decodeWorkingTermsCommandResult,
  type WorkingTermsAccount,
  type WorkingTermsApprovalBody,
  type WorkingTermsChangeBody,
  type WorkingTermsCommandResult,
  type WorkingTermsRejectionBody,
} from './WorkingTermsContract'

export const WORKING_TERMS_PATH = '/finance/working-terms'

export const workingTermsUrl = (partyId: string, companyAccountId: string) =>
  `${API_BASE}${WORKING_TERMS_PATH}/parties/${encodeURIComponent(partyId)}/accounts/${encodeURIComponent(companyAccountId)}`

export async function fetchWorkingTerms(companyId: string, partyId: string, companyAccountId: string,
  signal?: AbortSignal): Promise<ViewOutcome<WorkingTermsAccount>> {
  if (!isBoundUuid(companyId) || !isBoundUuid(partyId) || !isBoundUuid(companyAccountId)) return { type: 'malformed' }
  try {
    const response = await fetch(workingTermsUrl(partyId, companyAccountId), {
      method: 'GET',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' },
      cache: 'no-store',
      signal,
    })
    if (response.status !== 200) return { type: 'http', status: response.status }
    let body: unknown
    try {
      body = await response.json()
    } catch {
      return signal?.aborted ? { type: 'fence-stale' } : { type: 'malformed' }
    }
    const decoded = decodeWorkingTermsAccount(body, companyId, partyId, companyAccountId)
    return decoded.ok ? { type: 'ok-single', data: decoded.value } : { type: 'malformed' }
  } catch {
    return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

export type WorkingTermsCommand =
  | { readonly operation: 'set'; readonly body: WorkingTermsChangeBody }
  | { readonly operation: 'propose'; readonly body: WorkingTermsChangeBody }
  | { readonly operation: 'approve'; readonly proposalId: string; readonly body: WorkingTermsApprovalBody }
  | { readonly operation: 'reject'; readonly proposalId: string; readonly body: WorkingTermsRejectionBody }

export type WorkingTermsUnknownReason = 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type WorkingTermsCommandReply =
  | { readonly kind: 'answered'; readonly result: WorkingTermsCommandResult }
  | { readonly kind: 'refused'; readonly status: number }
  | { readonly kind: 'unknown'; readonly reason: WorkingTermsUnknownReason }

export function workingTermsCommandUrl(command: WorkingTermsCommand): string {
  const base = `${API_BASE}${WORKING_TERMS_PATH}`
  switch (command.operation) {
    case 'set':
      return base
    case 'propose':
      return `${base}/proposals`
    case 'approve':
      return `${base}/proposals/${encodeURIComponent(command.proposalId)}/approval`
    case 'reject':
      return `${base}/proposals/${encodeURIComponent(command.proposalId)}/rejection`
  }
}

const RESULT_STATUSES: ReadonlySet<number> = new Set([200, 409, 422])
const DEFINITE_STATUSES: ReadonlySet<number> = new Set([400, 401, 403, 404, 415])

function replayHeadersAgree(response: Response, result: WorkingTermsCommandResult): boolean {
  const replayed = response.headers.get('Idempotency-Replayed')
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (result.isReplay) return replayed === 'true' && original === result.originalCorrelationId
  return replayed === null && original === null
}

export async function sendWorkingTermsCommand(companyId: string, command: WorkingTermsCommand, idempotencyKey: string,
  signal?: AbortSignal): Promise<WorkingTermsCommandReply> {
  if (!isBoundUuid(companyId)) return { kind: 'unknown', reason: 'undecodable' }
  let response: Response
  try {
    response = await fetch(workingTermsCommandUrl(command), {
      method: 'POST',
      headers: {
        ...devHeaders(),
        'X-Company-Id': companyId,
        'Idempotency-Key': idempotencyKey,
        'Content-Type': 'application/json',
        Accept: 'application/json',
      },
      body: JSON.stringify(command.body),
      cache: 'no-store',
      signal,
    })
  } catch {
    return { kind: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }

  if (RESULT_STATUSES.has(response.status)) {
    let body: unknown
    try {
      body = await response.json()
    } catch {
      return { kind: 'unknown', reason: 'undecodable' }
    }
    const decoded = decodeWorkingTermsCommandResult(body, companyId)
    if (!decoded.ok || !replayHeadersAgree(response, decoded.value)) return { kind: 'unknown', reason: 'undecodable' }
    const expected = response.status === 200 ? 'Succeeded' : response.status === 422 ? 'ValidationFailed' : null
    const outcome = decoded.value.outcome
    if (expected !== null ? outcome !== expected : outcome !== 'VersionConflict' && outcome !== 'IdempotencyConflict') {
      return { kind: 'unknown', reason: 'undecodable' }
    }
    return { kind: 'answered', result: decoded.value }
  }
  if (response.status >= 500) return { kind: 'unknown', reason: 'service-unavailable' }
  if (DEFINITE_STATUSES.has(response.status)) return { kind: 'refused', status: response.status }
  return { kind: 'unknown', reason: 'unexpected-status' }
}
