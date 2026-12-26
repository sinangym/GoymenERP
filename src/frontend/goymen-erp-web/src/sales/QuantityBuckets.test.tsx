/** AG-049: the server's four buckets — strict decoding and display as they are (nothing recomputed on the screen). */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, within } from '@testing-library/react'
import { decodeQuantityBuckets } from './quantityBuckets'
import { decodeOrderShipmentRequests } from './salesShipmentRequest'
import { QUANTITY_BUCKETS_TEXT as T } from './salesText'
import { ShipmentRequestsView } from './SalesShipmentRequestsPanel'

const ORDER = '6d6d6d6d-6d6d-4d6d-8d6d-6d6d6d6d6d6d'
const LINE = '7e7e7e7e-7e7e-4e7e-8e7e-7e7e7e7e7e7e'
const KG = '66666666-6666-4666-8666-666666666666'
const BUCKETS = { productUndetermined: '80', notRequested: '12', openRequested: '3', countedShipped: '5', overShipped: '0', requestedBeyondShare: '0', totalShipped: '5', remaining: '95', returned: null, withCustomer: null, shareCorrectionWaiting: null }

afterEach(cleanup)

describe('AG-049 quantity buckets', () => {
  it('decodes exactly the eleven server figures, all seven shipment figures known or all unknown', () => {
    expect(decodeQuantityBuckets(BUCKETS)).toEqual(BUCKETS)
    const unknown = { productUndetermined: '80', notRequested: null, openRequested: null, countedShipped: null, overShipped: null, requestedBeyondShare: null, totalShipped: null, remaining: null, returned: null, withCustomer: null, shareCorrectionWaiting: null }
    expect(decodeQuantityBuckets(unknown)).toEqual(unknown)
    for (const wrong of [
      { ...BUCKETS, countedShipped: null },
      { ...BUCKETS, remaining: null, returned: null, withCustomer: null, shareCorrectionWaiting: null },
      { ...BUCKETS, productUndetermined: null },
      { ...BUCKETS, notRequested: '-1' },
      { ...BUCKETS, extra: '1' },
      (({ requestedBeyondShare: _omit, ...rest }) => rest)(BUCKETS),
    ]) {
      expect(decodeQuantityBuckets(wrong)).toBeNull()
    }
  })

  it('reads the order answer with or without the buckets and refuses a malformed bucket', () => {
    const base = { orderId: ORDER, lines: [], holds: [] }
    expect(decodeOrderShipmentRequests(base, ORDER)?.quantityBuckets).toEqual([])
    const withBuckets = { ...base, quantityBuckets: [{ orderLineId: LINE, unitId: KG, buckets: { ...BUCKETS, productUndetermined: '0' } }] }
    expect(decodeOrderShipmentRequests(withBuckets, ORDER)?.quantityBuckets[0].buckets.productUndetermined).toBe('0')
    expect(decodeOrderShipmentRequests({ ...base, quantityBuckets: [{ orderLineId: LINE, unitId: KG, buckets: {} }] }, ORDER)).toBeNull()
  })

  it('shows an order line its four buckets as the server sent them — the first is 0 — and an unknown one as not computable', () => {
    render(<ShipmentRequestsView lines={[{ lineId: LINE, lineNo: 1, product: 'SENTETIK-1', unitCode: 'kg' }]} requests={[]}
      buckets={[{ orderLineId: LINE, unitId: KG, buckets: { productUndetermined: '0', notRequested: '0', openRequested: '25', countedShipped: '0', overShipped: '0', requestedBeyondShare: '5', totalShipped: '0', remaining: '20', returned: null, withCustomer: null, shareCorrectionWaiting: null } }]}
      canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    const row = screen.getByTestId(`sales-order-quantity-buckets-${LINE}`)
    expect(within(row).getAllByRole('cell').map((cell) => cell.textContent)).toEqual(['Satır 1', '0 kg', '0 kg', '25 kg', '0 kg', '0 kg', '0 kg', '5 kg', '20 kg'])
    cleanup()

    render(<ShipmentRequestsView lines={[{ lineId: LINE, lineNo: 1, product: 'SENTETIK-1', unitCode: 'kg' }]} requests={[]}
      buckets={[{ orderLineId: LINE, unitId: KG, buckets: { productUndetermined: '0', notRequested: null, openRequested: null, countedShipped: null, overShipped: null, requestedBeyondShare: null, totalShipped: null, remaining: null, returned: null, withCustomer: null, shareCorrectionWaiting: null } }]}
      canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    expect(within(screen.getByTestId(`sales-order-quantity-buckets-${LINE}`)).getAllByRole('cell').map((cell) => cell.textContent))
      .toEqual(['Satır 1', '0 kg', T.unknown, T.unknown, T.unknown, T.unknown, T.unknown, T.unknown, T.unknown])
  })
})
