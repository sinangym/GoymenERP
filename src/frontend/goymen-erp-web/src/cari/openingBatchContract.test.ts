import { describe, expect, it } from 'vitest'
import {
  decodeCariOpeningBatchDecisionResult,
  decodeCariOpeningBatchLines,
  decodeCariOpeningBatchPendingLines,
  decodeCariOpeningBatchPreview,
  decodeCariOpeningBatchProblemIssues,
  decodeCariOpeningBatchQueue,
  decodeCariOpeningBatchView,
  isCariApplicationIncomplete,
} from './openingBatchContract'

const SHA = 'c'.repeat(64)
const BATCH = '44444444-5555-4666-8777-888888888888'

function view(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    batchId: BATCH, status: 'Submitted', fileName: 'SENTETIK-cari.csv', contentSha256: SHA, lineCount: 4, groupCount: 3,
    createCount: 1, linkCount: 1, mapCount: 1, warningCount: 2, submittedBy: 'SENTETIK-preparer',
    submittedAtUtc: '2026-12-03T08:00:00+00:00', decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1,
    appliedLines: 0, excludedLines: 0, applyFailureCode: null, ...overrides,
  }
}

const approved = (overrides: Record<string, unknown> = {}) => view({ status: 'Approved', decidedBy: 'SENTETIK-approver',
  decidedAtUtc: '2026-12-03T09:00:00Z', version: 2, appliedLines: 4, ...overrides })

function line(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    lineNumber: 2, sourceSystem: 'SENTETIK-ESKI', sourceId: 'C-1', integrationCode: 'SENTETIK-ENT-1', partyKind: 'Company',
    legalName: 'SENTETIK Ticaret A.Ş.', taxIdentityNumber: '1234567890', foreignCountryCode: null, roles: ['Customer', 'Supplier'],
    action: 'Create', partyCode: null, state: 'Pending', warnings: [], ...overrides,
  }
}

