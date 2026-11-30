import { developmentIdentityHeaderEnabled } from '../shell/authMode'
import type { ViewOutcome } from '../shell/uiState'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { isReferenceId, isVersionString } from '../sales/wirePrimitives'
import { decodeDocumentUpload, OWNER_KIND, type DocumentRow } from '../documents/contract'

export interface ConfirmationDocument { readonly documentId: string; readonly versionNo: number; readonly sha256: string }
export interface ConfirmationDraft { readonly answerId: string; readonly draftJson: string }
export interface SupplierConfirmation {
  readonly id: string; readonly companyId: string; readonly orderId: string; readonly orderVersion: string; readonly supplierPartyId: string
  readonly documentId: string; readonly documentVersion: number; readonly documentSha256: string
  readonly draftAnswerId: string | null; readonly draftAnswerSha256: string | null; readonly recordedBy: string; readonly recordedAtUtc: string
}
export interface SupplierConfirmationPage { readonly items: readonly SupplierConfirmation[]; readonly hasMore: boolean }
export type ConfirmationCommand = { readonly kind: 'record'; readonly confirmationId: string; readonly expectedOrderVersion: string
  readonly document: ConfirmationDocument; readonly draft?: ConfirmationDraft } | {
  readonly kind: 'source'; readonly draft: ConfirmationDraft; readonly sizeBytes: number; readonly sha256: string }
