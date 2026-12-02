import { API_BASE, purchasingHeaders } from './api'
import { post, type AdjustmentOutcome } from './receiptAdjustmentApi'
import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'
import { isDateOnly } from '../finance/dateOnly'
import { sameDecimal, positiveDifference } from '../finance/decimalText'
import type { ViewOutcome } from '../shell/uiState'
import type { IncomingInvoice, IncomingInvoiceLine, InvoiceAmounts } from './incomingInvoiceContract'
export interface CommercialBinding { readonly company: string; readonly actor: string; readonly invoice: IncomingInvoice; readonly line: IncomingInvoiceLine; readonly matchedQuantity?: string }
export interface CommercialInvoice {
  readonly id: string; readonly version: string; readonly lineId: string; readonly productId: string; readonly productVersion: string
  readonly supplierPartyId: string; readonly companyAccountId: string; readonly unitId: string; readonly linePurpose: string; readonly quantity: string
  readonly currencyId: string; readonly functionalCurrencyId: string; readonly moneyScale: number; readonly functionalScale: number; readonly officialRate: string | null
  readonly amounts: InvoiceAmounts; readonly functionalAmounts: InvoiceAmounts | null; readonly documentId: string; readonly documentVersion: string
  readonly documentSha256: string; readonly ettn: string; readonly officialNumber: string; readonly invoiceDate: string
  readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number; readonly preparedBy: string
}
export interface CommercialReceipt {
  readonly acceptanceId: string; readonly acceptanceLineId: string; readonly acceptanceVersion: string; readonly receiptId: string; readonly lotId: string
  readonly labelId: string; readonly labelVersion: string; readonly movementId: string; readonly locationId: string; readonly unitId: string
  readonly unitProfileId: string; readonly unitProfileVersion: string; readonly acceptedQuantity: string; readonly measuredQuantityKg: string | null
  readonly baseQuantity: string | null; readonly pieceCount: number | null; readonly occurrencePreparedBy: string; readonly physicalPreparedBy: string
}
export interface CommercialPreview { readonly companyId: string; readonly invoice: CommercialInvoice; readonly receipt: CommercialReceipt; readonly share?: { readonly acceptedQuantity: string; readonly matchedQuantity: string } }
export interface CommercialPage { readonly companyId: string; readonly invoiceId: string; readonly invoiceLineId: string; readonly invoiceVersion: string; readonly pageIndex: number; readonly hasNext: boolean; readonly items: readonly CommercialPreview[] }
export interface CommercialRequest { readonly reviewId: string; readonly expectedVersion: '0'; readonly invoiceId: string; readonly expectedInvoiceVersion: string
  readonly invoiceLineId: string; readonly acceptanceId: string; readonly acceptanceLineId: string; readonly expectedAcceptanceVersion: string
  readonly decision: 1 | 2; readonly reason: string; readonly matchedQuantity?: string }
const base = `${API_BASE}/purchasing/unordered-commercial-reviews`
const rec = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
function same(a: unknown, b: unknown): boolean {
  if (a === b) return true
  if (Array.isArray(a) && Array.isArray(b)) return a.length === b.length && a.every((v, i) => same(v, b[i]))
  return rec(a) && rec(b) && Object.keys(a).length === Object.keys(b).length && Object.keys(a).every(k => Object.hasOwn(b, k) && same(a[k], b[k]))
}
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() !== '' && v === v.trim()
const decimal = (v: unknown): v is string => typeof v === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(v)
const quantityText = (v: unknown): string | null => decimal(v) ? v.includes('.') ? v.replace(/0+$/, '').replace(/\.$/, '') : v : null
const positive = (v: unknown): v is string => decimal(v) && /[1-9]/.test(v)
const scale = (v: unknown): v is number => Number.isSafeInteger(v) && (v as number) >= 0 && (v as number) <= 28
const sameAmounts = (a: unknown, expected: InvoiceAmounts | null): boolean => expected === null ? a === null
  : rec(a) && exact(a, ['net', 'vat', 'withholding', 'payable']) && Object.entries(expected).every(([key, value]) => a[key] === value && decimal(value))
