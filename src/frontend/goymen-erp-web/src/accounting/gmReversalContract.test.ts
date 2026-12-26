/** S26b decoder and failure classification — SENTETIK samples of contract 1c5e51b1 §6, no real API. */

import { describe, expect, it } from 'vitest'
import { decodeGmDecision, decodeGmReversalList, decodeGmReversalProposal, validateGmRejectionReason } from './gmReversalContract'
import { classifyGmDecisionFailure } from './gmReversalApi'
import { gmKindLabel } from './gmReversalText'
import { SAMPLE_COMPANY, SAMPLE_GM_REJECT_REASON, sampleGmDecision, sampleGmItem, sampleGmList, sampleId } from './financeRejectionTestSamples'

const OTHER_COMPANY = 'bbbbbbbb-0000-0000-0000-000000000002'
const without = (key: string) => {
  const copy: Record<string, unknown> = { ...sampleGmItem() }
  delete copy[key]
  return copy
}

describe('General Manager list decoder', () => {
  it('decodes the §6 sample exactly', () => {
    const list = decodeGmReversalList(sampleGmList(), SAMPLE_COMPANY)
    expect(list?.items).toEqual([
      {
        kind: 'FinanceRejectionReversal',
        proposalId: sampleId('0306'),
        version: 2,
        accountingDate: '2026-09-20',
        transactionDate: '2026-09-20',
        totalDebit: '1250.5',
        currencyId: sampleId('0601'),
        reason: 'Finans reddi: SENTETIK kur hatası',
        proposedBy: sampleId('0011'),
        managerApprovedBy: sampleId('0014'),
        managerApprovedAtUtc: '2026-09-20T11:00:00+00:00',
        financeRejectionEventId: sampleId('0106'),
        canDecide: true,
      },
    ])
    expect(decodeGmReversalList(sampleGmList(SAMPLE_COMPANY, []), SAMPLE_COMPANY)?.items).toEqual([])
  })

  it('keeps an unknown kind as sent (normal journal kinds come later) and labels it "diğer"', () => {
    const decoded = decodeGmReversalProposal(sampleGmItem({ kind: 'NormalJournalReversal', financeRejectionEventId: null }))
    expect(decoded?.kind).toBe('NormalJournalReversal')
    expect(decoded?.financeRejectionEventId).toBeNull()
    expect(gmKindLabel('NormalJournalReversal')).toBe('diğer: NormalJournalReversal')
    expect(gmKindLabel('FinanceRejectionReversal')).toBe('Finans reddi ters fişi')
  })

  it.each([
    ['an extra key', { ...sampleGmItem(), journalNumber: 'X' }],
    ['the announced but absent reviewReasonSource', { ...sampleGmItem(), reviewReasonSource: null }],
    ['a missing canDecide', without('canDecide')],
    ['a missing kind', without('kind')],
    ['an empty kind', sampleGmItem({ kind: '' })],
    ['a numeric kind', sampleGmItem({ kind: 1 })],
    ['a numeric amount', sampleGmItem({ totalDebit: 1250.5 })],
    ['a negative amount', sampleGmItem({ totalDebit: '-1' })],
    ['a string version', sampleGmItem({ version: '2' })],
    ['a zero version', sampleGmItem({ version: 0 })],
    ['a fractional version', sampleGmItem({ version: 1.5 })],
    ['a bad date', sampleGmItem({ accountingDate: '2026-02-30' })],
    ['an instant without offset', sampleGmItem({ managerApprovedAtUtc: '2026-09-20T11:00:00' })],
    ['a string canDecide', sampleGmItem({ canDecide: 'true' })],
    ['a blank reason', sampleGmItem({ reason: '  ' })],
    ['a non-guid currency', sampleGmItem({ currencyId: 'TRY' })],
    ['a non-guid finance rejection', sampleGmItem({ financeRejectionEventId: 'x' })],
    ['the proposer as first approver', sampleGmItem({ managerApprovedBy: sampleId('0011') })],
    ['a null first approver', sampleGmItem({ managerApprovedBy: null })],
  ])('refuses %s', (_label, value) => {
    expect(decodeGmReversalProposal(value)).toBeNull()
    expect(decodeGmReversalList(sampleGmList(SAMPLE_COMPANY, [value]), SAMPLE_COMPANY)).toBeNull()
  })

  it('refuses another company, extra top-level keys, duplicates and more than 100 rows', () => {
    expect(decodeGmReversalList(sampleGmList(OTHER_COMPANY), SAMPLE_COMPANY)).toBeNull()
    expect(decodeGmReversalList({ ...sampleGmList(), nextCursor: null }, SAMPLE_COMPANY)).toBeNull()
    expect(decodeGmReversalList(sampleGmList(SAMPLE_COMPANY, [sampleGmItem(), sampleGmItem()]), SAMPLE_COMPANY)).toBeNull()
    const many = Array.from({ length: 101 }, (_, index) => sampleGmItem({ proposalId: sampleId(String(0x3000 + index)) }))
    expect(decodeGmReversalList(sampleGmList(SAMPLE_COMPANY, many), SAMPLE_COMPANY)).toBeNull()
    expect(decodeGmReversalList(sampleGmList(SAMPLE_COMPANY, many.slice(0, 100)), SAMPLE_COMPANY)?.items).toHaveLength(100)
    expect(decodeGmReversalList([], SAMPLE_COMPANY)).toBeNull()
  })
})

