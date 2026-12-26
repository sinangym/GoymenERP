/** S9a decoder and transport classification — SENTETIK fixtures, no real API. */

import { describe, expect, it } from 'vitest'
import {
  decodeFinanceRejection,
  decodeFinanceRejectionCandidates,
  decodeFinanceRejectionList,
  financeRejectionRequest,
  validateFinanceRejectionForm,
} from './financeRejectionContract'
import { classifyFinanceRejectionFailure } from './financeRejectionApi'
import { decodeJournalReversalProposal } from './journalReversalContract'
import { financeRejectionStatusView } from './financeRejectionText'
import {
  SAMPLE_COMPANY,
  SAMPLE_REVIEW_REASON_CLOSED,
  SAMPLE_REVIEW_REASON_GM,
  SAMPLE_REVIEW_REASON_MANAGER,
  sampleCandidates,
  sampleId,
  sampleManagerRejectedItem,
  sampleRejectionItems,
  sampleRejectionList,
} from './financeRejectionTestSamples'

const COMPANY = 'aaaaaaaa-0000-0000-0000-000000000001'
const OTHER_COMPANY = 'bbbbbbbb-0000-0000-0000-000000000002'
const EVENT = 'f1000000-0000-4000-8000-000000000001'
const PROPOSAL = 'a7000000-0000-4000-8000-000000000001'
const JOURNAL_A = 'a3000000-0000-4000-8000-000000000001'
const JOURNAL_B = 'a3000000-0000-4000-8000-000000000002'

function item(overrides: Record<string, unknown> = {}) {
  return {
    eventId: EVENT,
    companyId: COMPANY,
    sourceKind: 'expense-payment',
    sourceId: 'f2000000-0000-4000-8000-000000000001',
    rejectedBy: 'f3000000-0000-4000-8000-000000000001',
    recordedBy: 'f3000000-0000-4000-8000-000000000002',
    rejectedAtUtc: '2026-12-01T09:30:00+00:00',
    reversalOn: '2026-12-01',
    reason: 'SENTETIK ret gerekçesi',
    status: 'WaitingPeriod',
    proposalId: null,
    receivedAtUtc: '2026-12-01T09:31:00+00:00',
    parentEventId: null,
    proposalStatus: null,
    reviewReason: null,
    // #1441 update 802305bf: a source exactly when there is a reason ("recorded" unless the case says otherwise).
    reviewReasonSource: overrides.reviewReason !== undefined && overrides.reviewReason !== null ? 'recorded' : null,
    rejectedByStep: null,
    ...overrides,
  }
}

