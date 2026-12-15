/**
 * H-3 (FNS-D204) transport — the daily cash and bank report.
 *
 * | Call | Route |
 * |---|---|
 * | `fetchDailyTreasuryReport` | `GET /finance/daily-treasury-report?businessDate=` (`finance.treasury-balance.read`) |
 *
 * Without a day the server reports its own business day (Europe/Istanbul) and names it in the answer. Only 200 is a
 * report; any other status is an `http` outcome carrying the problem body (400 / 401 / 403 / 422 with its stable code /
 * 503 …), never a default. A 503 is "the ledger could not be told", never a zero. The company is only the verified shell
 * company in `X-Company-Id`.
 */

import type { ViewOutcome } from '../shell/uiState'
import { isBoundUuid } from './contract'
import { decodeDailyTreasuryReport, type DailyTreasuryReport } from './dailyTreasuryReportContract'
import { isDateOnly } from './dateOnly'
import { API_BASE, devHeaders } from './http'

export const DAILY_TREASURY_REPORT_PATH = '/finance/daily-treasury-report'

export function dailyTreasuryReportPath(businessDate: string | null): string {
  return businessDate === null
    ? DAILY_TREASURY_REPORT_PATH
    : `${DAILY_TREASURY_REPORT_PATH}?businessDate=${encodeURIComponent(businessDate)}`
}

export async function fetchDailyTreasuryReport(companyId: string, businessDate: string | null,
  signal?: AbortSignal): Promise<ViewOutcome<DailyTreasuryReport>> {
  if (!isBoundUuid(companyId) || (businessDate !== null && !isDateOnly(businessDate))) return { type: 'malformed' }
  try {
    const response = await fetch(`${API_BASE}${dailyTreasuryReportPath(businessDate)}`, {
      method: 'GET',
      headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' },
      cache: 'no-store',
      signal,
    })
    let body: unknown
    try {
      body = await response.json()
    } catch {
      if (signal?.aborted) return { type: 'fence-stale' }
      return response.status === 200 ? { type: 'malformed' } : { type: 'http', status: response.status }
    }
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const decoded = decodeDailyTreasuryReport(body, companyId, businessDate)
    return decoded.ok ? { type: 'ok-single', data: decoded.value } : { type: 'malformed' }
  } catch {
    return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' }
  }
}

/** The stable `code` of a problem body, or null. */
export function problemCode(body: unknown): string | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const code = (body as Record<string, unknown>).code
  return typeof code === 'string' ? code : null
}
