/**
 * Decoder/encoder tests against the VERBATIM #258 examples (SENTETIK/NOT_ENV).
 * Contract evidence for this client's parsing only — not API, SQL or provider readiness.
 */

import { describe, expect, it } from 'vitest'
import {
  decodeBankAccountPage,
  decodeCommandResult,
  decodeReadResult,
  decodeReceiptOpenAdvances,
  decodeSourceDetail,
  decodeSourcePage,
} from './contract'
import {
  EXAMPLE_ACCOUNT,
  EXAMPLE_BANK,
  EXAMPLE_COMPANY,
  EXAMPLE_CURRENCY,
  EXAMPLE_PARTY,
  EXAMPLE_PROFILE,
  NEGATIVE_EXAMPLE,
  NORMAL_EXAMPLE,
} from './contractExamples'
import { buildDraftSaveRequest, emptyManualReceiptFields } from './manualReceiptForm'
import { bankAccount, bankPage, sourceDetail, sourceSummary } from './testHarness'

const A = EXAMPLE_COMPANY
const clone = <T,>(value: T): T => JSON.parse(JSON.stringify(value)) as T

describe('normal example', () => {
  it('decodes the Succeeded draft result and keeps amount and version as exact text', () => {
    const decoded = decodeCommandResult(NORMAL_EXAMPLE.draftSaveResult, A)
    expect(decoded.ok).toBe(true)
    if (!decoded.ok || decoded.value.outcome !== 'Succeeded') throw new Error('expected success')
    const { source, unallocated } = decoded.value.resource
    expect(source.stage).toBe('Draft')
    expect(source.version).toBe('9007199254740993') // past 2^53 — a number would round it
    expect(source.amount).toEqual({ disclosure: 'Visible', money: { amount: '1000', currencyId: EXAMPLE_CURRENCY } })
    expect(unallocated).toEqual({ knowledge: 'Unavailable', amount: { disclosure: 'Unavailable', money: null } })
  })

  it('the form builds exactly the example DraftSave create request', () => {
    const built = buildDraftSaveRequest(
      { ...emptyManualReceiptFields(), treasuryAccountId: EXAMPLE_BANK, amount: '1000', occurredOn: '2026-09-13', description: 'SENTETIK/NOT_ENV' },
      {
        party: { partyId: EXAMPLE_PARTY, companyAccountId: EXAMPLE_ACCOUNT },
        identity: { draftId: null, expectedVersion: null },
        profile: EXAMPLE_PROFILE,
        bankAccounts: [bankAccount(A) as never],
      },
    )
    expect(built).toEqual({ ok: true, request: NORMAL_EXAMPLE.draftSave })
    if (built.ok) expect(JSON.stringify(built.request)).toBe(JSON.stringify(NORMAL_EXAMPLE.draftSave))
  })

  it('reads wrap resources in ReadResult with the outcome in the body', () => {
    expect(decodeReadResult({ outcome: 'Found', resource: bankPage(A) }, (r) => decodeBankAccountPage(r, A)).ok).toBe(true)
    expect(decodeReadResult({ outcome: 'Denied', resource: null }, (r) => decodeBankAccountPage(r, A))).toEqual({
      ok: true,
      value: { outcome: 'Denied', resource: null },
    })
    // A non-Found outcome carrying a resource, or Found without one, is not trusted.
    expect(decodeReadResult({ outcome: 'Denied', resource: bankPage(A) }, (r) => decodeBankAccountPage(r, A)).ok).toBe(false)
    expect(decodeReadResult({ outcome: 'Found', resource: null }, (r) => decodeBankAccountPage(r, A)).ok).toBe(false)
  })

  it('a list page decodes and carries the cursor verbatim', () => {
    const page = decodeSourcePage({ companyId: A, items: [sourceSummary(A)], nextCursor: 'opaque==' }, A)
    expect(page.ok && page.value.nextCursor).toBe('opaque==')
  })
})

