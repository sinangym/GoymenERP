/**
 * İP-15 / FNS-D146, FNS-D153 wire contract — paths, bodies and the strict decoders of the fixed asset card routes
 * (`OrganizationFixedAssetEndpoints`, `OrganizationFixedAssetContractsV1.cs`):
 *
 *   GET  /organization/fixed-assets                               -> OrganizationFixedAssetListViewV1
 *   GET  /organization/fixed-assets/choices                       -> OrganizationFixedAssetChoicesViewV1
 *   POST /organization/fixed-assets                               -> 204
 *   POST /organization/fixed-assets/{fixedAssetId}/versions       -> 204
 *
 * The number is the server's (FNS-D153); no depreciation or book value exists (YOL-D3); the acquisition amount is optional text, never a Number. Decoders fail CLOSED: exact keys,
 * one bad row, a repeated id or number invalidates the answer.
 */

import { isUuid } from '../settings/discountLimitContract'

export const FIXED_ASSETS_PATH = '/organization/fixed-assets'
export const FIXED_ASSET_CHOICES_PATH = `${FIXED_ASSETS_PATH}/choices`

export function fixedAssetVersionsPath(fixedAssetId: string): string {
  return `${FIXED_ASSETS_PATH}/${encodeURIComponent(fixedAssetId)}/versions`
}

export const FIXED_ASSET_STATUS = ['InUse', 'Faulty', 'Disposed'] as const
export type FixedAssetStatus = (typeof FIXED_ASSET_STATUS)[number]

export const FIXED_ASSET_PROBLEM = {
  requestInvalid: 'organization_fixed_asset_request_invalid',
  commandMetadataInvalid: 'organization_fixed_asset_command_metadata_invalid',
  reasonRequired: 'organization_fixed_asset_reason_required',
  notFound: 'organization_fixed_asset_not_found',
  locationInvalid: 'organization_fixed_asset_location_invalid',
  classInvalid: 'organization_fixed_asset_class_invalid',
  numberExhausted: 'organization_fixed_asset_number_exhausted',
  moneyProfileUnavailable: 'organization_fixed_asset_money_profile_unavailable',
  idempotencyConflict: 'organization_fixed_asset_idempotency_conflict',
  versionConflict: 'organization_fixed_asset_version_conflict',
  unavailable: 'organization_fixed_asset_unavailable',
} as const

export const FIXED_ASSET_STALE_CODES: readonly string[] = [FIXED_ASSET_PROBLEM.versionConflict, FIXED_ASSET_PROBLEM.notFound]

/** Technical bounds mirrored from `OrganizationFixedAssetInputLimitsV1` (storage shape, not policy). */
export const FIXED_ASSET_INPUT = {
  nameMaximumLength: 200,
  custodianMaximumLength: 200,
  serialNumberMaximumLength: 100,
  mikroCodeMaximumLength: 64,
  reasonMaximumLength: 4000,
  amountMaximumLength: 64,
} as const

export interface FixedAsset {
  readonly id: string
  readonly number: string
  readonly name: string
  readonly locationId: string
  readonly locationCode: string
  readonly locationName: string
  readonly classId: string | null
  readonly custodian: string | null
  readonly serialNumber: string | null
  readonly mikroCode: string | null
  readonly status: FixedAssetStatus
  readonly acquiredOn: string | null
  readonly acquisitionAmount: string | null
  readonly acquisitionCurrencyId: string | null
  readonly acquisitionCurrencyCode: string | null
  readonly version: string
  readonly recordedBy: string
  readonly recordedAtUtc: string
}

export interface FixedAssetChoice {
  readonly id: string
  readonly code: string
  readonly name: string
}

export interface FixedAssetChoices {
  readonly locations: readonly FixedAssetChoice[]
  readonly classesAvailable: boolean
  readonly classes: readonly FixedAssetChoice[]
  readonly currencies: readonly FixedAssetChoice[]
}

export interface CreateFixedAssetBody {
  readonly name: string
  readonly locationId: string
  readonly classId: string | null
  readonly custodian: string | null
  readonly serialNumber: string | null
  readonly mikroCode: string | null
  readonly reason: string
  readonly acquiredOn: string | null
  readonly acquisitionAmount: string | null
  readonly acquisitionCurrencyId: string | null
}

export interface RecordFixedAssetBody extends CreateFixedAssetBody {
  readonly expectedVersion: string
  readonly status: FixedAssetStatus
}

const NUMBER = /^DMB-[0-9]{6}$/
const DATE_ONLY = /^\d{4}-\d{2}-\d{2}$/
const AMOUNT = /^[0-9]+(\.[0-9]+)?$/
const CURRENCY_CODE = /^[A-Z]{3}$/
const POSITIVE_VERSION = /^[1-9][0-9]*$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/

const ROW_FIELDS = ['id', 'number', 'name', 'locationId', 'locationCode', 'locationName', 'classId', 'custodian',
  'serialNumber', 'mikroCode', 'status', 'acquiredOn', 'acquisitionAmount', 'acquisitionCurrencyId', 'acquisitionCurrencyCode',
  'version', 'recordedBy', 'recordedAtUtc'] as const
const CHOICE_FIELDS = ['id', 'code', 'name'] as const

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

function isOptionalText(value: unknown, maximum: number): value is string | null {
  return value === null || isText(value, maximum)
}

