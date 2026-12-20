/**
 * AT-024 on S-04 ("Kısmi teslimat sipariş kalanını doğru tutar"): the "Teslimat durumu" section shows per line the
 * shipped / delivered / remaining / excess quantity exactly as the server answers it (read from Logistics' recorded
 * deliveries), reads it afresh on every open, never invents a number for a failed or foreign answer and derives no
 * tolerance or completion state. Component evidence, NOT_ENV: the API answers here are the harness's.
 * SAT-S11 (B-33): "Sevk eden" shows the shippers Logistics names as received, "Bilinmiyor" when a shipment names nobody
 * and "—" when nothing is shipped; a shipper list that does not fit the shipped quantity is refused.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor, within } from '@testing-library/react'
import detailResponseRaw from './examples/detail-response.json?raw'
import { decodeDeliveryProgress, decodeDraftDetail, decodeShipmentStatus, type DraftDetail } from './contract'
import { ORDER_DETAIL_TEXT } from './salesText'
import { COMPANY_A, installFetch, json, renderSalesApp } from './testHarness'

const T = ORDER_DETAIL_TEXT.deliveryProgress
const DRAFT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
const LINE = '66666666-6666-6666-6666-666666666666'
const KG = '44444444-4444-4444-4444-444444444444'

type Body = Record<string, any>

const APPROVED = {
  submittedBy: 'satis-1',
  submittedAtUtc: '2026-09-19T09:00:00Z',
  decidedBy: 'onay-1',
  decidedAtUtc: '2026-09-19T09:05:00Z',
  rejectionReason: null,
}
const NOT_YET = { submittedBy: null, submittedAtUtc: null, decidedBy: null, decidedAtUtc: null, rejectionReason: null }

function detail(state = 'Approved', revision = 'Rev.0', version = '4'): Body {
  const body = JSON.parse(detailResponseRaw) as Body
  body.draft.approvalState = state
  body.draft.revision = revision
  body.draft.version = version
  body.approval = state === 'Approved' ? APPROVED : NOT_YET
  return body
}

const SHIPPER = 'SENTETIK-sevk-1'

function progress(
  values: { shipped: string; delivered: string; remaining: string; excess?: string; shippedBy?: readonly string[] | null },
  version = '4',
): Body {
  // A shipped quantity names its shipper unless the case says otherwise; nothing shipped names nobody.
  const shippedBy = /^0+(\.0+)?$/.test(values.shipped) ? [] : [SHIPPER]
  return {
    draftVersion: version,
    lines: [{ lineId: LINE, lineNo: 1, orderUnitId: KG, ordered: '1000', excess: '0', shippedBy, ...values }],
  }
}

afterEach(() => {
  cleanup()
  try {
    window.localStorage.clear()
  } catch {
    // no storage here
  }
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const progressCalls = <C extends { readonly url: string }>(calls: readonly C[]) => calls.filter((call) => call.url.endsWith('/delivery-progress'))

describe('S-04 delivery progress (AT-024)', () => {
  it('shows backend invoiced and unbilled quantities verbatim with actual evidence and leaves legacy missing evidence unknown', async () => {
    const body = progress({ shipped: '600', delivered: '400', remaining: '425' })
    body.lines[0].invoiceProgress = { invoiced: '300.125', deliveredNotInvoiced: '274.875',
      sourceVersion: `sales.order-invoiced-quantities.v1/${'a'.repeat(64)}` }
    installFetch({ onDetail: () => json(detail()), onDeliveryProgress: () => json(body) })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)
    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-invoiced').textContent).toBe('300.125'))
    expect(screen.getByTestId('sales-delivery-progress-line-1-uninvoiced').textContent).toBe('274.875')
    expect(screen.getByTestId('sales-delivery-progress-line-1-remaining').textContent).toBe('425')
    cleanup()
    installFetch({ onDetail: () => json(detail()), onDeliveryProgress: () => json(progress({ shipped: '600', delivered: '400', remaining: '425' })) })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)
    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-invoiced').textContent).toBe(T.invoiceUnknown))
    expect(screen.getByTestId('sales-delivery-progress-line-1-uninvoiced').textContent).toBe(T.invoiceUnknown)
  })

  it.each([
    null, { invoiced: '1', deliveredNotInvoiced: '0', sourceVersion: 'unproven' },
    { invoiced: '-1', deliveredNotInvoiced: '0', sourceVersion: `sales.order-invoiced-quantities.v1/${'a'.repeat(64)}` },
    { invoiced: '1', deliveredNotInvoiced: '0', sourceVersion: `sales.order-invoiced-quantities.v1/${'a'.repeat(64)}`, amount: '10' },
  ])('rejects malformed additive invoice evidence instead of manufacturing quantities: %j', invoiceProgress => {
    const body = progress({ shipped: '600', delivered: '400', remaining: '425' })
    body.lines[0].invoiceProgress = invoiceProgress
    expect(decodeDeliveryProgress(body, decodeDraftDetail(detail(), DRAFT)!)).toBeNull()
  })

  it('shows the server’s shipped, delivered and remaining quantity per line through a company-bound read-only GET', async () => {
    const harness = installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => json(progress({ shipped: '600', delivered: '400', remaining: '600' })),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    const section = await screen.findByTestId('sales-delivery-progress')
    await within(section).findByTestId('sales-delivery-progress-line-1')
    expect(within(section).getByRole('heading', { name: T.heading })).toBeTruthy()
    expect(screen.getByTestId('sales-delivery-progress-line-1-shipped').textContent).toBe('600')
    expect(screen.getByTestId('sales-delivery-progress-line-1-delivered').textContent).toBe('400')
    expect(screen.getByTestId('sales-delivery-progress-line-1-remaining').textContent).toBe('600')
    expect(screen.getByTestId('sales-delivery-progress-line-1-excess').textContent).toBe('0')
    expect(screen.getByTestId('sales-delivery-progress-line-1-shipped-by').textContent).toBe(SHIPPER)
    expect(within(section).getByRole('columnheader', { name: T.shippedBy })).toBeTruthy()
    const [read] = progressCalls(harness.calls)
    expect(read).toMatchObject({ method: 'GET', companyId: COMPANY_A, idempotencyKey: null, body: null })
    expect(read.url).toContain(`/sales/drafts/${DRAFT}/delivery-progress`)
  })

  it.each([
    ['every shipper the owner names, in its order', { shipped: '600', shippedBy: ['SENTETIK-sevk-A', 'SENTETIK-sevk-b'] }, 'SENTETIK-sevk-A, SENTETIK-sevk-b'],
    ['unknown when a shipment names nobody — never a partial list', { shipped: '600', shippedBy: null }, T.shippedByUnknown],
    ['a dash when nothing is shipped yet', { shipped: '0', shippedBy: [] }, T.shippedByNone],
  ] as const)('shows the shippers (SAT-S11): %s', async (_, values, expected) => {
    installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => json(progress({ ...values, delivered: '0', remaining: '1000' })),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-shipped-by').textContent).toBe(expected))
    expect(screen.getByTestId('sales-delivery-progress-line-1-shipped').textContent).toBe(values.shipped)
  })

  it('reads afresh when the order is opened again, so a delivery recorded meanwhile shows', async () => {
    let delivered = '400'
    const harness = installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => json(delivered === '400'
        ? progress({ shipped: '600', delivered: '400', remaining: '600' })
        : progress({ shipped: '1000', delivered: '1000', remaining: '0' })),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)
    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-delivered').textContent).toBe('400'))

    cleanup()
    delivered = '1000'
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-delivered').textContent).toBe('1000'))
    expect(screen.getByTestId('sales-delivery-progress-line-1-remaining').textContent).toBe('0')
    expect(progressCalls(harness.calls)).toHaveLength(2)
  })

  it('shows more delivered than ordered as an excess fact with nothing remaining, and no completion or tolerance text', async () => {
    installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => json(progress({ shipped: '1000.5', delivered: '1000.5', remaining: '0', excess: '0.5' })),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-excess').textContent).toBe('0.5'))
    expect(screen.getByTestId('sales-delivery-progress-line-1-remaining').textContent).toBe('0')
    const section = screen.getByTestId('sales-delivery-progress')
    expect(within(section).queryByText(/tamamland|kapandı|tolerans içinde|tolerans dışı/i)).toBeNull()
  })

  it('is not read for a draft that was never approved, and is read for a revised draft back in preparation', async () => {
    const preparing = installFetch({ onDetail: () => json(detail('Preparing')) })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)
    await screen.findByRole('heading', { name: 'SO-2026-0001' })
    expect(screen.queryByTestId('sales-delivery-progress')).toBeNull()
    expect(progressCalls(preparing.calls)).toHaveLength(0)

    cleanup()
    vi.unstubAllGlobals()
    const revised = installFetch({
      onDetail: () => json(detail('Preparing', 'Rev.1')),
      onDeliveryProgress: () => json(progress({ shipped: '400', delivered: '400', remaining: '600' })),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)
    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-delivered').textContent).toBe('400'))
    expect(progressCalls(revised.calls)).toHaveLength(1)
  })

  it('shows no number when the owner cannot answer (503) and offers a read-only retry of the same URL', async () => {
    let failing = true
    const harness = installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => (failing
        ? json({ status: 503 }, 503)
        : json(progress({ shipped: '600', delivered: '400', remaining: '600' }))),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    const section = await screen.findByTestId('sales-delivery-progress')
    const alert = await within(section).findByRole('alert')
    expect(alert.getAttribute('data-state')).toBe('service-unavailable')
    expect(within(section).queryByTestId('sales-delivery-progress-line-1')).toBeNull()

    failing = false
    within(section).getByRole('button').click()
    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-delivered').textContent).toBe('400'))
    const reads = progressCalls(harness.calls)
    expect(reads).toHaveLength(2)
    expect(new Set(reads.map((call) => `${call.method} ${call.url}`)).size).toBe(1)
  })

  it('refuses an answer that does not describe exactly this detail and shows it as unexpected, never as numbers', async () => {
    installFetch({
      onDetail: () => json(detail()),
      // Another version than the detail's: stale for this screen.
      onDeliveryProgress: () => json(progress({ shipped: '600', delivered: '400', remaining: '600' }, '3')),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    const section = await screen.findByTestId('sales-delivery-progress')
    const alert = await within(section).findByRole('alert')
    expect(alert.getAttribute('data-state')).toBe('malformed-response')
    expect(within(section).queryByTestId('sales-delivery-progress-line-1')).toBeNull()
  })
})

describe('decodeDeliveryProgress', () => {
  const draftDetail = decodeDraftDetail(detail(), DRAFT) as DraftDetail

  it('keeps decimal text verbatim for the detail’s lines', () => {
    expect(decodeDeliveryProgress(progress({ shipped: '600.125', delivered: '0', remaining: '1000' }), draftDetail)).toEqual({
      draftVersion: '4',
      lines: [{
        lineId: LINE, lineNo: 1, orderUnitId: KG, ordered: '1000',
        shipped: '600.125', delivered: '0', remaining: '1000', excess: '0', shippedBy: [SHIPPER],
      }],
    })
  })

  it('keeps an unnamed shipment as null and nothing shipped as an empty list (SAT-S11)', () => {
    expect(decodeDeliveryProgress(progress({ shipped: '600', delivered: '0', remaining: '1000', shippedBy: null }), draftDetail)
      ?.lines[0].shippedBy).toBeNull()
    expect(decodeDeliveryProgress(progress({ shipped: '0.000', delivered: '0', remaining: '1000' }), draftDetail)
      ?.lines[0].shippedBy).toEqual([])
  })

  it.each([
    ['an unknown member', (body: Body) => { body.lines[0].closed = true }],
    ['a missing member', (body: Body) => { delete body.lines[0].excess }],
    ['a number for a quantity', (body: Body) => { body.lines[0].delivered = 400 }],
    ['a negative quantity', (body: Body) => { body.lines[0].remaining = '-1' }],
    ['another line', (body: Body) => { body.lines[0].lineId = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb' }],
    ['another unit', (body: Body) => { body.lines[0].orderUnitId = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb' }],
    ['another ordered quantity', (body: Body) => { body.lines[0].ordered = '999' }],
    ['a missing line', (body: Body) => { body.lines = [] }],
    ['another version', (body: Body) => { body.draftVersion = '5' }],
    ['a missing shipper list', (body: Body) => { delete body.lines[0].shippedBy }],
    ['a shipper list that is not a list', (body: Body) => { body.lines[0].shippedBy = SHIPPER }],
    ['a shipper that is not text', (body: Body) => { body.lines[0].shippedBy = [7] }],
    ['a blank shipper', (body: Body) => { body.lines[0].shippedBy = ['  '] }],
    ['an untrimmed shipper', (body: Body) => { body.lines[0].shippedBy = [` ${SHIPPER}`] }],
    ['a shipper above the actor length', (body: Body) => { body.lines[0].shippedBy = ['x'.repeat(129)] }],
    ['a repeated shipper', (body: Body) => { body.lines[0].shippedBy = [SHIPPER, SHIPPER] }],
    ['shippers out of ordinal order', (body: Body) => { body.lines[0].shippedBy = ['SENTETIK-sevk-b', 'SENTETIK-sevk-A'] }],
    ['no shipper for a shipped quantity', (body: Body) => { body.lines[0].shippedBy = [] }],
    ['a shipper for nothing shipped', (body: Body) => { body.lines[0].shipped = '0'; body.lines[0].delivered = '0' }],
    ['an unknown shipper for nothing shipped', (body: Body) => {
      body.lines[0].shipped = '0'; body.lines[0].delivered = '0'; body.lines[0].shippedBy = null
    }],
  ])('refuses %s', (_, mutate) => {
    const body = progress({ shipped: '600', delivered: '400', remaining: '600' })
    mutate(body)
    expect(decodeDeliveryProgress(body, draftDetail)).toBeNull()
  })
})

/** S17: SENTETIK unit ids of the "hazır" units (the server sends the Settings identity and code). */
const PIECE = '5e0cbe45-61cc-541a-834a-366355de36e5'
const METRE = '564b68b4-02a8-5e72-af2a-4f5cb9b91702'

