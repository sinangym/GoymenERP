import { isCertificateRequest, type CertificateRequest } from '../ui/certificateRequest'
import { decodeLinePrice, isPurchasingGuid as guid, isPurchasingVersion as version, type PurchaseOrderLinePrice } from './contract'

export const ORDER_REVISION_STATES = ['Requested', 'Approved', 'Refused'] as const
export const ORDER_REVISION_RATE_STATES = ['NotApplicable', 'Open', 'Invoiced', 'NeedsLineApproval'] as const
export const ORDER_REVISION_LINE_STATES = ['Open', 'Invoiced', 'NeedsLineApproval'] as const

/** `price` null with `pricePending` false: the line has a price this person may not see. */
export interface RevisableLine { readonly lineId: string; readonly lineNo: number; readonly productId: string; readonly unitId: string; readonly ordered: string
  readonly accepted: string; readonly pricePending: boolean; readonly price: PurchaseOrderLinePrice | null; readonly state: typeof ORDER_REVISION_LINE_STATES[number]
  /** null: this line's certificate request is not revised (a service, or a cancelled order). */
  readonly certificateRequest: CertificateRequest | null }
export interface RevisionPrice { readonly lineId: string; readonly lineNo: number; readonly wasPending: boolean
  readonly previousPrice: PurchaseOrderLinePrice | null; readonly price: PurchaseOrderLinePrice | null }
export interface RevisionCertificate { readonly lineId: string; readonly lineNo: number; readonly previous: CertificateRequest; readonly current: CertificateRequest }
export interface RevisionRate { readonly rate: string; readonly rateDate: string }
/** `revisionNo` null: a refused proposal never got a number. */
export interface OrderRevisionItem { readonly revisionId: string; readonly revisionNo: number | null; readonly state: typeof ORDER_REVISION_STATES[number]
  readonly currencyCode: string | null; readonly prices: readonly RevisionPrice[]; readonly certificates: readonly RevisionCertificate[]
  readonly exchangeRate: { readonly previous: RevisionRate | null; readonly current: RevisionRate } | null; readonly reason: string; readonly requestedAtUtc: string
  readonly decisionReason: string | null; readonly decidedAtUtc: string | null; readonly changed: boolean; readonly canApprove: boolean; readonly canRefuse: boolean }
/** ALS-D9: the revision in force, the lines whose price may change and every proposal. */
export interface OrderRevisions { readonly orderId: string; readonly orderVersion: string; readonly revisionNo: number; readonly priceDisclosure: 'Visible' | 'Withheld'
  readonly currency: { readonly currencyId: string; readonly currencyCode: string; readonly scale: number } | null
  readonly exchangeRate: RevisionRate | null; readonly rateState: typeof ORDER_REVISION_RATE_STATES[number]
  readonly canRequest: boolean; readonly lines: readonly RevisableLine[]; readonly revisions: readonly OrderRevisionItem[] }
export interface OrderRevisionResponse { readonly revisionId: string; readonly order: OrderRevisions; readonly isReplay: boolean; readonly originalCorrelationId: string }
export interface RevisionPriceInput { readonly unitPrice: string; readonly discountPercent?: string; readonly discountAmount?: string
  readonly deferralPercent?: string; readonly deferralAmount?: string }
export type OrderRevisionCommand = { readonly action: 'request'; readonly request: { readonly expectedVersion: string
  readonly prices: readonly { readonly lineId: string; readonly price: RevisionPriceInput }[]; readonly reason: string; readonly currencyId?: string
  readonly certificates?: readonly { readonly lineId: string; readonly certificateRequest: CertificateRequest }[]; readonly exchangeRate?: RevisionRate } }
  | { readonly action: 'decision'; readonly revisionId: string; readonly request: { readonly approved: boolean; readonly reason: string | null } }

const LINE = ['lineId', 'lineNo', 'productId', 'unitId', 'ordered', 'accepted', 'pricePending', 'price', 'state', 'certificateRequest'] as const
const PRICE = ['lineId', 'lineNo', 'wasPending', 'previousPrice', 'price'] as const
const ITEM = ['revisionId', 'revisionNo', 'state', 'currencyCode', 'prices', 'certificates', 'exchangeRate', 'reason', 'requestedAtUtc', 'decisionReason', 'decidedAtUtc', 'changed', 'canApprove', 'canRefuse'] as const
const VIEW = ['orderId', 'orderVersion', 'revisionNo', 'priceDisclosure', 'currency', 'exchangeRate', 'rateState', 'canRequest', 'lines', 'revisions'] as const
function exact<K extends string>(value: unknown, keys: readonly K[]): value is Record<K, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
    && Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}
