import { API_BASE, inventoryHeaders } from './api'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { baseObject, baseExact, decodeBaseTransfer, type BaseTransfer } from './transferBaseV2Contract'
import { readBaseTransferSource } from './transferBaseV2Api'
import { decodeBaseReceipt, decodeBaseReceiptPage, isBaseReceiptAction, type BaseReceiptAction, type BaseReceiptDocument } from './transferBaseV2ReceiptContract'
const path = '/inventory/transfer-receipt-documents'
export function fetchBaseReceiptDocuments(transfer: BaseTransfer, cursor: string | null, signal?: AbortSignal) {
  const suffix = cursor === null ? '' : `?${new URLSearchParams({ cursor })}`
  return readBaseTransferSource(`${path}/by-transfer/${encodeURIComponent(transfer.transferId)}${suffix}`, transfer.companyId,
    raw => decodeBaseReceiptPage(raw, transfer, cursor), signal)
}
export function fetchBaseReceiptDocument(transfer: BaseTransfer, documentId: string, signal?: AbortSignal) {
  return readBaseTransferSource(`${path}/${encodeURIComponent(documentId)}`, transfer.companyId, raw => decodeBaseReceipt(raw, transfer, documentId), signal)
}
export type BaseReceiptResult = { readonly kind: 'document'; readonly document: BaseReceiptDocument } | { readonly kind: 'transfer'; readonly transfer: BaseTransfer }
function appliedDocument(raw: unknown, request: Exclude<BaseReceiptAction, { readonly kind: 'accept' }>): BaseReceiptDocument | null {
  const document = decodeBaseReceipt(raw, request.transfer)
  if (document === null) return null
  if (request.kind === 'create') return document.documentId === request.payload.documentId && document.status === 'Draft' && document.version === '1'
    && document.createdBy === request.actorId && document.receivedAtUtc !== null && Date.parse(document.receivedAtUtc) === Date.parse(request.payload.receivedAtUtc)
    && document.sourceTransferVersion === request.payload.expectedTransferVersion && document.lines.length === request.payload.lines.length
    && document.lines.every((line, index) => { const input = request.payload.lines[index]!
      return line.documentLineId === input.documentLineId && line.transferLineId === input.transferLineId && line.receivedQuantity === input.receivedQuantity
        && JSON.stringify(line.buckets) === JSON.stringify(input.buckets)
    }) ? document : null
  const prior = request.document
  return document.documentId === prior.documentId && document.version === '2' && document.status === 'Effective'
    && document.finalizedBy === request.actorId && document.finalizationReason === request.payload.reason && document.createdBy === prior.createdBy
    && document.createdAtUtc === prior.createdAtUtc && document.receivedAtUtc === prior.receivedAtUtc && document.sourceTransferVersion === prior.sourceTransferVersion
    && JSON.stringify(document.lines) === JSON.stringify(prior.lines) ? document : null
}
function appliedAcceptance(raw: unknown, request: Extract<BaseReceiptAction, { readonly kind: 'accept' }>): BaseTransfer | null {
  const original = request.transfer, value = decodeBaseTransfer(raw, original.companyId, original.transferId)
  if (value === null || BigInt(value.version) !== BigInt(original.version) + 1n || value.lines.length !== original.lines.length
    || value.sourceLocationId !== original.sourceLocationId || value.destinationLocationId !== original.destinationLocationId
    || value.sourceCustodianKind !== original.sourceCustodianKind || value.sourceCustodianId !== original.sourceCustodianId
    || value.destinationCustodianKind !== original.destinationCustodianKind || value.destinationCustodianId !== original.destinationCustodianId
    || value.plannedAtUtc !== original.plannedAtUtc || value.dispatchedAtUtc !== original.dispatchedAtUtc
    || !['PartiallyAccepted','Accepted'].includes(value.status)) return null
  for (let index = 0; index < value.lines.length; index++) {
    const line = value.lines[index]!, prior = original.lines[index]!
    if (line.lineId !== prior.lineId || line.labelId !== prior.labelId || line.unitId !== prior.unitId || line.unitProfileId !== prior.unitProfileId
      || line.unitProfileVersion !== prior.unitProfileVersion || line.quantityScale !== prior.quantityScale || line.expectedLabelVersion !== prior.expectedLabelVersion
      || line.plannedQuantity !== prior.plannedQuantity || line.dispatchedQuantity !== prior.dispatchedQuantity) return null
    if (line.lineId !== request.lineId) { if (JSON.stringify(line) !== JSON.stringify(prior)) return null; continue }
    const history = line.acceptances, priorHistory = prior.acceptances
    if (history === undefined || priorHistory === undefined || history.length !== priorHistory.length + 1
      || !priorHistory.every((entry, position) => JSON.stringify(entry) === JSON.stringify(history[position]))) return null
    const added = history[history.length - 1]!
    if (added.receiptDocumentId !== request.document.documentId || added.receiptDocumentLineId !== request.payload.incomingDocument.lineId
      || added.acceptedQuantity !== request.payload.receivedQuantity || Date.parse(added.acceptedAtUtc) !== Date.parse(request.payload.acceptedAtUtc)) return null
  }
  return value
}
export async function sendBaseReceiptAction(companyId: string, request: BaseReceiptAction, key: string): Promise<CommandOutcome<BaseReceiptResult>> {
  if (!isBaseReceiptAction(request) || request.transfer.companyId !== companyId || !/\/api\/v1\/?$/.test(API_BASE)) return { type: 'unknown', reason: 'unexpected' }
  const base = API_BASE.replace(/\/api\/v1\/?$/, '/api/v2')
  const route = request.kind === 'create' ? path : request.kind === 'finalize' ? `${path}/${encodeURIComponent(request.document.documentId)}/finalize`
    : `/inventory/transfers/${encodeURIComponent(request.transfer.transferId)}/receive-lines/${encodeURIComponent(request.lineId)}`
  try {
    const response = await fetch(`${base}${route}`, { method: 'POST', cache: 'no-store', headers: {
      ...inventoryHeaders(companyId), 'Content-Type': 'application/json', 'Idempotency-Key': key,
    }, body: JSON.stringify(request.payload) })
    let raw: unknown = null; try { raw = await response.json() } catch { /* Success requires current native proof. */ }
    if (response.status >= 500) return { type: 'unknown', reason: 'server' }
    const header = response.headers.get('Idempotency-Replayed'), correlation = response.headers.get('Idempotency-Original-Correlation-Id')
    if (response.status === 200 || response.status === 201) {
      let replayed: boolean, data: BaseReceiptResult | null
      if (request.kind === 'accept') {
        replayed = response.status === 200
        const transfer = appliedAcceptance(raw, request); data = transfer === null ? null : { kind: 'transfer', transfer }
      } else {
        if (!baseObject(raw) || !baseExact(raw,['document','isReplay','originalCorrelationId']) || typeof raw.isReplay !== 'boolean'
          || typeof raw.originalCorrelationId !== 'string' || !raw.originalCorrelationId.trim() || response.status !== (request.kind === 'create' && !raw.isReplay ? 201 : 200)) return { type: 'unknown', reason: 'unexpected' }
        replayed = raw.isReplay
        if (replayed && raw.originalCorrelationId !== correlation) return { type: 'unknown', reason: 'unexpected' }
        const document = appliedDocument(raw.document, request); data = document === null ? null : { kind: 'document', document }
      }
      const validHeaders = replayed ? header === 'true' && typeof correlation === 'string' && correlation.trim() !== '' : header === null && correlation === null
      return data === null || !validHeaders ? { type: 'unknown', reason: 'unexpected' } : { type: 'applied', data, replayed }
    }
    if (![400,401,403,404,409,415,422].includes(response.status)) return { type: 'unknown', reason: 'unexpected' }
    return { type: 'refused', status: response.status, code: baseObject(raw) && typeof raw.code === 'string' ? raw.code : null,
      companyId: null, groupCode: null, replayed: header === 'true' }
  } catch { return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' } }
}
