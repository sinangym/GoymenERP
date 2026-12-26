/**
 * kural + YOL-D152 (ASSUMPTION-GECDEVIR-1) — `GET /api/v1/settings/company-policies/finance-opening-late-transfer-last-day`:
 * the late opening transfer's last day as a versioned company policy. Never recorded: version "0", no history and the
 * decided default (2027-01-15). Strict decoder: exact keys, anything else is `null` (fail closed).
 */

export const FINANCE_OPENING_LATE_TRANSFER_PATH = '/settings/company-policies/finance-opening-late-transfer-last-day'
/** YOL-D152: the decided start value (`SettingsFinanceOpeningLateTransferDefaultsV1.DecidedDefaultLastDay`). */
export const FINANCE_OPENING_LATE_TRANSFER_DEFAULT = '2027-01-15'
/** Input bounds only (`MinimumLastDay` / `MaximumLastDay`); the server decides. */
export const FINANCE_OPENING_LATE_TRANSFER_RANGE = { minimum: '2026-01-01', maximum: '2030-12-31' } as const

export interface FinanceOpeningLateTransferVersion {
  readonly version: string; readonly lastDay: string; readonly recordedBy: string; readonly recordedAtUtc: string; readonly reason: string
}
export interface FinanceOpeningLateTransfer {
  readonly companyId: string; readonly lastDay: string; readonly version: string; readonly versions: readonly FinanceOpeningLateTransferVersion[]
}
export interface RecordFinanceOpeningLateTransferBody { readonly expectedVersion: string; readonly lastDay: string; readonly reason: string }

const object = (raw: unknown): raw is Record<string, unknown> => raw !== null && typeof raw === 'object' && !Array.isArray(raw)
const exact = (raw: Record<string, unknown>, names: readonly string[]) =>
  Object.keys(raw).length === names.length && names.every((name) => Object.hasOwn(raw, name))
const nonempty = (raw: unknown): raw is string => typeof raw === 'string' && raw.trim().length > 0
const version = (raw: unknown): raw is string =>
  typeof raw === 'string' && /^(0|[1-9]\d{0,18})$/.test(raw) && BigInt(raw) <= 9223372036854775807n
const instant = (raw: unknown): raw is string =>
  typeof raw === 'string' && raw.length <= 64 && /^\d{4}-\d\d-\d\dT.*(?:Z|[+-]\d\d:\d\d)$/.test(raw) && Number.isFinite(Date.parse(raw))

/** A real `YYYY-MM-DD` calendar day within the input bounds. */
export function isLastDay(raw: unknown): raw is string {
  if (typeof raw !== 'string') return false
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(raw)
  if (match === null) return false
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])]
  const probe = new Date(Date.UTC(year, month - 1, day))
  return probe.getUTCFullYear() === year && probe.getUTCMonth() === month - 1 && probe.getUTCDate() === day
    && raw >= FINANCE_OPENING_LATE_TRANSFER_RANGE.minimum && raw <= FINANCE_OPENING_LATE_TRANSFER_RANGE.maximum
}

const ROOT_KEYS = ['companyId', 'lastDay', 'decidedDefaultLastDay', 'version', 'versions'] as const
const VERSION_KEYS = ['version', 'lastDay', 'recordedBy', 'recordedAtUtc', 'reason'] as const

export function decodeFinanceOpeningLateTransfer(raw: unknown, company: string): FinanceOpeningLateTransfer | null {
  if (!object(raw) || !exact(raw, ROOT_KEYS) || typeof raw.companyId !== 'string' || raw.companyId.toLowerCase() !== company.toLowerCase()
    || !isLastDay(raw.lastDay) || raw.decidedDefaultLastDay !== FINANCE_OPENING_LATE_TRANSFER_DEFAULT || !version(raw.version)
    || !Array.isArray(raw.versions)) return null
  const history: FinanceOpeningLateTransferVersion[] = []
  for (const item of raw.versions) {
    if (!object(item) || !exact(item, VERSION_KEYS) || !version(item.version) || item.version === '0' || !isLastDay(item.lastDay)
      || !nonempty(item.recordedBy) || !instant(item.recordedAtUtc) || !nonempty(item.reason)
      || (history.length > 0 && BigInt(history[history.length - 1].version) <= BigInt(item.version))) return null
    history.push({ version: item.version, lastDay: item.lastDay, recordedBy: item.recordedBy, recordedAtUtc: item.recordedAtUtc, reason: item.reason })
  }
  // Version "0" is the decided default with no history; otherwise the newest history row is the day in force.
  if (raw.version === '0'
    ? raw.lastDay !== FINANCE_OPENING_LATE_TRANSFER_DEFAULT || history.length !== 0
    : history[0]?.version !== raw.version || history[0]?.lastDay !== raw.lastDay) return null
  return { companyId: company, lastDay: raw.lastDay, version: raw.version, versions: history }
}
