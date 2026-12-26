// SENTETIK: FNS-D121 decoder and TR mod-97 evidence; KIM-D64 (AG-034) request decoder.
import { describe, expect, it } from 'vitest'
import { decodePartyIbanChangeRequest, decodePartyIbanCommandResult, decodePartyIbanList, groupIban, isIbanShape, normalizeIban } from './partyIban'

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const party = '11111111-1111-4111-8111-111111111111'
const ibanRow = { id: '22222222-2222-4222-8222-222222222222', companyId: company, partyId: party, iban: 'TR130006200000000000000002',
  bankName: 'SENTETIK Banka', description: null, isActive: true, version: '1', addedBy: 'SENTETIK', addedAtUtc: '2026-11-23T08:00:00+00:00',
  deactivatedBy: null, deactivatedAtUtc: null, deactivationReason: null }
const requestRow = { id: '33333333-3333-4333-8333-333333333333', companyId: company, partyId: party, action: 'Add',
  ibanId: ibanRow.id, iban: ibanRow.iban, bankName: 'SENTETIK Banka', description: null, reason: null, status: 'Pending', version: '1',
  requestedBy: 'SENTETIK-maker', requestedAtUtc: '2026-12-22T08:00:00+00:00', decidedBy: null, decidedAtUtc: null, decisionNote: null }

describe('cari IBAN contract', () => {
  it('validates the ISO 13616 shape (FNS-D122, TR keeps 24 digits) and normalizes grouping', () => {
    expect(isIbanShape(normalizeIban('tr13 0006 2000 0000 0000 0000 02'))).toBe(true)
    expect(isIbanShape('TR130006200000000000000003')).toBe(false)
    expect(isIbanShape('TR1300062000000000000000A2')).toBe(false)
    expect(isIbanShape(normalizeIban('DE89 3704 0044 0532 0130 00'))).toBe(true)
    expect(isIbanShape('GB82WEST12345698765432')).toBe(true)
    expect(isIbanShape('NL91ABNA0417164300')).toBe(true)
    expect(isIbanShape('DE88370400440532013000')).toBe(false)
    expect(isIbanShape('TR13')).toBe(false)
    expect(groupIban('TR130006200000000000000002')).toBe('TR13 0006 2000 0000 0000 0000 02')
  })

  it('decodes the exact list and refuses another company, an extra key or an inconsistent passive row', () => {
    expect(decodePartyIbanList({ companyId: company, partyId: party, ibans: [ibanRow], requests: [] }, company, party)?.ibans).toHaveLength(1)
    expect(decodePartyIbanList({ companyId: party, partyId: party, ibans: [ibanRow], requests: [] }, company, party)).toBeNull()
    expect(decodePartyIbanList({ companyId: company, partyId: party, ibans: [{ ...ibanRow, extra: 1 }], requests: [] }, company, party)).toBeNull()
    expect(decodePartyIbanList({ companyId: company, partyId: party, ibans: [{ ...ibanRow, isActive: false }], requests: [] }, company, party)).toBeNull()
    expect(decodePartyIbanList({ companyId: company, partyId: party, ibans: [{ ...ibanRow, iban: 'TR130006200000000000000003' }], requests: [] }, company, party)).toBeNull()
  })

  it('a command result agrees with its outcome', () => {
    expect(decodePartyIbanCommandResult({ outcome: 'Succeeded', resource: null, code: null, replayed: false, request: requestRow },
      company, party)).not.toBeNull()
    expect(decodePartyIbanCommandResult({ outcome: 'Succeeded', resource: null, code: null, replayed: false, request: null }, company, party)).toBeNull()
    expect(decodePartyIbanCommandResult({ outcome: 'Succeeded', resource: ibanRow, code: null, replayed: false, request: null }, company, party)).toBeNull()
    expect(decodePartyIbanCommandResult({ outcome: 'Succeeded', resource: ibanRow, code: null, replayed: false }, company, party)).toBeNull()
    expect(decodePartyIbanCommandResult({ outcome: 'VersionConflict', resource: null, code: 'counterparty_party_iban_already_listed',
      replayed: false, request: null }, company, party)?.code).toBe('counterparty_party_iban_already_listed')
  })

  it('AG-034: decodes a request and refuses a decision by the requester, a rejection without a note or a reasonless deactivation', () => {
    expect(decodePartyIbanChangeRequest(requestRow, company, party)?.status).toBe('Pending')
    const decided = { ...requestRow, status: 'Approved', version: '2', decidedBy: 'SENTETIK-checker', decidedAtUtc: '2026-12-22T09:00:00+00:00' }
    expect(decodePartyIbanChangeRequest(decided, company, party)).not.toBeNull()
    expect(decodePartyIbanChangeRequest({ ...decided, decidedBy: 'SENTETIK-maker' }, company, party)).toBeNull()
    expect(decodePartyIbanChangeRequest({ ...decided, status: 'Rejected' }, company, party)).toBeNull()
    expect(decodePartyIbanChangeRequest({ ...decided, status: 'Rejected', decisionNote: 'SENTETIK not' }, company, party)).not.toBeNull()
    expect(decodePartyIbanChangeRequest({ ...requestRow, action: 'Deactivate' }, company, party)).toBeNull()
    expect(decodePartyIbanChangeRequest({ ...requestRow, action: 'Deactivate', reason: 'SENTETIK kapandi' }, company, party)).not.toBeNull()
    expect(decodePartyIbanChangeRequest({ ...requestRow, companyId: party }, company, party)).toBeNull()
    expect(decodePartyIbanChangeRequest({ ...requestRow, version: '2' }, company, party)).toBeNull()
    expect(decodePartyIbanList({ companyId: company, partyId: party, ibans: [] }, company, party)).toBeNull()
  })
})