describe('negative example results', () => {
  it.each([
    ['unavailableResult', 'Unavailable'],
    ['conflictResult', 'VersionConflict'],
    ['idempotencyConflictResult', 'IdempotencyConflict'],
  ] as const)('%s decodes as %s with no resource', (name, outcome) => {
    const decoded = decodeCommandResult(NEGATIVE_EXAMPLE[name], A)
    expect(decoded.ok && decoded.value.outcome).toBe(outcome)
    expect(decoded.ok && decoded.value.resource).toBeNull()
  })

  it('a redacted amount and an unavailable allocation decode without any digits', () => {
    const detail = decodeSourceDetail(
      sourceDetail(A, { source: { stage: 'Recorded', amount: NEGATIVE_EXAMPLE.redactedAmount }, unallocated: NEGATIVE_EXAMPLE.unavailableAllocation }),
      A,
    )
    expect(detail.ok).toBe(true)
    if (detail.ok) {
      expect(detail.value.source.amount).toEqual({ disclosure: 'Redacted', money: null })
      expect(JSON.stringify(detail.value)).not.toContain('"amount":"0"')
    }
  })
})

describe('fail-closed mutations of the normal resource', () => {
  const resource = NORMAL_EXAMPLE.draftSaveResult.resource

  function mutated(edit: (detail: Record<string, any>) => void): unknown {
    const detail = clone(resource) as Record<string, any>
    edit(detail)
    return detail
  }

  it.each([
    ['numeric amount', (d: Record<string, any>) => (d.source.amount.money.amount = 1000)],
    ['exponent amount', (d: Record<string, any>) => (d.source.amount.money.amount = '1e3')],
    ['zero source amount', (d: Record<string, any>) => (d.source.amount.money.amount = '0')],
    ['instant as occurredOn', (d: Record<string, any>) => (d.source.occurredOn = '2026-09-13T00:00:00Z')],
    ['numeric version', (d: Record<string, any>) => (d.source.version = 9007199254740993)],
    ['blank version', (d: Record<string, any>) => (d.source.version = '')],
    ['unknown member', (d: Record<string, any>) => (d.balance = '1000')],
    ['missing nullable member', (d: Record<string, any>) => delete d.source.valueOn],
    ['foreign company', (d: Record<string, any>) => (d.source.companyId = 'bbbbbbbb-0000-4000-8000-000000000002')],
    ['money in another currency', (d: Record<string, any>) => (d.source.amount.money.currencyId = EXAMPLE_ACCOUNT)],
    ['redacted amount with digits', (d: Record<string, any>) => (d.source.amount = { disclosure: 'Redacted', money: { amount: '1000', currencyId: EXAMPLE_CURRENCY } })],
    ['unknown stage token', (d: Record<string, any>) => (d.source.stage = 'Posted')],
    ['unknown disclosure token', (d: Record<string, any>) => (d.source.amount.disclosure = 'Hidden')],
    ['integer enum', (d: Record<string, any>) => (d.source.stage = 0)],
    ['unallocated unavailable but amount visible', (d: Record<string, any>) => (d.unallocated.amount = { disclosure: 'Visible', money: { amount: '0', currencyId: EXAMPLE_CURRENCY } })],
    ['known allocation with unavailable amount', (d: Record<string, any>) => (d.unallocated.knowledge = 'Known')],
    ['nil party id', (d: Record<string, any>) => (d.source.partyId = '00000000-0000-0000-0000-000000000000')],
    ['profile version with leading zero', (d: Record<string, any>) => (d.profile.version = '09')],
  ])('rejects %s', (_label, edit) => {
    expect(decodeSourceDetail(mutated(edit), A).ok).toBe(false)
  })

  it('AG-078: a collection receipt carries its instrument link, an unknown link stays a collection, a malformed one fails', () => {
    const id = 'cccccccc-0000-4000-8000-000000000078'
    const linked = decodeSourceDetail(mutated((d) => (d.collectedInstrument = { instrumentId: id })), A)
    expect(linked.ok && linked.value.collectedInstrument).toEqual({ instrumentId: id })
    const unknown = decodeSourceDetail(mutated((d) => (d.collectedInstrument = { instrumentId: null })), A)
    expect(unknown.ok && unknown.value.collectedInstrument).toEqual({ instrumentId: null })
    const plain = decodeSourceDetail(resource, A)
    expect(plain.ok && 'collectedInstrument' in plain.value).toBe(false)
    expect(decodeSourceDetail(mutated((d) => (d.collectedInstrument = null)), A).ok).toBe(false)
    expect(decodeSourceDetail(mutated((d) => (d.collectedInstrument = { instrumentId: 'x' })), A).ok).toBe(false)
    expect(decodeSourceDetail(mutated((d) => (d.collectedInstrument = { instrumentId: id, extra: 1 })), A).ok).toBe(false)
  })

  it('FNS-D263: the purpose members are optional, belong together and never invent an amount', () => {
    const id = 'cccccccc-0000-4000-8000-000000000263'
    const currencyId = (resource.source as { currencyId: string }).currencyId
    const amount = (text: string) => ({ disclosure: 'Visible', money: { amount: text, currencyId } })
    const customer = { purpose: 'CustomerReceipt', purposeChosenBy: 'SENTETIK-secen', confirmedOpenAdvance: amount('200'), openAdvance: amount('200') }
    const refund = { purpose: 'SupplierAdvanceRefund', purposeChosenBy: 'SENTETIK-secen', refundsAdvanceId: id, advanceRefund: amount('0') }
    // FNS-D312: money for a supplier return names the return; it is no advance refund.
    const returned = { purpose: 'SupplierReturnRefund', purposeChosenBy: 'SENTETIK-secen', refundsReturnId: id, returnRefund: amount('10') }
    for (const facts of [customer, refund, returned, { underAdvanceReview: amount('200') }, { openAdvance: { disclosure: 'Redacted', money: null } }]) {
      const decoded = decodeSourceDetail(mutated((d) => Object.assign(d, facts)), A)
      expect(decoded.ok && decoded.value).toMatchObject(facts)
    }
    const plain = decodeSourceDetail(resource, A)
    expect(plain.ok && 'purpose' in plain.value).toBe(false)
    for (const wrong of [{ ...customer, purpose: 'Other' }, { ...customer, purpose: null }, { purpose: 'CustomerReceipt' }, { purposeChosenBy: 'x' },
      { ...refund, refundsAdvanceId: undefined }, { ...customer, refundsAdvanceId: id }, { ...customer, advanceRefund: amount('1') },
      { ...returned, refundsReturnId: undefined }, { ...returned, refundsAdvanceId: id }, { ...returned, advanceRefund: amount('1') },
      { ...refund, returnRefund: amount('1') }, { ...refund, refundsReturnId: id }, { returnRefund: amount('1') },
      { ...refund, confirmedOpenAdvance: amount('1') }, { underAdvanceReview: amount('-1') }]) {
      expect(decodeSourceDetail(mutated((d) => Object.assign(d, wrong)), A).ok, JSON.stringify(wrong)).toBe(false)
    }
  })

  it('FNS-D312: the open returns are omitted or named, never an empty or half-readable list', () => {
    const [account, currencyId, id] = ['aaaaaaaa-0000-4000-8000-000000000312', 'bbbbbbbb-0000-4000-8000-000000000312', 'cccccccc-0000-4000-8000-000000000312']
    const amount = (text: string) => ({ disclosure: 'Visible', money: { amount: text, currencyId } })
    const body = { companyAccountId: account, currencyId, total: amount('0'), items: [] }
    const row = { returnId: id, documentId: id, businessDate: '2026-12-01', amount: amount('400.00'), left: amount('250.00') }
    const decode = (returns?: unknown) => decodeReceiptOpenAdvances(account, currencyId)(returns === undefined ? body : { ...body, returns })
    expect(decode()).toEqual({ ok: true, value: { total: amount('0'), items: [], returns: [] } })
    expect(decode([row])).toEqual({ ok: true, value: { total: amount('0'), items: [], returns: [row] } })
    for (const wrong of [[], null, [{ ...row, returnId: '' }], [{ ...row, businessDate: '2026-02-30' }], [{ ...row, left: amount('-1') }], [{ ...row, extra: 1 }]]) {
      expect(decode(wrong).ok, JSON.stringify(wrong)).toBe(false)
    }
  })

  it('source and bank versions are opaque strings: etag-v1 is valid, blank is not', () => {
    expect(decodeSourceDetail(mutated((d) => (d.source.version = 'etag-v1')), A).ok).toBe(true)
    expect(decodeSourceDetail(mutated((d) => (d.source.version = '   ')), A).ok).toBe(false)
    expect(decodeBankAccountPage(bankPage(A, [bankAccount(A, { version: 'etag-v1' })]), A).ok).toBe(true)
    expect(decodeBankAccountPage(bankPage(A, [bankAccount(A, { version: '' })]), A).ok).toBe(false)
  })

  it('a profile version is a positive Int64: MaxValue passes, MaxValue + 1 does not', () => {
    expect(decodeSourceDetail(mutated((d) => (d.profile.version = '9223372036854775807')), A).ok).toBe(true)
    expect(decodeSourceDetail(mutated((d) => (d.profile.version = '9223372036854775808')), A).ok).toBe(false)
    expect(decodeSourceDetail(mutated((d) => (d.profile.version = '10000000000000000000')), A).ok).toBe(false)
    expect(decodeSourceDetail(mutated((d) => (d.profile.version = 'etag-v1')), A).ok).toBe(false)
  })

  it('accepts a known zero unallocated amount — nothing left is a real answer', () => {
    const detail = mutated((d) => {
      d.source.stage = 'Reversed'
      d.unallocated = { knowledge: 'Known', amount: { disclosure: 'Visible', money: { amount: '0', currencyId: EXAMPLE_CURRENCY } } }
    })
    expect(decodeSourceDetail(detail, A).ok).toBe(true)
  })

  it('a Succeeded result without a resource, or a failure with one, is not trusted', () => {
    expect(decodeCommandResult({ ...NORMAL_EXAMPLE.draftSaveResult, resource: null }, A).ok).toBe(false)
    expect(decodeCommandResult({ ...NEGATIVE_EXAMPLE.conflictResult, resource }, A).ok).toBe(false)
    expect(decodeCommandResult({ ...NEGATIVE_EXAMPLE.conflictResult, outcome: 3 }, A).ok).toBe(false)
  })

  it('a bank page item from another company is refused', () => {
    expect(decodeBankAccountPage(bankPage(A, [bankAccount('bbbbbbbb-0000-4000-8000-000000000002')]), A).ok).toBe(false)
    expect(decodeBankAccountPage(bankPage(A, [bankAccount(A, { isUsableForReceipt: 'yes' })]), A).ok).toBe(false)
  })
})

