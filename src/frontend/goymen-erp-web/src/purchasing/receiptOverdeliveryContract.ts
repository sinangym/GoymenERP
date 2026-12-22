/**
 * AG-177 (ALS-D114; `PurchaseReceiptOverdeliveryV1`): how a receipt compares with what was expected, as the server judged and
 * recorded it. The screen shows the figures as received; it never recomputes an excess, a threshold or an outcome.
 */
export const RECEIPT_OVERDELIVERY_OUTCOMES = ['None', 'Silent', 'Warning', 'ApprovalRequired'] as const
export type ReceiptOverdeliveryOutcome = typeof RECEIPT_OVERDELIVERY_OUTCOMES[number]

export interface ReceiptOverdelivery {
  readonly outcome: ReceiptOverdeliveryOutcome
  /** What was expected: the chosen delivery slice's remainder or the order line's. */
  readonly basis: 'DeliverySlice' | 'OrderLine'
  readonly expectedQuantity: string
  readonly excessQuantity: string
  readonly orderLineExcessQuantity: string
  readonly deliverySliceId?: string
  readonly deliveryScheduleVersion?: string
  /** The Ayarlar thresholds in force when the delivery was entered; absent on a line that is not in kilograms. */
  readonly warningPercent?: string
  readonly approvalPercent?: string
  readonly policyVersion?: string
}

/** One slice of the line's current schedule a receipt may be linked to (`PurchaseReceiptDeliverySliceOptionV1`). */
export interface ReceiptDeliverySlice {
  readonly sliceId: string
  readonly sliceNo: number
  readonly deliveryDate: string
  readonly scheduleVersion: string
  readonly quantity: string
  readonly linkedReceivedQuantity: string
  readonly remainingQuantity: string
}

const REQUIRED = ['outcome', 'basis', 'expectedQuantity', 'excessQuantity', 'orderLineExcessQuantity'] as const
const LINK = ['deliverySliceId', 'deliveryScheduleVersion'] as const
const POLICY = ['warningPercent', 'approvalPercent', 'policyVersion'] as const
const SLICE = ['sliceId', 'sliceNo', 'deliveryDate', 'scheduleVersion', 'quantity', 'linkedReceivedQuantity', 'remainingQuantity'] as const
const DECIMAL = /^(?:0|[1-9]\d*)(?:\.\d*[1-9])?$/
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const EMPTY_GUID = '00000000-0000-0000-0000-000000000000'

const canonical = (value: unknown): value is string => typeof value === 'string' && DECIMAL.test(value)
const guid = (value: unknown): value is string => typeof value === 'string' && GUID.test(value) && value !== EMPTY_GUID
const version = (value: unknown): value is string => typeof value === 'string' && /^[1-9]\d{0,18}$/.test(value)
const record = (value: unknown): Record<string, unknown> | null => typeof value === 'object' && value !== null && !Array.isArray(value)
  ? value as Record<string, unknown> : null
/** All of the group's members, none of them, or neither (a partial group). */
const group = (source: Record<string, unknown>, names: readonly string[]): 'all' | 'none' | 'partial' => {
  const present = names.filter((name) => Object.hasOwn(source, name)).length
  return present === names.length ? 'all' : present === 0 ? 'none' : 'partial'
}

/**
 * Strict and fail closed: the slice link is there exactly for the slice basis, the thresholds all together or not at all, and the
 * outcome agrees with the excess (None ⇔ no excess; Silent and Warning exist only with thresholds). Anything else is `null`.
 */
export function decodeReceiptOverdelivery(value: unknown): ReceiptOverdelivery | null {
  const source = record(value)
  if (source === null || !REQUIRED.every((name) => Object.hasOwn(source, name))
    || !Object.keys(source).every((name) => ([...REQUIRED, ...LINK, ...POLICY] as readonly string[]).includes(name))
    || !(RECEIPT_OVERDELIVERY_OUTCOMES as readonly unknown[]).includes(source.outcome)
    || (source.basis !== 'DeliverySlice' && source.basis !== 'OrderLine')
    || !canonical(source.expectedQuantity) || !canonical(source.excessQuantity) || !canonical(source.orderLineExcessQuantity)) return null
  const link = group(source, LINK), policy = group(source, POLICY)
  if (link !== (source.basis === 'DeliverySlice' ? 'all' : 'none') || policy === 'partial') return null
  if (link === 'all' && (!guid(source.deliverySliceId) || !version(source.deliveryScheduleVersion))) return null
  if (policy === 'all' && (!canonical(source.warningPercent) || !canonical(source.approvalPercent) || !version(source.policyVersion))) return null
  if ((source.outcome === 'None') !== (source.excessQuantity === '0')) return null
  if ((source.outcome === 'Silent' || source.outcome === 'Warning') && policy !== 'all') return null
  return source as unknown as ReceiptOverdelivery
}

/** True when the judgement answers the slice link that was sent (none sent ⇔ judged against the order line). */
export function overdeliveryAnswersLink(judged: ReceiptOverdelivery | undefined,
  sent: { readonly deliverySliceId?: string; readonly deliveryScheduleVersion?: string }): boolean {
  if (sent.deliverySliceId === undefined) return judged?.deliverySliceId === undefined
  return judged?.deliverySliceId?.toLowerCase() === sent.deliverySliceId.toLowerCase()
    && judged.deliveryScheduleVersion === sent.deliveryScheduleVersion
}

/** The current schedule's slices: numbered 1..n, one schedule version, no slice twice; an empty list is never published. */
export function decodeReceiptDeliverySlices(value: unknown): readonly ReceiptDeliverySlice[] | null {
  if (!Array.isArray(value) || value.length === 0 || value.length > 500) return null
  const seen = new Set<string>()
  let schedule: unknown
  for (let index = 0; index < value.length; index++) {
    const slice = record(value[index])
    if (slice === null || Object.keys(slice).length !== SLICE.length || !SLICE.every((name) => Object.hasOwn(slice, name))
      || !guid(slice.sliceId) || seen.has(slice.sliceId.toLowerCase()) || slice.sliceNo !== index + 1
      || typeof slice.deliveryDate !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(slice.deliveryDate) || !version(slice.scheduleVersion)
      || !canonical(slice.quantity) || slice.quantity === '0' || !canonical(slice.linkedReceivedQuantity)
      || !canonical(slice.remainingQuantity)) return null
    if (index > 0 && slice.scheduleVersion !== schedule) return null
    schedule = slice.scheduleVersion
    seen.add(slice.sliceId.toLowerCase())
  }
  return value as readonly ReceiptDeliverySlice[]
}
