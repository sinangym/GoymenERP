import { API_BASE, purchasingHeaders } from './api'
import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'
import { invoiceQuantity, type IncomingInvoice } from './incomingInvoiceContract'
import { sameDecimal, positiveDifference } from '../finance/decimalText'
import type { ViewOutcome } from '../shell/uiState'
export interface UnorderedServiceSelection { readonly invoiceLineId: string; readonly controlId: string; readonly quantity: string }
export interface UnorderedServiceMatchOption { readonly controlId: string; readonly acceptanceId: string; readonly acceptanceLineId: string;
  readonly acceptanceVersion: string; readonly serviceTypeId: string; readonly serviceTypeVersion: string; readonly unitId: string;
  readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number; readonly acceptedQuantity: string;
  readonly availableQuantity: string; readonly invoiceLineIds: readonly string[] }
export interface UnorderedServiceMatchPage { readonly invoiceId: string; readonly invoiceVersion: string; readonly pageIndex: number;
  readonly hasMore: boolean; readonly items: readonly UnorderedServiceMatchOption[] }
const rec = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const keys = ['controlId','acceptanceId','acceptanceLineId','acceptanceVersion','serviceTypeId','serviceTypeVersion','unitId','unitProfileId',
  'unitProfileVersion','quantityScale','acceptedQuantity','availableQuantity','invoiceLineIds']
export function decodeUnorderedServiceMatchOptions(v: unknown, invoice: IncomingInvoice, page: number): UnorderedServiceMatchPage | null {
  if (!rec(v) || !exact(v, ['invoiceId','invoiceVersion','pageIndex','hasMore','items']) || invoice.status !== 'Recorded'
    || v.invoiceId !== invoice.id || v.invoiceVersion !== invoice.version || !version(v.invoiceVersion) || v.pageIndex !== page
    || typeof v.hasMore !== 'boolean' || !Array.isArray(v.items) || v.items.length > 25) return null
  for (const item of v.items) {
    if (!rec(item) || !exact(item, keys) || !['controlId','acceptanceId','acceptanceLineId','serviceTypeId','unitId','unitProfileId'].every(k => guid(item[k]))
      || !version(item.acceptanceVersion) || !version(item.serviceTypeVersion) || !version(item.unitProfileVersion)
      || !Number.isSafeInteger(item.quantityScale) || (item.quantityScale as number) < 0 || (item.quantityScale as number) > 6
      || !invoiceQuantity(item.acceptedQuantity) || !invoiceQuantity(item.availableQuantity)
      || !(sameDecimal(item.acceptedQuantity, item.availableQuantity) || positiveDifference(item.acceptedQuantity, item.availableQuantity) !== null)
      || !Array.isArray(item.invoiceLineIds) || item.invoiceLineIds.length === 0 || item.invoiceLineIds.length > invoice.lines.length
      || new Set(item.invoiceLineIds).size !== item.invoiceLineIds.length) return null
    for (const id of item.invoiceLineIds) {
      const line = invoice.lines.find(x => x.id === id)
      if (!guid(id) || line === undefined || line.linePurpose !== 'service' || line.serviceTypeId !== item.serviceTypeId || line.unitId !== item.unitId) return null
    }
  }
  if (new Set(v.items.map(x => x.controlId)).size !== v.items.length) return null
  return v as unknown as UnorderedServiceMatchPage
}
export async function fetchUnorderedServiceMatchOptions(company: string, invoice: IncomingInvoice, page: number, signal: AbortSignal): Promise<ViewOutcome<UnorderedServiceMatchPage>> {
  try {
    const query = new URLSearchParams({ expectedVersion: invoice.version, pageIndex: String(page) })
    const response = await fetch(`${API_BASE}/purchasing/invoices/${encodeURIComponent(invoice.id)}/unordered-service-match-options?${query}`,
      { headers: purchasingHeaders(company), signal, cache: 'no-store' })
    if (response.status !== 200) return { type: 'http', status: response.status }
    const value: unknown = await response.json().catch(() => null), decoded = decodeUnorderedServiceMatchOptions(value, invoice, page)
    return decoded === null ? { type: 'malformed' } : { type: 'ok-single', data: decoded }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