/** A text field as the server stores it: trimmed; empty becomes null for optional fields. */
export function normalizeFixedAssetText(text: string, maximum: number, required: boolean): string | null | undefined {
  const trimmed = text.trim()
  if (trimmed.length === 0) return required ? undefined : null
  return trimmed.length > maximum || CONTROL.test(trimmed) ? undefined : trimmed
}

function isDateOnly(value: unknown): value is string {
  if (typeof value !== 'string' || !DATE_ONLY.test(value)) return false
  const parsed = new Date(`${value}T00:00:00Z`)
  return !Number.isNaN(parsed.getTime()) && parsed.toISOString().slice(0, 10) === value
}

/** A positive plain decimal text as the server accepts it; never converted to a Number (money stays text). */
export function isFixedAssetAmount(value: unknown): value is string {
  return typeof value === 'string' && value.length <= FIXED_ASSET_INPUT.amountMaximumLength && AMOUNT.test(value) && /[1-9]/.test(value)
}

function decodeRow(raw: unknown): FixedAsset | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ROW_FIELDS)) return null
  const r = raw
  if (!isGuid(r.id) || typeof r.number !== 'string' || !NUMBER.test(r.number)) return null
  if (!isText(r.name, FIXED_ASSET_INPUT.nameMaximumLength) || !isGuid(r.locationId)) return null
  if (!isText(r.locationCode, 64) || !isText(r.locationName, 200)) return null
  if (r.classId !== null && !isGuid(r.classId)) return null
  if (!isOptionalText(r.custodian, FIXED_ASSET_INPUT.custodianMaximumLength)) return null
  if (!isOptionalText(r.serialNumber, FIXED_ASSET_INPUT.serialNumberMaximumLength)) return null
  if (!isOptionalText(r.mikroCode, FIXED_ASSET_INPUT.mikroCodeMaximumLength)) return null
  if (!FIXED_ASSET_STATUS.includes(r.status as FixedAssetStatus)) return null
  if (r.acquiredOn !== null && !isDateOnly(r.acquiredOn)) return null
  const hasAmount = r.acquisitionAmount !== null
  if (hasAmount) {
    if (!isFixedAssetAmount(r.acquisitionAmount) || !isGuid(r.acquisitionCurrencyId) || r.acquiredOn === null) return null
    if (typeof r.acquisitionCurrencyCode !== 'string' || !CURRENCY_CODE.test(r.acquisitionCurrencyCode)) return null
  } else if (r.acquisitionCurrencyId !== null || r.acquisitionCurrencyCode !== null) return null
  if (typeof r.version !== 'string' || !POSITIVE_VERSION.test(r.version)) return null
  if (typeof r.recordedBy !== 'string' || r.recordedBy.trim().length === 0) return null
  if (typeof r.recordedAtUtc !== 'string' || !INSTANT.test(r.recordedAtUtc) || Number.isNaN(Date.parse(r.recordedAtUtc))) return null
  return {
    id: r.id.toLowerCase(),
    number: r.number,
    name: r.name,
    locationId: r.locationId.toLowerCase(),
    locationCode: r.locationCode,
    locationName: r.locationName,
    classId: typeof r.classId === 'string' ? r.classId.toLowerCase() : null,
    custodian: r.custodian,
    serialNumber: r.serialNumber,
    mikroCode: r.mikroCode,
    status: r.status as FixedAssetStatus,
    acquiredOn: r.acquiredOn as string | null,
    acquisitionAmount: r.acquisitionAmount as string | null,
    acquisitionCurrencyId: typeof r.acquisitionCurrencyId === 'string' ? r.acquisitionCurrencyId.toLowerCase() : null,
    acquisitionCurrencyCode: r.acquisitionCurrencyCode as string | null,
    version: r.version,
    recordedBy: r.recordedBy,
    recordedAtUtc: r.recordedAtUtc,
  }
}

export function decodeFixedAssetList(raw: unknown): readonly FixedAsset[] | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['fixedAssets']) || !Array.isArray(raw.fixedAssets)) return null
  const rows: FixedAsset[] = []
  const ids = new Set<string>()
  const numbers = new Set<string>()
  for (const item of raw.fixedAssets) {
    const row = decodeRow(item)
    if (row === null || ids.has(row.id) || numbers.has(row.number)) return null
    ids.add(row.id)
    numbers.add(row.number)
    rows.push(row)
  }
  return rows
}

function decodeChoices(raw: unknown): FixedAssetChoice[] | null {
  if (!Array.isArray(raw)) return null
  const out: FixedAssetChoice[] = []
  const ids = new Set<string>()
  for (const item of raw) {
    if (!isRecord(item) || !hasExactKeys(item, CHOICE_FIELDS) || !isGuid(item.id)) return null
    if (!isText(item.code, 64) || !isText(item.name, 200) || ids.has(item.id.toLowerCase())) return null
    ids.add(item.id.toLowerCase())
    out.push({ id: item.id.toLowerCase(), code: item.code, name: item.name })
  }
  return out
}

export function decodeFixedAssetChoices(raw: unknown): FixedAssetChoices | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['locations', 'classesAvailable', 'classes', 'currencies'])) return null
  const locations = decodeChoices(raw.locations)
  const classes = decodeChoices(raw.classes)
  const currencies = decodeChoices(raw.currencies)
  if (locations === null || classes === null || currencies === null || typeof raw.classesAvailable !== 'boolean') return null
  if (!raw.classesAvailable && classes.length > 0) return null
  if (currencies.some((currency) => !CURRENCY_CODE.test(currency.code))) return null
  return { locations, classesAvailable: raw.classesAvailable, classes, currencies }
}
