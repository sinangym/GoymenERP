/**
 * DBS-2 (FNS-D201): reads and commands of the DBS workspace. A command answer is trusted only when its replay headers agree
 * with the body (`Idempotency-Replayed` ⇔ `replayed`, same original correlation) and the returned resource is the one the
 * command named; anything else is `unknown`, and the caller retries with the SAME key.
 */
import type { ViewOutcome } from '../shell/uiState'
import { isBoundUuid } from './contract'
import { decodeDbsCommandResult, decodeDbsLineDetail, decodeDbsWorkspace, type DbsCommandResult, type DbsDirection,
  type DbsLineDetail, type DbsProposalKind, type DbsWorkspace } from './dbsContract'
import { API_BASE, devHeaders } from './http'

const base = `${API_BASE}/finance/dbs`

export interface DbsProposeRequest {
  readonly proposalId: string; readonly kind: DbsProposalKind; readonly lineId: string; readonly lineExpectedVersion: string | null
  readonly direction: DbsDirection | null; readonly bankPartyId: string | null; readonly bankCompanyAccountId: string | null
  readonly counterpartyPartyId: string | null; readonly counterpartyCompanyAccountId: string | null
  readonly currencyId: string | null; readonly limitAmount: string | null; readonly reason: string
}
export type DbsAttempt =
  | { readonly operation: 'propose'; readonly key: string; readonly request: DbsProposeRequest }
  | { readonly operation: 'approve' | 'reject'; readonly key: string; readonly proposalId: string
      readonly request: { readonly expectedVersion: string; readonly reason: string | null } }
  | { readonly operation: 'assign'; readonly key: string; readonly request: {
      readonly assignmentId: string; readonly lineId: string; readonly openItemId: string; readonly openItemExpectedVersion: string
      readonly amount: string; readonly dueDate: string; readonly reference: string | null } }
  | { readonly operation: 'settle'; readonly key: string; readonly assignmentId: string
      readonly request: { readonly expectedVersion: string; readonly allocationId: string } }
  | { readonly operation: 'cancel'; readonly key: string; readonly assignmentId: string
      readonly request: { readonly expectedVersion: string; readonly reason: string } }

export type DbsCommandOutcome =
  | { readonly type: 'applied'; readonly result: DbsCommandResult; readonly replay: boolean }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown' }

async function read<T>(company: string, path: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(base + path, { headers: { ...devHeaders(), 'X-Company-Id': company }, cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decode(body)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}

export const fetchDbsWorkspace = (company: string, signal?: AbortSignal): Promise<ViewOutcome<DbsWorkspace>> =>
  read(company, '', body => decodeDbsWorkspace(body, company), signal)

export const fetchDbsLine = (company: string, lineId: string, signal?: AbortSignal): Promise<ViewOutcome<DbsLineDetail>> =>
  isBoundUuid(lineId) ? read(company, `/lines/${encodeURIComponent(lineId)}`, body => decodeDbsLineDetail(body, company, lineId), signal)
    : Promise.resolve({ type: 'http', status: 404, body: null })

function route(attempt: DbsAttempt): string {
  switch (attempt.operation) {
    case 'propose': return '/proposals'
    case 'approve': return `/proposals/${encodeURIComponent(attempt.proposalId)}/approval`
    case 'reject': return `/proposals/${encodeURIComponent(attempt.proposalId)}/rejection`
    case 'assign': return '/assignments'
    case 'settle': return `/assignments/${encodeURIComponent(attempt.assignmentId)}/settlement`
    case 'cancel': return `/assignments/${encodeURIComponent(attempt.assignmentId)}/cancellation`
  }
}

/** The resource a success must carry, and that it is the one this attempt named. */
function names(attempt: DbsAttempt, result: DbsCommandResult): boolean {
  const same = (left: string | undefined, right: string) => left !== undefined && left.toLowerCase() === right.toLowerCase()
  switch (attempt.operation) {
    case 'propose': return same(result.proposal?.id, attempt.request.proposalId) && result.proposal?.status === 'Proposed'
    case 'approve': return same(result.proposal?.id, attempt.proposalId) && result.proposal?.status === 'Approved'
    case 'reject': return same(result.proposal?.id, attempt.proposalId) && result.proposal?.status === 'Rejected'
    case 'assign': return same(result.assignment?.id, attempt.request.assignmentId) && result.assignment?.status === 'Open'
    case 'settle': return same(result.assignment?.id, attempt.assignmentId) && result.assignment?.status === 'Settled'
      && same(result.assignment?.settlementAllocationId ?? undefined, attempt.request.allocationId)
    case 'cancel': return same(result.assignment?.id, attempt.assignmentId) && result.assignment?.status === 'Cancelled'
  }
}

export async function sendDbs(company: string, attempt: DbsAttempt): Promise<DbsCommandOutcome> {
  let response: Response
  try {
    response = await fetch(base + route(attempt), {
      method: 'POST', cache: 'no-store', body: JSON.stringify(attempt.request),
      headers: { ...devHeaders(), 'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key },
    })
  } catch { return { type: 'unknown' } }
  const body: unknown = await response.json().catch(() => null)
  if ([400, 401, 403, 404, 415].includes(response.status)) return { type: 'refused', status: response.status, code: null }
  if (response.status !== 200 && response.status !== 409 && response.status !== 422) return { type: 'unknown' }
  const result = decodeDbsCommandResult(body, company)
  if (result === null) return { type: 'unknown' }
  const replayed = response.headers.get('Idempotency-Replayed') === 'true'
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (replayed !== result.replayed || replayed && original !== result.originalCorrelationId) return { type: 'unknown' }
  if (response.status === 200)
    return result.outcome === 'Succeeded' && names(attempt, result) ? { type: 'applied', result, replay: replayed } : { type: 'unknown' }
  const expected = response.status === 422 ? ['ValidationFailed'] : ['VersionConflict', 'IdempotencyConflict']
  return expected.includes(result.outcome) && (result.code !== null || result.outcome === 'IdempotencyConflict')
    ? { type: 'refused', status: response.status, code: result.code } : { type: 'unknown' }
}
