// SENTETIK / NOT_ENV: decoder evidence only.
import { describe, expect, it } from 'vitest'
import { decodeConfirmation, decodeConfirmationResult, decodeReconciliation } from './BankConfirmationContract'

const ID = '11111111-1111-4111-8111-111111111111', SRC = '22222222-2222-4222-8222-222222222222', BANK = '33333333-3333-4333-8333-333333333333'
const CUR = '44444444-4444-4444-8444-444444444444'
const confirmationBody = {
  id: ID, version: '1', sourceKind: 'Receipt', sourceId: SRC, bankAccountId: BANK, currencyId: CUR, amount: '1000.00', transactionOn: '2026-09-18',
  direction: 'Incoming', referenceNo: 'DEK-1', lineNo: null, status: 'Recorded', reuseOpened: false, reuseReason: null, reuseOpenedBy: null,
  recordedBy: 'SENTETIK-recorder', recordedAtUtc: '2026-09-18T08:00:00Z', decidedBy: null, decidedAtUtc: null, rejectionReason: null,
  stale: false, earlierUses: [], useSequence: 0, similarUses: [], revokedBy: null, revokedAtUtc: null, similarReason: null, sourcePending: false,
}

describe('bank confirmation contract', () => {
  it('decodes a pending number and refuses extra keys, a decided row without its decider and a rejection without a reason', () => {
    expect(decodeConfirmation(confirmationBody)?.referenceNo).toBe('DEK-1')
    expect(decodeConfirmation({ ...confirmationBody, extra: 1 })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, status: 'Confirmed' })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, status: 'Rejected', decidedBy: 'x', decidedAtUtc: '2026-09-18T09:00:00Z' })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, reuseOpened: true })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, amount: '-1' })).toBeNull()
  })

  it('decodes look-alike numbers and a revoked confirmation, and refuses a revocation that is not a rejection', () => {
    const look = { confirmationId: SRC, referenceNo: 'DEK1', sourceKind: 'ManualPayment', sourceId: ID, lineNo: null, transactionOn: '2026-09-18',
      amount: '5', direction: 'Outgoing', status: 'Confirmed' }
    expect(decodeConfirmation({ ...confirmationBody, similarUses: [look] })?.similarUses[0].referenceNo).toBe('DEK1')
    expect(decodeConfirmation({ ...confirmationBody, similarUses: [{ ...look, extra: 1 }] })).toBeNull()
    const revoked = { ...confirmationBody, status: 'Rejected', decidedBy: 'SENTETIK-c', decidedAtUtc: '2026-09-18T09:00:00Z', rejectionReason: 'SENTETIK',
      revokedBy: 'SENTETIK-r', revokedAtUtc: '2026-09-18T10:00:00Z', useSequence: 1 }
    expect(decodeConfirmation(revoked)?.revokedBy).toBe('SENTETIK-r')
    expect(decodeConfirmation({ ...revoked, status: 'Confirmed', rejectionReason: null })).toBeNull()
    expect(decodeConfirmation({ ...revoked, revokedAtUtc: null })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, useSequence: -1 })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, similarReason: 'SENTETIK ayrı işlem' })?.similarReason).toBe('SENTETIK ayrı işlem')
    expect(decodeConfirmation({ ...confirmationBody, similarReason: 7 })).toBeNull()
    expect(decodeConfirmation({ ...confirmationBody, sourcePending: true })?.sourcePending).toBe(true)
    expect(decodeConfirmation({ ...confirmationBody, sourcePending: null })).toBeNull()
    // FNS-D258: an employee advance movement is a bank source too.
    expect(decodeConfirmation({ ...confirmationBody, sourceKind: 'EmployeeAdvanceMovement' })?.sourceKind).toBe('EmployeeAdvanceMovement')
    expect(decodeConfirmation({ ...confirmationBody, sourceKind: 'SupplierAdvance' })).toBeNull()
    const { similarReason: _dropped, ...withoutReason } = confirmationBody
    expect(decodeConfirmation(withoutReason)).toBeNull()
  })

  it('decodes a command result and the reconciliation lists of the asked account only', () => {
    expect(decodeConfirmationResult({ outcome: 'Succeeded', resource: confirmationBody, code: null, replayed: false, originalCorrelationId: null })?.outcome).toBe('Succeeded')
    expect(decodeConfirmationResult({ outcome: 'Succeeded', resource: null, code: null, replayed: false, originalCorrelationId: null })).toBeNull()
    const lists = { bankAccountId: BANK, from: '2026-09-18', to: '2026-09-18',
      unmatched: [{ confirmationId: ID, sourceKind: 'Receipt', sourceId: SRC, referenceNo: 'DEK-3', lineNo: null, transactionOn: '2026-09-18',
        amount: '1000.00', direction: 'Incoming', reason: 'NotOnStatement', statementLine: null }],
      missing: [{ statementLineId: ID, importId: SRC, lineNumber: 3, transactionOn: '2026-09-18', direction: 'Incoming', amount: '50', reference: 'DEK-9' }],
      duplicates: [{ referenceNo: 'DEK-7', statementLineCount: 2, confirmationCount: 0 }],
      pending: [{ confirmationId: SRC, sourceKind: 'ExpensePayment', sourceId: ID, referenceNo: 'DEK-5', lineNo: 2, transactionOn: '2026-09-18',
        amount: '75.10', direction: 'Outgoing', recordedBy: 'SENTETIK-kaydeden', statementLine: null, factsDiffer: false }],
      unchecked: [{ statementLineId: SRC, importId: ID, lineNumber: 6, transactionOn: '2026-09-18', direction: 'Incoming', amount: '5', reference: null,
        reason: 'NoReference' }], uncheckedCount: 1,
      withoutRecord: [{ confirmationId: SRC, sourceKind: 'TreasuryTransfer', sourceId: ID, referenceNo: 'VRM-9', lineNo: null,
        transactionOn: '2026-09-18', amount: '50', direction: 'Outgoing', confirmedBy: 'SENTETIK-c', sourcePending: true }],
      otherDay: [{ statementLineId: ID, importId: SRC, lineNumber: 8, transactionOn: '2026-09-18', direction: 'Incoming', amount: '40',
        reference: 'DEK-2', confirmationId: SRC, confirmedOn: '2026-09-17', confirmedDirection: 'Incoming', confirmedAmount: '40.00' }] }
    expect(decodeReconciliation(lists, BANK)?.duplicates[0].referenceNo).toBe('DEK-7')
    // S02 P3-c review: a difference carries its statement line; a line beside "not on the statement", a malformed or absent one is refused.
    const shown = { statementLineId: SRC, importId: ID, lineNumber: 4, transactionOn: '2026-09-18', direction: 'Incoming', amount: '100' }
    const differ = { ...lists.unmatched[0], reason: 'FactsDiffer', statementLine: shown }
    expect(decodeReconciliation({ ...lists, unmatched: [differ] }, BANK)?.unmatched[0].statementLine?.amount).toBe('100')
    expect(decodeReconciliation({ ...lists, unmatched: [{ ...differ, reason: 'NotOnStatement' }] }, BANK)).toBeNull()
    expect(decodeReconciliation({ ...lists, unmatched: [{ ...differ, statementLine: { ...shown, amount: 'x' } }] }, BANK)).toBeNull()
    const { statementLine: _noLine, ...withoutLine } = lists.unmatched[0]
    expect(decodeReconciliation({ ...lists, unmatched: [withoutLine] }, BANK)).toBeNull()
    // inceleme S02 P3-3: a line confirmed for another day is its own list, with both dates; the same day or an absent list is refused.
    expect(decodeReconciliation(lists, BANK)?.otherDay[0].confirmedOn).toBe('2026-09-17')
    expect(decodeReconciliation({ ...lists, otherDay: [{ ...lists.otherDay[0], confirmedOn: '2026-09-18' }] }, BANK)).toBeNull()
    const { otherDay: _none, ...beforeP3 } = lists
    expect(decodeReconciliation(beforeP3, BANK)).toBeNull()
    // S02 condition 4 report: the numbers waiting for confirmation are a list of their own; a malformed or absent one is refused.
    expect(decodeReconciliation(lists, BANK)?.pending.map((row) => row.recordedBy)).toEqual(['SENTETIK-kaydeden'])
    expect(decodeReconciliation({ ...lists, pending: undefined }, BANK)).toBeNull()
    expect(decodeReconciliation({ ...lists, pending: [{ ...lists.pending[0], recordedBy: '' }] }, BANK)).toBeNull()
    expect(decodeReconciliation({ ...lists, pending: [{ ...lists.pending[0], status: 'Recorded' }] }, BANK)).toBeNull()
    // S02 P3-c review (DEK-10): a waiting number holds its statement line; "facts differ" needs a line; a malformed line or flag is refused.
    const held = { ...lists.pending[0], statementLine: shown, factsDiffer: true }
    expect(decodeReconciliation({ ...lists, pending: [held] }, BANK)?.pending[0].statementLine?.lineNumber).toBe(4)
    expect(decodeReconciliation({ ...lists, pending: [{ ...held, statementLine: null }] }, BANK)).toBeNull()
    expect(decodeReconciliation({ ...lists, pending: [{ ...held, factsDiffer: 'yes' }] }, BANK)).toBeNull()
    expect(decodeReconciliation({ ...lists, pending: [{ ...held, statementLine: { ...shown, direction: 'Up' } }] }, BANK)).toBeNull()
    const { factsDiffer: _noFlag, ...withoutFlag } = held
    expect(decodeReconciliation({ ...lists, pending: [withoutFlag] }, BANK)).toBeNull()
    // inceleme: the unchecked lines are listed and their count must agree.
    expect(decodeReconciliation(lists, BANK)?.uncheckedCount).toBe(1)
    expect(decodeReconciliation({ ...lists, uncheckedCount: 0 }, BANK)).toBeNull()
    expect(decodeReconciliation(lists, BANK)?.withoutRecord[0].sourcePending).toBe(true)
    expect(decodeReconciliation({ ...lists, withoutRecord: [{ ...lists.withoutRecord[0], sourcePending: 'yes' }] }, BANK)).toBeNull()
    const { withoutRecord: _gone, ...older } = lists
    expect(decodeReconciliation(older, BANK)).toBeNull()
    expect(decodeReconciliation({ ...lists, unchecked: [{ ...lists.unchecked[0], reason: 'Other' }] }, BANK)).toBeNull()
    expect(decodeReconciliation(lists, SRC)).toBeNull()
    expect(decodeReconciliation({ ...lists, duplicates: [{ referenceNo: 'X', statementLineCount: 1, confirmationCount: 1 }] }, BANK)).toBeNull()
  })
})
