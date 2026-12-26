/** WRK-03 slice 3: the strict decoders of the General Manager journal rows (synthetic data, SENTETIK). */

import { describe, expect, it } from 'vitest'
import {
  GM_JOURNAL_REVERSAL_KIND,
  GM_NORMAL_JOURNAL_DRAFT_KIND,
  decodeGmJournalDecisionResult,
  decodeGmJournalItem,
  decodeGmJournalPreview,
  gmJournalRowLink,
  isGmJournalDecisionRequest,
  projectGmJournalPage,
} from './gmJournalDecisionContract'
import { decodeApprovalPage } from './approvalInboxContract'
import { decodeWorkInbox } from './workInboxContract'
import {
  GM_COMPANY, GM_DRAFT, GM_PROPOSAL, gmFacts, gmInbox, gmInboxItem, gmInboxSource, gmPreview, gmResult,
} from './gmJournalFixtures'

const OTHER = '10000000-0000-0000-0000-000000000002'

describe('General Manager journal preview decoder', () => {
  it.each([
    [GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL],
    [GM_NORMAL_JOURNAL_DRAFT_KIND, GM_DRAFT],
  ] as const)('accepts the exact waiting shape of %s and keeps the server text', (kind, id) => {
    const decoded = decodeGmJournalPreview(gmPreview(kind, id), GM_COMPANY, kind, id)
    expect(decoded?.facts).toMatchObject({ totalDebit: '1234.50', currencyCode: 'TRY', version: 2, canDecide: true })
    expect(decoded?.sourceVersion).toBe('2')
  })

  it('reads a decided cycle (no generalManagerJournal, or JSON null) as not decidable', () => {
    expect(decodeGmJournalPreview(gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, null), GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL)?.facts).toBeNull()
    expect(decodeGmJournalPreview(gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, null, { generalManagerJournal: null }),
      GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL)?.facts).toBeNull()
  })

  const reversal = (preview: unknown) => decodeGmJournalPreview(preview, GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL)
  const facts = (overrides: Record<string, unknown>) => gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, gmFacts(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, overrides))
  const withoutFact = (key: string) => {
    const human: Record<string, unknown> = { ...gmFacts(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL) }
    delete human[key]
    return gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, human)
  }
  const withoutTop = (key: string) => {
    const preview: Record<string, unknown> = { ...gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL) }
    delete preview[key]
    return preview
  }

  it.each([
    ['an extra top-level key', gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, undefined, { extra: 1 })],
    ['an extra fact key', facts({ extra: 1 })],
    ['a missing fact key', withoutFact('lockoutReason')],
    ['a missing top-level key', withoutTop('approvalSupported')],
    ['a waiting cycle without its facts', withoutTop('generalManagerJournal')],
    ['a decided cycle with facts', gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, undefined, { pending: false, rejectionSupported: false, approvalSupported: false })],
    ['another company', gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, undefined, { companyId: OTHER })],
    ['another record', gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, undefined, { itemId: GM_DRAFT })],
    ['another kind', gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, undefined, { kind: GM_NORMAL_JOURNAL_DRAFT_KIND })],
    ['a version other than the source version', facts({ version: 3 })],
    ['a version as text', facts({ version: '2' })],
    ['a number amount', facts({ totalDebit: 1234.5 })],
    ['a signed amount', facts({ totalDebit: '-1' })],
    ['a draft record kind under the reversal kind', facts({ recordKind: 'NormalJournalDraft' })],
    ['canDecide with a reason', facts({ canDecide: true, cannotDecideReason: 'excluded_actor:proposer' })],
    ['not decidable without a reason', facts({ canDecide: false, cannotDecideReason: null })],
    ['an unknown exclusion code', facts({ canDecide: false, cannotDecideReason: 'excluded_actor:somebody' })],
    ['an unknown lockout code', facts({ lockoutReason: 'other' })],
    ['a Finance-rejection reversal without its event', facts({ financeRejectionEventId: null })],
    ['the proposer as first approver', facts({ firstApprovedBy: gmFacts(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL).proposedBy })],
    ['a non-calendar date', facts({ accountingDate: '2026-02-30' })],
    ['a reversal without its reason', facts({ reason: null })],
    ['a reason requirement', gmPreview(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, undefined, { approvalReasonRequired: true })],
  ])('refuses %s', (_name, preview) => {
    expect(reversal(preview)).toBeNull()
  })

  it('refuses a normal draft with a reason', () => {
    expect(decodeGmJournalPreview(gmPreview(GM_NORMAL_JOURNAL_DRAFT_KIND, GM_DRAFT, gmFacts(GM_NORMAL_JOURNAL_DRAFT_KIND, GM_DRAFT, { reason: 'x' })),
      GM_COMPANY, GM_NORMAL_JOURNAL_DRAFT_KIND, GM_DRAFT)).toBeNull()
  })
})

