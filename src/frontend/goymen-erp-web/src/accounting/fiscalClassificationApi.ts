import type { ViewOutcome } from '../shell/uiState'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'
import { parseAmountInput } from '../finance/decimalText'

export interface FiscalShare { readonly purpose: 'production-input' | 'resale'; readonly quantity: string }
export interface FiscalLine {
  readonly sourceId: string; readonly sourceLineId: string; readonly sourceVersion: string
  readonly sourceInvoiceNumber?: string | null; readonly sourceLineNumber?: number | null
  readonly admissionVersion: string; readonly classificationVersion: string; readonly unitId: string
  readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number
  readonly sourceQuantity: string; readonly state: 'AdmissionWaiting' | 'AwaitingPosting'; readonly shares: readonly FiscalShare[]
  readonly voucherId?: string | null; readonly voucherVersion?: string | null
}
export interface FiscalWorkspace { readonly companyId: string; readonly lines: readonly FiscalLine[]; readonly nextOffset: number | null }
export interface FiscalAttempt { readonly key: string; readonly body: string }
export type FiscalOutcome = { readonly type: 'acknowledged' } | { readonly type: 'refused'; readonly status: number } | { readonly type: 'unknown'; readonly status?: 401 | 403 }
const base = `${ACCOUNTING_BASE}/fiscal-classifications`
const rec = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const guid = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(v) && v !== '00000000-0000-0000-0000-000000000000'
const version = (v: unknown, zero = false): v is string => typeof v === 'string' && /^(0|[1-9][0-9]{0,18})$/.test(v)
  && (zero || v !== '0') && BigInt(v) <= 9223372036854775807n
const quantity = (v: unknown): v is string => typeof v === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]{1,28})?$/.test(v)
  && /[1-9]/.test(v) && BigInt(v.replace('.', '')) <= 79228162514264337593543950335n
const keys = ['sourceId', 'sourceLineId', 'sourceVersion', 'admissionVersion', 'classificationVersion', 'unitId',
  'unitProfileId', 'unitProfileVersion', 'quantityScale', 'sourceQuantity', 'state', 'shares'] as const
