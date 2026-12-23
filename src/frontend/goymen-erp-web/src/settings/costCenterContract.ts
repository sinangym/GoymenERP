/**
 * İP-15 / FNS-D145 wire contract — the paths, request bodies and strict runtime decoder of the company's two-level cost
 * centers (`SettingsCostCenterEndpoints`, `SettingsCostCentersV1.cs`):
 *
 *   GET  /settings/cost-centers                              -> SettingsCostCenterListViewV1
 *   POST /settings/cost-centers                              -> 204
 *   POST /settings/cost-centers/{costCenterId}/versions      -> 204
 *
 * Nothing is seeded: the list starts empty and the screen suggests no department or line. The decoder fails CLOSED: keys
 * must match the contract exactly, a department has no parent, a line's parent is a department listed before it, and one
 * bad row or a repeated id or code invalidates the whole answer.
 */

import { isUuid } from './discountLimitContract'
import { REFERENCE_LIST_INPUT, isReferenceListCode, normalizeReferenceListName } from './referenceListContract'

export const COST_CENTERS_PATH = '/settings/cost-centers'

export function costCenterVersionsPath(costCenterId: string): string {
  return `${COST_CENTERS_PATH}/${encodeURIComponent(costCenterId)}/versions`
}

export const COST_CENTER_LEVEL = { department: 'Department', line: 'Line' } as const
export type CostCenterLevel = (typeof COST_CENTER_LEVEL)[keyof typeof COST_CENTER_LEVEL]

/** FNS-D145: the seven department kinds (`SettingsCostCenterDepartmentKindsV1.All`); a line carries none of its own. */
export const COST_CENTER_DEPARTMENT_KINDS = [
  'Production',
  'Warehouse',
  'Sales',
  'Purchasing',
  'FinanceAccounting',
  'Management',
  'Maintenance',
] as const
export type CostCenterDepartmentKind = (typeof COST_CENTER_DEPARTMENT_KINDS)[number]

export function isCostCenterDepartmentKind(value: unknown): value is CostCenterDepartmentKind {
  return typeof value === 'string' && (COST_CENTER_DEPARTMENT_KINDS as readonly string[]).includes(value)
}

/** The stable problem codes the screen distinguishes (`SettingsCostCenterProblemCodesV1`); others are a generic refusal. */
export const COST_CENTER_PROBLEM = {
  requestInvalid: 'settings_cost_center_request_invalid',
  commandMetadataInvalid: 'settings_cost_center_command_metadata_invalid',
  reasonRequired: 'settings_cost_center_reason_required',
  reasonTooLong: 'settings_cost_center_reason_too_long',
  codeConflict: 'settings_cost_center_code_conflict',
  notFound: 'settings_cost_center_not_found',
  parentInvalid: 'settings_cost_center_parent_invalid',
  parentInactive: 'settings_cost_center_parent_inactive',
  hasActiveLines: 'settings_cost_center_has_active_lines',
  idempotencyConflict: 'settings_cost_center_idempotency_conflict',
  versionConflict: 'settings_cost_center_version_conflict',
  providerUnavailable: 'settings_provider_unavailable',
  profileInvalid: 'settings_profile_invalid',
  accessDenied: 'settings_access_denied',
} as const

/** Refusals after which the screen's copy is stale: the form closes and the list is read again. */
export const COST_CENTER_STALE_CODES: readonly string[] = [COST_CENTER_PROBLEM.versionConflict, COST_CENTER_PROBLEM.notFound]

/** Technical bounds mirrored from the server (storage shape, not business policy). */
export const COST_CENTER_INPUT = REFERENCE_LIST_INPUT

export interface CostCenter {
  readonly id: string
  readonly level: CostCenterLevel
  /** One of the seven kinds for a department; null for a line. */
  readonly departmentKind: CostCenterDepartmentKind | null
  /** Null for a department; the department's id for a line. */
  readonly parentId: string | null
  readonly code: string
  readonly name: string
  readonly active: boolean
  /** The latest stored version: the next version's expected version. */
  readonly version: string
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

export interface CostCenterListView {
  readonly costCenters: readonly CostCenter[]
}

export interface CreateCostCenterBody {
  readonly level: CostCenterLevel
  readonly departmentKind: CostCenterDepartmentKind | null
  readonly parentId: string | null
  readonly code: string
  readonly name: string
  readonly reason: string
}

export interface RecordCostCenterBody {
  readonly expectedVersion: string
  readonly name: string
  readonly active: boolean
  readonly reason: string
}

const POSITIVE_VERSION = /^[1-9][0-9]*$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const INSTANT_MAXIMUM_LENGTH = 64

const ROW_FIELDS = ['id', 'level', 'departmentKind', 'parentId', 'code', 'name', 'active', 'version', 'recordedBy', 'recordedAtUtc'] as const
const VIEW_FIELDS = ['costCenters'] as const

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, fields: readonly string[]): boolean {
  const keys = Object.keys(value)
  return keys.length === fields.length && fields.every((field) => Object.prototype.hasOwnProperty.call(value, field))
}

function isGuid(value: unknown): value is string {
  return isUuid(value) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(value)
}

function isInstant(value: unknown): value is string {
  return (
    typeof value === 'string' && value.length <= INSTANT_MAXIMUM_LENGTH && INSTANT.test(value) && !Number.isNaN(Date.parse(value))
  )
}

function decodeRow(raw: unknown): CostCenter | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ROW_FIELDS)) return null
  const { id, level, departmentKind, parentId, code, name, active, version, recordedBy, recordedAtUtc } = raw
  if (!isGuid(id) || !isReferenceListCode(code)) return null
  if (level !== COST_CENTER_LEVEL.department && level !== COST_CENTER_LEVEL.line) return null
  if (level === COST_CENTER_LEVEL.department ? parentId !== null : !isGuid(parentId)) return null
  if (level === COST_CENTER_LEVEL.department ? !isCostCenterDepartmentKind(departmentKind) : departmentKind !== null) return null
  if (typeof name !== 'string' || normalizeReferenceListName(name) !== name) return null
  if (typeof active !== 'boolean' || typeof version !== 'string' || !POSITIVE_VERSION.test(version)) return null
  if (typeof recordedBy !== 'string' || recordedBy.trim().length === 0 || !isInstant(recordedAtUtc)) return null
  return {
    id: id.toLowerCase(),
    level,
    departmentKind: isCostCenterDepartmentKind(departmentKind) ? departmentKind : null,
    parentId: typeof parentId === 'string' ? parentId.toLowerCase() : null,
    code,
    name,
    active,
    version,
    recordedBy,
    recordedAtUtc,
  }
}

/** The company's cost centers. A line whose department is not listed before it, a repeated id or code, or one bad row fails. */
export function decodeCostCenterListView(raw: unknown): CostCenterListView | null {
  if (!isRecord(raw) || !hasExactKeys(raw, VIEW_FIELDS) || !Array.isArray(raw.costCenters)) return null
  const decoded: CostCenter[] = []
  const departments = new Set<string>()
  const ids = new Set<string>()
  const codes = new Set<string>()
  for (const item of raw.costCenters) {
    const row = decodeRow(item)
    if (row === null || ids.has(row.id) || codes.has(row.code)) return null
    if (row.parentId !== null && !departments.has(row.parentId)) return null
    if (row.level === COST_CENTER_LEVEL.department) departments.add(row.id)
    ids.add(row.id)
    codes.add(row.code)
    decoded.push(row)
  }
  return { costCenters: decoded }
}
