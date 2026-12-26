import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { decodeOpeningCheck, decodeOpeningStatus, type OpeningCheck, type OpeningStatus } from './openingJournalContract'

async function read<T>(url: string, companyId: string, decode: (body: unknown) => T | null,
  signal?: AbortSignal): Promise<ViewOutcome<T>> {
  let response: Response
  try {
    response = await fetch(url, { headers: { ...devHeaders(), 'X-Company-Id': companyId, Accept: 'application/json' }, signal })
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

/** Q-19: the opening journal's state per currency (`GET /accounting/opening-journal`); it writes nothing. */
export function fetchOpeningJournalStatus(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningStatus>> {
  return read(`${ACCOUNTING_BASE}/opening-journal`, companyId, body => decodeOpeningStatus(body, companyId), signal)
}

/** Q-19: one opening draft's difference report (trial balance + draft ↔ sub-ledger); it writes nothing. */
export function fetchOpeningJournalCheck(companyId: string, draftId: string, signal?: AbortSignal): Promise<ViewOutcome<OpeningCheck>> {
  return read(`${ACCOUNTING_BASE}/opening-journal/drafts/${encodeURIComponent(draftId)}/check`, companyId,
    body => decodeOpeningCheck(body, draftId), signal)
}
