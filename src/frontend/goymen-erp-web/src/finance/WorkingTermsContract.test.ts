// SENTETIK — synthetic identities only. Peşin müşteri kuralı.
import { describe, expect, it } from 'vitest'
import { decodeWorkingTermsAccount, decodeWorkingTermsCommandResult } from './WorkingTermsContract'

const COMPANY = 'aaaaaaaa-0000-4000-8000-000000000001'
const PARTY = '11111111-1111-4111-8111-111111111111'
const ACCOUNT = '44444444-4444-4444-8444-444444444444'
const RECORD = '55555555-5555-4555-8555-555555555555'

const record = (over: Record<string, unknown> = {}) => ({
  id: RECORD, companyId: COMPANY, partyId: PARTY, companyAccountId: ACCOUNT, terms: 'Credit', status: 'Approved',
  source: 'Direct', reason: 'SENTETIK gerekçe', revision: '1', rejectionReason: null, proposedAtUtc: '2026-12-22T10:00:00+00:00',
  decidedAtUtc: '2026-12-22T10:00:00+00:00', supersededAtUtc: null, version: '1', ...over,
})

const account = (over: Record<string, unknown> = {}) => ({
  companyId: COMPANY, partyId: PARTY, companyAccountId: ACCOUNT, terms: 'Credit', effective: record(), pending: null,
  revision: '1', isOwnPending: false, ...over,
})

const decode = (value: unknown) => decodeWorkingTermsAccount(value, COMPANY, PARTY, ACCOUNT)

describe('decodeWorkingTermsAccount', () => {
  it('decodes a chosen account and a NotSelected one without a record (no default)', () => {
    expect(decode(account()).ok).toBe(true)
    const notSelected = decode(account({ terms: 'NotSelected', effective: null, revision: '0' }))
    expect(notSelected.ok && notSelected.value.terms).toBe('NotSelected')
  })

  it('decodes a pending proposal from the opening file or a proposer', () => {
    const decoded = decode(account({
      effective: record({ source: 'OpeningBatch' }),
      pending: record({ id: '66666666-6666-4666-8666-666666666666', terms: 'Cash', status: 'Proposed', source: 'Proposal',
        revision: null, decidedAtUtc: null }),
      isOwnPending: true,
    }))
    expect(decoded.ok && decoded.value.pending?.terms).toBe('Cash')
  })

  it.each([
    ['NotSelected with a record', account({ terms: 'NotSelected' })],
    ['a chosen value without a record', account({ effective: null })],
    ['terms that disagree with the record', account({ terms: 'Cash' })],
    ['a revision that disagrees with the record', account({ revision: '2' })],
    ['a NotSelected record value', account({ effective: record({ terms: 'NotSelected' }) })],
    ['Vadeli spelled as terms', account({ terms: 'Vadeli' })],
    ['another company', account({ companyId: 'aaaaaaaa-0000-4000-8000-000000000002' })],
    ['another account', account({ companyAccountId: '44444444-4444-4444-8444-444444444445' })],
    ['a record of another party', account({ effective: record({ partyId: '11111111-1111-4111-8111-111111111112' }) })],
    ['an own pending without a proposal', account({ isOwnPending: true })],
    ['an approved pending', account({ pending: record() })],
    ['an extra member', { ...account(), limit: '0' }],
    ['an empty reason', account({ effective: record({ reason: ' ' }) })],
  ])('refuses %s', (_name, value) => {
    expect(decode(value).ok).toBe(false)
  })
})

describe('decodeWorkingTermsCommandResult', () => {
  it('decodes a success with its record and a refusal with its code', () => {
    expect(decodeWorkingTermsCommandResult({
      outcome: 'Succeeded', resource: record(), isReplay: false, originalCorrelationId: 'c', issues: [],
    }, COMPANY).ok).toBe(true)
    const refused = decodeWorkingTermsCommandResult({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'c',
      issues: [{ field: 'terms', code: 'working_terms_cash_has_credit_limit' }],
    }, COMPANY)
    expect(refused.ok && refused.value.issues[0]?.code).toBe('working_terms_cash_has_credit_limit')
  })

  it('refuses a success without a record or with an issue, and a refusal with a record', () => {
    expect(decodeWorkingTermsCommandResult({
      outcome: 'Succeeded', resource: null, isReplay: false, originalCorrelationId: 'c', issues: [],
    }, COMPANY).ok).toBe(false)
    expect(decodeWorkingTermsCommandResult({
      outcome: 'VersionConflict', resource: record(), isReplay: false, originalCorrelationId: 'c', issues: [],
    }, COMPANY).ok).toBe(false)
  })
})
