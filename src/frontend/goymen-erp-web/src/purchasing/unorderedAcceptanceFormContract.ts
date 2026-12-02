import { hasExactKeys } from '../finance/wireShape'
import { unorderedGuid, decodeRecordUnorderedAcceptance, type RecordUnorderedAcceptance } from './unorderedAcceptanceContract'
import { parseQuantityInput } from '../sales/wirePrimitives'
import type { ProductPurchaseCandidate } from './contract'
import type { DocumentRow } from '../documents/contract'
export interface UnorderedSupplier {
  readonly partyId: string
  readonly companyAccountId: string
  readonly companyId: string
  readonly code: string
  readonly name: string
  readonly partyVersion: string
  readonly accountVersion: string
}
export interface UnorderedService {
  readonly serviceTypeId: string
  readonly code: string
  readonly name: string
  readonly serviceTypeVersion: string
}
export interface UnorderedUnit {
  readonly unitId: string
  readonly code: string
  readonly dimensionCode: string
  readonly isKilogram: boolean
  readonly profileId: string
  readonly profileVersion: string
  readonly scale: number
}
export interface UnorderedFormPage<T> {
  readonly items: readonly T[]
  readonly searchWindowFull: boolean
}
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const text = (v: unknown): v is string => typeof v === 'string' && v === v.trim() && v.length > 0 && !/[\u0000-\u001f\u007f]/.test(v)
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9][0-9]*$/.test(v) && v.length <= 19 && BigInt(v) <= 9223372036854775807n
export function unorderedSafeVersion(v: string): number | null { return version(v) && BigInt(v) <= BigInt(Number.MAX_SAFE_INTEGER) ? Number(v) : null; }
function page<T>(v: unknown, decode: (v: unknown) => T | null, key: (v: T) => string): UnorderedFormPage<T> | null {
  if (!object(v) || !hasExactKeys(v, ['items', 'searchWindowFull']) || !Array.isArray(v.items) || v.items.length > 25 || typeof v.searchWindowFull !== 'boolean')
    return null
  const items = v.items.map(decode)
  if (items.some(item => item === null))
    return null
  const valid = items as T[]
  return new Set(valid.map(item => key(item).toLowerCase())).size !== valid.length ? null : { items: valid, searchWindowFull: v.searchWindowFull }
}
export function decodeUnorderedSuppliers(value: unknown, company: string) {
  return page<UnorderedSupplier>(value, item => {
    if (!object(item)
      || !hasExactKeys(item, ['partyId', 'companyAccountId', 'companyId', 'code', 'name', 'partyVersion', 'accountVersion'])
      || !unorderedGuid(item.partyId) || !unorderedGuid(item.companyAccountId) || !unorderedGuid(item.companyId)
      || item.companyId.toLowerCase() !== company.toLowerCase()
      || !text(item.code) || !text(item.name) || !version(item.partyVersion) || !version(item.accountVersion)) {
      return null
    }
    return item as unknown as UnorderedSupplier
  }, item => item.companyAccountId)
}

export function decodeUnorderedServices(value: unknown) {
  return page<UnorderedService>(value, item => {
    if (!object(item) || !hasExactKeys(item, ['serviceTypeId', 'code', 'name', 'serviceTypeVersion'])
      || !unorderedGuid(item.serviceTypeId) || !text(item.code) || !text(item.name) || !version(item.serviceTypeVersion)) {
      return null
    }
    return item as unknown as UnorderedService
  }, item => item.serviceTypeId)
}

export function decodeUnorderedUnits(value: unknown) {
  return page<UnorderedUnit>(value, item => {
    if (!object(item)
      || !hasExactKeys(item, ['unitId', 'code', 'dimensionCode', 'isKilogram', 'profileId', 'profileVersion', 'scale'])
      || !unorderedGuid(item.unitId) || !text(item.code) || !text(item.dimensionCode)
      || typeof item.isKilogram !== 'boolean' || !unorderedGuid(item.profileId) || !version(item.profileVersion)
      || typeof item.scale !== 'number' || !Number.isInteger(item.scale) || item.scale < 0 || item.scale > 6
      || item.isKilogram && item.scale > 3) {
      return null
    }
    return item as unknown as UnorderedUnit
  }, item => item.unitId)
}

/** An explicitly entered UTC time; never infer business date or use the browser's local zone/clock. */
export function unorderedOccurredUtc(value: string): string | null {
  const match = /^(\d{4}-\d{2}-\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,7}))?)?$/.exec(value)
  return match === null ? null : `${match[1]}T${match[2]}:${match[3]}:${match[4] ?? '00'}${match[5] ? '.' + match[5] : ''}Z`
}
export interface UnorderedFormSelection {
  readonly supplier: UnorderedSupplier
  readonly subject: {
    readonly kind: 'Goods'
    readonly product: ProductPurchaseCandidate
  } | {
    readonly kind: 'Service'
    readonly service: UnorderedService
  }
  readonly unit: UnorderedUnit
  readonly document: DocumentRow
  readonly sourceLineId: string
  readonly quantity: string
  readonly occurredUtc: string
  readonly businessDate: string
  readonly reason: string
}
export function buildUnorderedAcceptance(selection: UnorderedFormSelection, acceptanceId: string, lineId: string): RecordUnorderedAcceptance | null {
  const quantity = parseQuantityInput(selection.quantity), profileVersion = unorderedSafeVersion(selection.unit.profileVersion), occurred = unorderedOccurredUtc(selection.occurredUtc)
  if (!quantity.ok || profileVersion === null || occurred === null || selection.document.companyId.toLowerCase() !== selection.supplier.companyId.toLowerCase()
    || selection.document.ownerKind !== 'counterparty.party' || selection.document.ownerId.toLowerCase() !== selection.supplier.partyId.toLowerCase()
    || selection.document.scanState !== 'Clean' || !selection.document.downloadable)
    return null
  const subject = selection.subject.kind === 'Goods' ? { kind: 'Goods' as const, productId: selection.subject.product.productId, productVersion: selection.subject.product.productVersion }
    : { kind: 'Service' as const, serviceTypeId: selection.subject.service.serviceTypeId, serviceTypeVersion: selection.subject.service.serviceTypeVersion }
  if (selection.subject.kind === 'Goods' && (selection.subject.product.unitId.toLowerCase() !== selection.unit.unitId.toLowerCase()
    || selection.subject.product.profileId.toLowerCase() !== selection.unit.profileId.toLowerCase() || selection.subject.product.profileVersion !== selection.unit.profileVersion))
    return null
  return decodeRecordUnorderedAcceptance({
    businessDate: selection.businessDate, reason: selection.reason.trim() === '' ? null : selection.reason,
    occurrence: {
      acceptanceId, acceptanceLineId: lineId, expectedVersion: '0', supplierPartyId: selection.supplier.partyId, companyAccountId: selection.supplier.companyAccountId,
      expectedPartyVersion: selection.supplier.partyVersion, expectedAccountVersion: selection.supplier.accountVersion, subject, unitId: selection.unit.unitId,
      unitProfile: { profileId: selection.unit.profileId, version: profileVersion }, acceptedQuantity: quantity.value, occurredAtUtc: occurred,
      evidence: { documentId: selection.document.id, documentVersion: selection.document.versionNo, sha256: selection.document.sha256, sourceLineId: selection.sourceLineId.trim() }, controlEvidence: []
    }
  })
}
