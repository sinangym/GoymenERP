/**
 * F-04 wire decoders and the bank-account command rules. Unit evidence; SENTETIK/NOT_ENV.
 */

import { describe, expect, it } from 'vitest'
import { decodeBankAccountCommandResult, decodeBankAccountMasterPage, decodeCurrencyCandidates } from './bankAccountContract'
import {
  BANK_IDLE,
  accountAnswers,
  bankAttemptReducer,
  classifyBankReply,
  type BankAccountSnapshot,
  type BankAccountRequest,
} from './bankAccountCommand'
import { classifyReply } from './receiptCommand'
import { COMPANY_A, COMPANY_B, bankAccount, bankAccountCard } from './testHarness'

const ACCOUNT = 'aaaaaaaa-0000-4000-8000-0000000000b1'
const TRY = 'cccccccc-0000-4000-8000-0000000000c1'
const USD = 'cccccccc-0000-4000-8000-0000000000c2'
const PENDING_IBAN = {
  iban: 'TR120006200519786457841327',
  proposedBy: 'SENTETIK-proposer',
  proposedAtUtc: '2026-09-21T10:00:00Z',
  reason: 'SENTETIK banka gecisi',
}

const pending = (overrides: Record<string, unknown> = {}) =>
  bankAccount(COMPANY_A, { id: ACCOUNT, currencyId: TRY, displayName: 'SENTETIK Ana', isActive: false, isUsableForReceipt: false, version: '1', ...overrides })
const masterItem = (overrides: Record<string, unknown> = {}) => ({
  account: pending(),
  isOwnProposal: true,
  card: bankAccountCard({ moneyEligibility: 'Undeclared' }),
  isOwnPendingIbanProposal: false,
  ...overrides,
})

describe('decodeBankAccountMasterPage', () => {
  it('accepts the exact page with the caller flag', () => {
    const decoded = decodeBankAccountMasterPage({ companyId: COMPANY_A, items: [masterItem()] }, COMPANY_A)
    expect(decoded).toEqual({
      ok: true,
      value: { companyId: COMPANY_A, items: [{
        account: expect.objectContaining({ id: ACCOUNT, isActive: false }),
        isOwnProposal: true,
        card: bankAccountCard({ moneyEligibility: 'Undeclared' }),
        isOwnPendingIbanProposal: false,
      }] },
    })
  })

  it('keeps the normalised bank account code of the card (YOL-D118)', () => {
    const decoded = decodeBankAccountMasterPage({
      companyId: COMPANY_A,
      items: [masterItem({ card: bankAccountCard({ code: 'SNT-BNK_01' }) })],
    }, COMPANY_A)
    expect(decoded).toEqual({
      ok: true,
      value: { companyId: COMPANY_A, items: [expect.objectContaining({ card: expect.objectContaining({ code: 'SNT-BNK_01' }) })] },
    })
  })

  it('keeps an exact pending IBAN change separate from the currently approved card IBAN', () => {
    const card = bankAccountCard({
      iban: 'TR330006100519786457841326',
      pendingIbanChange: PENDING_IBAN,
    })
    const decoded = decodeBankAccountMasterPage({
      companyId: COMPANY_A,
      items: [masterItem({ card })],
    }, COMPANY_A)

    expect(decoded).toEqual({
      ok: true,
      value: {
        companyId: COMPANY_A,
        items: [expect.objectContaining({
          card: expect.objectContaining({
            iban: 'TR330006100519786457841326',
            pendingIbanChange: PENDING_IBAN,
          }),
        })],
      },
    })
  })

  it.each([
    ['another company', { companyId: COMPANY_B, items: [] }],
    ['an extra member', { companyId: COMPANY_A, items: [], nextCursor: null }],
    ['a missing card', { companyId: COMPANY_A, items: [{ account: pending(), isOwnProposal: true, isOwnPendingIbanProposal: false }] }],
    ['a non-boolean flag', { companyId: COMPANY_A, items: [masterItem({ isOwnProposal: 'yes' })] }],
    ['a malformed card', { companyId: COMPANY_A, items: [masterItem({ card: bankAccountCard({ moneyEligibility: null }) })] }],
    ['a pending IBAN with an extra member', {
      companyId: COMPANY_A,
      items: [masterItem({ card: bankAccountCard({ pendingIbanChange: { ...PENDING_IBAN, approved: false } }) })],
    }],
    ['a pending IBAN with a non-instant proposal time', {
      companyId: COMPANY_A,
      items: [masterItem({ card: bankAccountCard({ pendingIbanChange: { ...PENDING_IBAN, proposedAtUtc: 'yesterday' } }) })],
    }],
    ['a pending IBAN with surrounding spaces', {
      companyId: COMPANY_A,
      items: [masterItem({ card: bankAccountCard({ pendingIbanChange: { ...PENDING_IBAN, iban: ` ${PENDING_IBAN.iban}` } }) })],
    }],
    ['a pending IBAN with a blank reason', {
      companyId: COMPANY_A,
      items: [masterItem({ card: bankAccountCard({ pendingIbanChange: { ...PENDING_IBAN, reason: ' ' } }) })],
    }],
    // YOL-D118: the code is a required member (null when absent) in the server's normalised form only.
    ['a card without the code member', {
      companyId: COMPANY_A,
      items: [masterItem({ card: Object.fromEntries(Object.entries(bankAccountCard()).filter(([key]) => key !== 'code')) })],
    }],
    ['a lower-case code', { companyId: COMPANY_A, items: [masterItem({ card: bankAccountCard({ code: 'snt-01' }) })] }],
    ['an empty code', { companyId: COMPANY_A, items: [masterItem({ card: bankAccountCard({ code: '' }) })] }],
    ['a code longer than 32', { companyId: COMPANY_A, items: [masterItem({ card: bankAccountCard({ code: 'A'.repeat(33) }) })] }],
    ['an account of another company', { companyId: COMPANY_A, items: [masterItem({ account: pending({ companyId: COMPANY_B }) })] }],
    ['the same account twice', { companyId: COMPANY_A, items: [masterItem(), masterItem()] }],
  ])('refuses %s', (_label, value) => {
    expect(decodeBankAccountMasterPage(value, COMPANY_A).ok).toBe(false)
  })
})