describe('General Manager journal row items', () => {
  const item = (kind: typeof GM_JOURNAL_REVERSAL_KIND | typeof GM_NORMAL_JOURNAL_DRAFT_KIND, id: string, link = gmJournalRowLink(kind, id)) =>
    ({ kind, approvalId: id, companyId: GM_COMPANY, documentLabel: id.slice(0, 8), link, waitingSinceUtc: '2026-12-18T07:00:00+00:00' })

  it('accepts exactly the owner link of each kind', () => {
    expect(decodeGmJournalItem(item(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL))?.link).toBe('/muhasebe/genel-mudur-ters-kayit-onaylari')
    expect(decodeGmJournalItem(item(GM_NORMAL_JOURNAL_DRAFT_KIND, GM_DRAFT))?.link).toBe(`/muhasebe/normal-fisler/${GM_DRAFT}`)
    expect(decodeGmJournalItem(item(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, `/muhasebe/ters-kayit-onay/${GM_PROPOSAL}`))).toBeNull()
    expect(decodeGmJournalItem({ ...item(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL), extra: 1 })).toBeNull()
  })

  it('projects the Work inbox items of one kind into an Onaylarım page, and an unavailable source as unavailable', () => {
    const inbox = decodeWorkInbox(gmInbox(
      [gmInboxItem(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL)],
      [gmInboxSource(GM_JOURNAL_REVERSAL_KIND), gmInboxSource(GM_NORMAL_JOURNAL_DRAFT_KIND, 'Unavailable')]), GM_COMPANY)
    expect(inbox).not.toBeNull()
    const page = projectGmJournalPage(inbox!, GM_JOURNAL_REVERSAL_KIND)
    expect(page).not.toBe('unavailable')
    const decoded = decodeApprovalPage(page, GM_JOURNAL_REVERSAL_KIND)
    expect(decoded?.items.map((row) => row.approvalId)).toEqual([GM_PROPOSAL])
    expect(decoded?.unreadable).toEqual([])
    expect(projectGmJournalPage(inbox!, GM_NORMAL_JOURNAL_DRAFT_KIND)).toBe('unavailable')
  })
})

describe('General Manager journal command', () => {
  it('accepts only approve without a reason and reject with a trimmed reason of at most 500 characters', () => {
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: true, reason: null })).toBe(true)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: false, reason: 'SENTETIK' })).toBe(true)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: false, reason: 'x'.repeat(500) })).toBe(true)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: false, reason: 'x'.repeat(501) })).toBe(false)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: false, reason: '   ' })).toBe(false)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: false, reason: null })).toBe(false)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: true, reason: 'x' })).toBe(false)
    expect(isGmJournalDecisionRequest({ expectedVersion: '0', approve: true, reason: null })).toBe(false)
    expect(isGmJournalDecisionRequest({ expectedVersion: '2', approve: true, reason: null, delegationId: null })).toBe(false)
  })

  it('accepts the decided state of this record only', () => {
    const ok = decodeGmJournalDecisionResult(gmResult(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, 'Approved'), GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, true)
    expect(ok?.state).toBe('Approved')
    expect(decodeGmJournalDecisionResult(gmResult(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, 'Rejected'), GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, true)).toBeNull()
    expect(decodeGmJournalDecisionResult(gmResult(GM_JOURNAL_REVERSAL_KIND, GM_DRAFT, 'Approved'), GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, true)).toBeNull()
    expect(decodeGmJournalDecisionResult({ ...gmResult(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, 'Approved'), extra: 1 }, GM_COMPANY, GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL, true)).toBeNull()
  })
})
