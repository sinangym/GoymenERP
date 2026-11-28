import { API_BASE, purchasingHeaders } from './api'
import { sameDecimal, positiveDifference } from '../finance/decimalText'
import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'
import type { IncomingInvoice, InvoiceAmounts } from './incomingInvoiceContract'
import type { ViewOutcome } from '../shell/uiState'
export interface UnorderedMatchOption { readonly reviewId: string; readonly invoiceLineId: string; readonly acceptanceId: string; readonly acceptanceLineId: string;
  readonly acceptanceVersion: string; readonly receiptId: string; readonly productId: string; readonly unitId: string; readonly unitProfileId: string;
  readonly unitProfileVersion: string; readonly quantity: string; readonly currencyId: string; readonly amounts: InvoiceAmounts; readonly functionalAmounts: InvoiceAmounts | null; readonly acceptedQuantity?: string }
export interface UnorderedMatchPage { readonly invoiceId: string; readonly invoiceVersion: string; readonly pageIndex: number; readonly hasMore: boolean; readonly items: readonly UnorderedMatchOption[] }
const record = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every(k => Object.hasOwn(v, k))
const quantity = (v: unknown): string | null => typeof v === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(v) && /[1-9]/.test(v)
  ? v.includes('.') ? v.replace(/0+$/, '').replace(/\.$/, '') : v : null
const amounts = (v: unknown, expected: InvoiceAmounts | null) => expected === null ? v === null : record(v)
  && exact(v, ['net','vat','withholding','payable']) && Object.entries(expected).every(([k, text]) => v[k] === text)
const keys = ['reviewId','invoiceLineId','acceptanceId','acceptanceLineId','acceptanceVersion','receiptId','productId','unitId','unitProfileId','unitProfileVersion','quantity','currencyId','amounts','functionalAmounts']
export function decodeUnorderedMatchOptions(v: unknown, invoice: IncomingInvoice, page: number): UnorderedMatchPage | null {
  if (!record(v) || !exact(v, ['invoiceId','invoiceVersion','pageIndex','hasMore','items']) || invoice.status !== 'Recorded'
    || v.invoiceId !== invoice.id || v.invoiceVersion !== invoice.version || !version(v.invoiceVersion) || v.pageIndex !== page
    || typeof v.hasMore !== 'boolean' || !Array.isArray(v.items) || v.items.length > 25) return null
  for (const item of v.items) {
    if (!record(item) || !exact(item, Object.hasOwn(item, 'acceptedQuantity') ? [...keys, 'acceptedQuantity'] : keys) || !['reviewId','invoiceLineId','acceptanceId','acceptanceLineId','receiptId','productId','unitId','unitProfileId'].every(k => guid(item[k]))
      || !version(item.acceptanceVersion) || !version(item.unitProfileVersion)) return null
    const line = invoice.lines.find(x => x.id === item.invoiceLineId)
    if (line === undefined || !['production-input','resale'].includes(line.linePurpose) || item.productId !== line.productId || item.unitId !== line.unitId
      || item.currencyId !== invoice.currencyId || quantity(item.quantity) === null || (item.acceptedQuantity === undefined ? quantity(item.quantity) !== quantity(line.quantity)
        : quantity(item.acceptedQuantity) === null || !(sameDecimal(item.quantity, item.acceptedQuantity as string)
          || positiveDifference(item.acceptedQuantity as string, item.quantity) !== null)
          || !(sameDecimal(item.quantity, line.quantity) || positiveDifference(line.quantity, item.quantity) !== null))
      || !amounts(item.amounts, line.amounts) || !amounts(item.functionalAmounts, line.functionalAmounts)) return null
  }
  if (new Set(v.items.map(item => item.reviewId)).size !== v.items.length) return null
  return v as unknown as UnorderedMatchPage
}
export async function fetchUnorderedMatchOptions(company: string, invoice: IncomingInvoice, page: number, signal: AbortSignal): Promise<ViewOutcome<UnorderedMatchPage>> {
  try {
    const query = new URLSearchParams({ expectedVersion: invoice.version, pageIndex: String(page) })
    const response = await fetch(`${API_BASE}/purchasing/invoices/${encodeURIComponent(invoice.id)}/unordered-match-options?${query}`,
      { headers: purchasingHeaders(company), signal, cache: 'no-store' })
    if (response.status !== 200) return { type: 'http', status: response.status }
    const value: unknown = await response.json().catch(() => null), decoded = decodeUnorderedMatchOptions(value, invoice, page)
    return decoded === null ? { type: 'malformed' } : { type: 'ok-single', data: decoded }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