describe('contract 1c5e51b1 samples (§3)', () => {
  it('decodes every sample item and the whole sample list', () => {
    const list = decodeFinanceRejectionList(sampleRejectionList(), SAMPLE_COMPANY)
    expect(list).not.toBeNull()
    expect(list?.items.map((row) => [row.eventId, row.status, row.proposalStatus, row.proposalId, row.parentEventId])).toEqual([
      [sampleId('0101'), 'WaitingPeriod', null, null, null],
      [sampleId('0102'), 'WaitingReview', null, null, null],
      [sampleId('0103'), 'WaitingReview', 'ClosedBySystem', null, null],
      [sampleId('0104'), 'ReversalRejected', 'Rejected', sampleId('0304'), null],
      [sampleId('0105'), 'NoOriginalJournal', null, null, null],
      [sampleId('0106'), 'Proposed', 'AwaitingGeneralManager', sampleId('0306'), sampleId('0105')],
      [sampleId('0107'), 'Proposed', 'Pending', sampleId('0307'), null],
    ])
    for (const item of sampleRejectionItems()) expect(decodeFinanceRejection(item, SAMPLE_COMPANY)).not.toBeNull()
  })

  it('keeps the review reason verbatim', () => {
    const list = decodeFinanceRejectionList(sampleRejectionList(), SAMPLE_COMPANY)
    expect(list?.items[2]?.reviewReason).toBe(SAMPLE_REVIEW_REASON_CLOSED)
    expect(list?.items[3]?.reviewReason).toBe(SAMPLE_REVIEW_REASON_GM)
  })

  it('decodes reviewReasonSource and rejectedByStep of the samples (#1441 update 802305bf)', () => {
    const list = decodeFinanceRejectionList(sampleRejectionList(), SAMPLE_COMPANY)
    expect(list?.items.map((row) => [row.reviewReasonSource, row.rejectedByStep])).toEqual([
      [null, null],
      ['derived', null],
      ['recorded', null],
      ['recorded', 'general-manager'],
      [null, null],
      [null, null],
      [null, null],
    ])
    const manager = decodeFinanceRejection(sampleManagerRejectedItem(), SAMPLE_COMPANY)
    expect(manager?.status).toBe('ReversalRejected')
    expect(manager?.rejectedByStep).toBe('manager')
    expect(manager?.reviewReasonSource).toBe('recorded')
    expect(manager?.reviewReason).toBe(SAMPLE_REVIEW_REASON_MANAGER)
  })

  it('refuses an item without the two new keys (exact keys)', () => {
    const [first] = sampleRejectionItems()
    expect(decodeFinanceRejection((({ reviewReasonSource: _drop, ...rest }) => rest)(first!), SAMPLE_COMPANY)).toBeNull()
    expect(decodeFinanceRejection((({ rejectedByStep: _drop, ...rest }) => rest)(first!), SAMPLE_COMPANY)).toBeNull()
  })

  it('requires a reason source exactly when there is a review reason', () => {
    expect(decodeFinanceRejection(item({ status: 'WaitingReview', reviewReason: 'SENTETIK', reviewReasonSource: null }), COMPANY)).toBeNull()
    expect(decodeFinanceRejection(item({ status: 'WaitingReview', reviewReason: null, reviewReasonSource: 'derived' }), COMPANY)).toBeNull()
    expect(decodeFinanceRejection(item({ status: 'WaitingReview', reviewReason: 'SENTETIK', reviewReasonSource: 'derived' }), COMPANY)?.reviewReasonSource).toBe('derived')
  })

  it('decodes an unrecognised reason source or rejecting step as Unknown, keeping the text as sent', () => {
    const decoded = decodeFinanceRejection(
      item({ status: 'ReversalRejected', proposalId: PROPOSAL, proposalStatus: 'Rejected', reviewReason: 'SENTETIK', reviewReasonSource: 'estimated', rejectedByStep: 'board' }),
      COMPANY,
    )
    expect(decoded?.reviewReasonSource).toBe('Unknown')
    expect(decoded?.reviewReasonSourceText).toBe('estimated')
    expect(decoded?.rejectedByStep).toBe('Unknown')
    expect(decoded?.rejectedByStepText).toBe('board')
    const list = decodeFinanceRejectionList({ companyId: COMPANY, items: [item(), item({ eventId: 'f1000000-0000-4000-8000-000000000002', status: 'WaitingReview', reviewReason: 'SENTETIK', reviewReasonSource: 'estimated' })] }, COMPANY)
    expect(list?.items).toHaveLength(2)
  })

  it.each([
    ['an empty reason source', { reviewReason: 'SENTETIK', reviewReasonSource: '' }],
    ['a numeric reason source', { reviewReason: 'SENTETIK', reviewReasonSource: 1 }],
    ['an empty rejecting step', { rejectedByStep: '' }],
    ['a numeric rejecting step', { rejectedByStep: 2 }],
  ])('refuses %s', (_label, overrides) => {
    expect(decodeFinanceRejection(item({ status: 'WaitingReview', ...overrides }), COMPANY)).toBeNull()
  })

  it('names the status of every sample row from status AND proposal status', () => {
    const views = sampleRejectionItems().map((item) => financeRejectionStatusView(decodeFinanceRejection(item, SAMPLE_COMPANY)!))
    expect(views.map((view) => [view.label, view.reopenable])).toEqual([
      ['Dönem seçimi bekliyor', false],
      ['Muhasebe incelemesi bekliyor', false],
      ['Sistem kapattı', true],
      ['Genel Müdür reddetti', true],
      ['Bu işlemin muhasebe fişi yok, ters fiş gerekmez', false],
      ['Genel Müdür onayı bekleniyor', false],
      ['Öneri onay bekliyor', false],
    ])
  })

  it('names the rejecting step of a ReversalRejected row only from rejectedByStep', () => {
    const view = (overrides: Record<string, unknown>) =>
      financeRejectionStatusView(decodeFinanceRejection(item({ status: 'ReversalRejected', proposalStatus: 'Rejected', reviewReason: 'SENTETIK', ...overrides }), COMPANY)!)
    expect(view({ rejectedByStep: 'general-manager' }).label).toBe('Genel Müdür reddetti')
    expect(view({ rejectedByStep: 'manager' }).label).toBe('Muhasebe onayında reddedildi')
    // Proposal status Rejected alone never names the General Manager.
    expect(view({ rejectedByStep: null }).label).toBe('Ters fiş önerisi reddedildi')
    expect(view({ rejectedByStep: 'board' }).label).toBe('Ters fiş önerisi reddedildi')
    for (const rejectedByStep of ['general-manager', 'manager', null, 'board']) {
      expect(view({ rejectedByStep }).reopenable).toBe(true)
    }
  })

  it('stays neutral for a ReversalRejected row without a rejecting step, whatever the proposal status, and still decodes it', () => {
    for (const proposalStatus of [null, 'ClosedBySystem', 'Pending', 'Rejected', 'SomethingLater']) {
      const decoded = decodeFinanceRejection(item({ status: 'ReversalRejected', proposalStatus, reviewReason: 'SENTETIK' }), COMPANY)
      expect(decoded).not.toBeNull()
      expect(financeRejectionStatusView(decoded!).label).toBe('Ters fiş önerisi reddedildi')
    }
  })

  it('marks only a derived reason', () => {
    const view = (reviewReasonSource: string) =>
      financeRejectionStatusView(decodeFinanceRejection(item({ status: 'WaitingReview', reviewReason: 'SENTETIK', reviewReasonSource }), COMPANY)!)
    expect(view('derived').reviewReasonDerived).toBe(true)
    expect(view('recorded').reviewReasonDerived).toBe(false)
    expect(view('estimated').reviewReasonDerived).toBe(false)
    expect(view('derived').reviewReason).toBe('SENTETIK')
  })
})

