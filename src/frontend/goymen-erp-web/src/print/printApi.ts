import { DOCUMENTS_API_BASE, documentHeaders } from '../documents/api'
import type { ViewOutcome } from '../shell/uiState'
import { decodePrintCommandResult, decodePrintJobDetail, decodePrintJobPage, type PrintCommandResult, type PrintJobDetail,
  type PrintJobPage, type PrintStatus } from './printContract'

const path = '/printing/jobs'

export type PrintCommand =
  | { readonly kind: 'retry'; readonly jobId: string; readonly expectedVersion: string }
  | { readonly kind: 'reprint'; readonly jobId: string; readonly expectedVersion: string; readonly reason: string }
  | { readonly kind: 'physical-outcome'; readonly jobId: string; readonly expectedVersion: string; readonly printed: boolean }

export type PrintCommandOutcome =
  | { readonly type: 'applied'; readonly result: PrintCommandResult }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'malformed-response' }

async function read<T>(suffix: string, company: string, decode: (v: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(`${DOCUMENTS_API_BASE}${path}${suffix}`, { headers: documentHeaders(company), signal })
    if (signal?.aborted) return { type: 'fence-stale' }
    if (response.status !== 200) return { type: 'http', status: response.status }
    let raw: unknown
    try { raw = await response.json() } catch { return { type: 'malformed' } }
    const data = decode(raw)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch {
    if (signal?.aborted) return { type: 'fence-stale' }
    return { type: navigator.onLine ? 'network-error' : 'offline' }
  }
}

export function fetchPrintJobs(company: string, status: PrintStatus | null, cursor: string | null,
  signal?: AbortSignal): Promise<ViewOutcome<PrintJobPage>> {
  const query = new URLSearchParams()
  if (status !== null) query.set('status', status)
  if (cursor !== null) query.set('cursor', cursor)
  const search = query.toString()
  const suffix = search === '' ? '' : `?${search}`
  return read(suffix, company, (v) => decodePrintJobPage(v, company), signal)
}

export const fetchPrintJob = (company: string, jobId: string, signal?: AbortSignal): Promise<ViewOutcome<PrintJobDetail>> =>
  read(`/${encodeURIComponent(jobId)}`, company, (v) => decodePrintJobDetail(v, company, jobId), signal)

function body(command: PrintCommand) {
  switch (command.kind) {
    case 'retry': return { expectedVersion: command.expectedVersion }
    case 'reprint': return { expectedVersion: command.expectedVersion, reason: command.reason }
    case 'physical-outcome': return { expectedVersion: command.expectedVersion, printed: command.printed }
  }
}

/** One print command with its Idempotency-Key; 200/409/422 carry the result body, other refusals are code-less. */
export async function sendPrintCommand(company: string, key: string, command: PrintCommand): Promise<PrintCommandOutcome> {
  try {
    const response = await fetch(`${DOCUMENTS_API_BASE}${path}/${encodeURIComponent(command.jobId)}/${command.kind}`, {
      method: 'POST',
      headers: { ...documentHeaders(company), 'Content-Type': 'application/json', 'Idempotency-Key': key },
      body: JSON.stringify(body(command)),
    })
    if (response.status >= 500) return { type: 'unknown', reason: 'service-unavailable' }
    if (![200, 400, 401, 403, 404, 409, 415, 422].includes(response.status)) return { type: 'unknown', reason: 'malformed-response' }
    let raw: unknown = null
    try { raw = await response.json() } catch { /* a code-less refusal may have no body */ }
    const result = raw === null ? null : decodePrintCommandResult(raw, company)
    if (response.status !== 200) {
      const code = result?.code ?? (raw !== null && typeof raw === 'object' && 'code' in raw && typeof raw.code === 'string' ? raw.code : null)
      return { type: 'refused', status: response.status, code }
    }
    if (result === null || result.outcome !== 'Succeeded' || result.job === null
      || result.job.id.toLowerCase() !== command.jobId.toLowerCase() && command.kind !== 'reprint')
      return { type: 'unknown', reason: 'malformed-response' }
    const replay = response.headers.get('Idempotency-Replayed')
    const original = response.headers.get('Idempotency-Original-Correlation-Id')
    if (result.isReplay ? replay !== 'true' || original !== result.originalCorrelationId : replay !== null || original !== null)
      return { type: 'unknown', reason: 'malformed-response' }
    return { type: 'applied', result }
  } catch {
    return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' }
  }
}