describe('DEC-FIN-014 customer POS collection detail', () => {
  const visible = (amount: string) => ({ disclosure: 'Visible', money: { amount, currencyId: EXAMPLE_CURRENCY } })
  const withPos = (pos: unknown, overrides: Record<string, unknown> = {}) => ({ ...sourceDetail(A, overrides), pos })

  it('decodes gross, commission and net kept apart; a bank transfer has pos null', () => {
    const decoded = decodeSourceDetail(withPos({ commissionBearer: 'Company', commission: visible('25.5'), bankNet: visible('974.5') }), A)
    expect(decoded.ok && decoded.value.pos).toEqual({ commissionBearer: 'Company', commission: visible('25.5'), bankNet: visible('974.5') })
    const transfer = decodeSourceDetail(sourceDetail(A), A)
    expect(transfer.ok && transfer.value.pos).toBeNull()
  })

  it.each([
    ['amounts that do not add up', { commissionBearer: 'Company', commission: visible('25.5'), bankNet: visible('975') }],
    ['a net equal to zero', { commissionBearer: 'Company', commission: visible('1000'), bankNet: visible('0') }],
    ['an unknown bearer', { commissionBearer: 'Supplier', commission: visible('25.5'), bankNet: visible('974.5') }],
    ['a bearer as a number', { commissionBearer: 1, commission: visible('25.5'), bankNet: visible('974.5') }],
    ['a disclosure other than the gross', { commissionBearer: 'Company', commission: { disclosure: 'Redacted', money: null }, bankNet: visible('974.5') }],
    ['an unknown member', { commissionBearer: 'Company', commission: visible('25.5'), bankNet: visible('974.5'), rate: '2.5' }],
    ['a missing member', { commissionBearer: 'Company', commission: visible('25.5') }],
    ['another currency', { commissionBearer: 'Company', commission: { disclosure: 'Visible', money: { amount: '25.5', currencyId: EXAMPLE_ACCOUNT } }, bankNet: visible('974.5') }],
  ])('refuses %s', (_label, pos) => expect(decodeSourceDetail(withPos(pos), A).ok).toBe(false))

  it('a Record result without the amount grant decodes with a redacted known unallocated amount', () => {
    const redacted = { disclosure: 'Redacted', money: null }
    const decoded = decodeCommandResult({
      outcome: 'Succeeded',
      isReplay: true,
      originalCorrelationId: 'SENTETIK-first',
      issues: [],
      resource: withPos({ commissionBearer: 'Company', commission: redacted, bankNet: redacted }, {
        source: { stage: 'Recorded', amount: redacted },
        recordedAtUtc: '2026-09-13T08:00:00Z',
        unallocated: { knowledge: 'Known', amount: redacted },
      }),
    }, A)
    expect(decoded.ok && decoded.value.outcome === 'Succeeded' && decoded.value.resource.unallocated)
      .toEqual({ knowledge: 'Known', amount: redacted })
  })

  it('a redacted gross carries redacted POS amounts and no digits', () => {
    const redacted = { disclosure: 'Redacted', money: null }
    const decoded = decodeSourceDetail(withPos({ commissionBearer: 'Customer', commission: redacted, bankNet: redacted },
      { source: { amount: redacted } }), A)
    expect(decoded.ok && decoded.value.pos).toEqual({ commissionBearer: 'Customer', commission: redacted, bankNet: redacted })
  })
})


