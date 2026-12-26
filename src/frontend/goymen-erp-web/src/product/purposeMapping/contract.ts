import { isBoundUuid } from '../wireGuards'
import {
  ROLE_KEYS, allowedClasses, decodeProposal, purposeVersion, samePurposeId, type PurchaseClass, type PurchasePurpose, type PurposeProposal,
  type PurposeRoles, type WorkCenter,
} from '../purposeProfile/contract'

/**
 * Z-01 bulk mapping + capacity list (V6 2.3): producible draft/active cards in ordinal code pages. The list only reads; a
 * bulk change is the card panel's own proposal (op 8) and decision (op 9), one per card. Accounts and quantities are other
 * modules' reads and are shown as "okunamadı" until they answer, never as zero.
 */
export const MAPPING_SOURCE = 'product.purpose-mapping.v1'
export const MAPPING_PAGE_SIZE = 50
export const MISSING_KEYS = ['defaultPurchasePurpose', 'workCenters'] as const
export type MissingKey = (typeof MISSING_KEYS)[number]
export interface MappingRow {
  readonly productId: string
  readonly code: string
  readonly name: string
  readonly productVersion: string
  readonly isDraft: boolean
  readonly roles: PurposeRoles
  readonly profileVersion: string
  readonly boughtForResale: boolean | null
  readonly customerGoodsProcessing: boolean | null
  readonly defaultPurchasePurpose: PurchasePurpose | null
  readonly workCenters: readonly WorkCenter[]
  readonly allowedClasses: readonly PurchaseClass[]
  /** D P2: the full pending proposal (what a bulk approver approves), never only its id. */
  readonly pending: PurposeProposal | null
  readonly missing: readonly MissingKey[]
}
export interface MappingPage { readonly companyId: string; readonly items: readonly MappingRow[]; readonly nextAfter: string | null }

const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const exact = (value: Record<string, unknown>, keys: readonly string[]) => Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const text = (value: unknown, maximum: number): value is string => typeof value === 'string' && value.trim() !== '' && value.length <= maximum
const nullableBool = (value: unknown) => value === null || typeof value === 'boolean'

/** Mirror of ProductPurposeMappingRulesV1.Missing. */
export function mappingMissing(defaultPurchasePurpose: PurchasePurpose | null, workCenterCount: number): MissingKey[] {
  const missing: MissingKey[] = []
  if (defaultPurchasePurpose === null) missing.push('defaultPurchasePurpose')
  if (workCenterCount === 0) missing.push('workCenters')
  return missing
}

function decodeRow(value: unknown): MappingRow | null {
  if (!object(value) || !exact(value, ['productId', 'code', 'name', 'productVersion', 'isDraft', 'roles', 'profileVersion', 'boughtForResale',
    'customerGoodsProcessing', 'defaultPurchasePurpose', 'workCenters', 'allowedClasses', 'pending', 'missing'])) return null
  const roles = value.roles
  if (!isBoundUuid(value.productId) || !text(value.code, 64) || !text(value.name, 250) || !purposeVersion(value.productVersion)
    || value.productVersion === '0' || typeof value.isDraft !== 'boolean' || !object(roles) || !exact(roles, ROLE_KEYS)
    || !ROLE_KEYS.every((key) => nullableBool(roles[key])) || roles.productionOutput !== true || !purposeVersion(value.profileVersion)
    || !nullableBool(value.boughtForResale) || !nullableBool(value.customerGoodsProcessing)
    || !(value.defaultPurchasePurpose === null || value.defaultPurchasePurpose === 1 || value.defaultPurchasePurpose === 2 || value.defaultPurchasePurpose === 3)
    || !Array.isArray(value.workCenters) || !value.workCenters.every((center) => object(center) && exact(center, ['companyId', 'workCenterId'])
      && isBoundUuid(center.companyId) && isBoundUuid(center.workCenterId))
    || !(value.pending === null || decodeProposal(value.pending) !== null) || !Array.isArray(value.allowedClasses) || !Array.isArray(value.missing)) return null
  const unset = value.profileVersion === '0'
  if (unset !== (value.defaultPurchasePurpose === null) || unset && (value.boughtForResale !== null || value.customerGoodsProcessing !== null
    || value.workCenters.length !== 0)) return null
  if (JSON.stringify(value.allowedClasses) !== JSON.stringify(allowedClasses(roles as unknown as PurposeRoles, value.boughtForResale === true))) return null
  if (JSON.stringify(value.missing) !== JSON.stringify(mappingMissing(value.defaultPurchasePurpose as PurchasePurpose | null, value.workCenters.length))) return null
  return value as unknown as MappingRow
}

/** Fails closed: a wrong company, an unordered page, a repeated card or a cursor that is not the last code is malformed. */
export function decodeMappingPage(value: unknown, companyId: string, after: string | null): MappingPage | null {
  if (!object(value) || !exact(value, ['companyId', 'items', 'nextAfter', 'sourceVersion']) || value.sourceVersion !== MAPPING_SOURCE
    || !isBoundUuid(value.companyId) || !samePurposeId(value.companyId, companyId) || !Array.isArray(value.items)
    || value.items.length > 100) return null
  const items: MappingRow[] = []
  for (const raw of value.items) { const row = decodeRow(raw); if (row === null) return null; items.push(row) }
  const codes = items.map((row) => row.code)
  for (let index = 0; index < codes.length; index++) {
    const previous = index === 0 ? after : codes[index - 1]
    if (previous !== null && !(previous < codes[index])) return null
  }
  if (value.nextAfter !== null && (items.length === 0 || value.nextAfter !== codes[codes.length - 1])) return null
  return { companyId: value.companyId, items, nextAfter: value.nextAfter as string | null }
}
