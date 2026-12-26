import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'

export const RETURN_SHARE_STATES = ['Unknown', 'Waiting', 'Approved', 'Known'] as const
export const RETURN_SHARE_CLAIM_STATES = ['Requested', 'Approved', 'Refused'] as const

export interface ReturnShareInvoice { readonly invoiceId: string; readonly documentNo: string; readonly invoiceDate: string; readonly quantity: string }
/** `changed`: the receipt's invoices or returns moved under it, so it can only be refused. */
export interface ReturnShareClaim { readonly claimId: string; readonly state: typeof RETURN_SHARE_CLAIM_STATES[number]; readonly invoicedQuantity: string
  readonly uninvoicedQuantity: string; readonly dispatchNo: string; readonly invoiceIds: readonly string[]; readonly reason: string; readonly requestedAtUtc: string
  readonly decisionReason: string | null; readonly decidedAtUtc: string | null; readonly changed: boolean; readonly canApprove: boolean; readonly canRefuse: boolean }
export interface ReturnShareReturn { readonly supplierReturnId: string; readonly goodsAcceptanceId: string; readonly lineId: string; readonly lineNo: number
  readonly productId: string; readonly unitId: string; readonly quantity: string; readonly returnedAtUtc: string; readonly state: typeof RETURN_SHARE_STATES[number]
  readonly maximumInvoiced: string; readonly maximumUninvoiced: string; readonly invoices: readonly ReturnShareInvoice[]; readonly claims: readonly ReturnShareClaim[] }
export interface ReturnShares { readonly orderId: string; readonly orderVersion: string; readonly canRequest: boolean; readonly returns: readonly ReturnShareReturn[] }
export interface ReturnShareResponse { readonly claimId: string; readonly order: ReturnShares; readonly isReplay: boolean; readonly originalCorrelationId: string }
export type ReturnShareCommand = { readonly action: 'request'; readonly request: { readonly expectedVersion: string; readonly supplierReturnId: string
  readonly goodsAcceptanceId: string; readonly invoicedQuantity: string; readonly uninvoicedQuantity: string; readonly dispatchNo: string
  readonly invoiceIds: readonly string[]; readonly reason: string } }
  | { readonly action: 'decision'; readonly claimId: string; readonly request: { readonly approved: boolean; readonly reason: string | null } }

const INVOICE = ['invoiceId', 'documentNo', 'invoiceDate', 'quantity'] as const
const CLAIM = ['claimId', 'state', 'invoicedQuantity', 'uninvoicedQuantity', 'dispatchNo', 'invoiceIds', 'reason', 'requestedAtUtc', 'decisionReason', 'decidedAtUtc', 'changed', 'canApprove', 'canRefuse'] as const
const RETURN = ['supplierReturnId', 'goodsAcceptanceId', 'lineId', 'lineNo', 'productId', 'unitId', 'quantity', 'returnedAtUtc', 'state', 'maximumInvoiced', 'maximumUninvoiced', 'invoices', 'claims'] as const
const VIEW = ['orderId', 'orderVersion', 'canRequest', 'returns'] as const
function exact<K extends string>(value: unknown, keys: readonly K[]): value is Record<K, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
    && Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}
const amount = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d{0,17})(?:\.\d{0,9}[1-9])?$/u.test(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const flag = (value: unknown): value is boolean => typeof value === 'boolean'
const among = <T extends string>(value: unknown, names: readonly T[]): value is T => names.some((name) => name === value)
const instant = (value: unknown): value is string => typeof value === 'string' && value.length <= 64
  && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/u.test(value) && !Number.isNaN(Date.parse(value))
const list = <T>(value: unknown, item: (entry: unknown) => entry is T, id: (entry: T) => string): value is readonly T[] =>
  Array.isArray(value) && value.every(item) && new Set(value.map(id)).size === value.length
/** An invoice that could not be read has no number; the server still names it. */
const invoice = (value: unknown): value is ReturnShareInvoice => exact(value, INVOICE) && guid(value.invoiceId) && typeof value.documentNo === 'string'
  && typeof value.invoiceDate === 'string' && /^\d{4}-\d{2}-\d{2}$/u.test(value.invoiceDate) && amount(value.quantity)
function claim(value: unknown): value is ReturnShareClaim {
  if (!exact(value, CLAIM) || !guid(value.claimId) || !among(value.state, RETURN_SHARE_CLAIM_STATES) || !amount(value.invoicedQuantity) || !amount(value.uninvoicedQuantity)
    || !text(value.dispatchNo) || !list(value.invoiceIds, guid, (entry) => entry) || !text(value.reason) || !instant(value.requestedAtUtc)
    || !(value.decisionReason === null || text(value.decisionReason)) || !flag(value.changed) || !flag(value.canApprove) || !flag(value.canRefuse)) return false
  return value.state === 'Requested' ? value.decidedAtUtc === null && value.decisionReason === null && !(value.canApprove && value.changed)
    : instant(value.decidedAtUtc) && !value.canApprove && !value.canRefuse && !value.changed && (value.state === 'Approved' || value.decisionReason !== null)
}
function returned(value: unknown): value is ReturnShareReturn {
  if (!exact(value, RETURN) || !guid(value.supplierReturnId) || !guid(value.goodsAcceptanceId) || !guid(value.lineId) || typeof value.lineNo !== 'number'
    || !Number.isSafeInteger(value.lineNo) || value.lineNo < 1 || !guid(value.productId) || !guid(value.unitId) || !amount(value.quantity) || !instant(value.returnedAtUtc)
    || !among(value.state, RETURN_SHARE_STATES) || !amount(value.maximumInvoiced) || !amount(value.maximumUninvoiced)
    || !list(value.invoices, invoice, (entry) => entry.invoiceId) || !list(value.claims, claim, (entry) => entry.claimId)) return false
  const waiting = value.claims.filter((entry) => entry.state === 'Requested').length
  return waiting === (value.state === 'Waiting' ? 1 : 0) && (value.state !== 'Approved' || value.claims.some((entry) => entry.state === 'Approved'))
}
export function decodeReturnShares(value: unknown, orderId: string): ReturnShares | null {
  return exact(value, VIEW) && guid(value.orderId) && value.orderId.toLowerCase() === orderId.toLowerCase() && version(value.orderVersion) && flag(value.canRequest)
    && list(value.returns, returned, (entry) => entry.supplierReturnId) ? value as unknown as ReturnShares : null
}
export function decodeReturnShareResponse(value: unknown, orderId: string, replay: boolean): ReturnShareResponse | null {
  if (!exact(value, ['claimId', 'order', 'isReplay', 'originalCorrelationId']) || !guid(value.claimId) || value.isReplay !== replay || !text(value.originalCorrelationId)) return null
  const order = decodeReturnShares(value.order, orderId)
  return order === null || !order.returns.some((entry) => entry.claims.some((item) => item.claimId === value.claimId)) ? null
    : { claimId: value.claimId, order, isReplay: replay, originalCorrelationId: value.originalCorrelationId }
}