/**
 * H-8 / YOL-D143: the shipment status of the one detail line (SENTETIK): open remainder and allocation as the server answers.
 * S17 (Sinan, 20 Dec 2026, KARARLAR.md @ 3fa2db1f): hazır per unit — 1250.5 kg in two allocations and 12 adet in one, apart.
 */
function shipment(values: Body = {}, version = '4'): Body {
  return {
    draftVersion: version,
    lines: [{
      lineId: LINE, lineNo: 1, orderUnitId: KG, unitCode: 'kg', remainingState: 'Measured', remaining: '600', unmeasuredReason: null,
      readyState: 'Allocated',
      ready: [{ unitId: KG, unitCode: 'kg', quantity: '1250.5', count: 2 }, { unitId: PIECE, unitCode: 'adet', quantity: '12', count: 1 }],
      ...values,
    }],
  }
}

const shipmentCalls = <C extends { readonly url: string }>(calls: readonly C[]) => calls.filter((call) => call.url.endsWith('/shipment-status'))

describe('S-04 delivery progress: açık kalan and hazır (H-8, YOL-D143)', () => {
  it('adds the two columns with distinct headers, joins the server figures by line id and reads them with a company-bound GET', async () => {
    const harness = installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => json(progress({ shipped: '400', delivered: '400', remaining: '600' })),
      onShipmentStatus: () => json(shipment({ lineId: LINE.toUpperCase() })),
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    const section = await screen.findByTestId('sales-delivery-progress')
    // S17: each unit in its own unit, Turkish digits, side by side — never converted or summed.
    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-ready').textContent).toBe('1.250,5 kg · 12 adet'))
    expect(screen.getByTestId('sales-delivery-progress-line-1-open-remaining').textContent).toBe(T.openRemainingValue('600', 'kg'))
    // The existing Kalan column keeps its own figure; the new columns are named apart (a11y: column headers in the table).
    expect(screen.getByTestId('sales-delivery-progress-line-1-remaining').textContent).toBe('600')
    const table = within(section).getByRole('table', { name: T.caption })
    expect(within(table).getByRole('columnheader', { name: T.openRemaining })).toBeTruthy()
    expect(within(table).getByRole('columnheader', { name: T.ready })).toBeTruthy()
    // S17: the header names no unit (it is no longer a kilogram column).
    expect(T.ready).toBe('Hazır (tahsis)')
    expect(T.ready).not.toContain('kg')
    expect(within(table).getByRole('columnheader', { name: T.remaining })).toBeTruthy()
    expect(T.openRemaining).not.toBe(T.remaining)
    expect(within(section).getByTestId('sales-delivery-progress-shipment-note').textContent).toContain('Sevkiyat raporu')
    const [read] = shipmentCalls(harness.calls)
    expect(read).toMatchObject({ method: 'GET', companyId: COMPANY_A, idempotencyKey: null, body: null })
    expect(read.url).toContain(`/sales/drafts/${DRAFT}/shipment-status`)
  })

  it.each([
    ['no allocation is a real 0', { readyState: 'None', ready: [] }, 'ready', T.readyNone],
    ['an order whose allocations cannot be stated per unit is unreadable, never 0', { readyState: 'Unreadable', ready: null }, 'ready', T.readyUnreadable],
    ['an unavailable owner is unreadable, never 0', { readyState: 'Unavailable', ready: null }, 'ready', T.shipmentUnreadable],
    ['a metre-only allocation in metres', { ready: [{ unitId: METRE, unitCode: 'm', quantity: '7.25', count: 1 }] }, 'ready', '7,25 m'],
    ['an unmeasured line names why, never a number', { remainingState: 'Unmeasured', remaining: null, unmeasuredReason: 'TolerancePolicyUnavailable' },
      'open-remaining', T.unmeasured.TolerancePolicyUnavailable],
    ['an order outside the open-order report shows a dash', { remainingState: 'NotOpen', remaining: null }, 'open-remaining', T.notOpen],
  ] as const)('shows %s', async (_, values, cell, expected) => {
    installFetch({ onDetail: () => json(detail()), onShipmentStatus: () => json(shipment(values)) })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)
    await waitFor(() => expect(screen.getByTestId(`sales-delivery-progress-line-1-${cell}`).textContent).toBe(expected))
  })

  it.each([
    ['not found (404)', () => json({ status: 404 }, 404)],
    ['unavailable (503)', () => json({ status: 503 }, 503)],
    ['malformed', () => json(shipment({ readyKg: '250.5' }))],
    ['for another version', () => json(shipment({}, '3'))],
  ] as const)('keeps the rest of the table when the shipment status read is %s and shows the two cells as unreadable, never 0', async (_, answer) => {
    installFetch({
      onDetail: () => json(detail()),
      onDeliveryProgress: () => json(progress({ shipped: '400', delivered: '400', remaining: '600' })),
      onShipmentStatus: answer,
    })
    renderSalesApp(`/satis/siparisler/${DRAFT}?sekme=gerceklesme`)

    await waitFor(() => expect(screen.getByTestId('sales-delivery-progress-line-1-ready').textContent).toBe(T.shipmentUnreadable))
    expect(screen.getByTestId('sales-delivery-progress-line-1-open-remaining').textContent).toBe(T.shipmentUnreadable)
    expect(screen.getByTestId('sales-delivery-progress-line-1-delivered').textContent).toBe('400')
    expect(screen.getByTestId('sales-delivery-progress-line-1-remaining').textContent).toBe('600')
    expect(within(screen.getByTestId('sales-delivery-progress')).queryByRole('alert')).toBeNull()
  })
})

