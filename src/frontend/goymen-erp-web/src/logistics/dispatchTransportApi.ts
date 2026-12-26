import { API_BASE, logisticsHeaders } from './api'
import { isReferenceId } from './contract'

export interface DispatchTransport {
  readonly dispatchNoteId: string
  readonly version: string
  readonly canChange: boolean
  readonly vehiclePlate: string | null
  readonly trailerPlate: string | null
  readonly carrierName: string | null
  readonly driverName: string | null
  readonly driverPhoneMasked: string | null
  readonly driverNationalIdMasked: string | null
  readonly recordedBy: string | null
  readonly recordedAtUtc: string | null
}

const TEXT_KEYS = ['vehiclePlate', 'trailerPlate', 'carrierName', 'driverName', 'driverPhoneMasked', 'driverNationalIdMasked', 'recordedBy',
  'recordedAtUtc'] as const
const KEYS = ['dispatchNoteId', 'version', 'canChange', ...TEXT_KEYS]
const MASKED = /^\*+[0-9]{4}$/

export function decodeDispatchTransport(value: unknown, dispatchNoteId: string): DispatchTransport | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const o = value as Record<string, unknown>
  const found = Object.keys(o)
  if (found.length !== KEYS.length || !KEYS.every((key) => found.includes(key))) return null
  if (!isReferenceId(o.dispatchNoteId) || o.dispatchNoteId.toLowerCase() !== dispatchNoteId.toLowerCase()
    || typeof o.version !== 'string' || !/^\d+$/.test(o.version) || typeof o.canChange !== 'boolean'
    || !TEXT_KEYS.every((key) => o[key] === null || typeof o[key] === 'string')
    // An unmasked number must never reach the screen, even if a server sent one.
    || !(o.driverPhoneMasked === null || MASKED.test(o.driverPhoneMasked as string))
    || !(o.driverNationalIdMasked === null || MASKED.test(o.driverNationalIdMasked as string))
    || (o.recordedAtUtc !== null && Number.isNaN(Date.parse(o.recordedAtUtc as string)))
    || (o.version === '0') !== (o.recordedBy === null) || (o.recordedBy === null) !== (o.recordedAtUtc === null)) return null
  return o as unknown as DispatchTransport
}

const path = (dispatchNoteId: string) => `${API_BASE}/logistics/dispatch-notes/${encodeURIComponent(dispatchNoteId)}/transport`

export async function fetchDispatchTransport(companyId: string, dispatchNoteId: string):
  Promise<{ type: 'ok'; data: DispatchTransport } | { type: 'failed' | 'forbidden' }> {
  try {
    const response = await fetch(path(dispatchNoteId),
      { credentials: 'include', headers: { Accept: 'application/json', ...logisticsHeaders(companyId) } })
    if (response.status === 403) return { type: 'forbidden' }
    if (response.status !== 200) return { type: 'failed' }
    const data = decodeDispatchTransport(await response.json(), dispatchNoteId)
    return data === null ? { type: 'failed' } : { type: 'ok', data }
  } catch {
    return { type: 'failed' }
  }
}

export interface DispatchTransportAttempt {
  readonly key: string
  readonly body: string
}

/** 'unknown' keeps the attempt: the same key and body are sent again, never a second version. */
export type DispatchTransportOutcome = { type: 'ok' } | { type: 'unknown' } | { type: 'refused'; code: string | null; status: number }

export async function recordDispatchTransport(companyId: string, dispatchNoteId: string, attempt: DispatchTransportAttempt):
  Promise<DispatchTransportOutcome> {
  try {
    const response = await fetch(path(dispatchNoteId), {
      method: 'POST', credentials: 'include', body: attempt.body,
      headers: { Accept: 'application/json', 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key, ...logisticsHeaders(companyId) },
    })
    if (response.status === 200) return { type: 'ok' }
    if (response.status >= 500 || response.status < 400) return { type: 'unknown' }
    let code: string | null = null
    try {
      const problem = (await response.json()) as { code?: unknown; errors?: readonly { code?: unknown }[] }
      const field = Array.isArray(problem.errors) ? problem.errors[0]?.code : undefined
      code = problem.code === 'validation_failed' && typeof field === 'string' ? field
        : typeof problem.code === 'string' ? problem.code : null
    } catch { code = null }
    return { type: 'refused', code, status: response.status }
  } catch {
    return { type: 'unknown' }
  }
}
