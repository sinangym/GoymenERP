import { hasExactKeys } from '../finance/wireShape'
import { isBoundUuid } from '../finance/contract'
import { readJson } from '../settings/discountLimitApi'

export const OWNER_FOLLOW_UP_PATH = '/work/owner-follow-ups'
export interface OwnerFollowUpItem {
  readonly invoiceId: string
  readonly invoiceLineId: string
  readonly invoiceVersion: string
  readonly invoiceLineNumber: number
  readonly invoiceNumber: string
  readonly acceptanceId: string
  readonly acceptanceLineId: string
  readonly acceptanceVersion: string
  readonly recordedAtUtc: string
}
export interface OwnerFollowUps {
  readonly companyId: string
  readonly items: readonly OwnerFollowUpItem[]
  readonly nextCursor: string | null
}
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const uuid = (v: unknown): v is string => typeof v === 'string' && v.length === 36 && isBoundUuid(v)
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9]\d{0,18}$/.test(v) && BigInt(v) <= 9223372036854775807n
const cursor = (v: unknown): v is string => typeof v === 'string' && v.length > 0 && v.length <= 2048
  && /^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/.test(v)
const instant = (v: unknown): v is string => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(v)
  && !v.startsWith('0000') && Number.isFinite(Date.parse(v)) && new Date(v).toISOString().slice(0, 19) === v.slice(0, 19)
const fields = ['invoiceId', 'invoiceLineId', 'invoiceVersion', 'invoiceLineNumber', 'invoiceNumber',
  'acceptanceId', 'acceptanceLineId', 'acceptanceVersion', 'recordedAtUtc']
export function decodeOwnerFollowUps(value: unknown, companyId: string): OwnerFollowUps | null {
  if (!object(value) || !hasExactKeys(value, ['companyId', 'items', 'nextCursor']) || !uuid(value.companyId)
    || value.companyId.toLowerCase() !== companyId.toLowerCase() || !Array.isArray(value.items) || value.items.length > 20
    || value.nextCursor !== null && !cursor(value.nextCursor)) return null
  const seen = new Set<string>()
  for (const item of value.items) {
    if (!object(item) || !hasExactKeys(item, fields) || !uuid(item.invoiceId) || !uuid(item.invoiceLineId)
      || !version(item.invoiceVersion) || !uuid(item.acceptanceId) || !uuid(item.acceptanceLineId) || !version(item.acceptanceVersion)
      || typeof item.invoiceLineNumber !== 'number' || !Number.isInteger(item.invoiceLineNumber) || item.invoiceLineNumber < 1 || item.invoiceLineNumber > 2147483647
      || typeof item.invoiceNumber !== 'string' || !item.invoiceNumber.trim() || item.invoiceNumber !== item.invoiceNumber.trim()
      || item.invoiceNumber.length > 128 || /[\u0000-\u001f\u007f]/.test(item.invoiceNumber) || !instant(item.recordedAtUtc)) return null
    const key = `${item.invoiceId}:${item.invoiceLineId}:${item.acceptanceId}:${item.acceptanceLineId}`.toLowerCase()
    if (seen.has(key)) return null
    seen.add(key)
  }
  return value as unknown as OwnerFollowUps
}
export const fetchOwnerFollowUps = (companyId: string, next: string | null, signal?: AbortSignal) =>
  readJson(`${OWNER_FOLLOW_UP_PATH}${next === null ? '' : `?cursor=${encodeURIComponent(next)}`}`,
    companyId, raw => decodeOwnerFollowUps(raw, companyId), signal)
