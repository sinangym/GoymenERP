import { API_BASE, inventoryHeaders } from './api'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { isTransferGuid, isTransferVersion } from './transferContract'
import { baseObject, baseExact, decodeBaseTransfer, type BaseTransfer } from './transferBaseV2Contract'
import { decodeTransferOutgoingDocumentForOwner, transferDispatchUtc, validSubcontractOrder, TRANSFER_OUTGOING_PATH, type TransferOutgoingDocument, type TransferOutgoingOwner } from './transferDispatchApi'

export const baseOutgoingOwner = (transfer: BaseTransfer): TransferOutgoingOwner => ({
  companyId: transfer.companyId, transferId: transfer.transferId, lineIds: transfer.lines.map(line => line.lineId),
})
interface Proof { readonly transfer: BaseTransfer; readonly actorId: string }
export type BaseTransferAction = Proof & (
  | { readonly kind: 'outgoing-create'; readonly payload: { readonly documentId: string; readonly transferId: string; readonly orderedTransferLineIds: readonly string[]; readonly eDispatchNumber: null; readonly eDispatchAssociation: 1 } }
  | { readonly kind: 'outgoing-finalize'; readonly document: TransferOutgoingDocument; readonly payload: { readonly expectedVersion: number } }
  | { readonly kind: 'dispatch'; readonly document: TransferOutgoingDocument; readonly payload: { readonly expectedTransferVersion: string; readonly dispatchedAtUtc: string; readonly outgoingDocumentId: string; readonly expectedOutgoingDocumentVersion: string; readonly subcontractOrderId?: string } }
  | { readonly kind: 'cancel-dispatch'; readonly payload: { readonly expectedTransferVersion: string; readonly cancelledAtUtc: string; readonly reason: string } }
)
export type BaseTransferActionResult = { readonly kind: 'document'; readonly document: TransferOutgoingDocument } | { readonly kind: 'transfer'; readonly transfer: BaseTransfer }
const reason = (value: unknown): value is string => typeof value === 'string' && value === value.trim() && value.length > 0 && value.length <= 500 && !/[\u0000-\u001f\u007f-\u009f]/.test(value)
const same = (left: unknown, right: unknown) => JSON.stringify(left) === JSON.stringify(right)
export function isBaseTransferAction(value: unknown): value is BaseTransferAction {
  if (!baseObject(value) || !baseObject(value.transfer) || typeof value.transfer.companyId !== 'string'
    || decodeBaseTransfer(value.transfer, value.transfer.companyId) === null || typeof value.actorId !== 'string' || !value.actorId.trim()
    || !baseObject(value.payload)) return false
  const t = value.transfer as unknown as BaseTransfer, p = value.payload
  if (value.kind === 'outgoing-create') return baseExact(value, ['transfer','actorId','kind','payload']) && t.status === 'Planned'
    && baseExact(p, ['documentId','transferId','orderedTransferLineIds','eDispatchNumber','eDispatchAssociation'])
    && isTransferGuid(p.documentId) && p.transferId === t.transferId && same(p.orderedTransferLineIds, t.lines.map(line => line.lineId))
    && p.eDispatchNumber === null && p.eDispatchAssociation === 1
  if (value.kind === 'cancel-dispatch') return baseExact(value, ['transfer','actorId','kind','payload']) && t.status === 'InTransit'
    && baseExact(p, ['expectedTransferVersion','cancelledAtUtc','reason']) && p.expectedTransferVersion === t.version
    && transferDispatchUtc(p.cancelledAtUtc) && reason(p.reason)
  if (!baseExact(value, ['transfer','actorId','kind','document','payload'])) return false
  const document = decodeTransferOutgoingDocumentForOwner(value.document, baseOutgoingOwner(t))
  if (document === null || document.eDispatchNumber !== null || t.status !== 'Planned') return false
  if (value.kind === 'outgoing-finalize') return document.status === 'Draft' && baseExact(p,['expectedVersion']) && p.expectedVersion === document.version
  return value.kind === 'dispatch' && document.status === 'Effective'
    && baseExact(p,['expectedTransferVersion','dispatchedAtUtc','outgoingDocumentId','expectedOutgoingDocumentVersion', ...(t.destinationCustodianKind === 'Counterparty' ? ['subcontractOrderId'] : [])])
    && validSubcontractOrder(t, p.subcontractOrderId)
    && p.expectedTransferVersion === t.version && isTransferVersion(p.expectedTransferVersion) && transferDispatchUtc(p.dispatchedAtUtc)
    && p.outgoingDocumentId === document.documentId && p.expectedOutgoingDocumentVersion === String(document.version)
}
function applied(raw: unknown, request: BaseTransferAction): BaseTransferActionResult | null {
  if (request.kind === 'outgoing-create' || request.kind === 'outgoing-finalize') {
    const document = decodeTransferOutgoingDocumentForOwner(raw, baseOutgoingOwner(request.transfer))
    if (document === null) return null
    if (request.kind === 'outgoing-create') return document.documentId === request.payload.documentId && document.status === 'Draft'
      && document.createdBy === request.actorId ? { kind: 'document', document } : null
    const prior = request.document
    return document.documentId === prior.documentId && document.status === 'Effective' && document.version === prior.version + 1
      && document.createdBy === prior.createdBy && document.createdAtUtc === prior.createdAtUtc && document.effectiveBy === request.actorId
      && document.eDispatchNumber === prior.eDispatchNumber ? { kind: 'document', document } : null
  }
  const prior = request.transfer, transfer = decodeBaseTransfer(raw, prior.companyId, prior.transferId)
  if (transfer === null || BigInt(transfer.version) !== BigInt(prior.version) + 1n || transfer.sourceLocationId !== prior.sourceLocationId
    || transfer.destinationLocationId !== prior.destinationLocationId || transfer.sourceCustodianKind !== prior.sourceCustodianKind
    || transfer.sourceCustodianId !== prior.sourceCustodianId || transfer.destinationCustodianKind !== prior.destinationCustodianKind
    || transfer.destinationCustodianId !== prior.destinationCustodianId || transfer.plannedAtUtc !== prior.plannedAtUtc
    || transfer.lines.length !== prior.lines.length || !transfer.lines.every((line, index) => {
      const original = prior.lines[index]!
      return line.lineId === original.lineId && line.labelId === original.labelId && line.expectedLabelVersion === original.expectedLabelVersion
        && line.unitId === original.unitId && line.unitProfileId === original.unitProfileId && line.unitProfileVersion === original.unitProfileVersion
        && line.quantityScale === original.quantityScale && line.plannedQuantity === original.plannedQuantity
    })) return null
  if (request.kind === 'dispatch') return transfer.status === 'InTransit' && transfer.dispatchedAtUtc !== null
    && Date.parse(transfer.dispatchedAtUtc) === Date.parse(request.payload.dispatchedAtUtc)
    && transfer.lines.every(line => line.status === 'InTransit' && line.dispatchedQuantity !== null) ? { kind: 'transfer', transfer } : null
  return transfer.status === 'DispatchCancelled' && transfer.dispatchedAtUtc === prior.dispatchedAtUtc
    && transfer.lines.every(line => line.status === 'DispatchCancelled') ? { kind: 'transfer', transfer } : null
}
export async function sendBaseTransferAction(companyId: string, request: BaseTransferAction, key: string): Promise<CommandOutcome<BaseTransferActionResult>> {
  if (!isBaseTransferAction(request) || request.transfer.companyId !== companyId) return { type: 'unknown', reason: 'unexpected' }
  const outgoing = request.kind === 'outgoing-create' || request.kind === 'outgoing-finalize'
  const api = outgoing ? API_BASE : /\/api\/v1\/?$/.test(API_BASE) ? API_BASE.replace(/\/api\/v1\/?$/, '/api/v2') : null
  if (api === null) return { type: 'unknown', reason: 'unexpected' }
  const path = request.kind === 'outgoing-create' ? TRANSFER_OUTGOING_PATH : request.kind === 'outgoing-finalize'
    ? `${TRANSFER_OUTGOING_PATH}/${encodeURIComponent(request.document.documentId)}/finalize`
    : `/inventory/transfers/${encodeURIComponent(request.transfer.transferId)}/${request.kind}`
  try {
    const response = await fetch(`${api}${path}`, { method: 'POST', cache: 'no-store', headers: {
      ...inventoryHeaders(companyId), 'Content-Type': 'application/json', 'Idempotency-Key': key,
    }, body: JSON.stringify(request.payload) })
    let raw: unknown = null
    try { raw = await response.json() } catch { /* An unproven result remains pending for original-key replay. */ }
    if (response.status >= 500) return { type: 'unknown', reason: 'server' }
    const replay = response.headers.get('Idempotency-Replayed'), correlation = response.headers.get('Idempotency-Original-Correlation-Id')
    if (response.status === 200 || response.status === 201) {
      let replayed: boolean
      let result: unknown = raw
      if (outgoing) {
        if (!baseObject(raw) || !baseExact(raw,['document','isReplay','originalCorrelationId']) || typeof raw.isReplay !== 'boolean'
          || typeof raw.originalCorrelationId !== 'string' || !raw.originalCorrelationId.trim()
          || response.status !== (request.kind === 'outgoing-create' ? 201 : 200)) return { type: 'unknown', reason: 'unexpected' }
        replayed = raw.isReplay
        if (replayed && raw.originalCorrelationId !== correlation) return { type: 'unknown', reason: 'unexpected' }
        result = raw.document
      } else replayed = response.status === 200
      const validHeaders = replayed ? replay === 'true' && typeof correlation === 'string' && correlation.trim() !== ''
        : replay === null && correlation === null
      if (!validHeaders) return { type: 'unknown', reason: 'unexpected' }
      const data = applied(result, request)
      return data === null ? { type: 'unknown', reason: 'unexpected' } : { type: 'applied', data, replayed }
    }
    if (![400,401,403,404,409,415,422].includes(response.status)) return { type: 'unknown', reason: 'unexpected' }
    const code = baseObject(raw) && typeof raw.code === 'string' ? raw.code : null
    return { type: 'refused', status: response.status, code, companyId: null, groupCode: null, replayed: replay === 'true' }
  } catch { return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' } }
}