export type ConfirmationResult = { readonly kind: 'record'; readonly record: SupplierConfirmation } | { readonly kind: 'source'; readonly document: DocumentRow }
const BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '/api/v1'
const path = (order: string) => `/purchasing/orders/${encodeURIComponent(order)}/supplier-confirmations`
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const hash = (v: unknown): v is string => typeof v === 'string' && /^[a-f0-9]{64}$/.test(v)
const text = (v: unknown): v is string => typeof v === 'string' && v.trim().length > 0
export function confirmationDocument(v: unknown): v is ConfirmationDocument {
  return object(v) && Object.keys(v).length === 3 && isReferenceId(v.documentId) && Number.isInteger(v.versionNo) && (v.versionNo as number) > 0 && (v.versionNo as number) <= 2147483647 && hash(v.sha256)
}
function draft(v: unknown): v is ConfirmationDraft { return object(v) && Object.keys(v).length === 2 && isReferenceId(v.answerId) && text(v.draftJson) }
export function confirmationCommand(v: unknown): v is ConfirmationCommand {
  if (!object(v)) return false
  if (v.kind === 'source') return Object.keys(v).length === 4 && draft(v.draft) && Number.isInteger(v.sizeBytes) && (v.sizeBytes as number) > 0 && hash(v.sha256)
  return v.kind === 'record' && isVersionString(v.expectedOrderVersion) && Object.keys(v).length === (v.draft === undefined ? 4 : 5) && isReferenceId(v.confirmationId) && confirmationDocument(v.document) && (v.draft === undefined || draft(v.draft))
}
export function decodeSupplierConfirmation(v: unknown, company: string, order: string): SupplierConfirmation | null {
  if (!object(v) || Object.keys(v).length !== 12 || !isReferenceId(v.id) || v.companyId !== company || v.orderId !== order
    || !isVersionString(v.orderVersion) || !isReferenceId(v.supplierPartyId) || !isReferenceId(v.documentId)
    || !Number.isInteger(v.documentVersion) || (v.documentVersion as number) < 1 || (v.documentVersion as number) > 2147483647 || !hash(v.documentSha256)
    || !(v.draftAnswerId === null && v.draftAnswerSha256 === null || isReferenceId(v.draftAnswerId) && hash(v.draftAnswerSha256))
    || !text(v.recordedBy) || !text(v.recordedAtUtc) || !/^\d{4}-\d{2}-\d{2}T.+(?:Z|\+00:00)$/.test(v.recordedAtUtc) || !Number.isFinite(Date.parse(v.recordedAtUtc))) return null
  return v as unknown as SupplierConfirmation
}
function headers(company: string) { return { 'X-Company-Id': company, ...(developmentIdentityHeaderEnabled() ? { 'X-Development-User': (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user' } : {}) } }
async function body(r: Response): Promise<unknown> { try { return await r.json() } catch { return null } }
export async function fetchSupplierConfirmations(company: string, order: string, page: number, signal: AbortSignal): Promise<ViewOutcome<SupplierConfirmationPage>> {
  try {
    const r = await fetch(`${BASE}${path(order)}?page=${page}`, { headers: headers(company), signal }), v = await body(r)
    if (signal.aborted) return { type: 'fence-stale' }
    if (r.status !== 200) return { type: 'http', status: r.status }
    if (!object(v) || Object.keys(v).length !== 2 || !Array.isArray(v.items) || v.items.length > 20 || typeof v.hasMore !== 'boolean') return { type: 'malformed' }
    const items = v.items.map(x => decodeSupplierConfirmation(x, company, order))
    return items.some(x => x === null) || new Set(items.map(x => x!.id)).size !== items.length ? { type: 'malformed' } : { type: 'ok-single', data: { items: items as SupplierConfirmation[], hasMore: v.hasMore } }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: 'network-error' } }
}
export async function previewSupplierConfirmation(company: string, order: string, expectedOrderVersion: string, document: ConfirmationDocument,
  source?: ConfirmationDraft, signal?: AbortSignal): Promise<ViewOutcome<true>> {
  try {
    const r = await fetch(`${BASE}${path(order)}/preview`, { method: 'POST', headers: { ...headers(company), 'Content-Type': 'application/json' }, signal,
      body: JSON.stringify({ expectedOrderVersion, document, ...(source ? { draft: source } : {}) }) }), v = await body(r)
    if (signal?.aborted) return { type: 'fence-stale' }
    if (r.status !== 200) return { type: 'http', status: r.status }
    return object(v) && Object.keys(v).length === 7 && v.companyId === company && v.orderId === order && v.documentId === document.documentId && v.versionNo === document.versionNo
      && v.sha256 === document.sha256 && v.answerId === (source?.answerId ?? null) && (source ? hash(v.answerSha256) : v.answerSha256 === null)
      ? { type: 'ok-single', data: true } : { type: 'malformed' }
  } catch { return { type: 'network-error' } }
}
export type ConfirmationCommandOutcome = CommandOutcome<ConfirmationResult> | { readonly type: 'unknown'; readonly reason: 'unexpected'; readonly authorityStatus: 401 | 403 }
export async function sendSupplierConfirmation(company: string, order: string, command: ConfirmationCommand, key: string): Promise<ConfirmationCommandOutcome> {
  const { kind, ...rest } = command
  const wire = kind === 'source' ? { draft: command.draft } : rest
  try {
    const r = await fetch(`${BASE}${path(order)}${kind === 'source' ? '/draft-source' : ''}`, { method: 'POST', headers: { ...headers(company), 'Content-Type': 'application/json', 'Idempotency-Key': key }, body: JSON.stringify(wire) }), v = await body(r)
    // The native owner can commit before its final authority fence refuses disclosure. Never erase that attempt.
    if (r.status === 401 || r.status === 403) return { type: 'unknown', reason: 'unexpected', authorityStatus: r.status }
    if (r.status !== 200) return r.status >= 500 || r.status < 400 ? { type: 'unknown', reason: 'server' }
      : { type: 'refused', status: r.status, code: object(v) && typeof v.code === 'string' ? v.code : null, companyId: null, groupCode: null, replayed: r.headers.get('Idempotency-Replayed') === 'true' }
    if (!object(v) || typeof v.isReplay !== 'boolean' || !text(v.originalCorrelationId)
      || (v.isReplay ? r.headers.get('Idempotency-Replayed') !== 'true' || r.headers.get('Idempotency-Original-Correlation-Id') !== v.originalCorrelationId
        : r.headers.get('Idempotency-Replayed') !== null || r.headers.get('Idempotency-Original-Correlation-Id') !== null)) return { type: 'unknown', reason: 'unexpected' }
    if (command.kind === 'source') {
      const answer = decodeDocumentUpload(v, { companyId: company, ownerKind: OWNER_KIND.purchasingPurchaseOrder, ownerId: order, sizeBytes: command.sizeBytes })
      return answer === null || answer.document.sha256 !== command.sha256 ? { type: 'unknown', reason: 'unexpected' } : { type: 'applied', data: { kind: 'source', document: answer.document }, replayed: v.isReplay }
    }
    const record = decodeSupplierConfirmation(v.record, company, order)
    return record === null || record.id !== command.confirmationId || record.orderVersion !== command.expectedOrderVersion
      || record.documentId !== command.document.documentId || record.documentVersion !== command.document.versionNo || record.documentSha256 !== command.document.sha256
      || record.draftAnswerId !== (command.draft?.answerId ?? null) ? { type: 'unknown', reason: 'unexpected' }
      : { type: 'applied', data: { kind: 'record', record }, replayed: v.isReplay }
  } catch { return { type: 'unknown', reason: 'network-error' } }
}
