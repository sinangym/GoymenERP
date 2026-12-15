/**
 * E-18 transport — the cash account (kasa) master (`/api/v1/finance/cash-accounts`; API-30).
 *
 * | Call | Route |
 * |---|---|
 * | `fetchCashAccountMaster` | `GET /finance/cash-accounts` (read authority) |
 * | `fetchCashAccountCurrencyCandidates` | `GET /finance/cash-accounts/currency-candidates` (propose authority) |
 * | `propose` | `POST /finance/cash-accounts` with `Idempotency-Key` |
 * | `passivation` | `POST /finance/cash-accounts/{accountId}/passivation` with `Idempotency-Key` |
 * | `reactivation` | `POST /finance/cash-accounts/{accountId}/reactivation` with `Idempotency-Key` |
 *
 * The approvals and rejections (of an opening, a passivation or a reactivation) are NOT called from here: they are
 * decided in the Work inbox (`/onaylarim/finance.cash-account*.v1/:approvalId`) by a different actor.
 *
 * Reads answer 200 with the resource; 401 / 403 / 503 become `http` outcomes. Commands answer
 * `CashAccountCommandResult` on 200 / 409 / 422; a replay carries `Idempotency-Replayed: true` and
 * `Idempotency-Original-Correlation-Id`, which must agree with the body. 400 / 401 / 403 / 404 / 415 are definite
 * refusals (403 is also the self-decision refusal, which no call here can provoke). 5xx, no reply or an undecodable
 * body is an UNKNOWN outcome: the caller retries with the SAME Idempotency-Key.
 *
 * The company is only the verified shell company in `X-Company-Id`; it is never put into a body.
 */

import type { ViewOutcome } from '../shell/uiState'
import { isBoundUuid, type Decoded } from './contract'
import {
  decodeCashAccountCommandResult,
  decodeCashAccountCurrencyCandidates,
  decodeCashAccountMasterPage,
  type CashAccountCommandResult,
  type CashAccountCurrencyCandidates,
  type CashAccountMasterPage,
  type CashAccountProposeBody,
  type CashAccountStateChangeBody,
} from './cashAccountContract'
import { API_BASE, devHeaders } from './http'

export const CASH_ACCOUNT_MASTER_PATH = '/finance/cash-accounts'
export const CASH_ACCOUNT_CURRENCY_CANDIDATES_PATH = `${CASH_ACCOUNT_MASTER_PATH}/currency-candidates`

export const cashAccountPassivationPath = (accountId: string) =>
  `${CASH_ACCOUNT_MASTER_PATH}/${encodeURIComponent(accountId)}/passivation`
export const cashAccountReactivationPath = (accountId: string) =>
  `${CASH_ACCOUNT_MASTER_PATH}/${encodeURIComponent(accountId)}/reactivation`