describe('finance rejection decoder', () => {
  it.each(['WaitingOriginal', 'WaitingPeriod', 'WaitingReview', 'NoOriginalJournal'])('decodes %s without a proposal', (status) => {
    const decoded = decodeFinanceRejection(item({ status }), COMPANY)
    expect(decoded?.status).toBe(status)
    expect(decoded?.statusText).toBe(status)
    expect(decoded?.proposalId).toBeNull()
  })

  it('decodes Proposed only with its proposal id', () => {
    expect(decodeFinanceRejection(item({ status: 'Proposed', proposalId: PROPOSAL }), COMPANY)?.proposalId).toBe(PROPOSAL)
    expect(decodeFinanceRejection(item({ status: 'Proposed' }), COMPANY)).toBeNull()
  })

  it.each(['WaitingReview', 'ReversalRejected'])('accepts a review reason on %s', (status) => {
    expect(decodeFinanceRejection(item({ status, reviewReason: 'SENTETIK inceleme' }), COMPANY)?.reviewReason).toBe('SENTETIK inceleme')
  })

  it.each(['WaitingOriginal', 'WaitingPeriod', 'Proposed', 'NoOriginalJournal'])('refuses a review reason on %s', (status) => {
    expect(decodeFinanceRejection(item({ status, proposalId: PROPOSAL, reviewReason: 'SENTETIK' }), COMPANY)).toBeNull()
  })

  it('does not judge the review reason of an unknown status', () => {
    expect(decodeFinanceRejection(item({ status: 'SomethingLater', reviewReason: 'SENTETIK' }), COMPANY)?.status).toBe('Unknown')
  })

  it('accepts a parent only on a book-value part row', () => {
    const parent = 'f1000000-0000-4000-8000-0000000000ff'
    expect(decodeFinanceRejection(item({ sourceKind: 'cash-exchange-book-value', parentEventId: parent }), COMPANY)?.parentEventId).toBe(parent)
    expect(decodeFinanceRejection(item({ sourceKind: 'cash-exchange-book-value' }), COMPANY)?.parentEventId).toBeNull()
    expect(decodeFinanceRejection(item({ sourceKind: 'cash-exchange', parentEventId: parent }), COMPANY)).toBeNull()
    expect(decodeFinanceRejection(item({ sourceKind: 'cash-exchange-book-value', parentEventId: 'x' }), COMPANY)).toBeNull()
  })

  it.each(['Pending', 'AwaitingGeneralManager', 'Approved', 'Rejected', 'ClosedBySystem'])('decodes proposal status %s', (proposalStatus) => {
    const decoded = decodeFinanceRejection(item({ status: 'Proposed', proposalId: PROPOSAL, proposalStatus }), COMPANY)
    expect(decoded?.proposalStatus).toBe(proposalStatus)
    expect(decoded?.proposalStatusText).toBe(proposalStatus)
  })

  it('maps an unrecognised proposal status to Unknown and keeps the server text', () => {
    const decoded = decodeFinanceRejection(item({ status: 'Proposed', proposalId: PROPOSAL, proposalStatus: 'AwaitingBoard' }), COMPANY)
    expect(decoded?.proposalStatus).toBe('Unknown')
    expect(decoded?.proposalStatusText).toBe('AwaitingBoard')
  })

  it.each([null, PROPOSAL])('decodes ReversalRejected (status 5) as itself, not Unknown (proposal %s)', (proposalId) => {
    const decoded = decodeFinanceRejection(item({ status: 'ReversalRejected', proposalId }), COMPANY)
    expect(decoded?.status).toBe('ReversalRejected')
    expect(decoded?.proposalId).toBe(proposalId)
  })

  it.each([
    ['SomethingLater', null],
    ['6', null],
    ['reversalrejected', PROPOSAL],
  ])('maps an unrecognised status %s to Unknown and keeps the server text', (status, proposalId) => {
    const decoded = decodeFinanceRejection(item({ status, proposalId }), COMPANY)
    expect(decoded?.status).toBe('Unknown')
    expect(decoded?.statusText).toBe(status)
    expect(decoded?.proposalId).toBe(proposalId)
  })

  it.each([
    ['an extra key', { ...item(), journalId: null }],
    ['a missing key', (({ receivedAtUtc: _drop, ...rest }) => rest)(item())],
    ['another company', item({ companyId: OTHER_COMPANY })],
    ['an empty status', item({ status: '' })],
    ['a numeric status', item({ status: 2 })],
    ['a null status', item({ status: null })],
    ['an empty guid', item({ eventId: '00000000-0000-0000-0000-000000000000' })],
    ['a bad reversal day', item({ reversalOn: '2026-02-30' })],
    ['an instant without offset', item({ rejectedAtUtc: '2026-12-01T09:30:00' })],
    ['a blank reason', item({ reason: '  ' })],
    ['an empty source kind', item({ sourceKind: '' })],
    ['a non-guid proposal', item({ status: 'Proposed', proposalId: 'x' })],
    ['a missing proposal status key', (({ proposalStatus: _drop, ...rest }) => rest)(item())],
    ['a missing review reason key', (({ reviewReason: _drop, ...rest }) => rest)(item())],
    ['a missing parent key', (({ parentEventId: _drop, ...rest }) => rest)(item())],
    ['an empty proposal status', item({ proposalStatus: '' })],
    ['a numeric proposal status', item({ proposalStatus: 3 })],
    ['a blank review reason', item({ status: 'WaitingReview', reviewReason: ' ' })],
  ])('refuses %s', (_label, value) => {
    expect(decodeFinanceRejection(value, COMPANY)).toBeNull()
  })

  it('decodes the list with exact keys, the bound company and unique events', () => {
    const list = decodeFinanceRejectionList({ companyId: COMPANY, items: [item(), item({ eventId: 'f1000000-0000-4000-8000-000000000002', status: 'WaitingReview' })] }, COMPANY)
    expect(list?.items.map((row) => row.status)).toEqual(['WaitingPeriod', 'WaitingReview'])
    expect(decodeFinanceRejectionList({ companyId: COMPANY, items: [] }, COMPANY)?.items).toEqual([])
    expect(decodeFinanceRejectionList({ companyId: OTHER_COMPANY, items: [] }, COMPANY)).toBeNull()
    expect(decodeFinanceRejectionList({ companyId: COMPANY, items: [], nextCursor: null }, COMPANY)).toBeNull()
    expect(decodeFinanceRejectionList({ companyId: COMPANY, items: [item(), item()] }, COMPANY)).toBeNull()
    expect(decodeFinanceRejectionList({ companyId: COMPANY, items: [item({ status: 7 })] }, COMPANY)).toBeNull()
    expect(decodeFinanceRejectionList([], COMPANY)).toBeNull()
  })
})

// sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor.
describe('reversal candidates decoder', () => {
  it('decodes the §4 sample with a nullable currency code', () => {
    const decoded = decodeFinanceRejectionCandidates(sampleCandidates(), SAMPLE_COMPANY, sampleId('0102'))
    expect(decoded?.items.map((row) => [row.journalId, row.currencyCode, row.totalDebit, row.alreadyReversedOrProposed])).toEqual([
      [sampleId('0401'), 'TRY', '1250.5', false],
      [sampleId('0402'), null, '100', true],
    ])
  })

  const candidate = (overrides: Record<string, unknown> = {}) => ({
    journalId: JOURNAL_A,
    kind: 'Original',
    periodId: 'a1000000-0000-4000-8000-000000000009',
    transactionDate: '2026-09-10',
    accountingDate: '2026-09-11',
    currencyId: 'a5000000-0000-4000-8000-000000000001',
    totalDebit: '1250.50',
    postingPurpose: 'synthetic-expense-payment',
    alreadyReversedOrProposed: false,
    currencyCode: 'TRY',
    ...overrides,
  })
  const body = (items: readonly unknown[], extra: Record<string, unknown> = {}) => ({ companyId: COMPANY, eventId: EVENT, items, ...extra })

  it('decodes the candidates of this event in this company, keeping the decimal text', () => {
    const decoded = decodeFinanceRejectionCandidates(body([candidate(), candidate({ journalId: JOURNAL_B, kind: 'Correction', alreadyReversedOrProposed: true })]), COMPANY, EVENT)
    expect(decoded?.items.map((item) => [item.journalId, item.kind, item.totalDebit, item.alreadyReversedOrProposed])).toEqual([
      [JOURNAL_A, 'Original', '1250.50', false],
      [JOURNAL_B, 'Correction', '1250.50', true],
    ])
    expect(decodeFinanceRejectionCandidates(body([candidate({ kind: 'Adjustment' })]), COMPANY, EVENT)?.items[0]?.kind).toBe('Adjustment')
    expect(decodeFinanceRejectionCandidates(body([]), COMPANY, EVENT)?.items).toEqual([])
  })

  it.each([
    ['another company', body([], { companyId: OTHER_COMPANY })],
    ['another event', body([], { eventId: 'f1000000-0000-4000-8000-000000000009' })],
    ['an extra top-level key', body([], { nextCursor: null })],
    ['a duplicate journal', body([candidate(), candidate()])],
    ['an extra candidate key', body([{ ...candidate(), journalNumber: 'X' }])],
    ['a missing candidate key', body([(({ postingPurpose: _drop, ...rest }) => rest)(candidate())])],
    ['a numeric amount', body([candidate({ totalDebit: 1250.5 })])],
    ['a negative amount', body([candidate({ totalDebit: '-1' })])],
    ['a string flag', body([candidate({ alreadyReversedOrProposed: 'false' })])],
    ['a bad date', body([candidate({ accountingDate: '2026-09-31' })])],
    ['an empty purpose', body([candidate({ postingPurpose: '' })])],
    ['a non-guid currency', body([candidate({ currencyId: 'TRY' })])],
    ['an empty kind', body([candidate({ kind: '' })])],
    ['a numeric kind', body([candidate({ kind: 1 })])],
    ['a missing kind', body([(({ kind: _drop, ...rest }) => rest)(candidate())])],
    ['a missing currency code key', body([(({ currencyCode: _drop, ...rest }) => rest)(candidate())])],
    ['an empty currency code', body([candidate({ currencyCode: '' })])],
    ['a numeric currency code', body([candidate({ currencyCode: 949 })])],
    ['not an object', []],
  ])('refuses %s', (_label, value) => {
    expect(decodeFinanceRejectionCandidates(value, COMPANY, EVENT)).toBeNull()
  })
})

