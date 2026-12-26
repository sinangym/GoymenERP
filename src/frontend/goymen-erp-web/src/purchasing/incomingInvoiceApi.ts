import { API_BASE, purchasingHeaders } from './api'
import { decodeInvoiceCorrection } from './invoiceCorrectionContract'
import { post } from './receiptAdjustmentApi'
import { decodeIncomingInvoice, decodeInvoiceCommand, decodeInvoicePage, decodeInvoiceReceipts, decodeInvoiceAdditionalCosts, decodeInvoiceClosureOptions,
  type IncomingInvoice, type IncomingInvoiceLine, type InvoiceCommand } from './incomingInvoiceContract'
import type { ViewOutcome } from '../shell/uiState'
import { decodeInvoiceDuplicateCheck } from './invoiceDuplicateContract'
import { decodeInvoiceWeightCommand, decodeInvoiceWeights, decodePendingInvoiceWeights, type InvoiceWeightCommand } from './invoiceWeightContract'
const base = `${API_BASE}/purchasing/invoices`
export async function read<T>(company: string, path: string, signal: AbortSignal, decode: (body: unknown) => T | null): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(path, { headers: purchasingHeaders(company), signal, cache: 'no-store' })
    if (response.status !== 200) return response.status >= 200 && response.status < 300
      ? { type: 'malformed' } : { type: 'http', status: response.status }
    let body: unknown
    try { body = await response.json() } catch { return { type: 'malformed' } }
    const data = decode(body)
    return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal.aborted ? { type: 'fence-stale' } : { type: navigator.onLine ? 'network-error' : 'offline' } }
}
export const fetchIncomingInvoices = (company: string, officialNumber: string, pageIndex: number, signal: AbortSignal) =>
  read(company, `${base}?${new URLSearchParams({ officialNumber, pageIndex: String(pageIndex) })}`, signal,
    (body) => decodeInvoicePage(body, company, pageIndex))
/** YOL-D259: finalised invoices Finance has not taken yet. */
export const fetchFinancePendingInvoices = (company: string, pageIndex: number, signal: AbortSignal) =>
  read(company, `${base}?${new URLSearchParams({ financePending: 'true', pageIndex: String(pageIndex) })}`, signal, (body) => {
    const page = decodeInvoicePage(body, company, pageIndex)
    return page?.items.every((item) => item.status === 'FinancePending') ? page : null
  })
export const fetchIncomingInvoice = (company: string, id: string, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(id)}`, signal, (body) => decodeIncomingInvoice(body, company, id))
export const fetchInvoiceReceipts = (company: string, invoice: IncomingInvoice, line: IncomingInvoiceLine, pageIndex: number, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(invoice.id)}/lines/${encodeURIComponent(line.id)}/receipt-candidates?pageIndex=${pageIndex}`,
    signal, (body) => decodeInvoiceReceipts(body, invoice, line, pageIndex))
export const fetchInvoiceAdditionalCosts = (company: string, invoice: IncomingInvoice, line: IncomingInvoiceLine, pageIndex: number, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(invoice.id)}/lines/${encodeURIComponent(line.id)}/additional-cost-candidates?pageIndex=${pageIndex}`,
    signal, body => decodeInvoiceAdditionalCosts(body, invoice, line, pageIndex))
/** ALS-D157: the returns this invoice may be closed with; the command reads them again. */
export const fetchInvoiceClosureOptions = (company: string, invoice: IncomingInvoice, pageIndex: number, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(invoice.id)}/closure-options?pageIndex=${pageIndex}`, signal, (body) => decodeInvoiceClosureOptions(body, invoice, pageIndex))
/** ALS-D168: what a waiting invoice waits for; the command reads it again under the orders' locks. */
export const fetchInvoiceCorrection = (company: string, invoice: IncomingInvoice, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(invoice.id)}/correction`, signal, (body) => decodeInvoiceCorrection(body, invoice))
export const submitInvoiceCommand = (company: string, id: string, command: InvoiceCommand, key: string) =>
  post(company, `${base}/${encodeURIComponent(id)}/${command.action}`, command.request, key, 200,
    (body, replay) => decodeInvoiceCommand(body, company, id, replay))
/** WP15 (1.16): the rule-based duplicate warning of a recorded invoice (read-only; never blocks). */
export const fetchInvoiceDuplicates = (company: string, id: string, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(id)}/duplicates`, signal, (body) => decodeInvoiceDuplicateCheck(body, id))
/** ALS-D162: the weight of a partly invoiced piece receipt; the answer and the approval are two people's commands. */
export const fetchInvoiceWeights = (company: string, id: string, signal: AbortSignal) =>
  read(company, `${base}/${encodeURIComponent(id)}/weight-shares`, signal, (body) => decodeInvoiceWeights(body, id))
export const fetchPendingInvoiceWeights = (company: string, signal: AbortSignal) =>
  read(company, `${base}/pending-weights`, signal, decodePendingInvoiceWeights)
export const submitInvoiceWeightCommand = (company: string, id: string, command: InvoiceWeightCommand, key: string) =>
  post(company, `${base}/${encodeURIComponent(id)}/weight-shares/${command.action}`, command.request, key, 200,
    (body, replay) => decodeInvoiceWeightCommand(body, id, replay))
