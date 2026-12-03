import { describe, expect, it } from 'vitest'
import {
  decodeOpeningBatchDecisionResult,
  decodeOpeningBatchPendingLines,
  decodeOpeningBatchPreview,
  decodeOpeningBatchProblemIssues,
  decodeOpeningBatchQueue,
  decodeOpeningBatchView,
} from './openingBatchContract'

const SHA = 'a'.repeat(64)
const BATCH = '11111111-2222-4333-8444-555555555555'
const SUBMITTER = 'SENTETIK-hazirlayan'
const APPROVER = 'SENTETIK-onaylayan'

function view(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    batchId: BATCH, status: 'Submitted', fileName: 'SENTETIK-acilis.csv', contentSha256: SHA, countedOn: '2026-12-31',
    lineCount: 3, totalKg: '2242.625', submittedBy: SUBMITTER, submittedAtUtc: '2026-12-02T17:00:00.1234567+00:00',
    decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedPieces: 0, excludedPieces: 0, applyFailureCode: null, ...overrides,
  }
}

const approved = () => view({ status: 'Approved', decidedBy: APPROVER, decidedAtUtc: '2026-12-02T18:00:00Z', version: 2, appliedPieces: 3 })

describe('opening batch decoders (P2-b, fail closed)', () => {
  it('reads a preview with its per-location totals and per-line issues exactly', () => {
    const preview = decodeOpeningBatchPreview({
      fileName: 'SENTETIK-acilis.csv', contentSha256: SHA, countedOn: '2026-12-31', lineCount: 3, totalKg: '2242.625',
      locations: [{ locationCode: 'SENTETIK-HOL', pieces: 3, totalKg: '2242.625' }],
      issues: [{ lineNumber: 4, field: 'quantityKg', code: 'quantity_invalid' }],
    })
    expect(preview?.locations).toEqual([{ locationCode: 'SENTETIK-HOL', pieces: 3, totalKg: '2242.625' }])
    expect(preview?.issues).toEqual([{ lineNumber: 4, field: 'quantityKg', code: 'quantity_invalid' }])
  })

  it('refuses a preview with an extra key, a short hash, a fractional count or a duplicated location', () => {
    const base = {
      fileName: 'f.csv', contentSha256: SHA, countedOn: '2026-12-31', lineCount: 1, totalKg: '1.000',
      locations: [{ locationCode: 'A', pieces: 1, totalKg: '1.000' }], issues: [],
    }
    expect(decodeOpeningBatchPreview(base)).not.toBeNull()
    expect(decodeOpeningBatchPreview({ ...base, extra: true })).toBeNull()
    expect(decodeOpeningBatchPreview({ ...base, contentSha256: 'abc' })).toBeNull()
    expect(decodeOpeningBatchPreview({ ...base, lineCount: 1.5 })).toBeNull()
    expect(decodeOpeningBatchPreview({ ...base, totalKg: '1.0001' })).toBeNull()
    expect(decodeOpeningBatchPreview({ ...base, locations: [base.locations[0], { locationCode: 'a', pieces: 1, totalKg: '1' }] })).toBeNull()
  })

  it('reads a waiting batch and an approved one, and refuses inconsistent decision facts', () => {
    expect(decodeOpeningBatchView(view())?.status).toBe('Submitted')
    expect(decodeOpeningBatchView(approved())?.decidedBy).toBe(APPROVER)
    // A waiting batch names no decider; a decided one must; a rejection needs its reason; the submitter never decides.
    expect(decodeOpeningBatchView(view({ decidedBy: APPROVER }))).toBeNull()
    expect(decodeOpeningBatchView(view({ status: 'Approved' }))).toBeNull()
    expect(decodeOpeningBatchView(view({ status: 'Rejected', decidedBy: APPROVER, decidedAtUtc: '2026-12-02T18:00:00Z' }))).toBeNull()
    expect(decodeOpeningBatchView(approved())).not.toBeNull()
    expect(decodeOpeningBatchView({ ...approved(), decidedBy: SUBMITTER })).toBeNull()
    expect(decodeOpeningBatchView(view({ status: 'Pending' }))).toBeNull()
    expect(decodeOpeningBatchView(view({ submittedAtUtc: '2026-12-02T17:00:00+03:00' }))).toBeNull()
    expect(decodeOpeningBatchView(view({ version: '1' }))).toBeNull()
    const { version: _version, ...missing } = view()
    expect(decodeOpeningBatchView(missing)).toBeNull()
  })

  it('reads the applied pieces and an apply failure only where an approval can carry them', () => {
    expect(decodeOpeningBatchView(view({ ...approved(), appliedPieces: 1, applyFailureCode: 'inventory_product_ineligible' }))?.applyFailureCode)
      .toBe('inventory_product_ineligible')
    expect(decodeOpeningBatchView(view({ appliedPieces: 1 }))).toBeNull()
    expect(decodeOpeningBatchView(view({ applyFailureCode: 'inventory_product_ineligible' }))).toBeNull()
    expect(decodeOpeningBatchView({ ...approved(), appliedPieces: 4 })).toBeNull()
    expect(decodeOpeningBatchView({ ...approved(), appliedPieces: -1 })).toBeNull()
  })

  it('accepts only waiting batches and unfinished approvals, distinct, in the approver queue', () => {
    expect(decodeOpeningBatchQueue({ items: [view()] })?.items).toHaveLength(1)
    expect(decodeOpeningBatchQueue({ items: [] })?.items).toEqual([])
    expect(decodeOpeningBatchQueue({ items: [approved()] })).toBeNull()
    expect(decodeOpeningBatchQueue({ items: [{ ...approved(), appliedPieces: 1 }] })?.items).toHaveLength(1)
    expect(decodeOpeningBatchQueue({ items: [view(), view()] })).toBeNull()
    expect(decodeOpeningBatchQueue({ items: [view()], next: null })).toBeNull()
  })

  it('reads a decision result only when an approval recorded every piece and a rejection none', () => {
    expect(decodeOpeningBatchDecisionResult({ batch: approved(), recordedPieces: 3, totalPieces: 3 })?.recordedPieces).toBe(3)
    expect(decodeOpeningBatchDecisionResult({ batch: approved(), recordedPieces: 2, totalPieces: 3 })).toBeNull()
    expect(decodeOpeningBatchDecisionResult({ batch: { ...approved(), appliedPieces: 2 }, recordedPieces: 3, totalPieces: 3 })).toBeNull()
    const rejected = view({ status: 'Rejected', decidedBy: APPROVER, decidedAtUtc: '2026-12-02T18:00:00Z', decisionReason: 'SENTETIK', version: 2 })
    expect(decodeOpeningBatchDecisionResult({ batch: rejected, recordedPieces: 0, totalPieces: 0 })?.batch.status).toBe('Rejected')
    expect(decodeOpeningBatchDecisionResult({ batch: rejected, recordedPieces: 3, totalPieces: 3 })).toBeNull()
    expect(decodeOpeningBatchDecisionResult({ batch: view(), recordedPieces: 0, totalPieces: 0 })).toBeNull()
  })

  it('reads excluded lines only on an approval and counts them toward completion (YOL-D55)', () => {
    const excluded = { ...approved(), appliedPieces: 2, excludedPieces: 1 }
    expect(decodeOpeningBatchView(excluded)?.excludedPieces).toBe(1)
    expect(decodeOpeningBatchQueue({ items: [excluded] })).toBeNull()
    expect(decodeOpeningBatchQueue({ items: [{ ...excluded, appliedPieces: 1 }] })?.items).toHaveLength(1)
    expect(decodeOpeningBatchView(view({ excludedPieces: 1 }))).toBeNull()
    expect(decodeOpeningBatchView({ ...approved(), appliedPieces: 3, excludedPieces: 1 })).toBeNull()
    const { excludedPieces: _excluded, ...missing } = view()
    expect(decodeOpeningBatchView(missing)).toBeNull()
    expect(decodeOpeningBatchDecisionResult({ batch: excluded, recordedPieces: 2, totalPieces: 2 })?.totalPieces).toBe(2)
    expect(decodeOpeningBatchDecisionResult({ batch: excluded, recordedPieces: 2, totalPieces: 3 })).toBeNull()
  })

  it('reads pending lines in line order and names a conflicting label only for a taken code', () => {
    const line = (lineNumber: number, blocks: unknown[] = []) => ({ lineNumber, sourceSystem: 'STOKERP', sourceId: `S-${lineNumber}`,
      locationId: BATCH, labelCode: `SENTETIK-${lineNumber}`, productId: BATCH, quantityKg: '10.500', blocks })
    const taken = { field: 'labelCode', code: 'label_code_taken', conflictLabelId: BATCH }
    expect(decodeOpeningBatchPendingLines({ batchId: BATCH, version: 2, items: [line(2), line(3, [taken])] })?.items[1].blocks[0].conflictLabelId)
      .toBe(BATCH)
    expect(decodeOpeningBatchPendingLines({ batchId: BATCH, version: 2, items: [line(3), line(2)] })).toBeNull()
    expect(decodeOpeningBatchPendingLines({ batchId: BATCH, version: 2, items: [] })).toBeNull()
    expect(decodeOpeningBatchPendingLines({ batchId: BATCH, version: 1, items: [line(2)] })).toBeNull()
    expect(decodeOpeningBatchPendingLines({ batchId: BATCH, version: 2, items: [line(2, [{ ...taken, code: 'location_inactive' }])] })).toBeNull()
    expect(decodeOpeningBatchPendingLines({ batchId: BATCH, version: 2, items: [line(2)], extra: 1 })).toBeNull()
  })

  it('reads the refused lines of a 422 problem and fails closed on a malformed list', () => {
    expect(decodeOpeningBatchProblemIssues({ code: 'inventory_opening_batch_has_issues', issues: [{ lineNumber: 2, field: 'sourceId', code: 'required' }] }))
      .toEqual([{ lineNumber: 2, field: 'sourceId', code: 'required' }])
    expect(decodeOpeningBatchProblemIssues({ code: 'x' })).toEqual([])
    expect(decodeOpeningBatchProblemIssues({ issues: [{ lineNumber: 0, field: 'sourceId', code: 'required' }] })).toBeNull()
  })
})