describe('finance rejection form (help only)', () => {
  const september = { periodId: 'a1000000-0000-4000-8000-000000000009', startsOn: '2026-09-01', endsOn: '2026-09-30' }
  const form = { journalId: '', periodId: september.periodId, transactionDate: '2026-09-10', accountingDate: '2026-09-30', valueDate: '', reason: ' gerekçe ' }

  it('accepts dates inside the chosen open period and sends journalId null for a WaitingPeriod rejection', () => {
    expect(validateFinanceRejectionForm(form, [september])).toBeNull()
    const request = financeRejectionRequest(PROPOSAL, { ...form, journalId: JOURNAL_A }, false)
    expect(request).toEqual({ proposalId: PROPOSAL, periodId: september.periodId, transactionDate: '2026-09-10', accountingDate: '2026-09-30', valueDate: null, reason: 'gerekçe', journalId: null })
  })

  it('requires one selectable candidate for a WaitingReview rejection and sends it', () => {
    expect(validateFinanceRejectionForm(form, [september], [JOURNAL_A])).toBe('journalId')
    expect(validateFinanceRejectionForm({ ...form, journalId: JOURNAL_B }, [september], [JOURNAL_A])).toBe('journalId')
    expect(validateFinanceRejectionForm({ ...form, journalId: JOURNAL_A }, [september], [JOURNAL_A])).toBeNull()
    expect(validateFinanceRejectionForm({ ...form, journalId: JOURNAL_A }, [september], [])).toBe('journalId')
    expect(financeRejectionRequest(PROPOSAL, { ...form, journalId: JOURNAL_A }, true).journalId).toBe(JOURNAL_A)
  })

  it.each([
    ['periodId', { periodId: '' }, [september]],
    ['periodId', {}, []],
    ['transactionDate', { transactionDate: '2026-10-01' }, [september]],
    ['accountingDate', { accountingDate: '2026-08-31' }, [september]],
    ['valueDate', { valueDate: '2026-13-01' }, [september]],
    ['reason', { reason: '   ' }, [september]],
  ] as const)('reports %s', (issue, patch, periods) => {
    expect(validateFinanceRejectionForm({ ...form, ...patch }, periods)).toBe(issue)
  })
})