const invoiceKeys = ['id','version','lineId','productId','productVersion','supplierPartyId','companyAccountId','unitId','linePurpose','quantity','currencyId','functionalCurrencyId','moneyScale','functionalScale','officialRate','amounts','functionalAmounts','documentId','documentVersion','documentSha256','ettn','officialNumber','invoiceDate','unitProfileId','unitProfileVersion','quantityScale','preparedBy']
const receiptKeys = ['acceptanceId','acceptanceLineId','acceptanceVersion','receiptId','lotId','labelId','labelVersion','movementId','locationId','unitId','unitProfileId','unitProfileVersion','acceptedQuantity','measuredQuantityKg','baseQuantity','pieceCount','occurrencePreparedBy','physicalPreparedBy']
export function decodeCommercialPreview(v: unknown, b: CommercialBinding): CommercialPreview | null {
  if (!rec(v) || !exact(v, Object.hasOwn(v, 'share') ? ['companyId','invoice','receipt','share'] : ['companyId','invoice','receipt']) || v.companyId !== b.company || !rec(v.invoice) || !rec(v.receipt)) return null
  const i = v.invoice, r = v.receipt, source = b.invoice, line = b.line
  if (!exact(i, invoiceKeys) || !exact(r, receiptKeys) || source.status !== 'Recorded'
    || i.id !== source.id || i.version !== source.version || i.lineId !== line.id || i.productId !== line.productId || i.unitId !== line.unitId
    || i.supplierPartyId !== source.supplierPartyId || i.companyAccountId !== source.companyAccountId || quantityText(i.quantity) !== quantityText(line.quantity) || i.linePurpose !== line.linePurpose
    || !version(i.version) || !version(i.productVersion) || !version(i.documentVersion) || !version(i.unitProfileVersion)
    || i.currencyId !== source.currencyId || i.functionalCurrencyId !== source.functionalCurrencyId || i.moneyScale !== source.moneyScale || i.functionalScale !== source.functionalScale
    || i.officialRate !== source.officialRate || i.documentId !== source.documentId || i.documentVersion !== source.documentVersion
    || i.ettn !== source.ettn || i.officialNumber !== source.officialNumber || i.invoiceDate !== source.invoiceDate || !isDateOnly(i.invoiceDate as string)
    || !sameAmounts(i.amounts, line.amounts) || !sameAmounts(i.functionalAmounts, line.functionalAmounts)
    || typeof i.documentSha256 !== 'string' || !/^[a-f0-9]{64}$/i.test(i.documentSha256) || !scale(i.quantityScale) || !text(i.preparedBy)
    || !guid(i.unitProfileId) || !positive(i.quantity)
    || !['acceptanceId','acceptanceLineId','receiptId','lotId','labelId','movementId','locationId'].every(k => guid(r[k]))
    || !['acceptanceVersion','labelVersion','unitProfileVersion'].every(k => version(r[k])) || r.unitId !== i.unitId || r.unitProfileId !== i.unitProfileId
    || r.unitProfileVersion !== i.unitProfileVersion || !positive(r.acceptedQuantity)
    || !Object.hasOwn(v, 'share') && quantityText(r.acceptedQuantity) !== quantityText(i.quantity)
    || r.measuredQuantityKg !== null && !positive(r.measuredQuantityKg) || r.baseQuantity !== null && !positive(r.baseQuantity)
    || r.baseQuantity !== null && (quantityText(r.baseQuantity) !== quantityText(r.acceptedQuantity) || r.measuredQuantityKg !== null || r.pieceCount !== null)
    || r.baseQuantity === null && r.measuredQuantityKg === null
    || r.pieceCount !== null && (!Number.isSafeInteger(r.pieceCount) || (r.pieceCount as number) < 1)
    || !text(r.occurrencePreparedBy) || !text(r.physicalPreparedBy)) return null
  if (Object.hasOwn(v, 'share')) {
    const share = v.share
    if (!rec(share) || !exact(share, ['acceptedQuantity','matchedQuantity']) || !positive(share.acceptedQuantity) || !positive(share.matchedQuantity)
      || !sameDecimal(share.acceptedQuantity, r.acceptedQuantity as string) || b.matchedQuantity === undefined
      || !sameDecimal(share.matchedQuantity, b.matchedQuantity)
      || !(sameDecimal(share.matchedQuantity, share.acceptedQuantity) || positiveDifference(share.acceptedQuantity, share.matchedQuantity) !== null)
      || !(sameDecimal(share.matchedQuantity, line.quantity) || positiveDifference(line.quantity, share.matchedQuantity) !== null)) return null
  } else if (b.matchedQuantity !== undefined) return null
  return v as unknown as CommercialPreview
}
export const commercialSubject = (p: CommercialPreview) => ({ invoiceId: p.invoice.id, expectedInvoiceVersion: p.invoice.version,
  invoiceLineId: p.invoice.lineId, acceptanceId: p.receipt.acceptanceId, acceptanceLineId: p.receipt.acceptanceLineId, expectedAcceptanceVersion: p.receipt.acceptanceVersion,
  ...(p.share === undefined ? {} : { matchedQuantity: p.share.matchedQuantity }) })
