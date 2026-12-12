/**
 * B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410): the service (HZM) order lines of one customer account
 * that can be invoiced without a dispatch note, pinned to
 * `GET /api/v1/sales/invoices/service-line-candidates?companyAccountId=<id>[&cursor=<next>]` (`sales.invoices.read`, no amount).
 * The server pages the account's orders newest first; `nextCursor` reads the next page (null on the last).
 *
 * A line is listed with what the server says is still uninvoiced (`remaining`, > 0); the screen proposes that quantity and
 * never computes a cap itself — a larger quantity is the server's 409 `service_line_over_invoiced`. Strict decoder: exact keys,
 * canonical decimals, each order line once, every order line of the account that was asked for; anything else is `malformed`.
 */

import { headers, readFailure, request } from './api'
import { isReferenceId } from './wirePrimitives'
import type { ViewOutcome } from '../shell/uiState'

export const SALES_INVOICE_SERVICE_LINE_CANDIDATES_PATH = '/sales/invoices/service-line-candidates'

export interface InvoiceServiceLineCandidate {
  readonly salesOrderId: string
  readonly salesOrderNo: string
  readonly salesOrderLineId: string
  readonly lineNo: number
  readonly productId: string
  /** The product and order unit as the order line recorded them (the dispatch-share candidate's "product as recorded"). */
  readonly productCode: string
  readonly productName: string
  readonly unitId: string
  readonly unitCode: string
  readonly ordered: string
  readonly invoiced: string
  readonly remaining: string
}

export interface InvoiceServiceLineCandidates {
  readonly items: readonly InvoiceServiceLineCandidate[]
  /** The server's cursor of the next page; null on the last. Opaque: sent back as it came, never built here. */
  readonly nextCursor: string | null
}

/** One service line as the person chose it for an invoice draft: the order line and the canonical quantity text. */
export interface InvoiceServiceLineChoice {
  readonly salesOrderId: string
  readonly salesOrderLineId: string
  readonly quantity: string
}

type Wire = Record<string, unknown>

function exact(value: unknown, keys: readonly string[]): Wire | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const obj = value as Wire
  if (Object.keys(obj).length !== keys.length) return null
  for (const key of keys) if (!Object.hasOwn(obj, key)) return null
  return obj
}

const DECIMAL_RE = /^(0|[1-9]\d*)(\.\d*[1-9])?$/
const TEXT_MAX = 512
const CURSOR_MAX = 512
const isCursor = (v: unknown): v is string | null => v === null || (typeof v === 'string' && v.length > 0 && v.length <= CURSOR_MAX)
const isText = (v: unknown): v is string => typeof v === 'string' && v.trim().length > 0 && v.length <= TEXT_MAX
const isDecimal = (v: unknown): v is string => typeof v === 'string' && v.length <= 64 && DECIMAL_RE.test(v)
const isPositiveDecimal = (v: unknown): v is string => isDecimal(v) && /[1-9]/.test(v)
const isPositiveInt = (v: unknown): v is number => typeof v === 'number' && Number.isInteger(v) && v >= 1

const ITEM_KEYS = [
  'salesOrderId', 'salesOrderNo', 'salesOrderLineId', 'lineNo', 'productId', 'productCode', 'productName', 'unitId', 'unitCode',
  'ordered', 'invoiced', 'remaining',
] as const

function decodeItem(value: unknown): InvoiceServiceLineCandidate | null {
  const o = exact(value, ITEM_KEYS)
  if (o === null || !isReferenceId(o.salesOrderId) || !isText(o.salesOrderNo) || !isReferenceId(o.salesOrderLineId)
    || !isPositiveInt(o.lineNo) || !isReferenceId(o.productId) || !isText(o.productCode) || !isText(o.productName)
    || !isReferenceId(o.unitId) || !isText(o.unitCode) || !isPositiveDecimal(o.ordered)
    || !isDecimal(o.invoiced) || !isPositiveDecimal(o.remaining)) return null
  return {
    salesOrderId: o.salesOrderId, salesOrderNo: o.salesOrderNo, salesOrderLineId: o.salesOrderLineId, lineNo: o.lineNo,
    productId: o.productId, productCode: o.productCode, productName: o.productName, unitId: o.unitId, unitCode: o.unitCode,
    ordered: o.ordered, invoiced: o.invoiced, remaining: o.remaining,
  }
}

/** `SalesInvoiceServiceLineCandidatesResponse`: each order line once. */
export function decodeInvoiceServiceLineCandidates(value: unknown): InvoiceServiceLineCandidates | null {
  const o = exact(value, ['items', 'nextCursor'])
  if (o === null || !Array.isArray(o.items) || !isCursor(o.nextCursor)) return null
  const seen = new Set<string>()
  const items: InvoiceServiceLineCandidate[] = []
  for (const entry of o.items) {
    const item = decodeItem(entry)
    if (item === null || seen.has(item.salesOrderLineId.toLowerCase())) return null
    seen.add(item.salesOrderLineId.toLowerCase())
    items.push(item)
  }
  return { items, nextCursor: o.nextCursor }
}

export const invoiceServiceLineCandidatesPath = (companyAccountId: string, cursor: string | null = null) =>
  `${SALES_INVOICE_SERVICE_LINE_CANDIDATES_PATH}?${new URLSearchParams(
    cursor === null ? { companyAccountId } : { companyAccountId, cursor },
  ).toString()}`

export async function fetchInvoiceServiceLineCandidates(
  companyId: string,
  companyAccountId: string,
  signal?: AbortSignal,
  cursor: string | null = null,
): Promise<ViewOutcome<InvoiceServiceLineCandidates>> {
  const raw = await request(invoiceServiceLineCandidatesPath(companyAccountId, cursor), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const candidates = decodeInvoiceServiceLineCandidates(raw.body)
  return candidates === null ? { type: 'malformed' } : { type: 'ok-single', data: candidates }
}

/** How the screen names a service line: the order's number and the line number. */
export const serviceLineLabel = (line: Pick<InvoiceServiceLineCandidate, 'salesOrderNo' | 'lineNo'>) =>
  `${line.salesOrderNo} / ${line.lineNo}`