describe('propose failure classification', () => {
  it.each([
    [400, { code: 'accounting_request_invalid', field: 'reason' }, { kind: 'validation', field: 'reason' }],
    [400, null, { kind: 'validation', field: null }],
    [403, null, { kind: 'forbidden' }],
    [404, null, { kind: 'not-found' }],
    [404, { code: 'finance_rejection_not_found' }, { kind: 'not-found' }],
    [409, { code: 'finance_rejection_not_waiting_for_period' }, { kind: 'not-waiting' }],
    [409, { code: 'finance_rejection_original_unavailable' }, { kind: 'original-unavailable' }],
    [409, { code: 'finance_rejection_correction_linked' }, { kind: 'correction-linked' }],
    [409, { code: 'accounting_concurrent_change' }, { kind: 'concurrent-change' }],
    [409, { code: 'accounting_version_conflict' }, { kind: 'concurrent-change' }],
    [409, { code: 'accounting_journal_reversal_proposal_content_conflict' }, { kind: 'content-conflict' }],
    [409, { code: 'idempotency_conflict' }, { kind: 'idempotency-conflict' }],
    [422, { code: 'finance_rejection_period_not_open' }, { kind: 'period-not-open' }],
    [422, { code: 'accounting_other_rule' }, { kind: 'rule', code: 'accounting_other_rule' }],
    [415, null, { kind: 'unsupported-media' }],
  ])('%i %j', (status, body, expected) => {
    expect(classifyFinanceRejectionFailure(status, body)).toEqual(expected)
  })

  it('leaves an undescribed conflict unclassified (the caller treats it as unknown)', () => {
    expect(classifyFinanceRejectionFailure(409, { code: 'something_else' })).toBeNull()
    expect(classifyFinanceRejectionFailure(409, null)).toBeNull()
    expect(classifyFinanceRejectionFailure(418, { code: 'x' })).toBeNull()
  })
})

