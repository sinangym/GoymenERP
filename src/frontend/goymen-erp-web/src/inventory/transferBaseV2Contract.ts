import { isTransferGuid as guid, isTransferVersion as version, isTransferInstant as instant } from './transferContract'
import { decodeInventoryLabelPhysicalV2, type InventoryLabelPhysicalV2 } from './labelPhysicalContractV2'

export const baseObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
export const baseExact = (value: Record<string, unknown>, fields: readonly string[]) => Object.keys(value).length === fields.length && fields.every(field => Object.hasOwn(value, field))
export const baseQuantity = (value: unknown): value is string => typeof value === 'string' && /^(0|[1-9][0-9]*)([.][0-9]{0,17}[1-9])?$/.test(value) && value.replace('.', '').length <= 29
export interface BaseTransferBucket { readonly sequence: number; readonly block: 'Free' | 'Blocked'; readonly dispatchedQuantity: string; readonly acceptedQuantity: string; readonly remainingTransitQuantity: string }
export interface BaseTransferAcceptance { readonly sequence: number; readonly acceptedAtUtc: string; readonly acceptedQuantity: string; readonly receiptDocumentId: string; readonly receiptDocumentLineId: string; readonly labelVersionAfterAcceptance: string }
export interface BaseTransferLine {
  readonly lineId: string; readonly labelId: string; readonly expectedLabelVersion: string; readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: string;
  readonly quantityScale: number; readonly plannedQuantity: string; readonly dispatchedQuantity: string | null; readonly acceptedQuantity: string;
  readonly remainingTransitQuantity: string | null; readonly status: string; readonly buckets?: readonly BaseTransferBucket[]; readonly acceptances?: readonly BaseTransferAcceptance[]
}
export interface BaseTransfer {
  readonly transferId: string; readonly companyId: string; readonly version: string; readonly status: string;
  readonly sourceLocationId: string; readonly sourceCustodianKind: 'Company' | 'Counterparty'; readonly sourceCustodianId: string;
  readonly destinationLocationId: string; readonly destinationCustodianKind: 'Company' | 'Counterparty'; readonly destinationCustodianId: string;
  readonly plannedAtUtc: string; readonly dispatchedAtUtc: string | null; readonly lines: readonly BaseTransferLine[]
}
const lineFields = ['lineId','labelId','expectedLabelVersion','unitId','unitProfileId','unitProfileVersion','quantityScale','plannedQuantity','dispatchedQuantity','acceptedQuantity','remainingTransitQuantity','status'] as const
const statuses = ['Planned','InTransit','PartiallyAccepted','Accepted','DispatchCancelled','Closed']
const positive = (value: unknown): value is number => Number.isSafeInteger(value) && (value as number) > 0
const party = (value: unknown) => value === 'Company' || value === 'Counterparty'
export function decodeBaseTransfer(raw: unknown, companyId: string, transferId?: string): BaseTransfer | null {
  if (!baseObject(raw) || !baseExact(raw, ['transferId','companyId','version','status','sourceLocationId','sourceCustodianKind','sourceCustodianId','destinationLocationId','destinationCustodianKind','destinationCustodianId','plannedAtUtc','dispatchedAtUtc','lines'])
    || raw.companyId !== companyId || !guid(raw.transferId) || transferId !== undefined && raw.transferId !== transferId || !version(raw.version)
    || !statuses.includes(String(raw.status)) || !guid(raw.sourceLocationId) || !guid(raw.sourceCustodianId) || !party(raw.sourceCustodianKind)
    || !guid(raw.destinationLocationId) || !guid(raw.destinationCustodianId) || !party(raw.destinationCustodianKind)
    || !instant(raw.plannedAtUtc) || !(raw.dispatchedAtUtc === null || instant(raw.dispatchedAtUtc)) || !Array.isArray(raw.lines) || raw.lines.length < 1 || raw.lines.length > 100) return null
  for (const line of raw.lines) {
    if (!baseObject(line) || !baseExact(line, [...lineFields, ...(Object.hasOwn(line,'buckets') ? ['buckets'] : []), ...(Object.hasOwn(line,'acceptances') ? ['acceptances'] : [])])
      || !guid(line.lineId) || !guid(line.labelId) || !version(line.expectedLabelVersion) || !guid(line.unitId) || !guid(line.unitProfileId) || !version(line.unitProfileVersion)
      || !Number.isInteger(line.quantityScale) || (line.quantityScale as number) < 0 || (line.quantityScale as number) > 28
      || !baseQuantity(line.plannedQuantity) || line.plannedQuantity === '0' || !baseQuantity(line.acceptedQuantity)
      || !(line.dispatchedQuantity === null || baseQuantity(line.dispatchedQuantity)) || !(line.remainingTransitQuantity === null || baseQuantity(line.remainingTransitQuantity))
      || !['Planned','InTransit','PartiallyAccepted','Accepted','DispatchCancelled','WrittenOff'].includes(String(line.status))) return null
    if (Object.hasOwn(line,'buckets') && (!Array.isArray(line.buckets) || !line.buckets.every(bucket => baseObject(bucket)
      && baseExact(bucket,['sequence','block','dispatchedQuantity','acceptedQuantity','remainingTransitQuantity']) && positive(bucket.sequence)
      && (bucket.block === 'Free' || bucket.block === 'Blocked') && baseQuantity(bucket.dispatchedQuantity) && baseQuantity(bucket.acceptedQuantity) && baseQuantity(bucket.remainingTransitQuantity))
      || new Set(line.buckets.map(bucket => bucket.sequence)).size !== line.buckets.length)) return null
    if (Object.hasOwn(line,'acceptances') && (!Array.isArray(line.acceptances) || !line.acceptances.every(receipt => baseObject(receipt)
      && baseExact(receipt,['sequence','acceptedAtUtc','acceptedQuantity','receiptDocumentId','receiptDocumentLineId','labelVersionAfterAcceptance']) && positive(receipt.sequence)
      && instant(receipt.acceptedAtUtc) && baseQuantity(receipt.acceptedQuantity) && guid(receipt.receiptDocumentId) && guid(receipt.receiptDocumentLineId) && version(receipt.labelVersionAfterAcceptance))
      || new Set(line.acceptances.map(receipt => receipt.sequence)).size !== line.acceptances.length)) return null
  }
  return new Set(raw.lines.map(line => line.lineId)).size === raw.lines.length ? raw as unknown as BaseTransfer : null
}
export interface BasePlanCandidate { readonly physical: InventoryLabelPhysicalV2; readonly hasActiveAllocation: boolean }
export interface BasePlanCandidates { readonly companyId: string; readonly query: string | null; readonly limit: 25; readonly items: readonly BasePlanCandidate[]; readonly searchWindowFull: boolean }
export function decodeBasePlanCandidates(raw: unknown, company: string, query: string | null): BasePlanCandidates | null {
  if (!baseObject(raw) || !baseExact(raw,['companyId','query','limit','items','searchWindowFull']) || raw.companyId !== company || raw.query !== query || raw.limit !== 25
    || !Array.isArray(raw.items) || raw.items.length > 25 || typeof raw.searchWindowFull !== 'boolean' || raw.searchWindowFull && raw.items.length !== 25) return null
  const items: BasePlanCandidate[] = []
  for (const item of raw.items) {
    if (!baseObject(item) || !baseExact(item,['physical','hasActiveAllocation']) || !baseObject(item.physical) || typeof item.hasActiveAllocation !== 'boolean' || !guid(item.physical.labelId)) return null
    const physical = decodeInventoryLabelPhysicalV2(item.physical, company, item.physical.labelId)
    if (physical === null || physical.quantityKind !== 'BaseUnit' || physical.costStatus !== 'NotProjected') return null
    items.push({ physical, hasActiveAllocation: item.hasActiveAllocation })
  }
  return new Set(items.map(item => item.physical.labelId)).size === items.length ? { companyId: company, query, limit: 25, items, searchWindowFull: raw.searchWindowFull } : null
}
export interface BasePlanRequest {
  readonly transferId: string; readonly sourceLocationId: string; readonly sourceCustodianKind: 'Company' | 'Counterparty'; readonly sourceCustodianId: string;
  readonly destinationLocationId: string; readonly destinationCustodianKind: 'Company' | 'Counterparty'; readonly destinationCustodianId: string; readonly plannedAtUtc: string;
  readonly lines: readonly { readonly lineId: string; readonly labelId: string; readonly expectedLabelVersion: string; readonly plannedQuantity: string }[]
}
export function isBasePlanRequest(raw: unknown): raw is BasePlanRequest {
  return baseObject(raw) && baseExact(raw,['transferId','sourceLocationId','sourceCustodianKind','sourceCustodianId','destinationLocationId','destinationCustodianKind','destinationCustodianId','plannedAtUtc','lines'])
    && guid(raw.transferId) && guid(raw.sourceLocationId) && party(raw.sourceCustodianKind) && guid(raw.sourceCustodianId)
    && guid(raw.destinationLocationId) && party(raw.destinationCustodianKind) && guid(raw.destinationCustodianId) && instant(raw.plannedAtUtc)
    && Array.isArray(raw.lines) && raw.lines.length > 0 && raw.lines.length <= 100 && raw.lines.every(line => baseObject(line)
      && baseExact(line,['lineId','labelId','expectedLabelVersion','plannedQuantity']) && guid(line.lineId) && guid(line.labelId) && version(line.expectedLabelVersion) && baseQuantity(line.plannedQuantity) && line.plannedQuantity !== '0')
}
