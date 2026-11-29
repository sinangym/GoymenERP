import { isBoundUuid } from '../finance/contract'
import { hasExactKeys } from '../finance/wireShape'

export interface ExceptionHomeItem {
  readonly kind: string; readonly itemId: string; readonly title: string; readonly link: string
  readonly dueAtUtc: string | null; readonly ruleVersion: string | null
  readonly awaitingPermission: string | null; readonly sourceVersion: string | null
}
export interface ExceptionHomeSection {
  readonly state: 'Disabled' | 'Ready' | 'Partial' | 'Forbidden' | 'Unavailable'
  readonly knownCount: number | null; readonly hasMore: boolean
  readonly timingUnknownCount: number | null; readonly items: readonly ExceptionHomeItem[]
}
export interface ExceptionHome {
  readonly companyId: string; readonly state: 'Disabled' | 'Ready'; readonly generatedAtUtc: string
  readonly overdueApprovals: ExceptionHomeSection; readonly orphanedApprovals: ExceptionHomeSection; readonly overdueTasks: ExceptionHomeSection
}
const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const instant = (value: unknown): value is string => typeof value === 'string' && /^\d{4}-\d\d-\d\dT.*(?:Z|[+-]\d\d:\d\d)$/.test(value) && Number.isFinite(Date.parse(value))
const text = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0
const count = (value: unknown): value is number => Number.isSafeInteger(value) && (value as number) >= 0
function section(raw: unknown): ExceptionHomeSection | null {
  if (!object(raw) || !hasExactKeys(raw, ['state', 'knownCount', 'hasMore', 'timingUnknownCount', 'items'])
    || typeof raw.state !== 'string' || !['Disabled', 'Ready', 'Partial', 'Forbidden', 'Unavailable'].includes(raw.state)
    || !(raw.knownCount === null || count(raw.knownCount)) || typeof raw.hasMore !== 'boolean'
    || !(raw.timingUnknownCount === null || count(raw.timingUnknownCount)) || !Array.isArray(raw.items)) return null
  for (const item of raw.items) {
    if (!object(item) || !hasExactKeys(item, ['kind', 'itemId', 'title', 'link', 'dueAtUtc', 'ruleVersion', 'awaitingPermission', 'sourceVersion'])
      || !text(item.kind) || !isBoundUuid(item.itemId) || !text(item.title) || typeof item.link !== 'string'
      || !/^\/[A-Za-z0-9/_\-?=&.%]*$/.test(item.link) || item.link.includes('//')
      || !(item.dueAtUtc === null || instant(item.dueAtUtc))
      || ![item.ruleVersion, item.awaitingPermission, item.sourceVersion].every(value => value === null || text(value))) return null
  }
  const available = raw.state === 'Ready' || raw.state === 'Partial'
  if (available ? raw.knownCount !== raw.items.length : raw.knownCount !== null || raw.items.length !== 0 || raw.hasMore || raw.timingUnknownCount !== null) return null
  if (raw.state === 'Ready' && (raw.hasMore || (raw.timingUnknownCount as number | null) !== null && raw.timingUnknownCount !== 0)) return null
  if (new Set(raw.items.map(item => `${item.kind}|${item.itemId}`)).size !== raw.items.length) return null
  return raw as unknown as ExceptionHomeSection
}
export function decodeExceptionHome(raw: unknown, companyId: string): ExceptionHome | null {
  if (!object(raw) || !hasExactKeys(raw, ['companyId', 'state', 'generatedAtUtc', 'overdueApprovals', 'orphanedApprovals', 'overdueTasks'])
    || raw.companyId !== companyId || typeof raw.state !== 'string' || !['Disabled', 'Ready'].includes(raw.state) || !instant(raw.generatedAtUtc)) return null
  const approvals = section(raw.overdueApprovals), orphans = section(raw.orphanedApprovals), tasks = section(raw.overdueTasks)
  if (!approvals || !orphans || !tasks || (raw.state === 'Disabled' && [approvals, orphans, tasks].some(value => value.state !== 'Disabled'))
    || (raw.state === 'Ready' && [approvals, orphans, tasks].some(value => value.state === 'Disabled'))) return null
  return raw as unknown as ExceptionHome
}
