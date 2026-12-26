import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'

/** Null is "could not be read"; it is never zero. */
export interface PeriodWaits {
  readonly companyId: string; readonly periodId: string; readonly startsOn: string; readonly endsOn: string; readonly documentsWithoutVoucher: number
  readonly documentsWithoutDay: number; readonly vouchersAwaitingApproval: number; readonly invoicesAwaitingDifference: number | null
  readonly receiptsWithoutClass: number | null; readonly draftsAwaitingApproval: number; readonly costsAwaitingVoucher: number | null
}

// OpenAPI: AccountingPeriodWaitsViewV1.
const KEYS = ['companyId', 'periodId', 'startsOn', 'endsOn', 'documentsWithoutVoucher', 'documentsWithoutDay', 'vouchersAwaitingApproval',
  'invoicesAwaitingDifference', 'receiptsWithoutClass', 'draftsAwaitingApproval', 'costsAwaitingVoucher'] as const
const count = (value: unknown) => typeof value === 'number' && Number.isSafeInteger(value) && value >= 0
const same = (value: unknown, expected: string) => typeof value === 'string' && value.toLowerCase() === expected.toLowerCase()

export function decodePeriodWaits(body: unknown, company: string, period: string): PeriodWaits | null {
  if (typeof body !== 'object' || body === null || Array.isArray(body)) return null
  const row = body as Record<string, unknown>
  return exactKeys(row, KEYS) && same(row.companyId, company) && same(row.periodId, period)
    && [row.startsOn, row.endsOn].every(day => typeof day === 'string' && isDateOnly(day))
    && [row.documentsWithoutVoucher, row.documentsWithoutDay, row.vouchersAwaitingApproval, row.draftsAwaitingApproval].every(count)
    && [row.invoicesAwaitingDifference, row.receiptsWithoutClass, row.costsAwaitingVoucher].every(value => value === null || count(value)) ? row as unknown as PeriodWaits : null
}

export async function fetchPeriodWaits(company: string, period: string, signal?: AbortSignal): Promise<ViewOutcome<PeriodWaits>> {
  try {
    const response = await fetch(`${ACCOUNTING_BASE}/periods/${period}/waits`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodePeriodWaits(body, company, period)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
