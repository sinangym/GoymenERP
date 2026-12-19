/**
 * İP-15 / FNS-D142 wire contract (Sinan #1189 7874130749) — paths, bodies and strict decoders of the employee list routes
 * (`OrganizationEmployeeEndpoints`, `OrganizationEmployeeContractsV1.cs`):
 *
 *   GET  /organization/employees                        -> OrganizationEmployeeListViewV1
 *   GET  /organization/employees/user-choices?query=    -> OrganizationEmployeeUserChoicesViewV1
 *   POST /organization/employees                        -> 204
 *   POST /organization/employees/{employeeId}/versions  -> 204
 *
 * Minimal personal data: code, name, optional ERP user link, active. Decoders fail CLOSED: exact keys, one bad row, a
 * repeated id or code invalidates the answer.
 */

import { isUuid } from '../settings/discountLimitContract'

export const EMPLOYEES_PATH = '/organization/employees'
export const EMPLOYEE_USER_CHOICES_PATH = `${EMPLOYEES_PATH}/user-choices`

export function employeeVersionsPath(employeeId: string): string {
  return `${EMPLOYEES_PATH}/${encodeURIComponent(employeeId)}/versions`
}

export function employeeUserChoicesPath(query: string): string {
  const trimmed = query.trim()
  return trimmed.length === 0 ? EMPLOYEE_USER_CHOICES_PATH : `${EMPLOYEE_USER_CHOICES_PATH}?query=${encodeURIComponent(trimmed)}`
}

export const EMPLOYEE_PROBLEM = {
  requestInvalid: 'organization_employee_request_invalid',
  commandMetadataInvalid: 'organization_employee_command_metadata_invalid',
  reasonRequired: 'organization_employee_reason_required',
  codeConflict: 'organization_employee_code_conflict',
  notFound: 'organization_employee_not_found',
  userInvalid: 'organization_employee_user_invalid',
  userAlreadyLinked: 'organization_employee_user_already_linked',
  idempotencyConflict: 'organization_employee_idempotency_conflict',
  versionConflict: 'organization_employee_version_conflict',
  unavailable: 'organization_employee_unavailable',
} as const

export const EMPLOYEE_STALE_CODES: readonly string[] = [EMPLOYEE_PROBLEM.versionConflict, EMPLOYEE_PROBLEM.notFound]

/** Technical bounds mirrored from `OrganizationEmployeeInputLimitsV1` (storage shape, not policy). */
export const EMPLOYEE_INPUT = {
  codeMaximumLength: 32,
  nameMaximumLength: 200,
  reasonMaximumLength: 4000,
  userQueryMaximumLength: 100,
} as const

export interface Employee {
  readonly id: string
  readonly code: string
  readonly name: string
  readonly userId: string | null
  readonly userDisplayName: string | null
  readonly active: boolean
  readonly version: string
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

export interface EmployeeUserChoice {
  readonly id: string
  readonly displayName: string
}

export interface EmployeeUserChoices {
  readonly users: readonly EmployeeUserChoice[]
  readonly hasMore: boolean
}

export interface CreateEmployeeBody {
  readonly code: string
  readonly name: string
  readonly userId: string | null
  readonly reason: string
}

export interface RecordEmployeeBody {
  readonly expectedVersion: string
  readonly name: string
  readonly userId: string | null
  readonly active: boolean
  readonly reason: string
}

const CODE = /^[A-Z0-9][A-Z0-9._-]{0,31}$/
const POSITIVE_VERSION = /^[1-9][0-9]*$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/

const ROW_FIELDS = ['id', 'code', 'name', 'userId', 'userDisplayName', 'active', 'version', 'recordedBy', 'recordedAtUtc'] as const
const USER_FIELDS = ['id', 'displayName'] as const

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

function isText(value: unknown, maximum: number): value is string {
  return typeof value === 'string' && value.trim() === value && value.length > 0 && value.length <= maximum && !CONTROL.test(value)
}

/** The code as the server accepts it (upper-case letters, digits, '.', '_', '-', starting with a letter or digit). */
export function isEmployeeCode(value: unknown): value is string {
  return typeof value === 'string' && CODE.test(value)
}

/** A text field as the server stores it: trimmed; `undefined` when empty, too long or holding control characters. */
export function normalizeEmployeeText(text: string, maximum: number): string | undefined {
  const trimmed = text.trim()
  return trimmed.length === 0 || trimmed.length > maximum || CONTROL.test(trimmed) ? undefined : trimmed
}

function decodeRow(raw: unknown): Employee | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ROW_FIELDS)) return null
  const r = raw
  if (!isGuid(r.id) || !isEmployeeCode(r.code) || !isText(r.name, EMPLOYEE_INPUT.nameMaximumLength)) return null
  if (r.userId !== null && !isGuid(r.userId)) return null
  if (r.userDisplayName !== null && (r.userId === null || typeof r.userDisplayName !== 'string' || r.userDisplayName.trim().length === 0)) return null
  if (typeof r.active !== 'boolean') return null
  if (typeof r.version !== 'string' || !POSITIVE_VERSION.test(r.version)) return null
  if (typeof r.recordedBy !== 'string' || r.recordedBy.trim().length === 0) return null
  if (typeof r.recordedAtUtc !== 'string' || !INSTANT.test(r.recordedAtUtc) || Number.isNaN(Date.parse(r.recordedAtUtc))) return null
  return {
    id: r.id.toLowerCase(),
    code: r.code,
    name: r.name,
    userId: typeof r.userId === 'string' ? r.userId.toLowerCase() : null,
    userDisplayName: r.userDisplayName as string | null,
    active: r.active,
    version: r.version,
    recordedBy: r.recordedBy,
    recordedAtUtc: r.recordedAtUtc,
  }
}

export function decodeEmployeeList(raw: unknown): readonly Employee[] | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['employees']) || !Array.isArray(raw.employees)) return null
  const rows: Employee[] = []
  const ids = new Set<string>()
  const codes = new Set<string>()
  for (const item of raw.employees) {
    const row = decodeRow(item)
    if (row === null || ids.has(row.id) || codes.has(row.code)) return null
    ids.add(row.id)
    codes.add(row.code)
    rows.push(row)
  }
  return rows
}

export function decodeEmployeeUserChoices(raw: unknown): EmployeeUserChoices | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['users', 'hasMore']) || !Array.isArray(raw.users) || typeof raw.hasMore !== 'boolean') return null
  const users: EmployeeUserChoice[] = []
  const ids = new Set<string>()
  for (const item of raw.users) {
    if (!isRecord(item) || !hasExactKeys(item, USER_FIELDS) || !isGuid(item.id)) return null
    if (typeof item.displayName !== 'string' || item.displayName.trim().length === 0 || ids.has(item.id.toLowerCase())) return null
    ids.add(item.id.toLowerCase())
    users.push({ id: item.id.toLowerCase(), displayName: item.displayName })
  }
  return { users, hasMore: raw.hasMore }
}