const amount = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d{0,17})(?:\.\d{0,5}[1-9])?$/u.test(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const flag = (value: unknown): value is boolean => typeof value === 'boolean'
const count = (value: unknown, least: number): value is number => typeof value === 'number' && Number.isSafeInteger(value) && value >= least
const among = <T extends string>(value: unknown, names: readonly T[]): value is T => names.some((name) => name === value)
const instant = (value: unknown): value is string => typeof value === 'string' && value.length <= 64
  && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/u.test(value) && !Number.isNaN(Date.parse(value))
const list = <T>(value: unknown, item: (entry: unknown) => entry is T, id: (entry: T) => string): value is readonly T[] =>
  Array.isArray(value) && value.every(item) && new Set(value.map(id)).size === value.length
const rated = (value: unknown): value is RevisionRate => exact(value, ['rate', 'rateDate']) && typeof value.rate === 'string'
  && /^(?:0|[1-9]\d{0,17})(?:\.\d{0,9}[1-9])?$/u.test(value.rate) && /[1-9]/u.test(value.rate) && typeof value.rateDate === 'string'
  && /^\d{4}-\d{2}-\d{2}$/u.test(value.rateDate) && !Number.isNaN(Date.parse(value.rateDate))
const certified = (value: unknown): value is RevisionCertificate => exact(value, ['lineId', 'lineNo', 'previous', 'current']) && guid(value.lineId) && count(value.lineNo, 1)
  && isCertificateRequest(value.previous) && isCertificateRequest(value.current) && value.previous !== value.current
const rateChange = (value: unknown): boolean => exact(value, ['previous', 'current']) && (value.previous === null || rated(value.previous)) && rated(value.current)
/** A price is there exactly when prices are shown and the line has one. */
const priced = (value: unknown, visible: boolean, has: boolean): boolean => visible && has ? decodeLinePrice(value) !== null : value === null

const line = (visible: boolean) => (value: unknown): value is RevisableLine => exact(value, LINE) && guid(value.lineId) && count(value.lineNo, 1) && guid(value.productId)
  && guid(value.unitId) && amount(value.ordered) && amount(value.accepted) && flag(value.pricePending) && priced(value.price, visible, !value.pricePending)
  && among(value.state, ORDER_REVISION_LINE_STATES) && (value.certificateRequest === null || isCertificateRequest(value.certificateRequest))
const price = (visible: boolean) => (value: unknown): value is RevisionPrice => exact(value, PRICE) && guid(value.lineId) && count(value.lineNo, 1) && flag(value.wasPending)
  && priced(value.previousPrice, visible, !value.wasPending) && priced(value.price, visible, true)
const item = (visible: boolean) => (value: unknown): value is OrderRevisionItem => {
  if (!exact(value, ITEM) || !guid(value.revisionId) || !(value.revisionNo === null || count(value.revisionNo, 2)) || !among(value.state, ORDER_REVISION_STATES)
    || !(value.currencyCode === null || text(value.currencyCode)) || !list(value.prices, price(visible), (entry) => entry.lineId)
    || !list(value.certificates, certified, (entry) => entry.lineId) || !(value.exchangeRate === null || rateChange(value.exchangeRate))
    || value.prices.length === 0 && value.certificates.length === 0 && value.exchangeRate === null
    || !text(value.reason) || !instant(value.requestedAtUtc) || !(value.decisionReason === null || text(value.decisionReason))
    || !flag(value.changed) || !flag(value.canApprove) || !flag(value.canRefuse) || (value.revisionNo === null) !== (value.state === 'Refused')) return false
  return value.state === 'Requested' ? value.decidedAtUtc === null && value.decisionReason === null && !(value.canApprove && (value.changed || !visible))
    : instant(value.decidedAtUtc) && !value.canApprove && !value.canRefuse && !value.changed && (value.state === 'Approved' || value.decisionReason !== null)
}
export function decodeOrderRevisions(value: unknown, orderId: string): OrderRevisions | null {
  if (!exact(value, VIEW) || !guid(value.orderId) || value.orderId.toLowerCase() !== orderId.toLowerCase() || !version(value.orderVersion) || !count(value.revisionNo, 1)
    || !among(value.priceDisclosure, ['Visible', 'Withheld'] as const) || !flag(value.canRequest)
    || !(value.exchangeRate === null || rated(value.exchangeRate)) || !among(value.rateState, ORDER_REVISION_RATE_STATES)) return null
  const visible = value.priceDisclosure === 'Visible', { currency } = value
  if (!(currency === null || exact(currency, ['currencyId', 'currencyCode', 'scale']) && guid(currency.currencyId) && text(currency.currencyCode) && count(currency.scale, 0))
    || !list(value.lines, line(visible), (entry) => entry.lineId) || !list(value.revisions, item(visible), (entry) => entry.revisionId)) return null
  const pending = value.revisions.filter((entry) => entry.state === 'Requested').length
  if (pending > 1 || value.canRequest && (pending > 0 || !visible || value.rateState !== 'Open' && !value.lines.some((entry) => entry.state === 'Open' || entry.certificateRequest !== null))
    || currency === null && (value.lines.some((entry) => !entry.pricePending) || value.exchangeRate !== null || value.rateState !== 'NotApplicable')) return null
  return value as unknown as OrderRevisions
}
export function decodeOrderRevisionResponse(value: unknown, orderId: string, replay: boolean): OrderRevisionResponse | null {
  if (!exact(value, ['revisionId', 'order', 'isReplay', 'originalCorrelationId']) || !guid(value.revisionId) || value.isReplay !== replay
    || !text(value.originalCorrelationId)) return null
  const order = decodeOrderRevisions(value.order, orderId)
  return order === null || !order.revisions.some((entry) => entry.revisionId === value.revisionId) ? null
    : { revisionId: value.revisionId, order, isReplay: replay, originalCorrelationId: value.originalCorrelationId }
}
