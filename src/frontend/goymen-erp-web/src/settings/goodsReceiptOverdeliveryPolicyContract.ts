import { isDateText } from './discountLimitContract'

export const GOODS_RECEIPT_OVERDELIVERY_POLICY_PERMISSION = 'settings.goods-receipt-overdelivery-policies.manage'
export const GOODS_RECEIPT_OVERDELIVERY_POLICY_PATH = '/settings/goods-receipt-overdelivery-policy'
export interface GoodsReceiptOverdeliveryPolicyVersion {
  readonly policyId: string; readonly version: string; readonly warningPercent: string; readonly approvalPercent: string
  readonly publishedBy: string; readonly publishedAtUtc: string; readonly reason: string
}
export interface GoodsReceiptOverdeliveryPolicy {
  readonly companyId: string; readonly version: string; readonly current: GoodsReceiptOverdeliveryPolicyVersion | null
  readonly versions: readonly GoodsReceiptOverdeliveryPolicyVersion[]
}
export interface PublishGoodsReceiptOverdeliveryPolicyBody {
  readonly expectedVersion: string; readonly warningPercent: string; readonly approvalPercent: string; readonly reason: string
}
const object = (raw: unknown): raw is Record<string, unknown> => raw !== null && typeof raw === 'object' && !Array.isArray(raw)
const exact = (raw: Record<string, unknown>, names: readonly string[]) => Object.keys(raw).length === names.length && names.every((key) => Object.hasOwn(raw, key))
const text = (raw: unknown): raw is string => typeof raw === 'string' && raw.trim().length > 0
const uuid = (raw: unknown): raw is string => typeof raw === 'string' && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(raw) && !/^0{8}-(?:0{4}-){3}0{12}$/.test(raw)
const version = (raw: unknown): raw is string => typeof raw === 'string' && /^(0|[1-9]\d{0,18})$/.test(raw) && BigInt(raw) <= 9223372036854775807n
/** Shape and the 0..100 range only. No arithmetic, conversion or approval rule is duplicated in the browser. */
export const overdeliveryPercentInput = (raw: string) => /^(?:(?:0|[1-9]\d?)(?:\.\d{1,6})?|100(?:\.0{1,6})?)$/.test(raw)
const canonicalPercent = (raw: unknown): raw is string => typeof raw === 'string' && overdeliveryPercentInput(raw) && (!raw.includes('.') || !raw.endsWith('0'))
function item(raw: unknown): GoodsReceiptOverdeliveryPolicyVersion | null {
  if (!object(raw) || !exact(raw, ['policyId', 'version', 'warningPercent', 'approvalPercent', 'publishedBy', 'publishedAtUtc', 'reason'])
    || !uuid(raw.policyId) || !version(raw.version) || raw.version === '0' || !canonicalPercent(raw.warningPercent) || !canonicalPercent(raw.approvalPercent)
    || !text(raw.publishedBy) || raw.publishedBy.length > 128 || !text(raw.reason) || raw.reason.length > 4000
    || typeof raw.publishedAtUtc !== 'string' || !/^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(raw.publishedAtUtc)
    || !isDateText(raw.publishedAtUtc.slice(0, 10)) || !Number.isFinite(Date.parse(raw.publishedAtUtc))) return null
  return { policyId: raw.policyId, version: raw.version, warningPercent: raw.warningPercent, approvalPercent: raw.approvalPercent,
    publishedBy: raw.publishedBy, publishedAtUtc: raw.publishedAtUtc, reason: raw.reason }
}
export function decodeGoodsReceiptOverdeliveryPolicy(raw: unknown, company: string): GoodsReceiptOverdeliveryPolicy | null {
  if (!object(raw) || !exact(raw, ['companyId', 'version', 'current', 'versions']) || raw.companyId !== company || !uuid(raw.companyId) || !version(raw.version) || !Array.isArray(raw.versions)) return null
  const versions: GoodsReceiptOverdeliveryPolicyVersion[] = []; const ids = new Set<string>()
  for (const candidate of raw.versions) {
    const decoded = item(candidate)
    if (decoded === null || ids.has(decoded.policyId.toLowerCase()) || BigInt(decoded.version) !== BigInt(raw.version) - BigInt(versions.length)) return null
    ids.add(decoded.policyId.toLowerCase()); versions.push(decoded)
  }
  if (BigInt(versions.length) !== BigInt(raw.version)) return null
  const current = raw.current === null ? null : item(raw.current)
  if (raw.version === '0' ? raw.current !== null || versions.length !== 0 : current === null || JSON.stringify(current) !== JSON.stringify(versions[0])) return null
  return { companyId: company, version: raw.version, current, versions }
}
