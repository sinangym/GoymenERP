import { isBoundUuid, isInstant } from '../wireGuards'

/**
 * Z-01 (KIM-D152) "Hesaplar" tab: the card's four account roles read from Accounting's product account rules (C, migration
 * 52741). Product holds no second account table; this tab only reads Accounting's answer. Shapes follow the five answers C's
 * server produced on real SQL: a group template answers with no rule id but its mapping version; a rule
 * without an account (not applicable / ended) has no verification state.
 */
export const ACCOUNT_ROLES = ['150', '151', '152', '153'] as const
export type AccountRole = (typeof ACCOUNT_ROLES)[number]
export type AccountBasis = 'product-rule' | 'group-template'
export type RuleEffect = 'Account' | 'NotApplicable' | 'Ended'
export type RuleStatus = 'Proposed' | 'Approved' | 'Rejected' | 'Superseded'

export interface ProductAccountRoleAnswer {
  readonly role: AccountRole
  readonly accountId: string | null
  readonly accountCode: string | null
  readonly basis: AccountBasis | null
  readonly ruleId: string | null
  readonly ruleVersion: number | null
  readonly accountVerified: boolean
  readonly waitingReason: string | null
}
export interface ProductAccountRule {
  readonly id: string
  readonly productId: string
  readonly role: AccountRole
  readonly locationId: string | null
  readonly branchId: string | null
  readonly effect: RuleEffect
  readonly accountId: string | null
  readonly accountCode: string | null
  readonly validFrom: string
  readonly reason: string
  readonly status: RuleStatus
  readonly version: number
  readonly proposedByUserId: string
  readonly proposedAtUtc: string
  readonly decidedByUserId: string | null
  readonly decidedAtUtc: string | null
  readonly decisionNote: string | null
  /** null = the rule names no account (Uygulanmaz / Sona erdi); false = an account not verified yet. */
  readonly accountVerified: boolean | null
}
export interface ProductAccounts {
  readonly productId: string
  readonly day: string
  readonly roles: readonly ProductAccountRoleAnswer[]
  readonly rules: readonly ProductAccountRule[]
  readonly unverifiedAccountCount: number
}

const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const exact = (value: Record<string, unknown>, keys: readonly string[]) => Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const day = (value: unknown): value is string => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)
const text = (value: unknown, maximum: number): value is string => typeof value === 'string' && value.trim() !== '' && value.length <= maximum
const nullableId = (value: unknown) => value === null || isBoundUuid(value)
const role = (value: unknown): value is AccountRole => (ACCOUNT_ROLES as readonly unknown[]).includes(value)
const version = (value: unknown): value is number => Number.isSafeInteger(value) && (value as number) >= 1
const samePair = (id: unknown, code: unknown) => (id === null) === (code === null) && nullableId(id) && (code === null || text(code, 64))

function decodeRole(value: unknown): ProductAccountRoleAnswer | null {
  if (!object(value) || !exact(value, ['role', 'accountId', 'accountCode', 'basis', 'ruleId', 'ruleVersion', 'accountVerified', 'waitingReason'])
    || !role(value.role) || !samePair(value.accountId, value.accountCode)
    || !(value.basis === null || value.basis === 'product-rule' || value.basis === 'group-template')
    || !nullableId(value.ruleId) || !(value.ruleVersion === null || version(value.ruleVersion))
    // The version is the rule's or the group mapping's: present exactly when there is a source; a rule id only for a product rule.
    || (value.basis === null) !== (value.ruleVersion === null) || (value.basis === 'product-rule') !== (value.ruleId !== null)
    || typeof value.accountVerified !== 'boolean' || !(value.waitingReason === null || text(value.waitingReason, 128))) return null
  // An answered role names its account and source; an unanswered one says why it waits (never a silent other account).
  if (value.accountId === null ? value.waitingReason === null || value.accountVerified : value.basis === null || value.waitingReason !== null) return null
  return value as unknown as ProductAccountRoleAnswer
}

export function decodeRule(value: unknown, productId: string): ProductAccountRule | null {
  if (!object(value) || !exact(value, ['id', 'productId', 'role', 'locationId', 'branchId', 'effect', 'accountId', 'accountCode', 'validFrom', 'reason',
    'status', 'version', 'proposedByUserId', 'proposedAtUtc', 'decidedByUserId', 'decidedAtUtc', 'decisionNote', 'accountVerified'])) return null
  if (!isBoundUuid(value.id) || value.productId !== productId || !role(value.role) || !nullableId(value.locationId) || !nullableId(value.branchId)
    || !(value.effect === 'Account' || value.effect === 'NotApplicable' || value.effect === 'Ended') || !samePair(value.accountId, value.accountCode)
    || (value.effect === 'Account') !== (value.accountId !== null) || !day(value.validFrom) || !text(value.reason, 1000)
    || !(value.status === 'Proposed' || value.status === 'Approved' || value.status === 'Rejected' || value.status === 'Superseded') || !version(value.version)
    || !isBoundUuid(value.proposedByUserId) || !isInstant(value.proposedAtUtc)
    || (value.accountId === null ? value.accountVerified !== null : typeof value.accountVerified !== 'boolean')) return null
  const decided = value.status !== 'Proposed'
  if (decided ? !isBoundUuid(value.decidedByUserId) || !isInstant(value.decidedAtUtc) || value.decidedByUserId === value.proposedByUserId
    : value.decidedByUserId !== null || value.decidedAtUtc !== null || value.decisionNote !== null) return null
  if (!(value.decisionNote === null || text(value.decisionNote, 1000))) return null
  return value as unknown as ProductAccountRule
}

/** Fails closed: the four roles exactly once in order, every rule of this product, the counter a whole number. */
export function decodeProductAccounts(value: unknown, productId: string): ProductAccounts | null {
  if (!object(value) || !exact(value, ['productId', 'day', 'roles', 'rules', 'unverifiedAccountCount']) || value.productId !== productId
    || !day(value.day) || !Array.isArray(value.roles) || !Array.isArray(value.rules)
    || !Number.isSafeInteger(value.unverifiedAccountCount) || (value.unverifiedAccountCount as number) < 0) return null
  const roles: ProductAccountRoleAnswer[] = []
  for (const raw of value.roles) { const decoded = decodeRole(raw); if (decoded === null) return null; roles.push(decoded) }
  if (roles.map((item) => item.role).join(',') !== ACCOUNT_ROLES.join(',')) return null
  const rules: ProductAccountRule[] = []
  for (const raw of value.rules) { const decoded = decodeRule(raw, productId); if (decoded === null) return null; rules.push(decoded) }
  return { productId, day: value.day, roles, rules, unverifiedAccountCount: value.unverifiedAccountCount as number }
}