export function decodeFiscalWorkspace(v: unknown, company: string): FiscalWorkspace | null {
  if (!rec(v) || !exactKeys(v, ['companyId', 'lines', 'nextOffset']) || !guid(v.companyId) || v.companyId.toLowerCase() !== company.toLowerCase()
    || !Array.isArray(v.lines) || v.nextOffset !== null && (!Number.isSafeInteger(v.nextOffset) || (v.nextOffset as number) < 20 || (v.nextOffset as number) > 10000)) return null
  const seen = new Set<string>()
  for (const line of v.lines) {
    if (!rec(line) || !exactKeys(line, keys, ['sourceInvoiceNumber', 'sourceLineNumber', 'voucherId', 'voucherVersion']) || !['sourceId', 'sourceLineId', 'unitId', 'unitProfileId'].every(k => guid(line[k]))
      || line.sourceInvoiceNumber !== undefined && line.sourceInvoiceNumber !== null && (typeof line.sourceInvoiceNumber !== 'string' || line.sourceInvoiceNumber.trim() === '' || /[\u0000-\u001f]/.test(line.sourceInvoiceNumber))
      || line.sourceLineNumber !== undefined && line.sourceLineNumber !== null && (!Number.isSafeInteger(line.sourceLineNumber) || (line.sourceLineNumber as number) < 1)
      || !version(line.sourceVersion) || !version(line.admissionVersion) || !version(line.classificationVersion, true)
      || !version(line.unitProfileVersion) || !Number.isSafeInteger(line.quantityScale) || (line.quantityScale as number) < 0 || (line.quantityScale as number) > 28
      || !quantity(line.sourceQuantity) || (line.sourceQuantity.split('.')[1]?.length ?? 0) > (line.quantityScale as number)
      || (line.state !== 'AdmissionWaiting' && line.state !== 'AwaitingPosting')
      || (line.state === 'AdmissionWaiting' ? line.voucherId != null || line.voucherVersion != null
        : !guid(line.voucherId) || !version(line.voucherVersion) || !Number.isSafeInteger(line.sourceLineNumber) || (line.sourceLineNumber as number) < 1)
      || !Array.isArray(line.shares) || line.shares.length < 1 || line.shares.length > 2) return null
    const identity = `${line.sourceId}:${line.sourceLineId}`.toLowerCase()
    if (seen.has(identity)) return null
    seen.add(identity)
    const purposes = new Set<string>()
    for (const share of line.shares) {
      if (!rec(share) || !exactKeys(share, ['purpose', 'quantity']) || (share.purpose !== 'production-input' && share.purpose !== 'resale')
        || !quantity(share.quantity) || (share.quantity.split('.')[1]?.length ?? 0) > (line.quantityScale as number) || purposes.has(share.purpose)) return null
      purposes.add(share.purpose)
    }
  }
  return v as unknown as FiscalWorkspace
}
export function fiscalAttempt(line: FiscalLine, production: string, resale: string, key: string): FiscalAttempt | null {
  const shares: FiscalShare[] = []
  for (const [purpose, input] of [['production-input', production], ['resale', resale]] as const) {
    if (input.trim() === '') continue
    const parsed = parseAmountInput(input)
    if (!parsed.ok || !quantity(parsed.wire)) return null
    shares.push({ purpose, quantity: parsed.wire })
  }
  if (!shares.length || !guid(line.sourceId) || !guid(line.sourceLineId) || !version(line.sourceVersion)
    || !version(line.admissionVersion) || !version(line.classificationVersion, true)
    || (line.state === 'AdmissionWaiting' ? line.voucherId != null || line.voucherVersion != null
      : line.state !== 'AwaitingPosting' || !guid(line.voucherId) || !version(line.voucherVersion) || !Number.isSafeInteger(line.sourceLineNumber) || (line.sourceLineNumber as number) < 1)) return null
  // Only validated numeric lexemes are inserted. Never convert quantities or I64 versions through JS Number.
  const voucher = line.state === 'AwaitingPosting' ? `,"expectedVoucherVersion":${line.voucherVersion}` : ''
  return { key, body: `{"sourceId":${JSON.stringify(line.sourceId)},"sourceLineId":${JSON.stringify(line.sourceLineId)},"expectedSourceVersion":${JSON.stringify(line.sourceVersion)},"expectedAdmissionVersion":${line.admissionVersion},"expectedClassificationVersion":${line.classificationVersion}${voucher},"shares":[${shares.map(s => `{"purpose":${JSON.stringify(s.purpose)},"quantity":${s.quantity}}`).join(',')}]}` }
}
export async function fetchFiscalWorkspace(company: string, offset: number, signal?: AbortSignal): Promise<ViewOutcome<FiscalWorkspace>> {
  try {
    const response = await fetch(`${base}/workspace?offset=${offset}`, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeFiscalWorkspace(body, company)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
export async function recordFiscalShares(company: string, attempt: FiscalAttempt): Promise<FiscalOutcome> {
  try {
    const response = await fetch(`${base}/shares`, { method: 'POST', headers: { ...devHeaders(), 'X-Company-Id': company,
      'Idempotency-Key': attempt.key, 'Content-Type': 'application/json' }, body: attempt.body })
    // The command receipt has numeric decimals. It is not used as current UI state; reopen the owner workspace.
    if (response.status === 200) return { type: 'acknowledged' }
    if (response.status === 401 || response.status === 403) return { type: 'unknown', status: response.status }
    const body: unknown = await response.json().catch(() => null)
    const knownConflict = rec(body) && ['accounting_concurrent_change', 'accounting_version_conflict', 'idempotency_conflict'].includes(body.code as string)
    return [400, 415].includes(response.status) || response.status === 409 && knownConflict
      ? { type: 'refused', status: response.status } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