async function read<T>(b: CommercialBinding, suffix: string, body: unknown, signal: AbortSignal, decode: (v: unknown) => T | null): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(`${base}/${suffix}`, { method: 'POST', signal, headers: { ...purchasingHeaders(b.company), 'Content-Type': 'application/json' }, body: JSON.stringify(body) })
    const value: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body: value }
    const data = decode(value); return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
export function fetchCommercialCandidates(b: CommercialBinding, page: number, signal: AbortSignal): Promise<ViewOutcome<CommercialPage>> {
  return read(b, 'candidates', { invoiceId: b.invoice.id, invoiceLineId: b.line.id, expectedInvoiceVersion: b.invoice.version, pageIndex: page, ...(b.matchedQuantity === undefined ? {} : { matchedQuantity: b.matchedQuantity }) }, signal, v => {
    if (!rec(v) || !exact(v, ['companyId','invoiceId','invoiceLineId','invoiceVersion','pageIndex','hasNext','items']) || v.companyId !== b.company
      || v.invoiceId !== b.invoice.id || v.invoiceLineId !== b.line.id || v.invoiceVersion !== b.invoice.version || v.pageIndex !== page || typeof v.hasNext !== 'boolean'
      || !Array.isArray(v.items) || v.items.length > 20) return null
    const items = v.items.map(item => decodeCommercialPreview(item, b))
    if (items.some(item => item === null) || new Set(items.map(item => item === null ? '' : `${item.receipt.acceptanceId}:${item.receipt.acceptanceLineId}`)).size !== items.length) return null
    return { ...v, items } as unknown as CommercialPage
  })
}
export function fetchCommercialPreview(b: CommercialBinding, selected: CommercialPreview, signal: AbortSignal) {
  return read(b, 'preview', commercialSubject(selected), signal, v => {
    const answer = decodeCommercialPreview(v, b)
    return answer !== null && same(answer, selected) ? answer : null
  })
}
export function recordCommercialReview(b: CommercialBinding, preview: CommercialPreview, request: CommercialRequest, key: string): Promise<AdjustmentOutcome<CommercialRequest>> {
  return post(b.company, base, request, key, 200, (v, replay) => {
    if (!rec(v) || !exact(v, ['record','isReplay','originalCorrelationId']) || v.isReplay !== replay || !text(v.originalCorrelationId) || !rec(v.record)
      || !exact(v.record, ['version','request','facts','reviewedBy','reviewedAtUtc']) || v.record.version !== '1'
      || !same(v.record.request, request) || v.record.reviewedBy !== b.actor || typeof v.record.reviewedAtUtc !== 'string'
      || !Number.isFinite(Date.parse(v.record.reviewedAtUtc))) return null
    const facts = decodeCommercialPreview(v.record.facts, b)
    return facts !== null && same(facts, preview) ? request : null
  })
}
