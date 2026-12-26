import { describe, expect, it } from 'vitest'
import { decodePurchaseOrderCommandResponse, decodePurchaseOrderDetail, decodePurchaseOrderList, supplierDisplayOf } from './contract'

const COMPANY_GDC = '10000000-0000-0000-0000-000000000001'
/** The legacy `PurchaseOrderSummaryView`: what create/approve command responses carry. */
const commandSummary = {
  id: '11111111-1111-4111-8111-111111111111', companyId: COMPANY_GDC,
  status: 'Draft', version: '1', supplierPartyId: '33333333-3333-4333-8333-333333333333',
  companyAccountId: '44444444-4444-4444-8444-444444444444', sourceRequestId: null,
  effectiveOn: '2026-09-22', createdAtUtc: '2026-09-22T10:00:00Z', updatedAtUtc: '2026-09-22T10:00:00Z', lineCount: 1,
}
const supplierDisplay = {
  partyId: commandSummary.supplierPartyId, code: 'CAR-000042',
  legalName: 'Çağlayan Öğütücü Şişecam Ürünleri Sanayi ve Ticaret Limited Şirketi', tradeName: 'Çağlayan Şişecam',
}
/** The #661 `PurchaseOrderReadSummaryViewV1`: what GET list/detail carry. */
const summary = { ...commandSummary, supplierDisplay }
const line = {
  lineId: '55555555-5555-4555-8555-555555555555', lineNo: 1, kind: 'General', parentLineId: null,
  sourceRequestLineId: null, productId: '66666666-6666-4666-8666-666666666666', productVersion: '7',
  unitId: '77777777-7777-4777-8777-777777777777', ordered: '10', technical: '0', committed: '10', accepted: '0', remaining: '10',
}