describe('journal reversal proposal status 4 (S26b: Genel müdür onayı bekliyor)', () => {
  const proposal = (overrides: Record<string, unknown> = {}) => ({
    proposalId: PROPOSAL,
    companyId: COMPANY,
    sourceJournalId: JOURNAL_A,
    reversalJournalId: null,
    periodId: 'a1000000-0000-4000-8000-000000000009',
    transactionDate: '2026-09-23',
    accountingDate: '2026-09-24',
    valueDate: null,
    reason: 'SENTETIK',
    proposedBy: 'f3000000-0000-4000-8000-000000000001',
    proposedAtUtc: '2026-09-24T09:00:00+00:00',
    status: 'AwaitingGeneralManager',
    decidedBy: null,
    decidedAtUtc: null,
    decisionReason: null,
    version: 2,
    ...overrides,
  })

  it('decodes it with no reversal journal and no decision fields (contract §8a)', () => {
    expect(decodeJournalReversalProposal(proposal(), COMPANY)?.status).toBe('AwaitingGeneralManager')
  })

  it.each([
    ['a reversal journal', { reversalJournalId: JOURNAL_B }],
    ['a half decision', { decidedBy: 'f3000000-0000-4000-8000-000000000009' }],
    ['the proposer as decider', { decidedBy: 'f3000000-0000-4000-8000-000000000001', decidedAtUtc: '2026-09-24T10:00:00+00:00' }],
    ['a full first decision', { decidedBy: 'f3000000-0000-4000-8000-000000000009', decidedAtUtc: '2026-09-24T10:00:00+00:00' }],
    ['a decision reason', { decisionReason: 'SENTETIK' }],
  ])('refuses %s', (_label, overrides) => {
    expect(decodeJournalReversalProposal(proposal(overrides), COMPANY)).toBeNull()
  })

  it('still refuses an invented status', () => {
    expect(decodeJournalReversalProposal(proposal({ status: 'AwaitingBoard' }), COMPANY)).toBeNull()
  })
})
