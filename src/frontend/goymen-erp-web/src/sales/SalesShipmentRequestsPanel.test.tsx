/**
 * AG-109 (DEC-SAL-003, K-04): the shipment request panel shows the server's text (8 t requested, 5 t shipped, 3 t open), sends a
 * new request with the line ledger's version ("0" before the first), names the exceeds-line refusal and keeps the same key for the
 * retry of an unknown outcome. Checked through the presentational view with a stub transport. Every identity is synthetic.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import type { OrderCommandOutcome } from './orderAttempt'
import { decodeLineShipmentRequests, showsShipmentRequests, type LineShipmentRequests, type ShipmentRequestMutation } from './salesShipmentRequest'
import { SALES_SHIPMENT_REQUEST_TEXT as T } from './salesShipmentRequestText'
import { ShipmentRequestsView, type PendingShipmentRequestAction } from './SalesShipmentRequestsPanel'

const ORDER = '6d6d6d6d-6d6d-4d6d-8d6d-6d6d6d6d6d6d'
const LINE = '7e7e7e7e-7e7e-4e7e-8e7e-7e7e7e7e7e7e'
const OTHER_LINE = '0b0b0b0b-0b0b-4b0b-8b0b-0b0b0b0b0b0b'
const REQUEST = '9a9a9a9a-9a9a-4a9a-8a9a-9a9a9a9a9a9a'

const ledgerWire = {
  orderId: ORDER, orderLineId: LINE, unitId: '33333333-3333-4333-8333-333333333333', lineQuantity: '20', requestedQuantity: '8',
  openRequestedQuantity: '3', availableToRequest: '12', shippedKnown: true, version: '1', hasUnlinkedLegacyShipment: false,
  requests: [{
    requestId: REQUEST, revision: 1, quantity: '8', shippedQuantity: '5', openQuantity: '3', requestedDate: '2026-12-21',
    deliveryAddress: null,
    revisions: [{ revision: 1, quantity: '8', delta: '8', requestedDate: '2026-12-21', deliveryAddress: null, change: 'Requested',
      recordedBy: 'synthetic-seller', recordedAtUtc: '2026-12-20T06:00:00+00:00', reason: null }],
  }],
}

const lines = [{ lineId: LINE, lineNo: 1, product: 'SENTETIK-1' }, { lineId: OTHER_LINE, lineNo: 2, product: 'SENTETIK-2' }]

afterEach(cleanup)

describe('SalesShipmentRequestsPanel', () => {
  it('is shown on an approved order and on a once-approved order with a pending or rejected revision (A10, AG-110)', () => {
    expect(showsShipmentRequests({ approvalState: 'Approved', revision: 'Rev.0' })).toBe(true)
    expect(showsShipmentRequests({ approvalState: 'PendingApproval', revision: 'Rev.1' })).toBe(true)
    expect(showsShipmentRequests({ approvalState: 'Rejected', revision: 'Rev.1' })).toBe(true)
    expect(showsShipmentRequests({ approvalState: 'Preparing', revision: 'Rev.2' })).toBe(true)
    expect(showsShipmentRequests({ approvalState: 'PendingApproval', revision: 'Rev.0' })).toBe(false)
    expect(showsShipmentRequests({ approvalState: 'Rejected', revision: 'Rev.0' })).toBe(false)
  })

  it('decodes strictly and shows the server numbers', () => {
    const ledger = decodeLineShipmentRequests(ledgerWire) as LineShipmentRequests
    expect(decodeLineShipmentRequests({ ...ledgerWire, extra: 1 })).toBeNull()
    render(<ShipmentRequestsView lines={lines} requests={[ledger]} canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    expect(screen.getByTestId('sales-shipment-requests-1-numbers').textContent).toBe(T.numbers('20', '8', '3', '12'))
    expect(screen.getByTestId('sales-shipment-requests-2-none')).toBeTruthy()
    expect(screen.queryByTestId('sales-shipment-requests-1-legacy-note')).toBeNull()
  })

  it('S29: notes a shipment made before the request link only when the server says so, and refuses a missing or non-boolean flag', () => {
    const { hasUnlinkedLegacyShipment: _omitted, ...withoutFlag } = ledgerWire
    expect(decodeLineShipmentRequests(withoutFlag)).toBeNull()
    expect(decodeLineShipmentRequests({ ...ledgerWire, hasUnlinkedLegacyShipment: 'true' })).toBeNull()
    const ledger = decodeLineShipmentRequests({ ...ledgerWire, hasUnlinkedLegacyShipment: true }) as LineShipmentRequests
    expect(ledger.hasUnlinkedLegacyShipment).toBe(true)
    render(<ShipmentRequestsView lines={lines} requests={[ledger]} canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    expect(screen.getByTestId('sales-shipment-requests-1-legacy-note').textContent).toBe(T.legacyUnlinkedShipment)
  })

  it('requests with version 0 on a line without requests and names the exceeds-line refusal', async () => {
    const send = vi.fn(async (_: PendingShipmentRequestAction): Promise<OrderCommandOutcome<ShipmentRequestMutation>> => ({
      type: 'http', status: 422,
      problem: { status: 422, code: 'sales_shipment_request_exceeds_line', correlationId: null, errors: [] } as any,
    }))
    render(<ShipmentRequestsView lines={lines} requests={[]} canWrite send={send} onRecorded={vi.fn()} />)
    fireEvent.change(screen.getByLabelText(T.quantity, { selector: '#sales-shipment-requests-2-quantity' }), { target: { value: '25' } })
    fireEvent.change(screen.getByLabelText(T.date, { selector: '#sales-shipment-requests-2-date' }), { target: { value: '2026-12-22' } })
    fireEvent.submit(screen.getByTestId('sales-shipment-requests-2-form'))
    await waitFor(() => expect(screen.getByTestId('sales-shipment-requests-notice').textContent)
      .toContain(T.problem.sales_shipment_request_exceeds_line))
    const action = send.mock.calls[0][0]
    expect(action.kind === 'request' ? action.payload : null)
      .toEqual({ expectedVersion: '0', quantity: '25', requestedDate: '2026-12-22', deliveryAddress: null })
  })

  it('shows why a line waits during a pending revision and offers no new request on it (AG-110 Option 3)', () => {
    render(<ShipmentRequestsView lines={lines} requests={[]} canWrite send={vi.fn()} onRecorded={vi.fn()}
      holds={[{ orderLineId: LINE, hold: 'None' }, { orderLineId: OTHER_LINE, hold: 'LineRevisionPending' }]} />)
    expect(screen.getByTestId('sales-shipment-requests-1-form')).toBeTruthy()
    expect(screen.getByTestId('sales-shipment-requests-2-hold').textContent).toBe(T.hold.LineRevisionPending)
    expect(screen.queryByTestId('sales-shipment-requests-2-form')).toBeNull()
  })

  it('keeps the same key for the retry of an unknown outcome', async () => {
    const send = vi.fn(async (_: PendingShipmentRequestAction): Promise<OrderCommandOutcome<ShipmentRequestMutation>> => ({ type: 'offline' }))
    render(<ShipmentRequestsView lines={lines} requests={[]} canWrite send={send} onRecorded={vi.fn()} />)
    fireEvent.change(screen.getByLabelText(T.quantity, { selector: '#sales-shipment-requests-1-quantity' }), { target: { value: '2' } })
    fireEvent.change(screen.getByLabelText(T.date, { selector: '#sales-shipment-requests-1-date' }), { target: { value: '2026-12-22' } })
    fireEvent.submit(screen.getByTestId('sales-shipment-requests-1-form'))
    await waitFor(() => expect(screen.getByTestId('sales-shipment-requests-retry')).toBeTruthy())
    fireEvent.click(screen.getByTestId('sales-shipment-requests-retry'))
    await waitFor(() => expect(send).toHaveBeenCalledTimes(2))
    expect(send.mock.calls[1][0].key).toBe(send.mock.calls[0][0].key)
  })
})
