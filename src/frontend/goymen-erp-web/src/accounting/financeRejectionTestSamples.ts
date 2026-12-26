/**
 * Test-only SENTETIK samples of the S9a/S26b contract (#1441's 1c5e51b1 summary, §3 / §4 / §6), with the "…0101" ids
 * expanded to full GUIDs ("00000000-0000-4000-8000-000000000101"). The summary abbreviates the later list items; the
 * fields it leaves out ("every item also has companyId, rejectedBy, recordedBy, rejectedAtUtc, reversalOn", and the
 * remaining keys of the same shape) are filled from item 0101. Imported only by tests.
 *
 * sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor. `reviewReasonSource` and
 * `rejectedByStep` follow #1441's update 802305bf (written summary only; that head is not reachable here).
 */

export const sampleId = (suffix: string) => `00000000-0000-4000-8000-${suffix.padStart(12, '0')}`

export const SAMPLE_COMPANY = sampleId('0001')

const BASE_ITEM = {
  eventId: sampleId('0101'),
  companyId: SAMPLE_COMPANY,
  sourceKind: 'expense-payment',
  sourceId: sampleId('0201'),
  rejectedBy: sampleId('0011'),
  recordedBy: sampleId('0012'),
  rejectedAtUtc: '2026-09-20T09:00:00+00:00',
  reversalOn: '2026-09-20',
  reason: 'SENTETIK yanlış tutar',
  status: 'WaitingPeriod',
  proposalId: null as string | null,
  receivedAtUtc: '2026-09-20T09:01:00+00:00',
  parentEventId: null as string | null,
  proposalStatus: null as string | null,
  reviewReason: null as string | null,
  reviewReasonSource: null as string | null,
  rejectedByStep: null as string | null,
}

export type SampleRejection = typeof BASE_ITEM

const sampleItem = (overrides: Partial<SampleRejection>): SampleRejection => ({ ...BASE_ITEM, ...overrides })

export const SAMPLE_REVIEW_REASON_MANY_JOURNALS =
  'Reddedilen işlemin birden çok kesinleşmiş muhasebe fişi var; sistem seçmez, muhasebe yetkilisi tersleyeceği fişi seçer.'
export const SAMPLE_REVIEW_REASON_CLOSED =
  'Asıl muhasebe fişine sonradan bir düzeltme fişi bağlandı; ters fiş yazılmadı, öneri sistemce kapatıldı ve Finans reddi muhasebe incelemesine döndü.'
export const SAMPLE_REVIEW_REASON_GM = 'SENTETIK tutar Genel Müdür onayına uygun değil'

/** §3: the seven sample rows, in the server's order. */
export function sampleRejectionItems(companyId: string = SAMPLE_COMPANY): SampleRejection[] {
  return [
    sampleItem({}),
    sampleItem({ eventId: sampleId('0102'), sourceId: sampleId('0202'), sourceKind: 'cash-transfer', status: 'WaitingReview', reviewReason: SAMPLE_REVIEW_REASON_MANY_JOURNALS, reviewReasonSource: 'derived' }),
    sampleItem({ eventId: sampleId('0103'), sourceId: sampleId('0203'), status: 'WaitingReview', proposalStatus: 'ClosedBySystem', reviewReason: SAMPLE_REVIEW_REASON_CLOSED, reviewReasonSource: 'recorded' }),
    sampleItem({ eventId: sampleId('0104'), sourceId: sampleId('0204'), status: 'ReversalRejected', proposalId: sampleId('0304'), proposalStatus: 'Rejected', reviewReason: SAMPLE_REVIEW_REASON_GM, reviewReasonSource: 'recorded', rejectedByStep: 'general-manager' }),
    sampleItem({ eventId: sampleId('0105'), sourceId: sampleId('0205'), sourceKind: 'cash-exchange', status: 'NoOriginalJournal' }),
    sampleItem({ eventId: sampleId('0106'), sourceId: sampleId('0206'), sourceKind: 'cash-exchange-book-value', status: 'Proposed', proposalId: sampleId('0306'), parentEventId: sampleId('0105'), proposalStatus: 'AwaitingGeneralManager' }),
    sampleItem({ eventId: sampleId('0107'), sourceId: sampleId('0207'), sourceKind: 'cash-transfer', status: 'Proposed', proposalId: sampleId('0307'), proposalStatus: 'Pending' }),
  ].map((item) => ({ ...item, companyId }))
}