describe('purchasing read contract', () => {
  it('carries the owner document number exactly and keeps old unnumbered rows explicit', () => {
    const numbered = { ...summary, documentNumber: 'ALI-2027-000001' }
    expect(decodePurchaseOrderList({ items: [numbered], nextCursor: null })?.items[0].documentNumber).toBe('ALI-2027-000001')
    expect(decodePurchaseOrderDetail({ order: numbered, lines: [line] })?.order.documentNumber).toBe('ALI-2027-000001')
    expect(decodePurchaseOrderList({ items: [summary], nextCursor: null })?.items[0].documentNumber).toBeUndefined()
    for (const documentNumber of [null, '', 1, 'ALI-2027-1\n', 'invented']) {
      expect(decodePurchaseOrderList({ items: [{ ...summary, documentNumber }], nextCursor: null })).toBeNull()
    }
  })

  it('H-12: carries the per-unit totals and receipt badge together, exactly, on list and detail; never half or malformed', () => {
    const quantityTotals = [
      { unitId: line.unitId, unitKind: 'Kilogram', ordered: '2000.0', accepted: '1000', remaining: '1000.0' },
      { unitId: '88888888-8888-4888-8888-888888888888', unitKind: 'Piece', ordered: '40', accepted: '0', remaining: '40' },
    ]
    const receipt = { ...summary, quantityTotals, receiptState: 'Partial' }
    const listed = decodePurchaseOrderList({ items: [{ ...receipt, pricePending: false }], nextCursor: null })?.items[0]
    expect(listed?.quantityTotals).toEqual(quantityTotals)
    expect(listed?.receiptState).toBe('Partial')
    expect(listed?.pricePending).toBe(false)
    expect(decodePurchaseOrderDetail({ order: receipt, lines: [line] })?.order.receiptState).toBe('Partial')
    expect(decodePurchaseOrderList({ items: [{ ...summary, quantityTotals: [], receiptState: 'None' }], nextCursor: null })?.items[0].quantityTotals).toEqual([])
    for (const bad of [
      { ...summary, quantityTotals },
      { ...summary, receiptState: 'None' },
      { ...receipt, receiptState: 'Received' },
      { ...receipt, quantityTotals: null },
      { ...receipt, quantityTotals: [{ ...quantityTotals[0], unitKind: 'Ton' }] },
      { ...receipt, quantityTotals: [{ ...quantityTotals[0], ordered: '-1' }] },
      { ...receipt, quantityTotals: [{ ...quantityTotals[0], extra: 1 }] },
      { ...receipt, quantityTotals: [quantityTotals[0], { ...quantityTotals[0], unitId: quantityTotals[0].unitId.toUpperCase() }] },
    ]) {
      expect(decodePurchaseOrderList({ items: [bad], nextCursor: null })).toBeNull()
    }
  })

  it('decodes exact list and detail shapes', () => {
    expect(decodePurchaseOrderList({ items: [summary], nextCursor: null })?.items[0].companyId).toBe(COMPANY_GDC)
    const detail = decodePurchaseOrderDetail({ order: summary, lines: [line] })
    expect(detail?.order.companyId).toBe(COMPANY_GDC)
    expect(detail?.lines[0].remaining).toBe('10')
    expect(detail?.acceptances).toEqual([])
    expect(decodePurchaseOrderCommandResponse({
      detail: { order: commandSummary, lines: [line] },
      isReplay: true,
      originalCorrelationId: 'legacy-corr',
    })?.detail.acceptances).toEqual([])
  })

  it('reads the record-bound supplier identity on list and detail exactly as the server sent it', () => {
    expect(decodePurchaseOrderList({ items: [summary], nextCursor: null })?.items[0].supplierDisplay).toEqual(supplierDisplay)
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line] })?.order.supplierDisplay).toEqual(supplierDisplay)
    // A null trade name is a legitimate value, not a missing one.
    const noTrade = { ...summary, supplierDisplay: { ...supplierDisplay, tradeName: null } }
    expect(decodePurchaseOrderList({ items: [noTrade], nextCursor: null })?.items[0].supplierDisplay.tradeName).toBeNull()
    // The party id is compared as an id, not as a string: casing does not unbind it.
    const upper = { ...summary, supplierDisplay: { ...supplierDisplay, partyId: supplierDisplay.partyId.toUpperCase() } }
    expect(decodePurchaseOrderDetail({ order: upper, lines: [line] })).not.toBeNull()
  })

  it.each([
    ['missing', commandSummary],
    ['null', { ...commandSummary, supplierDisplay: null }],
    ['an extra field', { ...summary, supplierDisplay: { ...supplierDisplay, taxNumber: '1' } }],
    ['a missing field', { ...commandSummary, supplierDisplay: { partyId: supplierDisplay.partyId, code: 'CAR-000042', legalName: 'A' } }],
    ['an empty code', { ...summary, supplierDisplay: { ...supplierDisplay, code: '' } }],
    ['an empty legal name', { ...summary, supplierDisplay: { ...supplierDisplay, legalName: '' } }],
    ['a whitespace-only code', { ...summary, supplierDisplay: { ...supplierDisplay, code: '   ' } }],
    ['a whitespace-only legal name', { ...summary, supplierDisplay: { ...supplierDisplay, legalName: ' \t\n ' } }],
    ['an empty trade name', { ...summary, supplierDisplay: { ...supplierDisplay, tradeName: '' } }],
    ['a whitespace-only trade name', { ...summary, supplierDisplay: { ...supplierDisplay, tradeName: '   ' } }],
    ['a non-string trade name', { ...summary, supplierDisplay: { ...supplierDisplay, tradeName: 7 } }],
    ['a malformed party id', { ...summary, supplierDisplay: { ...supplierDisplay, partyId: 'not-a-guid' } }],
    ['a nil party id', { ...summary, supplierDisplay: { ...supplierDisplay, partyId: '00000000-0000-0000-0000-000000000000' } }],
    ['another party than the order names', { ...summary, supplierDisplay: { ...supplierDisplay, partyId: COMPANY_GDC } }],
  ])('fails closed on list and detail when supplierDisplay is %s', (_name, order) => {
    expect(decodePurchaseOrderList({ items: [order], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderDetail({ order, lines: [line] })).toBeNull()
  })

  it('keeps create/approve command responses on the legacy shape, and refuses a read-shaped one', () => {
    const command = decodePurchaseOrderCommandResponse({
      detail: { order: commandSummary, lines: [line] }, isReplay: false, originalCorrelationId: 'corr-1',
    })
    expect(command?.detail.order).toEqual(commandSummary)
    expect(command === null ? null : supplierDisplayOf(command.detail.order)).toBeNull()
    expect(decodePurchaseOrderCommandResponse({
      detail: { order: summary, lines: [line] }, isReplay: false, originalCorrelationId: 'corr-1',
    })).toBeNull()
  })

  it('offers an identity to the screen only when it is valid and bound to the order', () => {
    expect(supplierDisplayOf(decodePurchaseOrderDetail({ order: summary, lines: [line] })!.order)).toEqual(supplierDisplay)
    expect(supplierDisplayOf(commandSummary as never)).toBeNull()
    expect(supplierDisplayOf({ ...summary, supplierDisplay: { ...supplierDisplay, partyId: COMPANY_GDC } } as never)).toBeNull()
    expect(supplierDisplayOf({ ...summary, supplierDisplay: { ...supplierDisplay, code: '' } } as never)).toBeNull()
    expect(supplierDisplayOf({ ...summary, supplierDisplay: { ...supplierDisplay, tradeName: '  ' } } as never)).toBeNull()
  })

  it('checks the identity without rewriting it: surrounding spaces are kept exactly as sent', () => {
    const padded = { ...supplierDisplay, code: ' CAR-000042 ', legalName: ' Örnek A.Ş. ', tradeName: ' Örnek ' }
    expect(decodePurchaseOrderDetail({ order: { ...summary, supplierDisplay: padded }, lines: [line] })?.order.supplierDisplay).toEqual(padded)
  })

  it('decodes exact immutable acceptance history in details and command responses', () => {
    const acceptances = [{
      acceptanceId: '88888888-8888-4888-8888-888888888888', lineId: line.lineId,
      quantity: '4.25', recordedAtUtc: '2026-10-05T09:00:00Z',
    }]
    const detail = decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances })
    expect(detail?.acceptances).toEqual(acceptances)
    expect(decodePurchaseOrderCommandResponse({
      detail: { order: commandSummary, lines: [line], acceptances },
      isReplay: false,
      originalCorrelationId: 'corr-1',
    })?.detail.acceptances).toEqual(acceptances)
  })

  it('fails closed on loose, malformed, duplicate or unlinked acceptance history', () => {
    const acceptance = {
      acceptanceId: '88888888-8888-4888-8888-888888888888', lineId: line.lineId,
      quantity: '4.25', recordedAtUtc: '2026-10-05T09:00:00Z',
    }
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [acceptance], extra: true })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [{ ...acceptance, extra: true }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [{ ...acceptance, quantity: '0' }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [{ ...acceptance, recordedAtUtc: 'not-an-instant' }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [{ ...acceptance, certificateRequest: 'Type31' }] })?.acceptances[0]?.certificateRequest).toBe('Type31')
    for (const certificateRequest of ['3.1', null]) expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [{ ...acceptance, certificateRequest }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [{ ...acceptance, lineId: COMPANY_GDC }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line], acceptances: [acceptance, acceptance] })).toBeNull()
  })

  it('fails closed on loose fields, bad quantities and a line-count mismatch', () => {
    expect(decodePurchaseOrderList({ items: [{ ...summary, extra: true }], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderList({ items: [{ ...summary, companyId: 'not-a-guid' }], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderList({ items: [{ ...summary, companyId: '00000000-0000-0000-0000-000000000000' }], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [{ ...line, remaining: '-1' }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: { ...summary, lineCount: 2 }, lines: [line] })).toBeNull()
  })

  it('decodes a line carrying its delivery schedule (A3 API-30) and still accepts the shapes before it', () => {
    const deliverySchedule = [
      { sliceId: '99999999-9999-4999-8999-999999999991', sliceNo: 1, quantity: '4.5', deliveryDate: '2026-10-01' },
      { sliceId: '99999999-9999-4999-8999-999999999992', sliceNo: 2, quantity: '5.5', deliveryDate: '2026-09-15' },
    ]
    const current = { ...line, cancelled: '0' }
    const priced = { ...current, price: null }
    const currentBody = (lines: unknown[]) => ({ lines, acceptances: [], cancellation: null })
    const pricedBody = (lines: unknown[]) => ({ ...currentBody(lines), priceDisclosure: 'Withheld', currency: null, pricePending: null })
    for (const body of [
      currentBody([{ ...current, deliverySchedule }]),
      pricedBody([{ ...priced, deliverySchedule }]),
      pricedBody([{ ...priced, deliverySchedule: [] }]),
    ]) {
      const expected = (body.lines[0] as { deliverySchedule: unknown }).deliverySchedule
      expect(decodePurchaseOrderDetail({ order: summary, ...body })?.lines[0].deliverySchedule).toEqual(expected)
      expect(decodePurchaseOrderCommandResponse({
        detail: { order: commandSummary, ...body }, isReplay: false, originalCorrelationId: 'corr-1',
      })?.detail.lines[0].deliverySchedule).toEqual(expected)
    }
    expect(decodePurchaseOrderDetail({ order: summary, lines: [line] })?.lines[0].deliverySchedule).toBeUndefined()
    expect(decodePurchaseOrderDetail({ order: summary, ...currentBody([current]) })?.lines[0].deliverySchedule).toBeUndefined()
    expect(decodePurchaseOrderDetail({ order: summary, ...pricedBody([priced]) })?.lines[0].deliverySchedule).toBeUndefined()
    // A schedule never rides on a line from before A1-3.
    expect(decodePurchaseOrderDetail({ order: summary, lines: [{ ...line, deliverySchedule }] })).toBeNull()
  })

  it('API-11: carries the closed share and its closure together on every current body; never half or malformed', () => {
    const closure = { closedBy: 'SENTETIK-kullanici', closedAtUtc: '2026-12-20T09:00:00+00:00', reason: 'SENTETIK eksik teslim' }
    // The members the server writes on every line (`PurchaseOrderLineView`).
    const wire = { ...line, cancelled: '0', closed: '0', closure: null, price: null, deliverySchedule: [] }
    const body = (item: object) => ({ lines: [item], acceptances: [], cancellation: null, priceDisclosure: 'Withheld', currency: null, pricePending: null })
    for (const item of [wire, { ...wire, closed: '4.5', closure }]) {
      expect(decodePurchaseOrderDetail({ order: summary, ...body(item) })?.lines[0]).toEqual(item)
      expect(decodePurchaseOrderCommandResponse({
        detail: { order: commandSummary, ...body(item) }, isReplay: false, originalCorrelationId: 'corr-1',
      })?.detail.lines[0]).toEqual(item)
    }
    const { closed: _closed, ...withoutClosed } = wire
    const { closure: _closure, ...withoutClosure } = wire
    for (const bad of [withoutClosed, withoutClosure, { ...wire, closed: 0 }, { ...wire, closed: null }, { ...wire, closure: { ...closure, reason: ' ' } },
      { ...wire, closure: { ...closure, extra: 1 } }, { ...wire, closure: { ...closure, closedAtUtc: '2026-12-20' } }]) {
      expect(decodePurchaseOrderDetail({ order: summary, ...body(bad) })).toBeNull()
    }
  })

  it('fails closed on a malformed delivery schedule', () => {
    const slice = { sliceId: '99999999-9999-4999-8999-999999999991', sliceNo: 1, quantity: '10', deliveryDate: '2026-10-01' }
    const priced = { ...line, cancelled: '0', price: null }
    const body = { acceptances: [], cancellation: null, priceDisclosure: 'Withheld', currency: null, pricePending: null }
    expect(decodePurchaseOrderDetail({ order: summary, lines: [{ ...priced, deliverySchedule: [slice] }], ...body })).not.toBeNull()
    const refused = [
      null,
      {},
      [{ ...slice, extra: true }],
      [{ ...slice, sliceId: 'not-a-guid' }],
      [{ ...slice, sliceId: '00000000-0000-0000-0000-000000000000' }],
      [{ ...slice, sliceNo: 2 }],
      [{ ...slice, quantity: '0' }],
      [{ ...slice, quantity: '-1' }],
      [{ ...slice, quantity: 10 }],
      [{ ...slice, deliveryDate: '2026-02-30' }],
      [{ ...slice, deliveryDate: '2026-10-01T00:00:00Z' }],
      [{ ...slice, quantity: '5' }, { ...slice, sliceNo: 2, quantity: '5' }],
      [{ ...slice, quantity: '5' }, { ...slice, sliceId: slice.sliceId.toUpperCase(), sliceNo: 2, quantity: '5' }],
      Array.from({ length: 501 }, (_, index) => ({
        ...slice, sliceId: `99999999-9999-4999-8999-${String(index).padStart(12, '0')}`, sliceNo: index + 1, quantity: '1',
      })),
    ]
    for (const deliverySchedule of refused) {
      expect(decodePurchaseOrderDetail({ order: summary, lines: [{ ...priced, deliverySchedule }], ...body })).toBeNull()
    }
  })

  it('fails closed on non-canonical versions, invalid instants, dates and line kinds', () => {
    expect(decodePurchaseOrderList({ items: [{ ...summary, version: '02' }], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderList({ items: [{ ...summary, updatedAtUtc: 'not-an-instant' }], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderList({ items: [{ ...summary, effectiveOn: '2026-02-30' }], nextCursor: null })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [{ ...line, kind: 'Unknown' }] })).toBeNull()
    expect(decodePurchaseOrderDetail({ order: summary, lines: [{ ...line, productVersion: '9223372036854775808' }] })).toBeNull()
  })
})