describe('General Manager decision decoder', () => {
  const approve = { decision: 'approve' as const, proposalId: sampleId('0306'), expectedVersion: 2, reason: null }
  const reject = { decision: 'reject' as const, proposalId: sampleId('0306'), expectedVersion: 2, reason: SAMPLE_GM_REJECT_REASON }

  it('decodes the §6 approve and reject samples against what was sent', () => {
    expect(decodeGmDecision(sampleGmDecision('approve'), SAMPLE_COMPANY, approve)?.reversalJournalId).toBe(sampleId('0706'))
    const rejected = decodeGmDecision(sampleGmDecision('reject'), SAMPLE_COMPANY, reject)
    expect(rejected?.status).toBe('Rejected')
    expect(rejected?.reversalJournalId).toBeNull()
    expect(rejected?.decisionReason).toBe(SAMPLE_GM_REJECT_REASON)
  })

  it.each([
    ['an approval with a decision reason', sampleGmDecision('approve', SAMPLE_COMPANY, { decisionReason: 'x' }), approve],
    ['an approval without a reversal journal', sampleGmDecision('approve', SAMPLE_COMPANY, { reversalJournalId: null }), approve],
    ['a rejection answering an approval', sampleGmDecision('reject'), approve],
    ['an approval answering a rejection', sampleGmDecision('approve'), reject],
    ['a rejection with another reason', sampleGmDecision('reject', SAMPLE_COMPANY, { decisionReason: 'başka' }), reject],
    ['a rejection with a reversal journal', sampleGmDecision('reject', SAMPLE_COMPANY, { reversalJournalId: sampleId('0706') }), reject],
    ['another proposal', sampleGmDecision('approve', SAMPLE_COMPANY, { proposalId: sampleId('0399') }), approve],
    ['another company', sampleGmDecision('approve', OTHER_COMPANY), approve],
    ['an unchanged version', sampleGmDecision('approve', SAMPLE_COMPANY, { version: 2 }), approve],
    ['still awaiting', sampleGmDecision('approve', SAMPLE_COMPANY, { status: 'AwaitingGeneralManager', reversalJournalId: null }), approve],
  ])('refuses %s', (_label, body, sent) => {
    expect(decodeGmDecision(body, SAMPLE_COMPANY, sent)).toBeNull()
  })

  it('requires a non-blank rejection reason within the bound', () => {
    expect(validateGmRejectionReason('  ')).toBe(false)
    expect(validateGmRejectionReason('x'.repeat(1025))).toBe(false)
    expect(validateGmRejectionReason(' SENTETIK ')).toBe(true)
  })
})

describe('General Manager decision failure classification', () => {
  it.each([
    [400, { code: 'accounting_request_invalid', field: 'reason' }, { kind: 'validation', field: 'reason' }],
    [422, { code: 'accounting_request_invalid', field: 'reason' }, { kind: 'validation', field: 'reason' }],
    [422, { code: 'accounting_request_invalid' }, { kind: 'validation', field: null }],
    [422, { code: 'accounting_period_closed' }, { kind: 'rule', code: 'accounting_period_closed' }],
    [401, null, { kind: 'unauthenticated' }],
    [403, { code: 'forbidden' }, { kind: 'forbidden' }],
    [404, null, { kind: 'not-found' }],
    [409, { code: 'accounting_version_conflict', expectedVersion: '2', currentVersion: '3' }, { kind: 'version-conflict' }],
    [409, { code: 'accounting_journal_reversal_not_awaiting_general_manager' }, { kind: 'not-awaiting' }],
    [409, { code: 'accounting_journal_reversal_awaiting_general_manager' }, { kind: 'awaiting' }],
    [409, { code: 'idempotency_conflict' }, { kind: 'idempotency-conflict' }],
    [415, null, { kind: 'unsupported-media' }],
  ])('%i %j', (status, body, expected) => {
    expect(classifyGmDecisionFailure(status, body)).toEqual(expected)
  })

  it('leaves an undescribed answer unclassified (the caller treats it as unknown)', () => {
    expect(classifyGmDecisionFailure(409, { code: 'something_else' })).toBeNull()
    expect(classifyGmDecisionFailure(409, null)).toBeNull()
    expect(classifyGmDecisionFailure(422, null)).toBeNull()
    expect(classifyGmDecisionFailure(418, { code: 'x' })).toBeNull()
  })
})
