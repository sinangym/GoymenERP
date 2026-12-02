import { expect, it } from 'vitest'
import { buildUnorderedAcceptance, decodeUnorderedSuppliers, decodeUnorderedUnits, decodeUnorderedServices, unorderedSafeVersion, type UnorderedFormSelection } from './unorderedAcceptanceFormContract'
const id = (n: number) => `${n.toString().padStart(8, '0')}-abcd-4abc-8abc-abcdefabcdef`
function selection(): UnorderedFormSelection {
  return {
    supplier: { partyId: id(1), companyAccountId: id(2), companyId: id(3), code: 'SUP-1', name: 'SENTETIK tedarikçi', partyVersion: '9007199254740993', accountVersion: '3' },
    subject: { kind: 'Goods', product: { productId: id(4), productVersion: '7', code: 'P-1', name: 'SENTETIK ürün', unitId: id(5), unitCode: 'kg', profileId: id(6), profileVersion: '8' } },
    unit: { unitId: id(5), code: 'kg', dimensionCode: 'Mass', isKilogram: true, profileId: id(6), profileVersion: '8', scale: 3 },
    document: { id: id(7), companyId: id(3), ownerKind: 'counterparty.party', ownerId: id(1), versionNo: 2, fileName: 'SENTETIK.pdf', contentType: 'application/pdf', sizeBytes: 10, sha256: 'a'.repeat(64), scanState: 'Clean', downloadable: true, uploadedBy: 'SENTETIK', uploadedAtUtc: '2026-11-28T06:00:00Z' },
    sourceLineId: 'satır-4', quantity: '12,5', occurredUtc: '2026-11-28T06:00:00.1234567', businessDate: '2026-11-27', reason: 'SENTETIK acil kabul',
  }
}
it('builds an explicit occurrence from actual owner selections without numeric rounding or deriving business date', () => {
  const request = buildUnorderedAcceptance(selection(), id(8), id(9))!
  expect(request.occurrence.expectedPartyVersion).toBe('9007199254740993')
  expect(request.occurrence.acceptedQuantity).toBe('12.5')
  expect(request.occurrence.occurredAtUtc).toBe('2026-11-28T06:00:00.1234567Z')
  expect(request.businessDate).toBe('2026-11-27')
  expect(request.occurrence.evidence).toEqual({ documentId: id(7), documentVersion: 2, sha256: 'a'.repeat(64), sourceLineId: 'satır-4' })
  expect(request.occurrence.controlEvidence).toEqual([])
})
it.each(['foreign-company', 'foreign-owner', 'unclean', 'unreadable', 'wrong-profile', 'unsafe-profile', 'missing-line', 'missing-time'])('keeps occurrence closed on missing or mismatched native provenance: %s', fault => {
  const original = selection()
  const changed = {
    ...original,
    ...(fault === 'foreign-company' ? { document: { ...original.document, companyId: id(99) } } : {}),
    ...(fault === 'foreign-owner' ? { document: { ...original.document, ownerId: id(99) } } : {}),
    ...(fault === 'unclean' ? { document: { ...original.document, scanState: 'NotScanned' as const } } : {}),
    ...(fault === 'unreadable' ? { document: { ...original.document, downloadable: false } } : {}),
    ...(fault === 'wrong-profile' ? { unit: { ...original.unit, profileId: id(99) } } : {}),
    ...(fault === 'unsafe-profile' ? { unit: { ...original.unit, profileVersion: '9007199254740993' } } : {}),
    ...(fault === 'missing-line' ? { sourceLineId: '' } : {}),
    ...(fault === 'missing-time' ? { occurredUtc: '' } : {}),
  }
  expect(buildUnorderedAcceptance(changed, id(8), id(9))).toBeNull()
})
it('supports a real service selection without applying the steel product unit rule', () => {
  const original = selection()
  const request = buildUnorderedAcceptance({ ...original, subject: { kind: 'Service', service: { serviceTypeId: id(10), serviceTypeVersion: '12', code: 'SVC', name: 'SENTETIK hizmet' } }, unit: { ...original.unit, code: 'saat', isKilogram: false } }, id(8), id(9))!
  expect(request.occurrence.subject).toEqual({ kind: 'Service', serviceTypeId: id(10), serviceTypeVersion: '12' })
})
it('validates exact narrow owner projections and preserves string versions', () => {
  const original = selection()
  expect(decodeUnorderedSuppliers({ items: [original.supplier], searchWindowFull: false }, id(3))?.items[0].partyVersion).toBe('9007199254740993')
  expect(decodeUnorderedSuppliers({ items: [{ ...original.supplier, balance: '10' }], searchWindowFull: false }, id(3))).toBeNull()
  expect(decodeUnorderedSuppliers({ items: [original.supplier], searchWindowFull: false }, id(99))).toBeNull()
  expect(decodeUnorderedUnits({ items: [original.unit], searchWindowFull: false })).not.toBeNull()
  expect(decodeUnorderedServices({ items: [{ serviceTypeId: id(10), code: 'SVC', name: 'SENTETIK hizmet', serviceTypeVersion: '12' }], searchWindowFull: false })).not.toBeNull()
  expect(unorderedSafeVersion('9007199254740993')).toBeNull()
})
