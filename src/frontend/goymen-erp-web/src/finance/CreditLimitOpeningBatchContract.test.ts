import { describe, expect, it } from 'vitest'
import {
  decodeCreditLimitOpeningBatchView,
  decodeCreditLimitOpeningDecisionResult,
  decodeCreditLimitOpeningLines,
  decodeCreditLimitOpeningPendingLines,
  decodeCreditLimitOpeningPreview,
  decodeCreditLimitOpeningProblemIssues,
  decodeCreditLimitOpeningQueue,
  isCreditLimitOpeningIncomplete,
} from './CreditLimitOpeningBatchContract'
import { approvedView, CLO_BATCH, openingLine, openingLines, openingPreview, openingView } from './creditLimitOpeningFixtures'

// Synthetic decoder tests (YOL-D76), NOT_ENV.
describe('kredi limiti açılış partisi sözleşmesi', () => {
  it('decodes the exact preview, view, lines and pending lines and keeps amounts as text', () => {
    expect(decodeCreditLimitOpeningPreview(openingPreview())?.totals[0].totalLimit).toBe('2500.50')
    const view = decodeCreditLimitOpeningBatchView(openingView())
    expect(view?.zeroLines).toBe(1)
    expect(decodeCreditLimitOpeningLines(openingLines())?.items[0].limitAmount).toBe('1500.50')
    expect(decodeCreditLimitOpeningPendingLines({ batchId: CLO_BATCH, version: 2, items: [{ lineNumber: 3, partyCode: 'CAR-000102',
      legalName: 'SENTETIK', currencyCode: 'EUR', limitAmount: '10', blocks: [{ field: 'partyCode', code: 'limit_changed' }] }] }))
      .not.toBeNull()
  })

  it('refuses a missing, an extra, a mistyped and a null field (fail closed)', () => {
    const { zeroLines: _removed, ...missing } = openingView()
    expect(decodeCreditLimitOpeningBatchView(missing)).toBeNull()
    expect(decodeCreditLimitOpeningBatchView(openingView({ extra: 1 }))).toBeNull()
    expect(decodeCreditLimitOpeningBatchView(openingView({ lineCount: '3' }))).toBeNull()
    expect(decodeCreditLimitOpeningBatchView(openingView({ fileName: null }))).toBeNull()
    expect(decodeCreditLimitOpeningLines(openingLines([openingLine({ limitAmount: 1500.5 })]))).toBeNull()
    expect(decodeCreditLimitOpeningLines(openingLines([openingLine({ previousLimitAmount: '10' })]))).toBeNull()
    expect(decodeCreditLimitOpeningPreview(openingPreview({ totals: [{ currencyCode: 'TRY', lines: 1, totalLimit: '1,5' }] }))).toBeNull()
  })

  it('holds the decision rules: decider is not the preparer, a rejection names a reason, counts stay inside the file', () => {
    expect(decodeCreditLimitOpeningBatchView(approvedView({ decidedBy: 'SENTETIK-hazirlayan' }))).toBeNull()
    expect(decodeCreditLimitOpeningBatchView(openingView({ status: 'Rejected', decidedBy: 'x', decidedAtUtc: '2026-12-06T11:00:00Z' })))
      .toBeNull()
    expect(decodeCreditLimitOpeningBatchView(approvedView({ appliedLines: 3 }))).toBeNull()
    expect(decodeCreditLimitOpeningBatchView(openingView({ appliedLines: 1 }))).toBeNull()
  })

  it('counts 0 lines as done: an approved batch with every other line recorded is complete', () => {
    const complete = decodeCreditLimitOpeningBatchView(approvedView())!
    expect(isCreditLimitOpeningIncomplete(complete)).toBe(false)
    expect(isCreditLimitOpeningIncomplete(decodeCreditLimitOpeningBatchView(approvedView({ appliedLines: 1 }))!)).toBe(true)
    expect(decodeCreditLimitOpeningQueue({ items: [approvedView()] })).toBeNull()
    expect(decodeCreditLimitOpeningQueue({ items: [openingView()] })?.items).toHaveLength(1)
  })

  it('restates the decision: an approval is its recorded lines of the lines it records, a rejection is 0 of 0', () => {
    expect(decodeCreditLimitOpeningDecisionResult({ batch: approvedView(), appliedLines: 2, totalLines: 2 })).not.toBeNull()
    expect(decodeCreditLimitOpeningDecisionResult({ batch: approvedView(), appliedLines: 2, totalLines: 3 })).toBeNull()
    const rejected = openingView({ status: 'Rejected', decidedBy: 'SENTETIK-onaylayan', decidedAtUtc: '2026-12-06T11:00:00Z',
      decisionReason: 'SENTETIK', version: 2 })
    expect(decodeCreditLimitOpeningDecisionResult({ batch: rejected, appliedLines: 0, totalLines: 0 })).not.toBeNull()
  })

  it('reads problem issues: absent is empty, malformed is null', () => {
    expect(decodeCreditLimitOpeningProblemIssues({ code: 'x' })).toEqual([])
    expect(decodeCreditLimitOpeningProblemIssues({ issues: [{ lineNumber: 2, field: 'partyCode', code: 'party_unknown' }] }))
      .toHaveLength(1)
    expect(decodeCreditLimitOpeningProblemIssues({ issues: [{ lineNumber: 2 }] })).toBeNull()
  })
})