describe('decodeShipmentStatus', () => {
  const draftDetail = decodeDraftDetail(detail(), DRAFT) as DraftDetail

  it('keeps decimal text verbatim and each state with exactly its own figures', () => {
    expect(decodeShipmentStatus(shipment(), draftDetail)?.lines[0]).toEqual({
      lineId: LINE, lineNo: 1, orderUnitId: KG, unitCode: 'kg', remainingState: 'Measured', remaining: '600', unmeasuredReason: null,
      readyState: 'Allocated',
      ready: [{ unitId: KG, unitCode: 'kg', quantity: '1250.5', count: 2 }, { unitId: PIECE, unitCode: 'adet', quantity: '12', count: 1 }],
    })
    expect(decodeShipmentStatus(shipment({ readyState: 'None', ready: [] }), draftDetail)?.lines[0].ready).toEqual([])
    expect(decodeShipmentStatus(shipment({ readyState: 'Unreadable', ready: null }), draftDetail)?.lines[0].ready).toBeNull()
  })

  it.each([
    ['an unknown member', (body: Body) => { body.lines[0].extra = 1 }],
    ['a missing member', (body: Body) => { delete body.lines[0].ready }],
    ['the old kilogram members', (body: Body) => { delete body.lines[0].ready; body.lines[0].readyKg = '250.5'; body.lines[0].readyCount = 2 }],
    ['another line', (body: Body) => { body.lines[0].lineId = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb' }],
    ['another unit', (body: Body) => { body.lines[0].orderUnitId = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb' }],
    ['another version', (body: Body) => { body.draftVersion = '5' }],
    ['a missing line', (body: Body) => { body.lines = [] }],
    ['an unknown remaining state', (body: Body) => { body.lines[0].remainingState = 'Closed' }],
    ['a number for the remainder', (body: Body) => { body.lines[0].remaining = 600 }],
    ['a negative remainder', (body: Body) => { body.lines[0].remaining = '-1' }],
    ['a remainder on an unmeasured line', (body: Body) => {
      body.lines[0].remainingState = 'Unmeasured'; body.lines[0].unmeasuredReason = 'DeliveryAnswerInvalid'
    }],
    ['an unknown unmeasured reason', (body: Body) => {
      body.lines[0].remainingState = 'Unmeasured'; body.lines[0].remaining = null; body.lines[0].unmeasuredReason = 'Other'
    }],
    ['a reason on a measured line', (body: Body) => { body.lines[0].unmeasuredReason = 'PendingReapproval' }],
    ['an unknown ready state', (body: Body) => { body.lines[0].readyState = 'Reserved' }],
    ['no unit on an allocated line', (body: Body) => { body.lines[0].ready = [] }],
    ['no list on an allocated line', (body: Body) => { body.lines[0].ready = null }],
    ['a zero quantity on an allocated line', (body: Body) => { body.lines[0].ready[0].quantity = '0' }],
    ['a number for a quantity', (body: Body) => { body.lines[0].ready[0].quantity = 1250.5 }],
    ['no count on an allocated unit', (body: Body) => { body.lines[0].ready[1].count = 0 }],
    ['the same unit twice', (body: Body) => { body.lines[0].ready[1].unitId = KG }],
    ['the same unit code twice', (body: Body) => { body.lines[0].ready[1].unitCode = 'kg' }],
    ['a blank unit code in the list', (body: Body) => { body.lines[0].ready[1].unitCode = ' ' }],
    ['an unknown member in a unit', (body: Body) => { body.lines[0].ready[0].kg = '1' }],
    ['a figure on a "none" line', (body: Body) => { body.lines[0].readyState = 'None' }],
    ['an empty list on an unreadable line', (body: Body) => {
      body.lines[0].readyState = 'Unreadable'; body.lines[0].ready = []
    }],
    ['a blank unit code', (body: Body) => { body.lines[0].unitCode = ' ' }],
  ])('refuses %s', (_, mutate) => {
    const body = shipment()
    mutate(body)
    expect(decodeShipmentStatus(body, draftDetail)).toBeNull()
  })
})