describe('decodeCurrencyCandidates', () => {
  it('keeps the owner order and adds nothing', () => {
    const decoded = decodeCurrencyCandidates(
      { companyId: COMPANY_A, items: [
        { currencyId: USD, code: 'USD', displayLabel: 'SENTETIK Dolar' },
        { currencyId: TRY, code: 'TRY', displayLabel: 'SENTETIK Lira' },
      ] },
      COMPANY_A,
    )
    expect(decoded.ok && decoded.value.items.map((item) => item.code)).toEqual(['USD', 'TRY'])
  })

  it('accepts an honest empty list', () => {
    expect(decodeCurrencyCandidates({ companyId: COMPANY_A, items: [] }, COMPANY_A)).toEqual({ ok: true, value: { companyId: COMPANY_A, items: [] } })
  })

  it.each([
    ['a repeated currency', [{ currencyId: TRY, code: 'TRY', displayLabel: 'A' }, { currencyId: TRY, code: 'TRY', displayLabel: 'B' }]],
    ['a blank code', [{ currencyId: TRY, code: ' ', displayLabel: 'A' }]],
    ['a nil identity', [{ currencyId: '00000000-0000-0000-0000-000000000000', code: 'TRY', displayLabel: 'A' }]],
    ['an extra member', [{ currencyId: TRY, code: 'TRY', displayLabel: 'A', scale: 2 }]],
  ])('refuses %s', (_label, items) => {
    expect(decodeCurrencyCandidates({ companyId: COMPANY_A, items }, COMPANY_A).ok).toBe(false)
  })
})

describe('decodeBankAccountCommandResult', () => {
  const envelope = (overrides: Record<string, unknown>) => ({
    outcome: 'Succeeded', resource: pending(), isReplay: false, originalCorrelationId: 'SENTETIK-1', issues: [], ...overrides,
  })

  it('decodes a success and a refusal', () => {
    expect(decodeBankAccountCommandResult(envelope({}), COMPANY_A).ok).toBe(true)
    expect(decodeBankAccountCommandResult(envelope({ outcome: 'VersionConflict', resource: null, issues: [{ field: 'expectedVersion', code: 'version_conflict' }] }), COMPANY_A).ok).toBe(true)
  })

  it('accepts a status-only answer without a correlation, but never a replay without one', () => {
    expect(decodeBankAccountCommandResult(envelope({ outcome: 'Denied', resource: null, originalCorrelationId: '' }), COMPANY_A).ok).toBe(true)
    expect(decodeBankAccountCommandResult(envelope({ isReplay: true, originalCorrelationId: '' }), COMPANY_A).ok).toBe(false)
  })

  it('refuses a refusal that carries a resource, or a success without one', () => {
    expect(decodeBankAccountCommandResult(envelope({ outcome: 'Denied' }), COMPANY_A).ok).toBe(false)
    expect(decodeBankAccountCommandResult(envelope({ resource: null }), COMPANY_A).ok).toBe(false)
  })
})

