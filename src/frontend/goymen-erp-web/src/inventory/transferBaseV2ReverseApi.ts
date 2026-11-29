import { API_BASE, inventoryHeaders } from './api'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { isTransferGuid as guid } from './transferContract'
import { transferDispatchUtc } from './transferDispatchApi'
import { baseObject, baseExact, baseQuantity, decodeBaseTransfer, type BaseTransfer, type BasePlanCandidate } from './transferBaseV2Contract'
import { decodeInventoryLabelPhysicalV2 } from './labelPhysicalContractV2'
import { baseReceiptReason } from './transferBaseV2ReceiptContract'
export interface BaseReverseRequest {
  readonly original: BaseTransfer
  readonly currentLabel: BasePlanCandidate
  readonly payload: { readonly reverseTransferId: string; readonly expectedOriginalVersion: string; readonly plannedAtUtc: string; readonly reason: string;
    readonly lines: readonly { readonly lineId: string; readonly originalLineId: string; readonly originalAcceptanceSequence: number; readonly expectedLabelVersion: string; readonly plannedQuantity: string }[] }
}
export function eligibleReverseLabel(transfer: BaseTransfer, lineId: string, candidate: BasePlanCandidate): boolean {
  const line = transfer.lines.find(value => value.lineId === lineId), label = candidate.physical
  return line !== undefined && label.companyId === transfer.companyId && label.labelId === line.labelId && label.quantityKind === 'BaseUnit'
    && label.unitId === line.unitId && label.unitProfileId === line.unitProfileId && String(label.unitProfileVersion) === line.unitProfileVersion
    && label.quantityScale === line.quantityScale && label.balances.some(balance => balance.locationId === transfer.destinationLocationId
      && balance.custodianKind === transfer.destinationCustodianKind && balance.custodianId === transfer.destinationCustodianId && balance.quantity !== '0')
}
export function isBaseReverseRequest(raw: unknown): raw is BaseReverseRequest {
  if (!baseObject(raw) || !baseExact(raw,['original','currentLabel','payload']) || !baseObject(raw.original) || typeof raw.original.companyId !== 'string'
    || !baseObject(raw.currentLabel) || !baseExact(raw.currentLabel,['physical','hasActiveAllocation']) || typeof raw.currentLabel.hasActiveAllocation !== 'boolean'
    || !baseObject(raw.currentLabel.physical) || typeof raw.currentLabel.physical.labelId !== 'string' || !baseObject(raw.payload)) return false
  const original = decodeBaseTransfer(raw.original,raw.original.companyId), p = raw.payload
  const physical = decodeInventoryLabelPhysicalV2(raw.currentLabel.physical,raw.original.companyId,raw.currentLabel.physical.labelId)
  if (original === null || physical === null || !baseExact(p,['reverseTransferId','expectedOriginalVersion','plannedAtUtc','reason','lines'])
    || !guid(p.reverseTransferId) || p.reverseTransferId === original.transferId || p.expectedOriginalVersion !== original.version
    || !transferDispatchUtc(p.plannedAtUtc) || !baseReceiptReason(p.reason) || !Array.isArray(p.lines) || p.lines.length !== 1) return false
  const line = p.lines[0]
  if (!baseObject(line) || !baseExact(line,['lineId','originalLineId','originalAcceptanceSequence','expectedLabelVersion','plannedQuantity'])
    || !guid(line.lineId) || !guid(line.originalLineId) || !Number.isSafeInteger(line.originalAcceptanceSequence) || (line.originalAcceptanceSequence as number) < 1
    || line.expectedLabelVersion !== physical.labelVersion || !baseQuantity(line.plannedQuantity) || line.plannedQuantity === '0'
    || !eligibleReverseLabel(original,line.originalLineId,{ physical,hasActiveAllocation:raw.currentLabel.hasActiveAllocation })) return false
  const accepted = original.lines.find(value => value.lineId === line.originalLineId)?.acceptances?.find(value => value.sequence === line.originalAcceptanceSequence)
  return accepted !== undefined && Date.parse(p.plannedAtUtc) >= Date.parse(accepted.acceptedAtUtc)
}
export async function sendBaseReverse(companyId: string, request: BaseReverseRequest, key: string): Promise<CommandOutcome<BaseTransfer>> {
  if (!isBaseReverseRequest(request) || request.original.companyId !== companyId || !/\/api\/v1\/?$/.test(API_BASE)) return { type:'unknown',reason:'unexpected' }
  const base = API_BASE.replace(/\/api\/v1\/?$/,'/api/v2'), input = request.payload.lines[0]!
  try {
    const response = await fetch(`${base}/inventory/transfers/${encodeURIComponent(request.original.transferId)}/reverse`,{ method:'POST',cache:'no-store',
      headers:{ ...inventoryHeaders(companyId),'Content-Type':'application/json','Idempotency-Key':key },body:JSON.stringify(request.payload) })
    let raw: unknown = null; try { raw = await response.json() } catch { /* A native plan is released only with its exact occurrence link. */ }
    if (response.status >= 500) return { type:'unknown',reason:'server' }
    if (response.status === 200 || response.status === 201) {
      const replayed = response.status === 200, header = response.headers.get('Idempotency-Replayed'), correlation = response.headers.get('Idempotency-Original-Correlation-Id')
      if (replayed ? header !== 'true' || !correlation?.trim() : header !== null || correlation !== null) return { type:'unknown',reason:'unexpected' }
      if (!baseObject(raw) || !baseExact(raw,['transfer','reversal']) || !baseObject(raw.reversal)
        || !baseExact(raw.reversal,['reverseTransferId','originalTransferId','reason','lines']) || raw.reversal.reverseTransferId !== request.payload.reverseTransferId
        || raw.reversal.originalTransferId !== request.original.transferId || raw.reversal.reason !== request.payload.reason
        || !Array.isArray(raw.reversal.lines) || raw.reversal.lines.length !== 1) return { type:'unknown',reason:'unexpected' }
      const value = decodeBaseTransfer(raw.transfer,companyId,request.payload.reverseTransferId), original = request.original
      const source = original.lines.find(line => line.lineId === input.originalLineId)!, accepted = source.acceptances!.find(value => value.sequence === input.originalAcceptanceSequence)!
      const link: unknown = raw.reversal.lines[0]
      if (value === null || value.status !== 'Planned' || value.version !== '1' || value.dispatchedAtUtc !== null || value.lines.length !== 1
        || value.sourceLocationId !== original.destinationLocationId || value.sourceCustodianId !== original.destinationCustodianId || value.sourceCustodianKind !== original.destinationCustodianKind
        || value.destinationLocationId !== original.sourceLocationId || value.destinationCustodianId !== original.sourceCustodianId || value.destinationCustodianKind !== original.sourceCustodianKind
        || Date.parse(value.plannedAtUtc) !== Date.parse(request.payload.plannedAtUtc) || value.lines[0]!.lineId !== input.lineId || value.lines[0]!.labelId !== source.labelId
        || value.lines[0]!.expectedLabelVersion !== input.expectedLabelVersion || value.lines[0]!.plannedQuantity !== input.plannedQuantity
        || value.lines[0]!.unitId !== source.unitId || value.lines[0]!.unitProfileId !== source.unitProfileId || value.lines[0]!.unitProfileVersion !== source.unitProfileVersion
        || value.lines[0]!.quantityScale !== source.quantityScale || !baseObject(link)
        || !baseExact(link,['lineId','originalLineId','originalAcceptanceSequence','acceptedQuantity','plannedQuantity','receiptDocumentId','receiptDocumentLineId'])
        || link.lineId !== input.lineId || link.originalLineId !== input.originalLineId || link.originalAcceptanceSequence !== input.originalAcceptanceSequence
        || link.acceptedQuantity !== accepted.acceptedQuantity || link.plannedQuantity !== input.plannedQuantity || link.receiptDocumentId !== accepted.receiptDocumentId
        || link.receiptDocumentLineId !== accepted.receiptDocumentLineId) return { type:'unknown',reason:'unexpected' }
      return { type:'applied',data:value,replayed }
    }
    if (![400,401,403,404,409,415,422].includes(response.status)) return { type:'unknown',reason:'unexpected' }
    return { type:'refused',status:response.status,code:baseObject(raw) && typeof raw.code === 'string' ? raw.code : null,companyId:null,groupCode:null,replayed:false }
  } catch { return { type:'unknown',reason:navigator.onLine ? 'network-error' : 'offline' } }
}
