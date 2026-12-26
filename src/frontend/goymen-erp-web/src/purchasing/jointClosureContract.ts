import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'

export const JOINT_CLOSURE_STATES = ['Requested', 'Approved', 'Refused'] as const
export const JOINT_MATERIAL_STATES = ['None', 'Found', 'Unavailable'] as const
export const JOINT_MATERIAL_PLACES = ['AtSubcontractor', 'OnTheWayOut', 'OnTheWayBack'] as const

/** One open line; `serviceOrderId` null is the order's own goods line. All quantities are the server's text; nothing is computed here. */
export interface JointOpenLine { readonly serviceOrderId: string | null; readonly documentNumber: string | null; readonly lineId: string; readonly lineNo: number | null
  readonly name: string | null; readonly unitId: string; readonly unitCode: string | null; readonly ordered: string; readonly accepted: string; readonly remaining: string
  readonly canSelect: boolean }
export type JointClosingLine = Omit<JointOpenLine, 'remaining' | 'canSelect'> & { readonly closing: string }
export interface JointMaterial { readonly subcontractorPartyId: string; readonly transferId: string; readonly place: typeof JOINT_MATERIAL_PLACES[number]
  readonly labelCode: string; readonly quantityKg: string | null
  /** Present and true when the label also holds goods of another purchase. */ readonly sharedWithOtherSource?: true }
export interface JointServiceOrder { readonly serviceOrderId: string; readonly documentNumber: string; readonly version: string
  /** `Unavailable`: the stock side did not answer, which is not "nothing there". */
  readonly materialState: typeof JOINT_MATERIAL_STATES[number]; readonly materials: readonly JointMaterial[] }
export interface JointClosureItem { readonly closureId: string; readonly state: typeof JOINT_CLOSURE_STATES[number]; readonly goods: JointClosingLine | null
  readonly services: readonly JointClosingLine[]; readonly noLinkedLine: boolean; readonly reason: string; readonly requestedAtUtc: string
  readonly decisionReason: string | null; readonly decidedAtUtc: string | null; readonly balanceChanged: boolean; readonly canApprove: boolean; readonly canRefuse: boolean }
/** ALS-D167: the undelivered goods of an order and the undone work bought for them. */
export interface JointClosure { readonly orderId: string; readonly orderVersion: string; readonly isJoint: boolean; readonly canRequest: boolean; readonly isSuggested: boolean
  readonly goods: readonly JointOpenLine[]; readonly services: readonly JointOpenLine[]; readonly serviceOrders: readonly JointServiceOrder[]
  readonly closures: readonly JointClosureItem[] }
export interface JointClosureResponse { readonly closureId: string; readonly order: JointClosure; readonly isReplay: boolean; readonly originalCorrelationId: string }
export type JointClosureCommand = { readonly action: 'request'; readonly request: { readonly expectedVersion: string; readonly goodsLineId: string | null
  readonly serviceOrders: readonly { readonly serviceOrderId: string; readonly expectedVersion: string }[]; readonly serviceLineIds: readonly string[]
  readonly noLinkedLine: boolean; readonly reason: string } }
  | { readonly action: 'decision'; readonly closureId: string; readonly request: { readonly approved: boolean; readonly reason: string | null } }

const LINE = ['serviceOrderId', 'documentNumber', 'lineId', 'lineNo', 'name', 'unitId', 'unitCode', 'ordered', 'accepted'] as const
const MATERIAL = ['subcontractorPartyId', 'transferId', 'place', 'labelCode', 'quantityKg'] as const
const DOCUMENT = ['serviceOrderId', 'documentNumber', 'version', 'materialState', 'materials'] as const
const ITEM = ['closureId', 'state', 'goods', 'services', 'noLinkedLine', 'reason', 'requestedAtUtc', 'decisionReason', 'decidedAtUtc', 'balanceChanged', 'canApprove', 'canRefuse'] as const
const VIEW = ['orderId', 'orderVersion', 'isJoint', 'canRequest', 'isSuggested', 'goods', 'services', 'serviceOrders', 'closures'] as const
function exact<K extends string>(value: unknown, keys: readonly K[]): value is Record<K, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
    && Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}