describe('the draft save regression: a status-only 403 is a refusal, not an unknown', () => {
  it('classifies the HTTP port\'s restated Denied (empty correlation) as denied', () => {
    const restated = { kind: 'body' as const, body: { outcome: 'Denied', resource: null, isReplay: false, originalCorrelationId: '', issues: [] } }
    expect(
      classifyReply(restated, COMPANY_A, { operation: 'draft-save', body: { draftId: null, expectedVersion: null, preparation: null as never } }),
    ).toEqual({ type: 'refused', reason: 'denied', issues: [], replayed: false })
  })
})

describe('bank-account command rules', () => {
  const propose: BankAccountRequest = {
    operation: 'bank-account-propose',
    body: {
      displayName: 'SENTETIK Ana',
      currencyId: TRY,
      bankName: 'SENTETIK Banka',
      accountType: 'SENTETIK Vadesiz',
      moneyMovementEligible: false,
      branchName: null,
      branchCode: null,
      iban: null,
      accountNumber: null,
      code: null,
    },
  }
  const approve: BankAccountRequest = { operation: 'bank-account-approve', accountId: ACCOUNT, body: { expectedVersion: '1' } }
  const snapshot = (request: BankAccountRequest): BankAccountSnapshot => ({
    key: 'k-1',
    binding: { sessionEpoch: 1, actorId: 'SENTETIK-actor', companyId: COMPANY_A },
    request,
    identity: 'id-1',
  })
  const reply = (body: Record<string, unknown>) => ({ kind: 'body' as const, body })

  it('a success settles only the command it answers', () => {
    expect(accountAnswers(propose, pending() as never)).toBe(true)
    expect(accountAnswers(propose, pending({ currencyId: USD }) as never)).toBe(false)
    expect(accountAnswers(approve, pending() as never)).toBe(false)
    expect(accountAnswers(approve, pending({ isActive: true, isUsableForReceipt: true, version: '2' }) as never)).toBe(true)
    expect(
      classifyBankReply(reply({ outcome: 'Succeeded', resource: pending({ id: 'aaaaaaaa-0000-4000-8000-0000000000b9', isActive: true }), isReplay: false, originalCorrelationId: 'c', issues: [] }), COMPANY_A, approve),
    ).toEqual({ type: 'unknown', reason: 'malformed' })
  })

  it('no reply and Unavailable are unknown; the form freezes', () => {
    const submitted = bankAttemptReducer(BANK_IDLE, { type: 'SUBMIT', snapshot: snapshot(approve) })
    const unknown = bankAttemptReducer(submitted, { type: 'SETTLE', key: 'k-1', settlement: classifyBankReply({ kind: 'no-reply' }, COMPANY_A, approve) })
    expect(unknown).toMatchObject({ phase: 'unknown', reason: 'no-reply' })
    expect(classifyBankReply(reply({ outcome: 'Unavailable', resource: null, isReplay: false, originalCorrelationId: '', issues: [] }), COMPANY_A, approve)).toEqual({ type: 'unknown', reason: 'unavailable' })
    // Frozen: a fresh submit is refused.
    expect(bankAttemptReducer(unknown, { type: 'SUBMIT', snapshot: { ...snapshot(approve), key: 'k-2' } })).toBe(unknown)
  })

  it('after an unknown, a non-replayed refusal of the resend stays unknown; a replayed refusal settles', () => {
    const unknown = bankAttemptReducer(
      bankAttemptReducer(BANK_IDLE, { type: 'SUBMIT', snapshot: snapshot(approve) }),
      { type: 'SETTLE', key: 'k-1', settlement: { type: 'unknown', reason: 'no-reply' } },
    )
    const resent = bankAttemptReducer(unknown, { type: 'RESEND' })
    expect(resent).toMatchObject({ phase: 'submitting', unresolvedSince: 'no-reply' })
    const gate = bankAttemptReducer(resent, { type: 'SETTLE', key: 'k-1', settlement: { type: 'refused', reason: 'denied', issues: [], replayed: false } })
    expect(gate).toMatchObject({ phase: 'unknown', reason: 'no-reply', lastRefusal: 'denied' })
    const replayed = bankAttemptReducer(bankAttemptReducer(gate, { type: 'RESEND' }), {
      type: 'SETTLE', key: 'k-1', settlement: { type: 'refused', reason: 'version-conflict', issues: [], replayed: true },
    })
    expect(replayed).toMatchObject({ phase: 'refused', reason: 'version-conflict' })
  })

  it('a late answer for another key settles nothing', () => {
    const submitted = bankAttemptReducer(BANK_IDLE, { type: 'SUBMIT', snapshot: snapshot(propose) })
    expect(bankAttemptReducer(submitted, { type: 'SETTLE', key: 'k-other', settlement: { type: 'unknown', reason: 'no-reply' } })).toBe(submitted)
  })
})