export const SAMPLE_REVIEW_REASON_MANAGER = 'SENTETIK muhasebe onayında gerekçe yetersiz'

/**
 * #1441 update 802305bf: a rejection whose proposal the FIRST approver (manager) rejected. Not one of the §3 rows; kept
 * apart so the §3 list stays as the summary gives it.
 */
export function sampleManagerRejectedItem(companyId: string = SAMPLE_COMPANY): SampleRejection {
  return sampleItem({
    eventId: sampleId('0108'),
    companyId,
    sourceId: sampleId('0208'),
    status: 'ReversalRejected',
    proposalId: sampleId('0308'),
    proposalStatus: 'Rejected',
    reviewReason: SAMPLE_REVIEW_REASON_MANAGER,
    reviewReasonSource: 'recorded',
    rejectedByStep: 'manager',
  })
}

export const sampleRejectionList = (companyId: string = SAMPLE_COMPANY) => ({ companyId, items: sampleRejectionItems(companyId) })

/** §4: the two sample candidates of rejection 0102. */
export function sampleCandidates(companyId: string = SAMPLE_COMPANY, eventId: string = sampleId('0102')) {
  return {
    companyId,
    eventId,
    items: [
      { journalId: sampleId('0401'), kind: 'Original', periodId: sampleId('0501'), transactionDate: '2026-09-20', accountingDate: '2026-09-20', currencyId: sampleId('0601'), totalDebit: '1250.5', postingPurpose: 'cash-transfer', alreadyReversedOrProposed: false, currencyCode: 'TRY' as string | null },
      { journalId: sampleId('0402'), kind: 'Original', periodId: sampleId('0501'), transactionDate: '2026-09-20', accountingDate: '2026-09-20', currencyId: sampleId('0602'), totalDebit: '100', postingPurpose: 'cash-transfer', alreadyReversedOrProposed: true, currencyCode: null as string | null },
    ],
  }
}

/** §6: the General Manager list sample (one FinanceRejectionReversal item). */
export function sampleGmItem(overrides: Record<string, unknown> = {}) {
  return {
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
    financeRejectionEventId: sampleId('0106') as string | null,
    canDecide: true,
    ...overrides,
  }
}

export const sampleGmList = (companyId: string = SAMPLE_COMPANY, items: readonly unknown[] = [sampleGmItem()]) => ({ companyId, items })

export const SAMPLE_GM_REJECT_REASON = 'SENTETIK tutar Genel Müdür onayına uygun değil'

/** §6: the 200 decision views (approve and reject). */
export function sampleGmDecision(decision: 'approve' | 'reject', companyId: string = SAMPLE_COMPANY, overrides: Record<string, unknown> = {}) {
  return {
    proposalId: sampleId('0306'),
    companyId,
    sourceJournalId: sampleId('0406'),
    reversalJournalId: decision === 'approve' ? sampleId('0706') : null,
    periodId: sampleId('0501'),
    transactionDate: '2026-09-20',
    accountingDate: '2026-09-20',
    valueDate: '2026-09-20',
    reason: 'Finans reddi: SENTETIK kur hatası',
    proposedBy: sampleId('0011'),
    proposedAtUtc: '2026-09-20T09:05:00+00:00',
    status: decision === 'approve' ? 'Approved' : 'Rejected',
    decidedBy: sampleId('0015'),
    decidedAtUtc: '2026-09-20T12:00:00+00:00',
    decisionReason: decision === 'approve' ? null : SAMPLE_GM_REJECT_REASON,
    version: 3,
    ...overrides,
  }
}
