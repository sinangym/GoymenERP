import { describe, expect, it } from 'vitest'
import { decodeOpeningLateTransfer } from './OpeningLateTransferContract'
import { decodeOpenItemOpeningBatchView, decodeOpenItemOpeningCompletions, decodeOpenItemOpeningDecisionResult, decodeOpenItemOpeningPreview, decodeOpenItemOpeningQueue } from './OpenItemOpeningBatchContract'
import { decodeInstrumentOpeningBatchView } from './InstrumentOpeningBatchContract'
import { OPEN_ITEM_OPENING_MAPPED_CODES } from './OpenItemOpeningBatchText'
import { openItemCompletion, openItemPreview, openItemView } from './openItemOpeningFixtures'

const late = { outcome: 'Late', late: true, lastDay: '2027-01-15', periodOpen: true, openingDate: '2026-12-31' }

describe('kural geç devir sözleşmesi', () => {
  it('decodes the late-transfer state strictly and fails closed on a contradiction', () => {
    expect(decodeOpeningLateTransfer(late)).toEqual(late)
    expect(decodeOpeningLateTransfer({ outcome: 'NotLate', late: false, lastDay: '2027-01-15', periodOpen: null, openingDate: null }))
      .not.toBeNull()
    expect(decodeOpeningLateTransfer({ ...late, late: false })).toBeNull()
    expect(decodeOpeningLateTransfer({ ...late, openingDate: null })).toBeNull()
    expect(decodeOpeningLateTransfer({ ...late, outcome: 'Maybe' })).toBeNull()
    expect(decodeOpeningLateTransfer({ ...late, lastDay: '15.01.2027' })).toBeNull()
    expect(decodeOpeningLateTransfer({ ...late, extra: 1 })).toBeNull()
    expect(decodeOpeningLateTransfer({ outcome: 'NotLate', late: false, lastDay: null, periodOpen: true, openingDate: null })).toBeNull()
  })

  it('reads a batch waiting for a period decision only with its reason and nothing recorded', () => {
    const waiting = openItemView({ status: 'AwaitingPeriodDecision', decidedBy: 'SENTETIK-onaylayan',
      decidedAtUtc: '2026-12-06T11:00:00+00:00', decisionReason: 'SENTETIK gec', version: 2 })
    expect(decodeOpenItemOpeningBatchView(waiting)?.status).toBe('AwaitingPeriodDecision')
    expect(decodeOpenItemOpeningBatchView({ ...waiting, decisionReason: null })).toBeNull()
    expect(decodeOpenItemOpeningBatchView({ ...waiting, appliedLines: 1 })).toBeNull()
    expect(decodeOpenItemOpeningQueue({ items: [waiting] })).not.toBeNull()
    expect(decodeOpenItemOpeningDecisionResult({ batch: waiting, appliedLines: 0, totalLines: 0 })).not.toBeNull()
    expect(decodeOpenItemOpeningDecisionResult({ batch: waiting, appliedLines: 0, totalLines: 2 })).toBeNull()
  })

  it('reads the server completion figures strictly (paid may be zero, to-add positive, exact keys)', () => {
    const item = openItemCompletion()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ completions: [item] }))?.completions).toEqual([item])
    expect(decodeOpenItemOpeningPreview(openItemPreview({ completions: [{ ...item, amountToAdd: '0' }] }))).toBeNull()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ completions: [{ ...item, paidEvidence: '' }] }))).toBeNull()
    expect(decodeOpenItemOpeningPreview(openItemPreview({ completions: [{ ...item, extra: 1 }] }))).toBeNull()
    expect(decodeOpenItemOpeningPreview({ ...openItemPreview(), completions: undefined })).toBeNull()
    expect(decodeOpenItemOpeningCompletions({ batchId: '00000000-0000-4000-8000-000000000001', version: 1, items: [item] })?.items)
      .toEqual([item])
  })

  it('maps every late-transfer code of both batches to Turkish text', () => {
    const codes = ['late_transfer_after_last_day', 'completion_paid_declaration_required', 'completion_paid_declaration_invalid',
      'completion_evidence_required', 'completion_declaration_above_document', 'completion_declaration_not_allowed',
      'completion_paid_differs_from_opening', 'open_item_opening_batch_completion_acknowledgement_required',
      'open_item_opening_batch_completion_acknowledgement_invalid', 'late_transfer_reason_required', 'late_transfer_period_decision_pending', 'late_transfer_unavailable',
      'document_already_in_opening', 'document_already_completed', 'completion_above_missing', 'completion_document_mismatch',
      'open_item_opening_batch_late_gate_unavailable', 'open_item_opening_batch_late_last_day_unavailable',
      'open_item_opening_batch_late_reason_required', 'open_item_opening_batch_period_decision_pending']
    expect(codes.filter((code) => !OPEN_ITEM_OPENING_MAPPED_CODES.includes(code))).toEqual([])
    expect(typeof decodeInstrumentOpeningBatchView).toBe('function')
  })
})
