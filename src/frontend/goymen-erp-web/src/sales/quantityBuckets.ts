/**
 * AG-049: the four mutually exclusive quantity buckets of a bağlantı or an order line and the two figures beyond the share (really
 * over-shipped; requested beyond it), what the order shipped in total and what is left of the bağlantı (SAT-D561), exactly as the server computed them (SalesQuantityBucketsV1). Nothing is summed or recomputed here: a null bucket is "hesaplanamadı", never 0.
 */
export interface QuantityBuckets {
  readonly productUndetermined: string
  readonly notRequested: string | null
  readonly openRequested: string | null
  readonly countedShipped: string | null
  readonly overShipped: string | null
  readonly requestedBeyondShare: string | null
  readonly totalShipped: string | null
  readonly remaining: string | null
  readonly returned: string | null
  readonly withCustomer: string | null
  readonly shareCorrectionWaiting: string | null
}

const QUANTITY = /^(0|[1-9][0-9]*)(\.[0-9]+)?$/
const KEYS = ['productUndetermined', 'notRequested', 'openRequested', 'countedShipped', 'overShipped', 'requestedBeyondShare',
  'totalShipped', 'remaining', 'returned', 'withCustomer', 'shareCorrectionWaiting'] as const

/** Strict: exactly the eleven keys; the first is quantity text; the seven shipment figures and, apart from them, the three return figures are all quantity text or all null. */
export function decodeQuantityBuckets(value: unknown): QuantityBuckets | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const item = value as Record<string, unknown>
  const own = Object.keys(item)
  if (own.length !== KEYS.length || !KEYS.every((key) => own.includes(key))) return null
  const isQuantity = (text: unknown): text is string => typeof text === 'string' && QUANTITY.test(text)
  if (!isQuantity(item.productUndetermined)) return null
  const rest = [item.notRequested, item.openRequested, item.countedShipped, item.overShipped, item.requestedBeyondShare,
    item.totalShipped, item.remaining]
  if (!rest.every(isQuantity) && !rest.every((text) => text === null)) return null
  const returns = [item.returned, item.withCustomer, item.shareCorrectionWaiting]
  if (!returns.every(isQuantity) && !returns.every((text) => text === null)) return null
  return {
    productUndetermined: item.productUndetermined,
    notRequested: item.notRequested as string | null,
    openRequested: item.openRequested as string | null,
    countedShipped: item.countedShipped as string | null,
    overShipped: item.overShipped as string | null,
    requestedBeyondShare: item.requestedBeyondShare as string | null,
    totalShipped: item.totalShipped as string | null,
    remaining: item.remaining as string | null,
    returned: item.returned as string | null,
    withCustomer: item.withCustomer as string | null,
    shareCorrectionWaiting: item.shareCorrectionWaiting as string | null,
  }
}
