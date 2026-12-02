import { expect, it } from 'vitest'
import { baseQuantity, decodeBaseTransfer } from './transferBaseV2Contract'
import { decodeTransferList } from './transferContract'
const id = '11111111-1111-4111-8111-111111111111', other = '22222222-2222-4222-8222-222222222222'
const version = '9223372036854775807', at = '2026-11-29T08:00:00Z'
const line = { lineId: id, labelId: id, expectedLabelVersion: version, unitId: id, unitProfileId: id, unitProfileVersion: version, quantityScale: 18,
  plannedQuantity: '1.000000000000000001', dispatchedQuantity: null, acceptedQuantity: '0', remainingTransitQuantity: null, status: 'Planned' }
const transfer = () => ({ transferId: id, companyId: id, version, status: 'Planned', sourceLocationId: id, sourceCustodianKind: 'Company', sourceCustodianId: id,
  destinationLocationId: other, destinationCustodianKind: 'Company', destinationCustodianId: id, plannedAtUtc: at, dispatchedAtUtc: null, lines: [{ ...line }] })
it('retains exact native base quantity and Int64 version text without a kg placeholder', () => {
  const result = decodeBaseTransfer(transfer(), id, id)
  expect(result?.version).toBe(version); expect(result?.lines[0]?.plannedQuantity).toBe(line.plannedQuantity)
  expect(baseQuantity('1.000000000000000001')).toBe(true)
  expect(baseQuantity('1.0000000000000000001')).toBe(false)
})
it.each([{ plannedKg: '1' }, { plannedQuantity: 1 }, { unitProfileVersion: 9223372036854775807 }, { quantityScale: 29 }])('rejects KG-shaped, rounded or unsupported line evidence %j', delta => {
  expect(decodeBaseTransfer({ ...transfer(), lines: [{ ...line, ...delta }] }, id, id)).toBeNull()
})
it('binds the actual owner and preserves only complete real bucket/acceptance sources', () => {
  expect(decodeBaseTransfer(transfer(), other, id)).toBeNull()
  const bucket = { sequence: 1, block: 'Free', dispatchedQuantity: '1', acceptedQuantity: '0', remainingTransitQuantity: '1' }
  const acceptance = { sequence: 3, acceptedAtUtc: at, acceptedQuantity: '1', receiptDocumentId: id, receiptDocumentLineId: id, labelVersionAfterAcceptance: version }
  expect(decodeBaseTransfer({ ...transfer(), lines: [{ ...line, buckets: [bucket], acceptances: [acceptance] }] }, id)?.lines[0]?.acceptances?.[0]?.sequence).toBe(3)
  expect(decodeBaseTransfer({ ...transfer(), lines: [{ ...line, buckets: [bucket, bucket] }] }, id)).toBeNull()
  expect(decodeBaseTransfer({ ...transfer(), lines: [{ ...line, acceptances: [{ ...acceptance, receiptDocumentId: null }] }] }, id)).toBeNull()
})
it('keeps legacy headers unchanged and uses only the native optional BaseUnit discriminator', () => {
  const summary = { transferId: id, companyId: id, version, status: 'Planned', sourceLocationId: id, destinationLocationId: other, plannedAtUtc: at, dispatchedAtUtc: null }
  const frame = (value: unknown) => ({ companyId: id, items: [{ transfer: value, sourceLocationCode: 'S', sourceLocationName: 'Kaynak', destinationLocationCode: 'D', destinationLocationName: 'Hedef' }], windowFull: false })
  expect(decodeTransferList(frame(summary))?.items[0]?.transfer.quantityKind).toBeUndefined()
  expect(decodeTransferList(frame({ ...summary, quantityKind: 'BaseUnit' }))?.items[0]?.transfer.quantityKind).toBe('BaseUnit')
  expect(decodeTransferList(frame({ ...summary, quantityKind: 'Unknown' }))).toBeNull()
  expect(decodeTransferList(frame({ ...summary, quantityKind: null }))).toBeNull()
})
