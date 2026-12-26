/** WRK-03 slice 3 test fixtures for the General Manager journal rows of Onaylarım (synthetic, SENTETIK; not a test file). */

import { GM_JOURNAL_REVERSAL_KIND, GM_NORMAL_JOURNAL_DRAFT_KIND, type GmJournalKind } from './gmJournalDecisionContract'

export const GM_COMPANY = '10000000-0000-0000-0000-000000000001'
export const GM_PROPOSAL = 'd1000000-0000-4000-8000-0000000000a1'
export const GM_DRAFT = 'd2000000-0000-4000-8000-0000000000b2'
export const GM_PROPOSER = 'e1000000-0000-4000-8000-0000000000c1'
export const GM_FIRST_APPROVER = 'e2000000-0000-4000-8000-0000000000c2'
export const GM_SOURCE_JOURNAL = 'f1000000-0000-4000-8000-0000000000d1'
export const GM_SOURCE_RECORD = 'f2000000-0000-4000-8000-0000000000d2'
export const GM_FINANCE_EVENT = 'f3000000-0000-4000-8000-0000000000d3'
export const GM_CURRENCY = 'a1000000-0000-4000-8000-0000000000e1'
export const GM_PERIOD = 'a2000000-0000-4000-8000-0000000000e2'
export const GM_PERMISSION = 'accounting.journal.gm-approve'
export const GM_WAITING_SINCE = '2026-12-18T07:00:00+00:00'

export const GM_RULE: Readonly<Record<GmJournalKind, string>> = {
  [GM_JOURNAL_REVERSAL_KIND]: 'accounting.journal-reversal-general-manager-approval-required',
  [GM_NORMAL_JOURNAL_DRAFT_KIND]: 'accounting.normal-journal-draft-general-manager-approval-required',
}

export const gmLinkOf = (kind: GmJournalKind, id: string) =>
  kind === GM_JOURNAL_REVERSAL_KIND ? '/muhasebe/genel-mudur-ters-kayit-onaylari' : `/muhasebe/normal-fisler/${id}`

/** One Work inbox item of a GM kind, as GET /work/inbox?view=awaiting-my-decision publishes it. */
export function gmInboxItem(kind: GmJournalKind, id: string, overrides: Record<string, unknown> = {}) {
  return {
    module: 'accounting', kind, itemId: id, documentLabel: id.slice(0, 8), link: gmLinkOf(kind, id),
    waitingSinceUtc: GM_WAITING_SINCE, awaitingPermission: GM_PERMISSION,
    duration: { class: 'BusinessDays', state: 'Undefined', limit: null, dueAtUtc: null, isOverdue: null, policyVersion: null, holidayCalendar: null },
    ruleVersion: `work.approval-rule:${kind}:0`,
    explanation: { rules: [{ ruleCode: GM_RULE[kind], threshold: null, actual: null, deviation: null, unit: null }], references: [] },
    ...overrides,
  }
}

export function gmInboxSource(kind: GmJournalKind, state: 'Ready' | 'Unavailable' = 'Ready') {
  return { module: 'accounting', kind, awaitingPermission: GM_PERMISSION, durationClass: 'BusinessDays', ruleVersion: `work.approval-rule:${kind}:0`, state, hasMore: false }
}

export function gmInbox(items: readonly unknown[], sources: readonly unknown[]) {
  return { companyId: GM_COMPANY, view: 'awaiting-my-decision', generatedAtUtc: '2026-12-23T07:00:00Z', items, sources }
}

/** The waiting cycle's human facts (generalManagerJournal) of a reversal or a normal draft. */
export function gmFacts(kind: GmJournalKind, id: string, overrides: Record<string, unknown> = {}) {
  const reversal = kind === GM_JOURNAL_REVERSAL_KIND
  return {
    recordKind: reversal ? 'FinanceRejectionReversal' : 'NormalJournalDraft', recordId: id, version: 2,
    accountingDate: '2026-12-15', transactionDate: '2026-12-14', totalDebit: '1234.50', currencyId: GM_CURRENCY, currencyCode: 'TRY',
    reason: reversal ? 'SENTETIK Finans reddi' : null, sourceDocumentId: reversal ? GM_SOURCE_JOURNAL : GM_SOURCE_RECORD,
    proposedBy: GM_PROPOSER, firstApprovedBy: GM_FIRST_APPROVER, firstApprovedAtUtc: '2026-12-18T07:00:00Z',
    financeRejectionEventId: reversal ? GM_FINANCE_EVENT : null, canDecide: true, cannotDecideReason: null, lockoutReason: null,
    ...overrides,
  }
}

/** WorkDecisionPreviewV1 of a GM kind; `facts: null` is a decided cycle (no generalManagerJournal). */
export function gmPreview(kind: GmJournalKind, id: string, facts: Record<string, unknown> | null = gmFacts(kind, id),
  overrides: Record<string, unknown> = {}) {
  const pending = facts !== null
  const references = kind === GM_JOURNAL_REVERSAL_KIND
    ? [{ role: 'journal', label: 'ref.', recordId: GM_SOURCE_JOURNAL, link: `/muhasebe/fisler/${GM_SOURCE_JOURNAL}` },
      { role: 'period', label: 'ref.', recordId: GM_PERIOD, link: null }]
    : [{ role: 'source-record', label: 'ref.', recordId: GM_SOURCE_RECORD, link: null },
      { role: 'currency', label: 'TRY', recordId: GM_CURRENCY, link: null }, { role: 'period', label: 'ref.', recordId: GM_PERIOD, link: null }]
  return {
    companyId: GM_COMPANY, kind, itemId: id, documentLabel: id.slice(0, 8), sourceVersion: pending ? '2' : '3', pending,
    approvalReasonRequired: false, references,
    rules: [{ ruleCode: GM_RULE[kind], threshold: null, actual: null, deviation: null, unit: null }],
    rejectionSupported: pending, approvalSupported: pending,
    ...(facts === null ? {} : { generalManagerJournal: facts }),
    ...overrides,
  }
}

export function gmResult(kind: GmJournalKind, id: string, state: 'Approved' | 'Rejected', replayed = false) {
  return { companyId: GM_COMPANY, kind, itemId: id, state, replayed, originalCorrelationId: 'corr-gm-1' }
}