const amount = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d{0,17})(?:\.\d{0,5}[1-9])?$/u.test(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const textOrNull = (value: unknown): value is string | null => value === null || text(value)
const flag = (value: unknown): value is boolean => typeof value === 'boolean'
const among = <T extends string>(value: unknown, names: readonly T[]): value is T => names.some((name) => name === value)
const instant = (value: unknown): value is string => typeof value === 'string' && value.length <= 64
  && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/u.test(value) && !Number.isNaN(Date.parse(value))
const list = <T>(value: unknown, item: (entry: unknown) => entry is T, id: (entry: T) => string): value is readonly T[] =>
  Array.isArray(value) && value.every(item) && new Set(value.map(id)).size === value.length

/** The order's own line has its number; a service document's line has its document and its name. */
function line(value: Record<typeof LINE[number], unknown>, own: boolean): boolean {
  return guid(value.lineId) && guid(value.unitId) && textOrNull(value.unitCode) && amount(value.ordered) && amount(value.accepted)
    && (own ? value.serviceOrderId === null && value.documentNumber === null && value.name === null
      && typeof value.lineNo === 'number' && Number.isSafeInteger(value.lineNo) && value.lineNo >= 1
      : guid(value.serviceOrderId) && text(value.documentNumber) && text(value.name) && value.lineNo === null)
}
const open = (own: boolean) => (value: unknown): value is JointOpenLine => exact(value, [...LINE, 'remaining', 'canSelect']) && line(value, own)
  && amount(value.remaining) && value.remaining !== '0' && flag(value.canSelect)
const closing = (own: boolean) => (value: unknown): value is JointClosingLine => exact(value, [...LINE, 'closing']) && line(value, own)
  && amount(value.closing) && value.closing !== '0'
const material = (value: unknown): value is JointMaterial => (exact(value, MATERIAL)
  || (exact(value, [...MATERIAL, 'sharedWithOtherSource']) && value.sharedWithOtherSource === true)) && guid(value.subcontractorPartyId) && guid(value.transferId)
  && among(value.place, JOINT_MATERIAL_PLACES) && text(value.labelCode) && (value.quantityKg === null || amount(value.quantityKg))
const document = (value: unknown): value is JointServiceOrder => exact(value, DOCUMENT) && guid(value.serviceOrderId) && text(value.documentNumber)
  && version(value.version) && among(value.materialState, JOINT_MATERIAL_STATES) && Array.isArray(value.materials) && value.materials.every(material)
  && (value.materialState === 'Found') === (value.materials.length > 0)
function item(value: unknown): value is JointClosureItem {
  if (!exact(value, ITEM) || !guid(value.closureId) || !among(value.state, JOINT_CLOSURE_STATES) || !(value.goods === null || closing(true)(value.goods))
    || !list(value.services, closing(false), (entry) => entry.lineId) || value.goods === null && value.services.length === 0 || !flag(value.noLinkedLine)
    || !text(value.reason) || !instant(value.requestedAtUtc) || !textOrNull(value.decisionReason)
    || !flag(value.balanceChanged) || !flag(value.canApprove) || !flag(value.canRefuse)) return false
  return value.state === 'Requested' ? value.decidedAtUtc === null && value.decisionReason === null && !(value.balanceChanged && value.canApprove)
    : instant(value.decidedAtUtc) && !value.canApprove && !value.canRefuse && !value.balanceChanged && (value.state === 'Approved' || value.decisionReason !== null)
}
export function decodeJointClosure(value: unknown, orderId: string): JointClosure | null {
  if (!exact(value, VIEW) || !guid(value.orderId) || value.orderId.toLowerCase() !== orderId.toLowerCase() || !version(value.orderVersion)
    || !flag(value.isJoint) || !flag(value.canRequest) || !flag(value.isSuggested)
    || !list(value.goods, open(true), (entry) => entry.lineId) || !list(value.services, open(false), (entry) => entry.lineId)
    || !list(value.serviceOrders, document, (entry) => entry.serviceOrderId) || !list(value.closures, item, (entry) => entry.closureId)) return null
  const { services, serviceOrders, closures } = value, pending = closures.filter((entry) => entry.state === 'Requested').length
  // Every open service line names a document whose version goes back with the request.
  if (services.some((entry) => !serviceOrders.some((order) => order.serviceOrderId === entry.serviceOrderId)) || pending > 1 || value.canRequest && (!value.isJoint || pending > 0)) return null
  return { orderId: value.orderId, orderVersion: value.orderVersion, isJoint: value.isJoint, canRequest: value.canRequest, isSuggested: value.isSuggested,
    goods: value.goods, services, serviceOrders, closures }
}
export function decodeJointClosureResponse(value: unknown, orderId: string, replay: boolean): JointClosureResponse | null {
  if (!exact(value, ['closureId', 'order', 'isReplay', 'originalCorrelationId']) || !guid(value.closureId) || value.isReplay !== replay
    || !text(value.originalCorrelationId)) return null
  const order = decodeJointClosure(value.order, orderId)
  return order === null || !order.closures.some((entry) => entry.closureId === value.closureId) ? null
    : { closureId: value.closureId, order, isReplay: replay, originalCorrelationId: value.originalCorrelationId }
}