describe('Cari opening batch decoders (P2-c)', () => {
  it('decodes a preview whose create, link and map counts add up to its Cari groups and fails closed otherwise', () => {
    const preview = {
      fileName: 'SENTETIK-cari.csv', contentSha256: SHA, lineCount: 4, groupCount: 3, createCount: 1, linkCount: 1, mapCount: 1,
      issues: [{ lineNumber: 3, field: 'taxId', code: 'tax_identity_placeholder' }],
      warnings: [{ lineNumber: 4, field: 'legalName', code: 'legal_name_differs', partyCode: 'CAR-990101' }],
    }
    expect(decodeCariOpeningBatchPreview(preview)?.warnings[0].partyCode).toBe('CAR-990101')
    expect(decodeCariOpeningBatchPreview({ ...preview, mapCount: 2 })).toBeNull()
    expect(decodeCariOpeningBatchPreview({ ...preview, groupCount: 5, createCount: 3 })).toBeNull()
    expect(decodeCariOpeningBatchPreview({ ...preview, extra: true })).toBeNull()
    expect(decodeCariOpeningBatchPreview({ ...preview, contentSha256: 'C'.repeat(64) })).toBeNull()
    expect(decodeCariOpeningBatchPreview({ ...preview, warnings: [{ lineNumber: 4, field: 'legalName', code: 'x' }] })).toBeNull()
  })

  it('keeps a waiting batch undecided, a rejection reasoned and a decision by another person', () => {
    expect(decodeCariOpeningBatchView(view())?.status).toBe('Submitted')
    expect(decodeCariOpeningBatchView(view({ decidedBy: 'SENTETIK-approver' }))).toBeNull()
    expect(decodeCariOpeningBatchView(view({ status: 'Rejected', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-03T09:00:00Z',
      version: 2, decisionReason: null }))).toBeNull()
    expect(decodeCariOpeningBatchView(view({ status: 'Rejected', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-03T09:00:00Z',
      version: 2, decisionReason: 'SENTETIK gerekçe' }))?.decisionReason).toBe('SENTETIK gerekçe')
    expect(decodeCariOpeningBatchView(approved({ decidedBy: 'SENTETIK-preparer' }))).toBeNull()
  })

  it('maps or excludes lines and carries an apply failure only on an approved batch, never beyond its lines', () => {
    expect(decodeCariOpeningBatchView(view({ appliedLines: 1 }))).toBeNull()
    expect(decodeCariOpeningBatchView(view({ applyFailureCode: 'counterparty_opening_batch_apply_refused' }))).toBeNull()
    expect(decodeCariOpeningBatchView(approved({ appliedLines: 3, excludedLines: 2 }))).toBeNull()
    const incomplete = decodeCariOpeningBatchView(approved({ appliedLines: 2, excludedLines: 1 }))
    expect(incomplete).not.toBeNull()
    expect(isCariApplicationIncomplete(incomplete!)).toBe(true)
    expect(isCariApplicationIncomplete(decodeCariOpeningBatchView(approved())!)).toBe(false)
  })

  it('accepts a partial approval answer that restates the batch and refuses one that does not', () => {
    const partial = approved({ appliedLines: 2 })
    expect(decodeCariOpeningBatchDecisionResult({ batch: partial, appliedLines: 2, totalLines: 4 })?.totalLines).toBe(4)
    expect(decodeCariOpeningBatchDecisionResult({ batch: partial, appliedLines: 4, totalLines: 4 })).toBeNull()
    expect(decodeCariOpeningBatchDecisionResult({ batch: approved({ appliedLines: 3, excludedLines: 1 }), appliedLines: 3, totalLines: 3 }))
      .not.toBeNull()
    const rejected = view({ status: 'Rejected', decidedBy: 'SENTETIK-approver', decidedAtUtc: '2026-12-03T09:00:00Z', version: 2,
      decisionReason: 'SENTETIK' })
    expect(decodeCariOpeningBatchDecisionResult({ batch: rejected, appliedLines: 0, totalLines: 4 })).not.toBeNull()
    expect(decodeCariOpeningBatchDecisionResult({ batch: view(), appliedLines: 0, totalLines: 4 })).toBeNull()
  })

  it('decodes a page of lines in order inside the total and refuses unknown actions, roles or a foreign TR identity form', () => {
    const page = { batchId: BATCH, version: 1, total: 4, offset: 0, items: [line(), line({ lineNumber: 3, action: 'Map', partyCode: 'CAR-990101',
      taxIdentityNumber: null, foreignCountryCode: 'DE', roles: ['Tolling'], warnings: ['roles_added'] })] }
    expect(decodeCariOpeningBatchLines(page)?.items[1].foreignCountryCode).toBe('DE')
    expect(decodeCariOpeningBatchLines({ ...page, items: [page.items[1], page.items[0]] })).toBeNull()
    expect(decodeCariOpeningBatchLines({ ...page, offset: 3 })).toBeNull()
    expect(decodeCariOpeningBatchLines({ ...page, items: [line({ action: 'Merge' })] })).toBeNull()
    expect(decodeCariOpeningBatchLines({ ...page, items: [line({ roles: ['Customer', 'Customer'] })] })).toBeNull()
    // KIM-D114: Service is not a role; a line naming it is a malformed answer.
    expect(decodeCariOpeningBatchLines({ ...page, items: [line({ roles: ['Service'] })] })).toBeNull()
    expect(decodeCariOpeningBatchLines({ ...page, items: [line({ roles: ['Supplier', 'Service'] })] })).toBeNull()
    expect(decodeCariOpeningBatchLines({ ...page, items: [line({ foreignCountryCode: 'de' })] })).toBeNull()
    expect(decodeCariOpeningBatchLines({ ...page, items: [line({ taxIdentityNumber: '12345' })] })).toBeNull()
  })

  it('keeps the queue to waiting or incomplete batches, distinct', () => {
    expect(decodeCariOpeningBatchQueue({ items: [view(), approved({ batchId: '55555555-5555-4666-8777-888888888888', appliedLines: 1 })] })
      ?.items).toHaveLength(2)
    expect(decodeCariOpeningBatchQueue({ items: [approved()] })).toBeNull()
    expect(decodeCariOpeningBatchQueue({ items: [view(), view()] })).toBeNull()
  })

  it('decodes pending lines with their blocks and the problem issues of a refusal', () => {
    const block = { field: 'taxId', code: 'account_exists', conflictPartyId: BATCH, conflictPartyCode: 'CAR-990301' }
    const line = { lineNumber: 3, sourceSystem: 'SENTETIK-ESKI', sourceId: 'C-2', legalName: 'SENTETIK Kişi',
      taxIdentityNumber: '11111111110', action: 'Link', blocks: [block] }
    const pending = { batchId: BATCH, version: 2, items: [line] }
    const withBlock = (changed: Record<string, unknown>) => ({ ...pending, items: [{ ...line, blocks: [{ ...block, ...changed }] }] })
    expect(decodeCariOpeningBatchPendingLines(pending)?.items[0].blocks[0]).toEqual(block)
    // A block names the conflicting card whole or not at all, and only for a code that meets another card.
    expect(decodeCariOpeningBatchPendingLines(withBlock({ conflictPartyId: null, conflictPartyCode: null }))?.items[0].blocks[0].conflictPartyId)
      .toBeNull()
    expect(decodeCariOpeningBatchPendingLines(withBlock({ conflictPartyCode: null }))).toBeNull()
    expect(decodeCariOpeningBatchPendingLines(withBlock({ conflictPartyId: null }))).toBeNull()
    expect(decodeCariOpeningBatchPendingLines(withBlock({ conflictPartyId: 'not-a-guid' }))).toBeNull()
    expect(decodeCariOpeningBatchPendingLines(withBlock({ code: 'party_inactive' }))).toBeNull()
    expect(decodeCariOpeningBatchPendingLines(withBlock({ code: 'party_inactive', conflictPartyId: null, conflictPartyCode: null })))
      .not.toBeNull()
    expect(decodeCariOpeningBatchPendingLines(withBlock({ extra: true }))).toBeNull()
    expect(decodeCariOpeningBatchPendingLines({ ...pending, items: [{ ...line, blocks: [{ field: 'taxId', code: 'account_exists' }] }] }))
      .toBeNull()
    expect(decodeCariOpeningBatchPendingLines({ ...pending, items: [] })).toBeNull()
    expect(decodeCariOpeningBatchPendingLines({ ...pending, version: 1 })).toBeNull()
    expect(decodeCariOpeningBatchProblemIssues({ code: 'x' })).toEqual([])
    expect(decodeCariOpeningBatchProblemIssues({ code: 'x', issues: [{ lineNumber: 0, field: 'taxId', code: 'y' }] })).toBeNull()
  })
})
