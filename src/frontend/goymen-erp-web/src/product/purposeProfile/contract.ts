import { isBoundUuid, isInstant } from '../wireGuards'

/**
 * Z-01 (KIM-D152/D153) with decision (a)+(b): the card's existing four product roles are the single source of truth;
 * the profile adds only the customer-goods flag, the default purchase purpose and the work centers. The card never
 * chooses an account, and the allowed classes only say what MAY be chosen on a purchase line.
 */
export const PURPOSE_SOURCE = 'product.purpose-profile.v2'
export const PURPOSE_REASON_MAXIMUM = 1000
export type PurchasePurpose = 1 | 2 | 3
export type PurchaseClass = 1 | 2
export const ROLE_KEYS = ['purchasable', 'sellable', 'productionInput', 'productionOutput'] as const
export type RoleKey = (typeof ROLE_KEYS)[number]
export type PurposeRoles = { readonly [K in RoleKey]: boolean | null }
export interface WorkCenter { readonly companyId: string; readonly workCenterId: string }
export interface PurposeProfile {
  readonly roles: PurposeRoles
  /** Its own flag ("hazır alınıp satılabilir"), never derived; valid only with purchasable and sellable. */
  readonly boughtForResale: boolean
  readonly customerGoodsProcessing: boolean
  readonly defaultPurchasePurpose: PurchasePurpose
  readonly workCenters: readonly WorkCenter[]
}
export interface PurposeProposal {
  readonly proposalId: string
  readonly status: 1
  readonly expectedProfileVersion: string
  readonly profile: PurposeProfile
  readonly proposedBy: string
  readonly proposedInCompanyId: string
  readonly reason: string
  readonly proposedAtUtc: string
  readonly decidedBy: null
  readonly decisionReason: null
  readonly decidedAtUtc: null
}
export interface PurposeView {
  readonly companyId: string
  readonly productId: string
  readonly productVersion: string
  readonly isDraft: boolean
  readonly roles: PurposeRoles
  readonly derivedRoles: readonly RoleKey[]
  readonly profileVersion: string
  readonly boughtForResale: boolean | null
  readonly customerGoodsProcessing: boolean | null
  readonly defaultPurchasePurpose: PurchasePurpose | null
  readonly workCenters: readonly WorkCenter[]
  readonly allowedClasses: readonly PurchaseClass[]
  readonly updatedAtUtc: string | null
  readonly pending: PurposeProposal | null
  readonly sourceVersion: string
}
export interface ProposeRequest {
  readonly proposalId: string
  readonly expectedProductVersion: string
  readonly expectedProfileVersion: string
  readonly roles: { readonly [K in RoleKey]: boolean }
  readonly boughtForResale: boolean
  readonly customerGoodsProcessing: boolean
  readonly defaultPurchasePurpose: PurchasePurpose
  readonly workCenters: readonly WorkCenter[]
  readonly reason: string
}
export interface DecideRequest { readonly decision: 1 | 2; readonly reason: string }
export interface PurposeMutation { readonly profile: PurposeView; readonly isReplay: boolean; readonly originalCorrelationId: string }

const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const exact = (value: Record<string, unknown>, keys: readonly string[]) => Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
export const samePurposeId = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()
export const purposeVersion = (value: unknown): value is string => typeof value === 'string' && /^(0|[1-9]\d{0,18})$/.test(value) && BigInt(value) <= 9_223_372_036_854_775_807n
const utc = (value: unknown): value is string => isInstant(value) && /(Z|\+00:00)$/.test(value)
const purpose = (value: unknown): value is PurchasePurpose => value === 1 || value === 2 || value === 3
const nullableBool = (value: unknown) => value === null || typeof value === 'boolean'

/** THE one derivation (mirror of ProductPurchaseClassesV1.Allowed): ProductionInput → Production; resale flag (with purchasable ∧ sellable) → Trade. */
export function allowedClasses(roles: PurposeRoles, boughtForResale: boolean): PurchaseClass[] {
  const classes: PurchaseClass[] = []
  if (roles.productionInput === true) classes.push(1)
  if (boughtForResale && roles.purchasable === true && roles.sellable === true) classes.push(2)
  return classes
}

/** Mirrors ProductPurposeProfileRulesV1 for a proposal (every role named); null means coherent. */
export function purposeRule(profile: PurposeProfile): 'attributeRequired' | 'resaleRequiresPurchasableAndSellable' | 'purposeMismatch' | 'workCenterRequiresManufacturing' | 'invalid' | null {
  const { roles, defaultPurchasePurpose, workCenters } = profile
  if (!purpose(defaultPurchasePurpose) || ROLE_KEYS.some((key) => typeof roles[key] !== 'boolean')
    || workCenters.some((center) => !isBoundUuid(center.companyId) || !isBoundUuid(center.workCenterId))) return 'invalid'
  if (ROLE_KEYS.every((key) => roles[key] === false) && !profile.customerGoodsProcessing && !profile.boughtForResale) return 'attributeRequired'
  if (profile.boughtForResale && (roles.purchasable !== true || roles.sellable !== true)) return 'resaleRequiresPurchasableAndSellable'
  const allowed = allowedClasses(roles, profile.boughtForResale)
  if ((defaultPurchasePurpose === 1 && !allowed.includes(1)) || (defaultPurchasePurpose === 2 && !allowed.includes(2))) return 'purposeMismatch'
  if (workCenters.length > 0 && roles.productionOutput !== true && !profile.customerGoodsProcessing) return 'workCenterRequiresManufacturing'
  return null
}

