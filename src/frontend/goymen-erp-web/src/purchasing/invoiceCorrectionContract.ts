import { isPurchasingGuid as guid } from './contract'
import { isDateOnly } from '../finance/dateOnly'
import { INCOMING_INVOICE_STATUSES, invoiceQuantity, type IncomingInvoice, type IncomingInvoiceStatus } from './incomingInvoiceContract'

/** One receipt of the waiting invoice, in the unit it was bought in. All numbers are the server's text; nothing is computed here. */
export interface InvoiceCorrectionReceipt { readonly purchaseOrderId: string; readonly purchaseOrderNumber: string | null; readonly orderLineNo: number
  readonly goodsAcceptanceId: string; readonly acceptedAtUtc: string; readonly productId: string; readonly unitId: string; readonly acceptedQuantity: string
  readonly returnedQuantity: string; readonly remainingQuantity: string; readonly invoicedQuantity: string
  /** null: Purchasing does not know it, which is not zero. */
  readonly expectedNet: string | null }
export interface InvoiceCorrectionDocument { readonly invoiceId: string; readonly officialNumber: string; readonly invoiceDate: string; readonly status: IncomingInvoiceStatus
  readonly net: string; readonly payable: string; readonly linked: boolean; readonly blockedCode?: string }
/** ALS-D168: what a waiting invoice waits for. An expectation and the debt Finance accepted are never one number. */
export interface InvoiceCorrection { readonly invoiceId: string; readonly invoiceVersion: string; readonly currencyId: string; readonly expectedNet: string | null
  readonly confirmedPayable: string | null; readonly receipts: readonly InvoiceCorrectionReceipt[]; readonly documents: readonly InvoiceCorrectionDocument[] }

const VIEW = ['invoiceId', 'invoiceVersion', 'currencyId', 'expectedNet', 'confirmedPayable', 'receipts', 'documents'] as const
const RECEIPT = ['purchaseOrderId', 'purchaseOrderNumber', 'orderLineNo', 'goodsAcceptanceId', 'acceptedAtUtc', 'productId', 'unitId', 'acceptedQuantity',
  'returnedQuantity', 'remainingQuantity', 'invoicedQuantity', 'expectedNet'] as const
const DOCUMENT = ['invoiceId', 'officialNumber', 'invoiceDate', 'status', 'net', 'payable', 'linked'] as const
function exact<K extends string>(value: unknown, keys: readonly K[]): value is Record<K, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value) && Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}
const text = (value: unknown): value is string => typeof value === 'string' && value.length > 0 && value.trim() === value
const quantity = (value: unknown) => value === '0' || invoiceQuantity(value)
const instant = (value: unknown) => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T.*(Z|\+00:00)$/.test(value) && Number.isFinite(Date.parse(value))

export function decodeInvoiceCorrection(value: unknown, invoice: IncomingInvoice): InvoiceCorrection | null {
  const money = (amount: unknown) => typeof amount === 'string' && /^(0|[1-9]\d*)(\.\d+)?$/.test(amount) && (amount.split('.')[1] ?? '').length === invoice.moneyScale
  if (!exact(value, VIEW) || value.invoiceId !== invoice.id || value.invoiceVersion !== invoice.version || value.currencyId !== invoice.currencyId
    || (value.expectedNet !== null && !money(value.expectedNet)) || (value.confirmedPayable !== null && !money(value.confirmedPayable))
    || !Array.isArray(value.receipts) || value.receipts.length === 0 || !Array.isArray(value.documents)) return null
  const receipts = new Set<unknown>(), documents = new Set<unknown>(), linked = invoice.closure?.correction?.correctedInvoiceId
  for (const item of value.receipts as readonly unknown[]) {
    if (!exact(item, RECEIPT) || !guid(item.purchaseOrderId) || !guid(item.goodsAcceptanceId) || receipts.has(item.goodsAcceptanceId)
      || (item.purchaseOrderNumber !== null && !text(item.purchaseOrderNumber)) || !Number.isSafeInteger(item.orderLineNo) || (item.orderLineNo as number) < 1
      || !instant(item.acceptedAtUtc) || ![item.acceptedQuantity, item.returnedQuantity, item.remainingQuantity, item.invoicedQuantity].every(quantity)
      || (item.expectedNet !== null && !money(item.expectedNet))
      || !invoice.lines.some((line) => line.productId === item.productId && line.unitId === item.unitId)) return null
    receipts.add(item.goodsAcceptanceId)
  }
  // One unknown part makes the whole unknown; a total beside it would be read as complete.
  if ((value.expectedNet === null) !== (value.receipts as readonly { expectedNet: unknown }[]).some((item) => item.expectedNet === null)) return null
  for (const item of value.documents as readonly unknown[]) {
    const blocked = typeof item === 'object' && item !== null && Object.hasOwn(item, 'blockedCode')
    if (!exact<string>(item, blocked ? [...DOCUMENT, 'blockedCode'] : DOCUMENT) || !guid(item.invoiceId) || item.invoiceId === invoice.id || documents.has(item.invoiceId)
      || !text(item.officialNumber) || typeof item.invoiceDate !== 'string' || !isDateOnly(item.invoiceDate) || !INCOMING_INVOICE_STATUSES.some((status) => status === item.status)
      || !money(item.net) || !money(item.payable) || item.linked !== (item.invoiceId === linked) || (blocked && !text(item.blockedCode))) return null
    documents.add(item.invoiceId)
  }
  return value as unknown as InvoiceCorrection
}