async function read<T>(path: string, companyId: string, decode: (body: unknown) => Decoded<T>,
  signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(`${API_BASE}${path}`, {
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
    const decoded = decode(body)
    return decoded.ok ? { type: 'ok-single', data: decoded.value } : { type: 'malformed' }
  } catch {
    return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

export function fetchCashAccountMaster(companyId: string,
  signal?: AbortSignal): Promise<ViewOutcome<CashAccountMasterPage>> {
  if (!isBoundUuid(companyId)) return Promise.resolve({ type: 'malformed' })
  return read(CASH_ACCOUNT_MASTER_PATH, companyId, (body) => decodeCashAccountMasterPage(body, companyId), signal)
}

export function fetchCashAccountCurrencyCandidates(companyId: string,
  signal?: AbortSignal): Promise<ViewOutcome<CashAccountCurrencyCandidates>> {
  if (!isBoundUuid(companyId)) return Promise.resolve({ type: 'malformed' })
  return read(CASH_ACCOUNT_CURRENCY_CANDIDATES_PATH, companyId,
    (body) => decodeCashAccountCurrencyCandidates(body, companyId), signal)
}

// ---------------------------------------------------------------------------------
// Commands
// ---------------------------------------------------------------------------------

export type CashAccountCommand =
  | { readonly operation: 'propose'; readonly body: CashAccountProposeBody }
  | { readonly operation: 'passivation'; readonly accountId: string; readonly body: CashAccountStateChangeBody }
  | { readonly operation: 'reactivation'; readonly accountId: string; readonly body: CashAccountStateChangeBody }

export type CashAccountOperation = CashAccountCommand['operation']

export type CashAccountUnknownReason =
  'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status'

export type CashAccountCommandReply =
  | { readonly kind: 'answered'; readonly result: CashAccountCommandResult }
  | { readonly kind: 'refused'; readonly status: number }
  | { readonly kind: 'unknown'; readonly reason: CashAccountUnknownReason }

export function cashAccountCommandPath(command: CashAccountCommand): string {
  switch (command.operation) {
    case 'propose':
      return CASH_ACCOUNT_MASTER_PATH
    case 'passivation':
      return cashAccountPassivationPath(command.accountId)
    case 'reactivation':
      return cashAccountReactivationPath(command.accountId)
  }
}

const RESULT_STATUSES: ReadonlySet<number> = new Set([200, 409, 422])
const DEFINITE_STATUSES: ReadonlySet<number> = new Set([400, 401, 403, 404, 415])

function replayHeadersAgree(response: Response, result: CashAccountCommandResult): boolean {
  const replayed = response.headers.get('Idempotency-Replayed')
  const original = response.headers.get('Idempotency-Original-Correlation-Id')
  if (result.isReplay) return replayed === 'true' && original === result.originalCorrelationId
  return replayed === null && original === null
}

/**
 * A success answers what was sent: a proposal is a NEW proposed account with the sent name and currency; a change
 * proposal is the named account, its state unchanged, with that change now pending.
 */
export function cashAccountAnswers(command: CashAccountCommand, result: CashAccountCommandResult): boolean {
  if (result.outcome !== 'Succeeded') return true
  const account = result.resource
  switch (command.operation) {
    case 'propose':
      return account.status === 'Proposed' && account.displayName === command.body.displayName &&
        account.currencyId.toLowerCase() === command.body.currencyId.toLowerCase()
    case 'passivation':
      return account.id.toLowerCase() === command.accountId.toLowerCase() && account.status === 'Approved' &&
        account.pendingChange === 'Passivation'
    case 'reactivation':
      return account.id.toLowerCase() === command.accountId.toLowerCase() && account.status === 'Passive' &&
        account.pendingChange === 'Reactivation'
  }
}

export async function sendCashAccountCommand(companyId: string, command: CashAccountCommand,
  idempotencyKey: string, signal?: AbortSignal): Promise<CashAccountCommandReply> {
  if (!isBoundUuid(companyId)) return { kind: 'unknown', reason: 'undecodable' }
  let response: Response
  try {
    response = await fetch(`${API_BASE}${cashAccountCommandPath(command)}`, {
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
    const decoded = decodeCashAccountCommandResult(body, companyId)
    if (!decoded.ok || !replayHeadersAgree(response, decoded.value) || !cashAccountAnswers(command, decoded.value)) {
      return { kind: 'unknown', reason: 'undecodable' }
    }
    const expected = response.status === 200 ? 'Succeeded' : response.status === 422 ? 'ValidationFailed' : null
    const outcome = decoded.value.outcome
    // 200 is only a success, 422 only a validation refusal, 409 only a conflict.
    if (expected !== null ? outcome !== expected : outcome !== 'VersionConflict' && outcome !== 'IdempotencyConflict') {
      return { kind: 'unknown', reason: 'undecodable' }
    }
    return { kind: 'answered', result: decoded.value }
  }
  if (response.status >= 500) return { kind: 'unknown', reason: 'service-unavailable' }
  if (DEFINITE_STATUSES.has(response.status)) return { kind: 'refused', status: response.status }
  return { kind: 'unknown', reason: 'unexpected-status' }
}
