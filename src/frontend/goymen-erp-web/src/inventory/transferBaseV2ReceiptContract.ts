import { isTransferGuid as guid, isTransferVersion as version } from './transferContract'
import { transferDispatchUtc as instant } from './transferDispatchApi'
import { baseObject as obj, baseExact as exact, baseQuantity as quantity, decodeBaseTransfer, type BaseTransfer } from './transferBaseV2Contract'
export interface BaseBucketSelection { readonly sequence: number; readonly receivedQuantity: string }
export interface BaseReceiptLine {
  readonly documentLineId: string; readonly transferLineId: string; readonly labelId: string; readonly unitId: string; readonly unitProfileId: string;
  readonly unitProfileVersion: string; readonly quantityScale: number; readonly dispatchedQuantity: string; readonly receivedQuantity: string; readonly buckets?: readonly BaseBucketSelection[]
}
export interface BaseReceiptDocument {
  readonly companyId: string; readonly documentId: string; readonly transferId: string; readonly version: string; readonly status: 'Draft' | 'Effective';
  readonly sourceTransferVersion: string; readonly receivedAtUtc: string; readonly lines: readonly BaseReceiptLine[]; readonly createdBy: string; readonly createdAtUtc: string;
  readonly finalizedBy: string | null; readonly finalizedAtUtc: string | null; readonly finalizationReason: string | null; readonly sourceVersion: 'inventory.transfer-receipt-document.v2'
}
export interface BaseReceiptPage { readonly companyId: string; readonly transferId: string; readonly items: readonly BaseReceiptDocument[]; readonly searchWindowFull: boolean; readonly nextCursor: string | null }
const hasControlCharacter = (value: string, includeC1 = false): boolean => [...value].some(character => {
  const code = character.charCodeAt(0)
  return code < 32 || code === 127 || includeC1 && code >= 128 && code <= 159
})
export const baseReceiptReason = (value: unknown): value is string => typeof value === 'string' && value.trim() === value && value.length > 0 && value.length <= 500 && !hasControlCharacter(value, true)
const actor = (value: unknown): value is string => typeof value === 'string' && value.trim() !== '' && value.length <= 128 && !hasControlCharacter(value)
const positive = (value: unknown): value is string => quantity(value) && value !== '0'
export function baseBucketSelections(value: unknown): value is readonly BaseBucketSelection[] {
  return Array.isArray(value) && value.length > 0 && value.every(bucket => obj(bucket) && exact(bucket,['sequence','receivedQuantity'])
    && Number.isSafeInteger(bucket.sequence) && (bucket.sequence as number) > 0 && positive(bucket.receivedQuantity))
    && new Set(value.map(bucket => bucket.sequence)).size === value.length
}
export function decodeBaseReceipt(raw: unknown, transfer: BaseTransfer, documentId?: string): BaseReceiptDocument | null {
  if (!obj(raw) || !exact(raw,['companyId','documentId','transferId','version','status','sourceTransferVersion','receivedAtUtc','lines','createdBy','createdAtUtc','finalizedBy','finalizedAtUtc','finalizationReason','sourceVersion'])
    || raw.companyId !== transfer.companyId || raw.transferId !== transfer.transferId || !guid(raw.documentId) || documentId !== undefined && raw.documentId !== documentId
    || !version(raw.version) || !version(raw.sourceTransferVersion) || !instant(raw.receivedAtUtc) || !instant(raw.createdAtUtc) || !actor(raw.createdBy)
    || raw.sourceVersion !== 'inventory.transfer-receipt-document.v2' || !Array.isArray(raw.lines) || raw.lines.length < 1 || raw.lines.length > 100) return null
  if (!(raw.status === 'Draft' && raw.version === '1' && raw.finalizedBy === null && raw.finalizedAtUtc === null && raw.finalizationReason === null
    || raw.status === 'Effective' && raw.version === '2' && actor(raw.finalizedBy) && instant(raw.finalizedAtUtc) && baseReceiptReason(raw.finalizationReason)
      && Date.parse(raw.finalizedAtUtc) >= Date.parse(raw.createdAtUtc))) return null
  for (const line of raw.lines) {
    if (!obj(line) || !exact(line,['documentLineId','transferLineId','labelId','unitId','unitProfileId','unitProfileVersion','quantityScale','dispatchedQuantity','receivedQuantity',...(Object.hasOwn(line,'buckets') ? ['buckets'] : [])])
      || !guid(line.documentLineId) || !guid(line.transferLineId) || !guid(line.labelId) || !guid(line.unitId) || !guid(line.unitProfileId) || !version(line.unitProfileVersion)
      || !positive(line.dispatchedQuantity) || !positive(line.receivedQuantity)) return null
    const source = transfer.lines.find(actual => actual.lineId === line.transferLineId)
    if (source === undefined || source.labelId !== line.labelId || source.unitId !== line.unitId || source.unitProfileId !== line.unitProfileId
      || source.unitProfileVersion !== line.unitProfileVersion || source.quantityScale !== line.quantityScale || source.dispatchedQuantity !== line.dispatchedQuantity) return null
    if (Object.hasOwn(line,'buckets') && (!baseBucketSelections(line.buckets)
      || !line.buckets.every(bucket => source.buckets?.some(actual => actual.sequence === bucket.sequence)))) return null
  }
  if (new Set(raw.lines.map(line => line.documentLineId)).size !== raw.lines.length || new Set(raw.lines.map(line => line.transferLineId)).size !== raw.lines.length) return null
  return raw as unknown as BaseReceiptDocument
}
export function decodeBaseReceiptPage(raw: unknown, transfer: BaseTransfer, cursor: string | null): BaseReceiptPage | null {
  if (!obj(raw) || !exact(raw,['companyId','transferId','items','searchWindowFull','nextCursor']) || raw.companyId !== transfer.companyId || raw.transferId !== transfer.transferId
    || !Array.isArray(raw.items) || raw.items.length > 50 || typeof raw.searchWindowFull !== 'boolean'
    || !(raw.searchWindowFull ? raw.items.length === 50 && typeof raw.nextCursor === 'string' && raw.nextCursor.length > 0 && raw.nextCursor.length <= 4096 && raw.nextCursor !== cursor : raw.nextCursor === null)) return null
  const items = raw.items.map(value => decodeBaseReceipt(value, transfer))
  return items.some(item => item === null) || new Set(items.map(item => item!.documentId)).size !== items.length ? null
    : { companyId: transfer.companyId, transferId: transfer.transferId, items: items as BaseReceiptDocument[], searchWindowFull: raw.searchWindowFull, nextCursor: raw.nextCursor as string | null }
}
interface Proof { readonly transfer: BaseTransfer; readonly actorId: string }
export type BaseReceiptAction = Proof & (
  | { readonly kind: 'create'; readonly payload: { readonly documentId: string; readonly transferId: string; readonly expectedTransferVersion: string; readonly receivedAtUtc: string;
    readonly lines: readonly { readonly documentLineId: string; readonly transferLineId: string; readonly receivedQuantity: string; readonly buckets: readonly BaseBucketSelection[] }[] } }
  | { readonly kind: 'finalize'; readonly document: BaseReceiptDocument; readonly payload: { readonly expectedDocumentVersion: string; readonly expectedTransferVersion: string; readonly reason: string } }
  | { readonly kind: 'accept'; readonly document: BaseReceiptDocument; readonly lineId: string; readonly payload: { readonly expectedTransferVersion: string; readonly acceptedAtUtc: string;
    readonly incomingDocument: { readonly kind: 'inventory.transfer.incoming'; readonly id: string; readonly lineId: string }; readonly expectedIncomingDocumentVersion: string;
    readonly receivedQuantity: string; readonly buckets?: readonly BaseBucketSelection[] } }
)
export function isBaseReceiptAction(raw: unknown): raw is BaseReceiptAction {
  if (!obj(raw) || !obj(raw.transfer) || typeof raw.transfer.companyId !== 'string' || !actor(raw.actorId) || !obj(raw.payload)) return false
  const t = decodeBaseTransfer(raw.transfer, raw.transfer.companyId), p = raw.payload
  if (t === null || !['InTransit','PartiallyAccepted'].includes(t.status) || p.expectedTransferVersion !== t.version) return false
  if (raw.kind === 'create') return exact(raw,['transfer','actorId','kind','payload']) && exact(p,['documentId','transferId','expectedTransferVersion','receivedAtUtc','lines'])
    && guid(p.documentId) && p.transferId === t.transferId && instant(p.receivedAtUtc) && Array.isArray(p.lines) && p.lines.length > 0 && p.lines.length <= 100
    && p.lines.every(line => {
      if (!obj(line) || !exact(line,['documentLineId','transferLineId','receivedQuantity','buckets']) || !guid(line.documentLineId) || !positive(line.receivedQuantity)
        || !baseBucketSelections(line.buckets)) return false
      const selections = line.buckets
      return t.lines.some(actual => actual.lineId === line.transferLineId && actual.remainingTransitQuantity !== '0'
        && selections.every(bucket => actual.buckets?.some(value => value.sequence === bucket.sequence)))
    })
    && new Set(p.lines.map(line => line.documentLineId)).size === p.lines.length && new Set(p.lines.map(line => line.transferLineId)).size === p.lines.length
  const d = decodeBaseReceipt(raw.document, t)
  if (d === null) return false
  if (raw.kind === 'finalize') return exact(raw,['transfer','actorId','kind','document','payload']) && d.status === 'Draft'
    && exact(p,['expectedDocumentVersion','expectedTransferVersion','reason']) && p.expectedDocumentVersion === d.version && baseReceiptReason(p.reason)
  if (raw.kind !== 'accept' || !exact(raw,['transfer','actorId','kind','document','lineId','payload']) || d.status !== 'Effective' || !guid(raw.lineId)
    || !exact(p,['expectedTransferVersion','acceptedAtUtc','incomingDocument','expectedIncomingDocumentVersion','receivedQuantity',...(Object.hasOwn(p,'buckets') ? ['buckets'] : [])])
    || !obj(p.incomingDocument) || !exact(p.incomingDocument,['kind','id','lineId']) || p.incomingDocument.kind !== 'inventory.transfer.incoming'
    || p.incomingDocument.id !== d.documentId || p.expectedIncomingDocumentVersion !== d.version || p.acceptedAtUtc !== d.receivedAtUtc) return false
  const source = t.lines.find(line => line.lineId === raw.lineId), line = d.lines.find(line => line.transferLineId === raw.lineId)
  return source !== undefined && line !== undefined && p.incomingDocument.lineId === line.documentLineId && p.receivedQuantity === line.receivedQuantity
    && JSON.stringify(p.buckets) === JSON.stringify(line.buckets) && source.acceptances !== undefined
    && !source.acceptances.some(receipt => receipt.receiptDocumentId === d.documentId && receipt.receiptDocumentLineId === line.documentLineId)
}
