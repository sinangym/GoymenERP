/**
 * KK-2 (FNS-D201): reads and commands of the company card workspace. A command answer is trusted only when its replay
 * headers agree with the body and the returned resource is the one the command named; anything else is `unknown`, and the
 * caller retries with the SAME key.
 */
import type { ViewOutcome } from '../shell/uiState'
import { isBoundUuid } from './contract'
import { decodeCardCommandResult, decodeCardDetail, decodeCardWorkspace, type CardCommandResult, type CardDetail,
  type CardProposalKind, type CardWorkspace } from './companyCardContract'
import { API_BASE, devHeaders } from './http'

const base = `${API_BASE}/finance/company-cards`

export interface CardProposeRequest {
  readonly proposalId: string; readonly kind: CardProposalKind; readonly cardId: string; readonly cardExpectedVersion: string | null
  readonly bankPartyId: string | null; readonly bankCompanyAccountId: string | null; readonly paymentBankAccountId: string | null
  readonly label: string | null; readonly lastFour: string | null; readonly currencyId: string | null
  readonly limitAmount: string | null; readonly reason: string
}
interface SpendBase {
  readonly spendId: string; readonly cardId: string; readonly spentOn: string; readonly amount: string
  readonly documentReference: string; readonly spenderUserId: string; readonly description: string | null
}
export type CardAttempt =
  | { readonly operation: 'propose'; readonly key: string; readonly request: CardProposeRequest }
  | { readonly operation: 'approve' | 'reject'; readonly key: string; readonly proposalId: string
      readonly request: { readonly expectedVersion: string; readonly reason: string | null } }
  | { readonly operation: 'spend'; readonly key: string; readonly request: SpendBase & { readonly expenseItemId: string } }
  | { readonly operation: 'payable-spend'; readonly key: string
      readonly request: SpendBase & { readonly payableOpenItemId: string; readonly payableExpectedVersion: string } }
  | { readonly operation: 'cancel-spend'; readonly key: string; readonly spendId: string
      readonly request: { readonly expectedVersion: string; readonly reason: string } }
  | { readonly operation: 'statement'; readonly key: string; readonly request: { readonly statementId: string; readonly cardId: string
      readonly cardExpectedVersion: string; readonly statementDate: string; readonly dueDate: string; readonly reference: string | null } }
  | { readonly operation: 'pay'; readonly key: string; readonly statementId: string
      readonly request: { readonly statementId: string; readonly statementExpectedVersion: string; readonly expensePaymentId: string } }

export type CardCommandOutcome =
  | { readonly type: 'applied'; readonly result: CardCommandResult; readonly replay: boolean }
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

export const fetchCardWorkspace = (company: string, signal?: AbortSignal): Promise<ViewOutcome<CardWorkspace>> =>
  read(company, '', body => decodeCardWorkspace(body, company), signal)

export const fetchCard = (company: string, cardId: string, signal?: AbortSignal): Promise<ViewOutcome<CardDetail>> =>
  isBoundUuid(cardId) ? read(company, `/${encodeURIComponent(cardId)}`, body => decodeCardDetail(body, company, cardId), signal)
    : Promise.resolve({ type: 'http', status: 404, body: null })

function route(attempt: CardAttempt): string {
  switch (attempt.operation) {
    case 'propose': return '/proposals'
    case 'approve': return `/proposals/${encodeURIComponent(attempt.proposalId)}/approval`
    case 'reject': return `/proposals/${encodeURIComponent(attempt.proposalId)}/rejection`
    case 'spend': return '/spends'
    case 'payable-spend': return '/payable-spends'
    case 'cancel-spend': return `/spends/${encodeURIComponent(attempt.spendId)}/cancellation`
    case 'statement': return '/statements'
    case 'pay': return '/statement-payments'
  }
}

/** The resource a success must carry, and that it is the one this attempt named. */
function names(attempt: CardAttempt, result: CardCommandResult): boolean {
  const same = (left: string | null | undefined, right: string) => typeof left === 'string' && left.toLowerCase() === right.toLowerCase()
  switch (attempt.operation) {
    case 'propose': return same(result.proposal?.id, attempt.request.proposalId) && result.proposal?.status === 'Proposed'
    case 'approve': return same(result.proposal?.id, attempt.proposalId) && result.proposal?.status === 'Approved'
    case 'reject': return same(result.proposal?.id, attempt.proposalId) && result.proposal?.status === 'Rejected'
    case 'spend': return same(result.spend?.id, attempt.request.spendId) && result.spend?.status === 'Recorded'
      && same(result.spend?.expenseItemId, attempt.request.expenseItemId)
    case 'payable-spend': return same(result.spend?.id, attempt.request.spendId) && result.spend?.status === 'Recorded'
      && same(result.spend?.payableOpenItemId, attempt.request.payableOpenItemId)
    case 'cancel-spend': return same(result.spend?.id, attempt.spendId) && result.spend?.status === 'Cancelled'
    case 'statement': return same(result.statement?.id, attempt.request.statementId)
    case 'pay': return same(result.statement?.id, attempt.statementId)
      && result.statement!.payments.some(payment => same(payment.expensePaymentId, attempt.request.expensePaymentId))
  }
}

export async function sendCard(company: string, attempt: CardAttempt): Promise<CardCommandOutcome> {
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
  const result = decodeCardCommandResult(body, company)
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