describe('Q7 recorded receipt number source binding', () => {
  it('accepts only a recorded source whose displayed number agrees with its immutable proof', () => {
    const documentNumber = { number: 'MAK-2026-000001', formatVersion: '1' }
    const receipt = sourceDetail(A, { source: { stage: 'Recorded', sourceNumber: documentNumber.number }, recordedAtUtc: '2026-11-17T09:00:00Z' })
    expect(decodeSourceDetail({ ...receipt, documentNumber }, A).ok).toBe(true)
    expect(decodeSourceDetail({ ...receipt, documentNumber: { ...documentNumber, number: 'MAK-2026-000002' } }, A).ok).toBe(false)
    expect(decodeSourceDetail({ ...receipt, documentNumber: null }, A).ok).toBe(false)
    expect(decodeSourceDetail({ ...sourceDetail(A), documentNumber }, A).ok).toBe(false)
    expect(decodeSourceDetail(sourceDetail(A), A).ok).toBe(true)
  })
})

describe('E-35 cash receipt source (FNS-D207, FNS-D211)', () => {
  const cash = (status: string | undefined, approval: unknown, stage = 'Recorded') => ({
    ...sourceDetail(A, { source: { stage, treasuryKind: 'Cash', ...(status === undefined ? {} : { cashApprovalStatus: status }) } }),
    recordedAtUtc: stage === 'Draft' ? null : '2026-12-15T08:00:00Z',
    bankReference: null,
    ...(approval === undefined ? {} : { cashApproval: approval }),
  })
  const pending = { status: 'Pending', decidedBy: null, decidedAtUtc: null, rejectionReason: null }

  it('decodes a pending, an approved and a rejected cash receipt with their decision', () => {
    const decoded = decodeSourceDetail(cash('Pending', pending), A)
    expect(decoded.ok && [decoded.value.source.treasuryKind, decoded.value.source.cashApprovalStatus, decoded.value.cashApproval]).toEqual(['Cash', 'Pending', pending])
    expect(decodeSourceDetail(cash('Approved', { status: 'Approved', decidedBy: 'SENTETIK onaylayan', decidedAtUtc: '2026-12-15T09:00:00Z', rejectionReason: null }), A).ok).toBe(true)
    expect(decodeSourceDetail(cash('Rejected', { status: 'Rejected', decidedBy: 'SENTETIK reddeden', decidedAtUtc: '2026-12-15T09:00:00Z', rejectionReason: 'SENTETIK sayım tutmadı' }, 'Reversed'), A).ok).toBe(true)
    const draft = decodeSourceDetail(cash(undefined, undefined, 'Draft'), A)
    expect(draft.ok && draft.value.source.treasuryKind).toBe('Cash')
    const bank = decodeSourceDetail(sourceDetail(A), A)
    expect(bank.ok && ['treasuryKind' in bank.value.source, 'cashApproval' in bank.value]).toEqual([false, false])
  })

  it.each([
    ['a status without its decision', cash('Pending', undefined)],
    ['a decision without its status', cash(undefined, pending)],
    ['statuses that disagree', cash('Approved', pending)],
    ['an approval without a decider', cash('Approved', { status: 'Approved', decidedBy: null, decidedAtUtc: null, rejectionReason: null })],
    ['a pending decision with a decider', cash('Pending', { ...pending, decidedBy: 'SENTETIK' })],
    ['a rejection without its reason', cash('Rejected', { status: 'Rejected', decidedBy: 'SENTETIK', decidedAtUtc: '2026-12-15T09:00:00Z', rejectionReason: null }, 'Reversed')],
    ['an approval state on a draft', cash('Pending', pending, 'Draft')],
    ['a bank book named Bank', { ...sourceDetail(A, { source: { treasuryKind: 'Bank' } }) }],
    ['an unknown status', cash('Waiting', { ...pending, status: 'Waiting' })],
  ])('refuses %s', (_label, body) => expect(decodeSourceDetail(body, A).ok).toBe(false))
})
