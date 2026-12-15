/**
 * H-2 (FNS-D204) transport — the treasury desk's reads.
 *
 * | Call | Route |
 * |---|---|
 * | `fetchTreasuryBalance` | `GET /finance/treasury-balances/{bank\|cash}/{accountId}?throughDate=` (`finance.treasury-balance.read`) |
 * | `fetchTreasuryBankAccounts` | `GET /finance/bank-accounts` (`finance.bank-account.read`) |
 *
 * The cash accounts are E-18's `fetchCashAccountMaster` (./cashAccountHttp.ts). Every read answers 200 with the
 * resource; any other status is an `http` outcome (401 / 403 / 404 / 503 …), never a default. A 503 on a balance is
 * "the ledger could not be told", never a zero.
 *
 * The company is only the verified shell company in `X-Company-Id`.
 */

import type { ViewOutcome } from '../shell/uiState'
import { decodeBankAccountPage, isBoundUuid, type BankAccountPage, type Decoded } from './contract'
import { isDateOnly } from './dateOnly'
import { API_BASE, devHeaders } from './http'
import { BANK_ACCOUNTS_PATH } from './httpPort'
import { decodeTreasuryBalance, type TreasuryBalance, type TreasuryBalanceRequest } from './treasuryBalanceContract'

export const TREASURY_BALANCES_PATH = '/finance/treasury-balances'

export function treasuryBalancePath(request: TreasuryBalanceRequest): string {
  const base = `${TREASURY_BALANCES_PATH}/${request.kind}/${encodeURIComponent(request.accountId)}`
  return request.throughDate === null ? base : `${base}?throughDate=${encodeURIComponent(request.throughDate)}`
}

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

export function fetchTreasuryBalance(companyId: string, request: TreasuryBalanceRequest,
  signal?: AbortSignal): Promise<ViewOutcome<TreasuryBalance>> {
  if (!isBoundUuid(companyId) || !isBoundUuid(request.accountId) ||
    (request.throughDate !== null && !isDateOnly(request.throughDate))) {
    return Promise.resolve({ type: 'malformed' })
  }
  return read(treasuryBalancePath(request), companyId, (body) => decodeTreasuryBalance(body, companyId, request), signal)
}

export function fetchTreasuryBankAccounts(companyId: string,
  signal?: AbortSignal): Promise<ViewOutcome<BankAccountPage>> {
  if (!isBoundUuid(companyId)) return Promise.resolve({ type: 'malformed' })
  return read(BANK_ACCOUNTS_PATH, companyId, (body) => decodeBankAccountPage(body, companyId), signal)
}
