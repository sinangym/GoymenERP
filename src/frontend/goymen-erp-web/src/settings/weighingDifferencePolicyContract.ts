import { isDateText } from './discountLimitContract'

export const WEIGHING_DIFFERENCE_POLICY_PERMISSION = 'settings.weighing-difference-policies.manage'
export const WEIGHING_DIFFERENCE_POLICY_PATH = '/settings/weighing-difference-policy'
export interface WeighingDifferencePolicyVersion {
  readonly policyId: string; readonly version: string; readonly excessApprovalRatePercent: string
  readonly publishedBy: string; readonly publishedAtUtc: string; readonly reason: string
}
export interface WeighingDifferencePolicy {
  readonly companyId: string; readonly version: string; readonly current: WeighingDifferencePolicyVersion | null
  readonly versions: readonly WeighingDifferencePolicyVersion[]
}
export interface PublishWeighingDifferencePolicyBody {
  readonly expectedVersion: string; readonly excessApprovalRatePercent: string; readonly reason: string
}
const object = (raw: unknown): raw is Record<string, unknown> => raw !== null && typeof raw === 'object' && !Array.isArray(raw)
const exact = (raw: Record<string, unknown>, names: readonly string[]) => Object.keys(raw).length === names.length && names.every((key) => Object.hasOwn(raw, key))
const text = (raw: unknown): raw is string => typeof raw === 'string' && raw.trim().length > 0
const uuid = (raw: unknown): raw is string => typeof raw === 'string' && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(raw) && !/^0{8}-(?:0{4}-){3}0{12}$/.test(raw)
const version = (raw: unknown): raw is string => typeof raw === 'string' && /^(0|[1-9]\d{0,18})$/.test(raw) && BigInt(raw) <= 9223372036854775807n
/** Shape and range only (above 0, at most 100, 4 decimals). No excess or approval rule is calculated in the browser. */
export const weighingRateInput = (raw: string) => /^(?:(?:0|[1-9]\d?)(?:\.\d{1,4})?|100(?:\.0{1,4})?)$/.test(raw) && /[1-9]/.test(raw)
const canonicalPercent = (raw: unknown): raw is string => typeof raw === 'string' && weighingRateInput(raw) && (!raw.includes('.') || !raw.endsWith('0'))
function item(raw: unknown): WeighingDifferencePolicyVersion | null {
  if (!object(raw) || !exact(raw, ['policyId', 'version', 'excessApprovalRatePercent', 'publishedBy', 'publishedAtUtc', 'reason'])
    || !uuid(raw.policyId) || !version(raw.version) || raw.version === '0' || !canonicalPercent(raw.excessApprovalRatePercent)
    || !text(raw.publishedBy) || raw.publishedBy.length > 128 || !text(raw.reason) || raw.reason.length > 4000
    || typeof raw.publishedAtUtc !== 'string' || !/^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(raw.publishedAtUtc)
    || !isDateText(raw.publishedAtUtc.slice(0, 10)) || !Number.isFinite(Date.parse(raw.publishedAtUtc))) return null
  return { policyId: raw.policyId, version: raw.version, excessApprovalRatePercent: raw.excessApprovalRatePercent,
    publishedBy: raw.publishedBy, publishedAtUtc: raw.publishedAtUtc, reason: raw.reason }
}
export function decodeWeighingDifferencePolicy(raw: unknown, company: string): WeighingDifferencePolicy | null {
  if (!object(raw) || !exact(raw, ['companyId', 'version', 'current', 'versions']) || raw.companyId !== company || !uuid(raw.companyId) || !version(raw.version) || !Array.isArray(raw.versions)) return null
  const versions: WeighingDifferencePolicyVersion[] = []; const ids = new Set<string>()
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
