import { describe, expect, it } from 'vitest'
import { BANK_PREPARATION_SCREEN, decodeBankHandoff, decodeBankPreparation } from './bankInstitutionPreparation'
const company = '11111111-1111-4111-8111-111111111111', actor = 'SyntheticActor'
const proposal = { expectedVersion: '9007199254740993', bankInstitutionId: null, name: 'Synthetic', eftCode: '0007', active: true, validFrom: '2026-11-29', validThrough: null, reason: 'Synthetic reason' }
const response = () => ({ companyId: company, actorId: actor, sourceSha256: 'a'.repeat(64), screenPath: BANK_PREPARATION_SCREEN,
  nativeRequest: { expectedVersion: proposal.expectedVersion, validFrom: proposal.validFrom, validThrough: null, entries: [{ bankInstitutionId: null, name: 'Synthetic', eftCode: '0007', active: true }], reason: proposal.reason },
  changes: [{ field: 'name', before: null, after: 'Synthetic' }], hasSegregationOfDutiesConflict: null, affectedOperations: null })
describe('C3 native bank form handoff', () => {
  it('retains exact long versions and explicitly unassessed impact without execution flags', () => {
    expect(decodeBankPreparation(response(), company, actor)?.nativeRequest.expectedVersion).toBe('9007199254740993')
    expect(decodeBankHandoff({ proposal, preparation: response() }, company, actor)).not.toBeNull()
  })
  it.each([
    { companyId: '22222222-2222-4222-8222-222222222222' }, { actorId: 'OtherActor' }, { screenPath: '/settings/publish' },
    { hasSegregationOfDutiesConflict: false }, { affectedOperations: [] }, { canExecute: true }, { sourceSha256: 'not-proof' },
    { nativeRequest: { ...response().nativeRequest, expectedVersion: 9007199254740992 } },
  ])('rejects foreign, broadened, lossy and fabricated-safe handoffs', patch => {
    expect(decodeBankPreparation({ ...response(), ...patch }, company, actor)).toBeNull()
  })
  it('rejects a payload changed from its source version', () => {
    expect(decodeBankHandoff({ proposal: { ...proposal, expectedVersion: '2' }, preparation: response() }, company, actor)).toBeNull()
  })
})
