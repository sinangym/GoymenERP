/**
 * İP-15 3b-1: the employee advance policy — the
 * currency, the amount limit and the number of days an advance may stay open. Nothing is seeded: version "0" carries no
 * value and an advance cannot be approved until a version is recorded. The decoder is strict and fails closed.
 */
export interface AdvanceCurrency { readonly currencyId: string; readonly code: string; readonly displayLabel: string }
export interface AdvancePolicyVersion { readonly version: string; readonly currencyId: string; readonly limit: string; readonly openDays: number; readonly recordedBy: string; readonly recordedAtUtc: string; readonly reason: string }
export interface AdvancePolicy {
  readonly companyId: string
  readonly currencyId: string | null
  readonly limit: string | null
  readonly openDays: number | null
  readonly version: string
  readonly history: readonly AdvancePolicyVersion[]
  readonly currencies: readonly AdvanceCurrency[]
}
export interface RecordAdvancePolicyBody { readonly expectedVersion: string; readonly currencyId: string; readonly limit: string; readonly openDays: number; readonly reason: string }
export const ADVANCE_POLICY_PATH = '/settings/company-policies/employee-advance'
export const ADVANCE_MAX_OPEN_DAYS = 366
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const AMOUNT = /^(0|[1-9]\d*)(\.\d*[1-9])?$/
const object = (raw: unknown): raw is Record<string, unknown> => raw !== null && typeof raw === 'object' && !Array.isArray(raw)
const keys = (raw: Record<string, unknown>, required: readonly string[], optional: readonly string[] = []) =>
  required.every((name) => Object.hasOwn(raw, name)) && Object.keys(raw).every((name) => required.includes(name) || optional.includes(name))
const text = (raw: unknown): raw is string => typeof raw === 'string' && raw.trim().length > 0
const version = (raw: unknown): raw is string => typeof raw === 'string' && /^(0|[1-9]\d{0,18})$/.test(raw) && BigInt(raw) <= 9223372036854775807n
const guid = (raw: unknown): raw is string => typeof raw === 'string' && GUID.test(raw) && !/^0{8}-/.test(raw)
/** A positive plain decimal as the server stores it (no sign, no exponent, no trailing zero). */
export const isAdvanceAmount = (raw: unknown): raw is string => typeof raw === 'string' && raw.length <= 64 && AMOUNT.test(raw) && raw !== '0'
const days = (raw: unknown): raw is number => typeof raw === 'number' && Number.isInteger(raw) && raw >= 1 && raw <= ADVANCE_MAX_OPEN_DAYS
const instant = (raw: unknown): raw is string => typeof raw === 'string' && /^\d{4}-\d\d-\d\dT.*(?:Z|[+-]\d\d:\d\d)$/.test(raw) && Number.isFinite(Date.parse(raw))
const absent = (raw: Record<string, unknown>, name: string) => !Object.hasOwn(raw, name) || raw[name] === null
export function decodeAdvancePolicy(raw: unknown, company: string): AdvancePolicy | null {
  if (!object(raw) || !keys(raw, ['companyId', 'version', 'history', 'currencies'], ['currencyId', 'limit', 'openDays'])
    || raw.companyId !== company || !version(raw.version) || !Array.isArray(raw.history) || !Array.isArray(raw.currencies)) return null
  const currencies: AdvanceCurrency[] = []
  for (const item of raw.currencies) {
    if (!object(item) || !keys(item, ['currencyId', 'code', 'displayLabel']) || !guid(item.currencyId) || !text(item.code) || !text(item.displayLabel)
      || currencies.some((known) => known.currencyId.toLowerCase() === (item.currencyId as string).toLowerCase())) return null
    currencies.push({ currencyId: item.currencyId, code: item.code, displayLabel: item.displayLabel })
  }
  const history: AdvancePolicyVersion[] = []
  for (const item of raw.history) {
    if (!object(item) || !keys(item, ['version', 'currencyId', 'limit', 'openDays', 'recordedBy', 'recordedAtUtc', 'reason']) || !version(item.version) || item.version === '0'
      || !guid(item.currencyId) || !isAdvanceAmount(item.limit) || !days(item.openDays) || !text(item.recordedBy) || !text(item.reason) || !instant(item.recordedAtUtc)
      || BigInt(item.version) > BigInt(raw.version) || (history.length > 0 && BigInt(history[history.length - 1].version) <= BigInt(item.version))) return null
    history.push({ version: item.version, currencyId: item.currencyId, limit: item.limit, openDays: item.openDays, recordedBy: item.recordedBy, recordedAtUtc: item.recordedAtUtc, reason: item.reason })
  }
  if (raw.version === '0') {
    if (history.length !== 0 || !absent(raw, 'currencyId') || !absent(raw, 'limit') || !absent(raw, 'openDays')) return null
    return { companyId: company, currencyId: null, limit: null, openDays: null, version: '0', history, currencies }
  }
  const current = history[0]
  if (current?.version !== raw.version || raw.currencyId !== current.currencyId || raw.limit !== current.limit || raw.openDays !== current.openDays) return null
  return { companyId: company, currencyId: current.currencyId, limit: current.limit, openDays: current.openDays, version: raw.version, history, currencies }
}