function decodeRoles(value: unknown): PurposeRoles | null {
  return object(value) && exact(value, ROLE_KEYS) && ROLE_KEYS.every((key) => nullableBool(value[key])) ? value as unknown as PurposeRoles : null
}

function decodeCenters(value: unknown): readonly WorkCenter[] | null {
  return Array.isArray(value) && value.every((center) => object(center) && exact(center, ['companyId', 'workCenterId'])
    && isBoundUuid(center.companyId) && isBoundUuid(center.workCenterId)) ? value as WorkCenter[] : null
}

function decodeProfile(value: unknown): PurposeProfile | null {
  if (!object(value) || !exact(value, ['roles', 'boughtForResale', 'customerGoodsProcessing', 'defaultPurchasePurpose', 'workCenters'])
    || decodeRoles(value.roles) === null || typeof value.boughtForResale !== 'boolean' || typeof value.customerGoodsProcessing !== 'boolean'
    || decodeCenters(value.workCenters) === null) return null
  const profile = value as unknown as PurposeProfile
  return purposeRule(profile) === null ? profile : null
}

/** The pending proposal exactly as the card panel decodes it (also used by the bulk mapping rows). */
export function decodeProposal(value: unknown): PurposeProposal | null {
  if (!object(value) || !exact(value, ['proposalId', 'status', 'expectedProfileVersion', 'profile', 'proposedBy', 'proposedInCompanyId',
    'reason', 'proposedAtUtc', 'decidedBy', 'decisionReason', 'decidedAtUtc'])) return null
  if (!isBoundUuid(value.proposalId) || value.status !== 1 || !purposeVersion(value.expectedProfileVersion) || !isBoundUuid(value.proposedBy)
    || !isBoundUuid(value.proposedInCompanyId) || typeof value.reason !== 'string' || value.reason.trim() === '' || !utc(value.proposedAtUtc)
    || value.decidedBy !== null || value.decisionReason !== null || value.decidedAtUtc !== null || decodeProfile(value.profile) === null) return null
  return value as unknown as PurposeProposal
}

/** No default profile is manufactured: profile version 0 carries no profile values and no time. */
export function decodePurposeView(value: unknown, companyId: string, productId: string): PurposeView | null {
  if (!object(value) || !exact(value, ['companyId', 'productId', 'productVersion', 'isDraft', 'roles', 'derivedRoles', 'profileVersion',
    'boughtForResale', 'customerGoodsProcessing', 'defaultPurchasePurpose', 'workCenters', 'allowedClasses', 'updatedAtUtc', 'pending', 'sourceVersion'])
    || !isBoundUuid(value.companyId) || !samePurposeId(value.companyId, companyId) || !isBoundUuid(value.productId) || !samePurposeId(value.productId, productId)
    || !purposeVersion(value.productVersion) || value.productVersion === '0' || typeof value.isDraft !== 'boolean' || !purposeVersion(value.profileVersion)
    || value.sourceVersion !== PURPOSE_SOURCE || !Array.isArray(value.allowedClasses) || !Array.isArray(value.derivedRoles)
    || !value.derivedRoles.every((key) => (ROLE_KEYS as readonly unknown[]).includes(key)) || decodeCenters(value.workCenters) === null) return null
  const roles = decodeRoles(value.roles)
  if (roles === null || JSON.stringify(value.allowedClasses) !== JSON.stringify(allowedClasses(roles, value.boughtForResale === true))) return null
  if (value.pending !== null && decodeProposal(value.pending) === null) return null
  if (value.profileVersion === '0') {
    if (value.boughtForResale !== null || value.customerGoodsProcessing !== null || value.defaultPurchasePurpose !== null || value.updatedAtUtc !== null
      || (value.workCenters as unknown[]).length !== 0) return null
  } else if (typeof value.boughtForResale !== 'boolean' || typeof value.customerGoodsProcessing !== 'boolean' || !purpose(value.defaultPurchasePurpose) || !utc(value.updatedAtUtc)) return null
  return value as unknown as PurposeView
}

export function decodePurposeMutation(value: unknown, companyId: string, productId: string): PurposeMutation | null {
  if (!object(value) || !exact(value, ['profile', 'isReplay', 'originalCorrelationId']) || typeof value.isReplay !== 'boolean'
    || typeof value.originalCorrelationId !== 'string' || value.originalCorrelationId.trim() === '' || value.originalCorrelationId.length > 128) return null
  const view = decodePurposeView(value.profile, companyId, productId)
  return view === null ? null : { profile: view, isReplay: value.isReplay, originalCorrelationId: value.originalCorrelationId }
}
